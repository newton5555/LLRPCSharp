//! Typed v2 NDJSON boundary. No SDK or terminal rendering dependencies.
use serde::Deserialize;
use std::{collections::BTreeMap,io::{self,BufRead,Read}};

pub const VERSION:u32=2;
const MAX_EVENT_BYTES:u64=1024*1024;

#[derive(Debug,Deserialize,PartialEq,Eq)]
#[serde(rename_all="snake_case")]
pub enum ResultCode{Ok,Cancelled,Busy,InvalidCommand,Failed}

#[derive(Debug,Deserialize)]
#[serde(tag="kind",rename_all="snake_case")]
pub enum ResultData{
    Status{
        simulated:bool,connected:bool,endpoint:String,inventory:String,frames:bool,
    },
    Capabilities{capabilities:ReaderCapabilities},
    InventoryIntent{action:String,intent:InventoryIntent,applied:Option<InventoryIntent>,pending:bool,
        #[serde(rename="isValid")] is_valid:Option<bool>},
    #[serde(rename_all="camelCase")]
    InventoryStatus{status:InventoryReaderState,intent:Option<InventoryIntent>,applied:Option<InventoryIntent>,
        pending:bool,is_caller_authored:Option<bool>,observed_managed_state:Option<String>,
        session_state:Option<String>,session_completed:Option<bool>,dropped_reports:Option<u64>},
    InventoryReports{total:usize,reports:Vec<InventoryReport>},
}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct InventoryReaderState{
    operation_state:String,
    resource_mode:String,
    observed_state:String,
    applied_ro_spec_id:Option<u32>,
    has_foreign_resources:Option<bool>,
}
#[derive(Debug,Deserialize)]
pub struct InventoryReport{epc:String,tid:String,antenna:Option<u16>,rssi:Option<i8>,seen:Option<u16>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ReaderCapabilities{
    max_number_of_antennas:u16,
    can_set_antenna_properties:bool,
    has_utc_clock_capability:bool,
    maximum_receive_sensitivity_dbm:Option<i16>,
    tx_powers:Vec<TxPower>,
    rx_sensitivities:Vec<RxSensitivity>,
    tx_frequencies:Vec<u32>,
    hop_tables:Vec<HopTable>,
    rf_modes:Vec<RfMode>,
    resource_limits:ResourceLimits,
    additional_parameter_count:u32,
}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct TxPower{index:u16,transmit_power_dbm:f64}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct RxSensitivity{index:u16,receive_sensitivity_db:i32}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct HopTable{hop_table_id:u8,frequencies:Vec<u32>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct RfMode{mode_identifier:u32}
#[derive(Debug,Deserialize)]
struct ResourceLimits{
    #[serde(rename="maxNumROSpecs")]
    max_ro_specs:Option<u32>,
    #[serde(rename="maxNumAccessSpecs")]
    max_access_specs:Option<u32>,
    #[serde(rename="maxNumOpSpecsPerAccessSpec")]
    max_op_specs:Option<u32>,
    #[serde(rename="maxNumSelectFiltersPerQuery")]
    max_select_filters:Option<u32>,
}
impl ReaderCapabilities{
    fn render(&self)->String{
        let yes_no=|value:bool|if value{"yes"}else{"no"};
        let limit=|value:Option<u32>|value.map_or_else(||"unknown".into(),|n|n.to_string());
        let list=|values:Vec<String>|if values.is_empty(){"none reported".into()}else{values.join(", ")};
        let frequency=|khz:u32|format!("{:.3} MHz",khz as f64/1000.0);
        let mut rows=vec![
            "Reader capabilities".into(),
            format!("Max antennas: {}",self.max_number_of_antennas),
            format!("Set antenna properties: {}",yes_no(self.can_set_antenna_properties)),
            format!("UTC clock: {}",yes_no(self.has_utc_clock_capability)),
            format!("Max Rx sensitivity: {}",self.maximum_receive_sensitivity_dbm.map_or_else(||"unknown".into(),|n|format!("{n} dBm"))),
            format!("Tx power: {}",list(self.tx_powers.iter().map(|p|format!("{}: {:.2} dBm",p.index,p.transmit_power_dbm)).collect())),
            format!("Rx sensitivity: {}",list(self.rx_sensitivities.iter().map(|p|format!("{}: {} dB offset",p.index,p.receive_sensitivity_db)).collect())),
            format!("Frequencies: {}",list(self.tx_frequencies.iter().copied().map(frequency).collect())),
            format!("RF modes: {}",list(self.rf_modes.iter().map(|m|m.mode_identifier.to_string()).collect())),
            format!("Max ROSpecs: {}",limit(self.resource_limits.max_ro_specs)),
            format!("Max AccessSpecs: {}",limit(self.resource_limits.max_access_specs)),
            format!("Max OpSpecs/AccessSpec: {}",limit(self.resource_limits.max_op_specs)),
            format!("Max select filters: {}",limit(self.resource_limits.max_select_filters)),
            format!("Additional parameters: {}",self.additional_parameter_count),
        ];
        for table in &self.hop_tables{
            rows.push(format!("Hop table {}: {}",table.hop_table_id,list(table.frequencies.iter().copied().map(frequency).collect())));
        }
        rows.join("\n")
    }
}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct InventoryIntent{
    antenna_ids:Vec<u16>,
    session:u8,
    tag_population_estimate:u16,
    mode_index:u16,
    tari:u16,
    report_every_n_tags:u16,
    priority:u8,
}
impl InventoryIntent{
    fn render(&self)->String{
        let antennas=if self.antenna_ids==[0]{"all".into()}else{
            self.antenna_ids.iter().map(u16::to_string).collect::<Vec<_>>().join(",")
        };
        format!("Antennas: {antennas} | Session: {} | Population: {} | Mode: {} | Tari: {} | Report every: {} | Priority: {}",
            self.session,self.tag_population_estimate,self.mode_index,self.tari,self.report_every_n_tags,self.priority)
    }
}
impl ResultData{
    // Status is deliberately rendered from data, not inferred from Host text.
    pub fn status_text(&self)->String{
        match self{
            Self::Capabilities{capabilities}=>capabilities.render(),
            Self::InventoryIntent{action,intent,applied,pending,is_valid}=>{
                let mut rows=vec![
                    match action.as_str(){
                        "inventory.set"=>"Inventory intent updated",
                        "inventory.prepare"=>"Inventory prepared",
                        "inventory.reset"=>"Inventory intent reset to defaults",
                        "inventory.clear"=>"Managed inventory cleared; local intent retained",
                        "inventory.load"=>"Inventory intent loaded",
                        "inventory.save"=>"Inventory intent saved",
                        "inventory.validate"=>"Inventory validation",
                        _=>"Inventory intent",
                    }.to_string(),
                    format!("Current intent: {}",intent.render()),
                    format!("Applied intent: {}",applied.as_ref().map_or_else(||"none".into(),InventoryIntent::render)),
                    format!("Pending changes: {}",if *pending{"yes"}else{"no"}),
                ];
                if let Some(valid)=is_valid{rows.push(format!("Valid: {}",if *valid{"yes"}else{"no"}));}
                rows.join("\n")
            },
            Self::InventoryStatus{status,intent,applied,pending,is_caller_authored,observed_managed_state,session_state,session_completed,dropped_reports}=>{
                let flag=|value:Option<bool>|value.map_or("unknown",|v|if v{"yes"}else{"no"});
                let claim=is_caller_authored.map_or("none",|v|if v{"caller-authored plan"}else{"ordinary settings"});
                format!("Inventory status\nOperation: {} | Resource mode: {}\nObservation: {} | Foreign resources: {}\nApplied graph: {} | ROSpec: {} | Observed state: {}\nLocal session: {} | Completed: {} | Dropped reports: {}\nCurrent intent: {}\nApplied intent: {}\nPending changes: {}",
                    status.operation_state,status.resource_mode,status.observed_state,flag(status.has_foreign_resources),
                    claim,status.applied_ro_spec_id.map_or_else(||"none".into(),|n|n.to_string()),observed_managed_state.as_deref().unwrap_or("unknown"),
                    session_state.as_deref().unwrap_or("none"),flag(*session_completed),dropped_reports.map_or_else(||"unknown".into(),|n|n.to_string()),
                    intent.as_ref().map_or_else(||"not initialized".into(),InventoryIntent::render),
                    applied.as_ref().map_or_else(||"none".into(),InventoryIntent::render),if *pending{"yes"}else{"no"})
            },
            Self::InventoryReports{total,reports}=>{
                let mut rows=vec![format!("Reader reports: {total} returned; showing {} (separate from live telemetry)",reports.len())];
                for report in reports{
                    rows.push(format!("EPC: {} | TID: {} | Antenna: {} | RSSI: {} | Seen: {}",
                        report.epc,if report.tid.is_empty(){"-"}else{&report.tid},
                        report.antenna.map_or_else(||"-".into(),|v|v.to_string()),
                        report.rssi.map_or_else(||"-".into(),|v|v.to_string()),
                        report.seen.map_or_else(||"-".into(),|v|v.to_string())));
                }
                rows.join("\n")
            },
            Self::Status{simulated:true,inventory,frames,..}=>{
                format!("SIMULATED host; inventory={}; frames={}",if inventory=="running"{"True"}else{"False"},if *frames{"True"}else{"False"})
            },
            Self::Status{connected:false,..}=>"SDK disconnected".into(),
            Self::Status{endpoint,inventory,..}=>format!("SDK connected=True; endpoint={endpoint}; inventory={inventory}"),
        }
    }
}
#[derive(Debug,Deserialize)]
#[serde(tag="type",rename_all="snake_case")]
pub enum HostEvent{
    Hello{protocol:u32,simulated:bool,commands:Vec<String>,hints:BTreeMap<String,String>},
    Inventory{running:bool,total:u64,unique:u64,rate:i64,tags:serde_json::Value,
        #[serde(default)] untracked:u64, #[serde(default)] dropped:u64},
    Connection{connected:bool,endpoint:String},
    Monitor{frames:bool},
    Started{id:u64,text:String,cancellable:bool},
    Result{id:u64,code:ResultCode,text:String,data:Option<ResultData>},
    Notice{text:String},
    Frame{text:String},
    Error{text:String},
    ProtocolError{text:String},
}
pub fn read_event(reader:&mut impl BufRead)->io::Result<Option<HostEvent>>{
    let mut line=Vec::new();
    let len=reader.take(MAX_EVENT_BYTES+1).read_until(b'\n',&mut line)?;
    if len==0{return Ok(None);}
    if len as u64>MAX_EVENT_BYTES || line.last()!=Some(&b'\n'){
        return Err(io::Error::new(io::ErrorKind::InvalidData,"Host event exceeds limit or is not newline terminated"));
    }
    serde_json::from_slice(&line).map(Some).map_err(|_|io::Error::new(io::ErrorKind::InvalidData,"Invalid v2 host event"))
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn explicit_result_code_and_structured_status(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"wrong display","data":{"kind":"status","simulated":true,"connected":false,"endpoint":"","inventory":"running","frames":false}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        match event{HostEvent::Result{code:ResultCode::Ok,data:Some(data),..}=>assert_eq!(data.status_text(),"SIMULATED host; inventory=True; frames=False"),_=>panic!("unexpected event")}
    }
    #[test]fn capabilities_are_rendered_from_typed_payload(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"not the display","data":{"kind":"capabilities","capabilities":{"maxNumberOfAntennas":4,"canSetAntennaProperties":true,"hasUtcClockCapability":false,"maximumReceiveSensitivityDbm":null,"txPowers":[{"index":1,"transmitPowerDbm":30.0}],"rxSensitivities":[{"index":2,"receiveSensitivityDb":3}],"txFrequencies":[920125],"hopTables":[],"rfModes":[{"modeIdentifier":5}],"resourceLimits":{"maxNumROSpecs":0,"maxNumAccessSpecs":null},"additionalParameterCount":0}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected capabilities");};
        let text=data.status_text();
        assert!(text.contains("Max antennas: 4"));
        assert!(text.contains("1: 30.00 dBm"));
        assert!(text.contains("2: 3 dB offset"));
        assert!(text.contains("920.125 MHz"));
        assert!(text.contains("RF modes: 5"));
        assert!(text.contains("Max ROSpecs: 0"));
        assert!(text.contains("Max AccessSpecs: unknown"));
    }
    #[test]fn inventory_intent_distinguishes_pending_and_applied(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"inventory_intent","action":"inventory.set","intent":{"antennaIds":[1],"session":2,"tagPopulationEstimate":64,"modeIndex":0,"tari":0,"reportEveryNTags":1,"priority":0},"applied":{"antennaIds":[1],"session":1,"tagPopulationEstimate":64,"modeIndex":0,"tari":0,"reportEveryNTags":1,"priority":0},"pending":true,"isValid":true}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected intent");};
        let text=data.status_text();
        assert!(text.contains("Current intent: Antennas: 1 | Session: 2"));
        assert!(text.contains("Applied intent: Antennas: 1 | Session: 1"));
        assert!(text.contains("Pending changes: yes"));
    }
    #[test]fn inventory_status_does_not_treat_stale_observation_as_known(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"inventory_status","status":{"operationState":"Idle","resourceMode":"StateUnknown","observedState":"Stale","appliedRoSpecId":null,"hasForeignResources":null},"intent":null,"applied":null,"pending":true,"isCallerAuthored":null,"observedManagedState":null,"sessionState":null,"sessionCompleted":null,"droppedReports":null}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected inventory status");};
        let text=data.status_text();
        assert!(text.contains("Observation: Stale | Foreign resources: unknown"));
        assert!(text.contains("Applied graph: none"));
        assert!(text.contains("Current intent: not initialized"));
        assert!(text.contains("Pending changes: yes"));
    }
    #[test]fn reader_reports_show_bounded_rows_and_explicit_total(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"inventory_reports","total":120,"reports":[{"epc":"ABCD","tid":"","antenna":1,"rssi":-67,"seen":3}]}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected reader reports");};
        let text=data.status_text();
        assert!(text.contains("120 returned; showing 1"));
        assert!(text.contains("EPC: ABCD | TID: - | Antenna: 1 | RSSI: -67 | Seen: 3"));
    }
    #[test]fn rejects_missing_or_invalid_required_fields(){
        for s in [r#"{"type":"result","id":1,"ok":true,"text":"old"}"#,r#"{"type":"result","id":1,"code":"maybe","text":"x"}"#,r#"{"type":"inventory","running":true,"total":-1,"unique":2,"rate":0,"tags":[]}"#]{
            assert!(serde_json::from_str::<HostEvent>(s).is_err());
        }
    }
    #[test]fn bounded_line_and_eof(){
        let mut input=io::Cursor::new(b"{\"type\":\"notice\",\"text\":\"ok\"}\n");
        assert!(matches!(read_event(&mut input).unwrap(),Some(HostEvent::Notice{..})));
        assert!(read_event(&mut input).unwrap().is_none());
        let mut large=io::Cursor::new(vec![b'x';MAX_EVENT_BYTES as usize+2]);
        assert!(read_event(&mut large).is_err());
        let mut partial=io::Cursor::new(b"{\"type\":\"notice\",\"text\":\"ok\"}");
        assert!(read_event(&mut partial).is_err());
    }
}
