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
    Plan{action:String,message:String,plan:PlanView},
    PlanTree{fields:Vec<PlanTreeField>,truncated:bool},
    #[serde(rename_all="camelCase")]
    ExpertResources{resource:String,total:usize,items:Vec<ExpertResourceRow>,observed_state:String},
    #[serde(rename_all="camelCase")]
    ExpertMutation{resource:String,action:String,id:u32,ro_spec_id:Option<u32>,managed_or_reserved:bool,observed_state:String,message:String},
    #[serde(rename_all="camelCase")]
    ExpertSession{action:String,mode:String,ro_spec_id:u32,state:String,completed:bool,message:String},
    #[serde(rename_all="camelCase")]
    ExpertTree{scope:String,resource:String,resource_id:Option<u32>,fields:Vec<PlanTreeField>,truncated:bool},
    ExpertDefinition{action:String,message:String,definition:ExpertDefinitionView},
    TagTargets{total:usize,candidates:Vec<TagCandidate>,live:bool},
    TagRead{read:TagReadView},
    TagMutation{mutation:TagMutationView},
    #[serde(rename_all="camelCase")]
    ExpertReview{pending:Option<ExpertPendingMutation>,review_required:bool,observed_state:String,ro_specs:ExpertReviewList,access_specs:ExpertReviewList,message:String},
    #[serde(rename_all="camelCase")]
    ConfigurationRead{settings:serde_json::Value,captured_at_utc:String,antennas:Vec<serde_json::Value>,gpis:Vec<serde_json::Value>,vendor_status_keys:Vec<String>,#[serde(default)] vendor_parameters:Vec<VendorConfigurationParameter>},
    ConfigurationField{field:String,value:serde_json::Value},
    ConfigurationSaved{file:String},
    #[serde(rename_all="camelCase")]
    GpioPorts{direction:String,captured_at_utc:String,ports:Vec<GpioPort>},
    GpioMutation{outcome:String,port:u16,requested:bool,before:Option<bool>,readback:Option<bool>,
        confirmation:Option<String>,message:String},
    ConfigurationMutation{action:String,outcome:String,confirmation:Option<String>,before:serde_json::Value,candidate:serde_json::Value,
        changes:Vec<ConfigurationChange>,diagnostics:Vec<SettingsDiagnostic>,readback:Option<serde_json::Value>,message:String},
    InventoryIntent{action:String,intent:InventoryIntent,applied:Option<InventoryIntent>,pending:bool,
        #[serde(rename="isValid")] is_valid:Option<bool>,diagnostics:Option<Vec<SettingsDiagnostic>>},
    #[serde(rename_all="camelCase")]
    SettingsValidation{action:String,is_valid:bool,diagnostics:Vec<SettingsDiagnostic>},
    #[serde(rename_all="camelCase")]
    InventoryStatus{status:InventoryReaderState,intent:Option<InventoryIntent>,applied:Option<InventoryIntent>,
        pending:bool,is_caller_authored:Option<bool>,observed_managed_state:Option<String>,
        session_state:Option<String>,session_completed:Option<bool>,dropped_reports:Option<u64>,session_mode:Option<String>,session_ro_spec_id:Option<u32>},
    InventoryReports{total:usize,reports:Vec<InventoryReport>},
}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct PlanView{definition:Option<PlanDefinition>,lifetime:Option<String>,confirmed_deployment:bool,applied_ro_spec_id:Option<u32>,operation_state:String,#[serde(default)] authority:Option<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct PlanDefinition{protocol_version:String,ro_spec_type:String,access_spec_count:usize,ro_spec_hex:String,access_spec_hex:Vec<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct PlanTreeField{path:String,#[serde(rename="type")] field_type:String,kind:String,value:Option<String>,editable:bool,choices:Vec<String>,child_count:Option<usize>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ExpertDefinitionView{resource:String,protocol_version:String,id:Option<u32>,ro_spec_id:Option<u32>,parameter_hex:Option<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ExpertPendingMutation{resource:String,id:u32,action:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ExpertReviewList{resource:String,total:usize,items:Vec<ExpertResourceRow>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct TagCandidate{selector:String,epc:String,antenna:Option<u16>,reads:u64,rssi:Option<i8>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct TagOperationPreview{index:usize,operation:String,payload:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct TagOperationView{op_spec_id:u16,success:bool,read_data_hex:String,total_words:usize,truncated:bool,words_written:Option<u16>,error:Option<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct TagMutationView{action:String,selector:String,requested_antenna:u16,outcome:String,confirmation:Option<String>,requested:Vec<TagOperationPreview>,epc:Option<String>,tid:Option<String>,antenna:Option<u16>,expected_count:usize,results:Vec<TagOperationView>,review_required:bool,message:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct TagReadView{action:String,selector:String,bank:String,word:u16,count:u16,requested_antenna:u16,epc:String,tid:String,antenna:Option<u16>,op_spec_id:u16,success:bool,read_words:Vec<u16>,total_words:usize,read_data_hex:String,truncated:bool,error:Option<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ExpertResourceRow{id:u32,ro_spec_id:Option<u32>,state:String,#[serde(rename="type")] resource_type:String,managed_or_reserved:bool}
#[derive(Debug,Deserialize)]
pub struct VendorConfigurationParameter{vendor:String,field:String,syntax:String,value:serde_json::Value,reported:bool,writable:bool}
#[derive(Debug,Deserialize)]
pub struct GpioPort{port:u16,configured:Option<bool>,state:serde_json::Value}
#[derive(Debug,Deserialize)]
pub struct ConfigurationChange{path:String,before:Option<serde_json::Value>,after:Option<serde_json::Value>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct SettingsDiagnostic{code:String,severity:String,path:String,message:String}
impl SettingsDiagnostic{
    fn render(&self)->String{format!("{} [{}] {}: {}",self.severity,self.code,self.path,self.message)}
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
    #[serde(default)]
    advanced_parameters:Vec<InventoryParameter>,
    #[serde(default)]
    basic_parameters:Vec<InventoryBasicParameter>,
    #[serde(default)]
    antenna_configurations:Vec<InventoryAntennaConfiguration>,
    #[serde(default)]
    filters:Vec<InventoryFilter>,
    state_aware_singulation:Option<InventorySingulation>,
}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct InventoryParameter{option:String,value:String,unit:Option<String>,applicable:bool,verified_support:Option<bool>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct InventoryBasicParameter{option:String,choices:Vec<String>,choice_source:String,choices_complete:bool,max_value:Option<u32>,ranges:Vec<InventoryNumberRange>}
#[derive(Debug,Deserialize)]
struct InventoryNumberRange{min:u32,max:u32,step:u32}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct InventoryAntennaConfiguration{antenna_id:u16,receiver_sensitivity_index:Option<u16>,transmit_power_index:Option<u16>,hop_table_id:Option<u16>,channel_index:Option<u16>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct InventoryFilter{index:usize,memory_bank:u16,bit_pointer:u16,mask_hex:String,bit_length:u16,match_action:String,non_match_action:String,state_aware_action:Option<InventoryStateAwareFilter>}
#[derive(Debug,Deserialize)]
struct InventoryStateAwareFilter{target:String,action:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
struct InventorySingulation{target:String,selected_flag:String}
impl InventoryIntent{
    fn render(&self)->String{
        let antennas=if self.antenna_ids==[0]{"all".into()}else{
            self.antenna_ids.iter().map(u16::to_string).collect::<Vec<_>>().join(",")
        };
        let mut text=format!("Antennas: {antennas} | Session: {} | Population: {} | Mode: {} | Tari: {} | Report every: {} | Priority: {}",
            self.session,self.tag_population_estimate,self.mode_index,self.tari,self.report_every_n_tags,self.priority);
        let fields=self.advanced_parameters.iter().filter(|p|p.applicable).map(|p|
            format!("{}={}{}{}",p.option.trim_start_matches("--"),p.value,p.unit.as_ref().map_or(String::new(),|u|format!(" {u}")),if p.verified_support==Some(false){" (unverified)"}else{""})).collect::<Vec<_>>();
        if !fields.is_empty(){text.push_str(&format!("\n  {}",fields.join(" | ")));}
        let mut hints=Vec::new();
        for p in self.basic_parameters.iter().filter(|p|p.choice_source=="reader"){
            match p.option.as_str(){
                "--antennas"=>if let Some(max)=p.max_value{hints.push(format!("Available antennas: 1-{max} (or all)"));},
                "--mode"=>if !p.choices.is_empty(){
                    let shown=p.choices.iter().take(12).cloned().collect::<Vec<_>>().join(",");
                    hints.push(format!("Advertised RF modes: {}{}",shown,if p.choices_complete && p.choices.len()<=12{""}else{" ..."}));
                },
                "--tari"=>if !p.ranges.is_empty(){
                    let ranges=p.ranges.iter().map(|r|format!("{}-{} ns (step {})",r.min,r.max,r.step)).collect::<Vec<_>>().join(", ");
                    hints.push(format!("Advertised Tari: {ranges}"));
                },
                _=>{}
            }
        }
        if !hints.is_empty(){text.push_str(&format!("\n  {}",hints.join(" | ")));}
        let idx=|n:Option<u16>|n.map_or_else(||"none".into(),|n|n.to_string());
        for antenna in &self.antenna_configurations{
            let id=if antenna.antenna_id==0{"all".into()}else{antenna.antenna_id.to_string()};
            text.push_str(&format!("\n  Antenna {id} RF: Rx={} Tx={} Hop={} Channel={}",idx(antenna.receiver_sensitivity_index),idx(antenna.transmit_power_index),idx(antenna.hop_table_id),idx(antenna.channel_index)));
        }
        for filter in &self.filters{
            let action=filter.state_aware_action.as_ref().map_or_else(||format!("{}/{}",filter.match_action,filter.non_match_action),|a|format!("{} / {}",a.target,a.action));
            text.push_str(&format!("\n  Filter {}: bank={} pointer={} mask={} bits={} action={}",filter.index,filter.memory_bank,filter.bit_pointer,filter.mask_hex,filter.bit_length,action));
        }
        if let Some(s)=&self.state_aware_singulation{
            text.push_str(&format!("\n  State-aware singulation: target={} SL={}",s.target,s.selected_flag));
        }
        text
    }
}
impl ResultData{
    // Status is deliberately rendered from data, not inferred from Host text.
    pub fn status_text(&self)->String{
        match self{
            Self::Capabilities{capabilities}=>capabilities.render(),
            Self::ExpertResources{resource,total,items,observed_state}=>{
                let mut rows=vec![format!("{resource}: {total} item(s) | Observation: {observed_state}")];
                for item in items{
                    let target=item.ro_spec_id.map_or_else(String::new,|id|format!(" | ROSpec {id}"));
                    rows.push(format!("{} {}: {}{}{}",item.resource_type,item.id,item.state,target,if item.managed_or_reserved{" | managed/reserved"}else{""}));
                }
                if items.len()<*total{rows.push("List truncated.".into());}
                rows.join("\n")
            },
            Self::ExpertReview{pending,review_required,observed_state,ro_specs,access_specs,message}=>{
                let mut rows=vec![message.clone(),format!("Review required: {} | Observation: {observed_state}",if *review_required{"yes"}else{"no"})];
                if let Some(p)=pending{rows.push(format!("Previous action: {} {} {}",p.resource,p.id,p.action));}
                for list in [ro_specs,access_specs]{
                    rows.push(format!("{}: {} item(s)",list.resource,list.total));
                    for item in &list.items{
                        let target=item.ro_spec_id.map_or_else(String::new,|id|format!(" | ROSpec {id}"));
                        rows.push(format!("{} {}: {}{}{}",item.resource_type,item.id,item.state,target,if item.managed_or_reserved{" | managed/reserved"}else{""}));
                    }
                    if list.items.len()<list.total{rows.push("List truncated.".into());}
                }
                rows.join("\n")
            },
            Self::TagTargets{total,candidates,live}=>{
                let mut rows=vec![format!("Observed tag candidates: {total} | Live: {} | Uniqueness not proven; explicit target required",if *live{"yes"}else{"no"})];
                for tag in candidates{
                    rows.push(format!("{} | EPC: {} | Antenna: {} | Reads: {} | RSSI: {}",tag.selector,tag.epc,tag.antenna.map_or_else(||"-".into(),|v|v.to_string()),tag.reads,tag.rssi.map_or_else(||"-".into(),|v|v.to_string())));
                }
                if candidates.len()<*total{rows.push("Candidate list truncated.".into());}
                rows.join("\n")
            },
            Self::TagMutation{mutation:m}=>{
                let mut rows=vec![format!("Tag {}: {}",m.action,m.outcome),m.message.clone(),format!("Target: {} | Requested antenna: {}",m.selector,m.requested_antenna)];
                for op in &m.requested{rows.push(format!("{}: {} | {}",op.index,op.operation,op.payload));}
                if let Some(epc)=&m.epc{rows.push(format!("Actual EPC: {epc} | TID: {} | Antenna: {}",m.tid.as_deref().unwrap_or("-"),m.antenna.map_or_else(||"-".into(),|v|v.to_string())));}
                rows.push(format!("Results: {}/{}",m.results.len(),m.expected_count));
                for op in &m.results{
                    rows.push(format!("OpSpec {}: {} | Read: {} ({} words) | Written: {}{}",op.op_spec_id,if op.success{"SUCCESS"}else{"FAILED"},op.read_data_hex,op.total_words,op.words_written.map_or_else(||"-".into(),|v|v.to_string()),if op.truncated{" [truncated]"}else{""}));
                    if let Some(error)=&op.error{rows.push(format!("Error: {error}"));}
                }
                if let Some(c)=&m.confirmation{rows.push(format!("Confirmation: --confirm {c}"));}
                if m.review_required{rows.push("Tag review required; inspect before retrying.".into());}
                rows.join("\n")
            },
            Self::TagRead{read}=>{
                let mut rows=vec![format!("Tag {}: {}",read.action,if read.success{"SUCCESS"}else{"FAILED"}),
                    format!("Target: {} | Bank: {} | Word: {} | Count: {} | Requested antenna: {}",read.selector,read.bank,read.word,read.count,read.requested_antenna),
                    format!("EPC: {} | TID: {} | Antenna: {} | OpSpec: {}",read.epc,if read.tid.is_empty(){"-"}else{&read.tid},read.antenna.map_or_else(||"-".into(),|v|v.to_string()),read.op_spec_id),
                    format!("Data: {} | {} words (showing {})",if read.read_data_hex.is_empty(){"-"}else{&read.read_data_hex},read.total_words,read.read_words.len())];
                if read.truncated{rows.push("Read result truncated.".into());}
                if let Some(error)=&read.error{rows.push(format!("Error: {error}"));}
                rows.join("\n")
            },
            Self::ExpertDefinition{action,message,definition}=>{
                let mut rows=vec![format!("{} draft {action}: {message}",definition.resource),format!("Protocol: {}",definition.protocol_version)];
                if let Some(id)=definition.id{rows.push(format!("Local definition ID: {id}"));}
                else{rows.push("No local definition".into());}
                if let Some(target)=definition.ro_spec_id{rows.push(format!("Target ROSpec: {target}"));}
                if let Some(hex)=&definition.parameter_hex{rows.push(format!("Definition: {} bytes",hex.len()/2));}
                rows.join("\n")
            },
            Self::ExpertTree{scope,resource,resource_id,fields,truncated}=>{
                let mut rows=vec![format!("{scope} {resource} parameter tree | ID: {}",resource_id.map_or_else(||"unknown".into(),|v|v.to_string()))];
                for field in fields{
                    let mut line=format!("{} [{} / {}]",field.path,field.field_type,field.kind);
                    if let Some(value)=&field.value{line.push_str(&format!(" = {value}"));}
                    if let Some(count)=field.child_count{line.push_str(&format!(" ({count})"));}
                    if field.editable{line.push_str(" [editable]");}
                    if !field.choices.is_empty(){line.push_str(&format!(" choices: {}",field.choices.join(", ")));}
                    rows.push(line);
                }
                if *truncated{rows.push("Tree truncated; select a subtree path.".into());}
                rows.join("\n")
            },
            Self::ExpertSession{action,mode,ro_spec_id,state,completed,message}=>format!("ROSpec {ro_spec_id}: {action}\n{message}\nSession mode: {mode} | State: {state} | Completed: {}",if *completed{"yes"}else{"no"}),
            Self::ExpertMutation{resource,action,id,ro_spec_id,managed_or_reserved,observed_state,message}=>{
                let mut rows=vec![format!("{resource} {id}: {action}"),message.clone(),format!("Observation: {observed_state}")];
                if let Some(target)=ro_spec_id{rows.push(format!("Target ROSpec: {target}"));}
                if *managed_or_reserved{rows.push("Managed/reserved resource; inspect SDK authority.".into());}
                rows.join("\n")
            },
            Self::PlanTree{fields,truncated}=>{
                let mut rows=vec!["Local Plan parameter tree (zero-based collection indexes)".to_string()];
                for field in fields{
                    let mut line=format!("{} [{} / {}]",field.path,field.field_type,field.kind);
                    if let Some(value)=&field.value{line.push_str(&format!(" = {value}"));}
                    if let Some(count)=field.child_count{line.push_str(&format!(" ({count})"));}
                    if field.editable{line.push_str(" [editable]");}
                    if !field.choices.is_empty(){line.push_str(&format!(" choices: {}",field.choices.join(", ")));}
                    rows.push(line);
                }
                if *truncated{rows.push("Tree truncated; use plan tree <path> to inspect a subtree.".into());}
                rows.join("\n")
            },
            Self::Plan{action,message,plan}=>{
                let mut rows=vec![format!("{action}: {message}"),format!("Operation: {} | Confirmed deployment: {}",plan.operation_state,if plan.confirmed_deployment{"yes"}else{"no"})];
                if let Some(authority)=&plan.authority{rows.push(format!("Authority: {authority}"));}
                if let Some(id)=plan.applied_ro_spec_id{rows.push(format!("Applied ROSpec: {id}"));}
                if let Some(lifetime)=&plan.lifetime{rows.push(format!("Lifetime: {lifetime}"));}
                if let Some(d)=&plan.definition{
                    rows.push(format!("Local Plan: {} | {} | {} AccessSpecs",d.protocol_version,d.ro_spec_type,d.access_spec_count));
                    if action=="plan.show"{
                        rows.push(format!("ROSpec: {}",d.ro_spec_hex));
                        for (i,hex) in d.access_spec_hex.iter().enumerate(){rows.push(format!("AccessSpec {}: {hex}",i+1));}
                    }
                }else{rows.push("No local Plan".into());}
                rows.join("\n")
            },
            Self::ConfigurationRead{settings,captured_at_utc,antennas,gpis,vendor_status_keys,vendor_parameters}=>{
                let mut text=format!("Reader configuration\nCaptured: {captured_at_utc}\n{}\nObserved antennas: {}\nGPI status: {}\nVendor status keys: {}",
                    serde_json::to_string_pretty(settings).unwrap_or_default(),
                    serde_json::to_string(antennas).unwrap_or_default(),
                    serde_json::to_string(gpis).unwrap_or_default(),
                    vendor_status_keys.join(", "));
                for field in vendor_parameters{
                    text.push_str(&format!("\n{} {}: {} | {} | {} | {}",field.vendor,field.field,field.value,
                        if field.reported{"reported"}else{"not reported"},if field.writable{"editable via SDK"}else{"read-only"},field.syntax));
                }
                text
            },
            Self::ConfigurationField{field,value}=>format!("Configuration: {field}\n{}",serde_json::to_string_pretty(value).unwrap_or_default()),
            Self::ConfigurationSaved{file}=>format!("Configuration saved: {file}"),
            Self::GpioPorts{direction,captured_at_utc,ports}=>{
                let mut rows=vec![format!("GPIO {direction} ports"),format!("Captured: {captured_at_utc}")];
                if ports.is_empty(){rows.push("No ports reported; hardware availability unknown.".into());}
                for p in ports{
                    let state=p.state.as_bool().map_or_else(||p.state.as_str().unwrap_or("Unknown"),|v|if v{"On"}else{"Off"});
                    let configured=p.configured.map_or_else(String::new,|v|format!(" | Configured: {}",if v{"yes"}else{"no"}));
                    rows.push(format!("Port {}: {}{}",p.port,state,configured));
                }
                rows.join("\n")
            },
            Self::GpioMutation{outcome,port,requested,before,readback,confirmation,message}=>{
                let state=|v:Option<bool>|v.map_or("Not reported",|b|if b{"On"}else{"Off"});
                let mut rows=vec![format!("gpo.set: {outcome}"),message.clone(),
                    format!("Port {port}: {} -> {}",state(*before),state(Some(*requested)))];
                if let Some(token)=confirmation{rows.push(format!("Confirmation: --confirm {token}"));}
                if readback.is_some(){rows.push(format!("Readback: {}",state(*readback)));}
                rows.join("\n")
            },
            Self::ConfigurationMutation{action,outcome,confirmation,before,candidate,changes,diagnostics,readback,message}=>{
                let mut rows=vec![format!("{action}: {outcome}"),message.clone()];
                let value=|v:&Option<serde_json::Value>|v.as_ref().map_or_else(||"<missing>".into(),|x|x.to_string());
                for change in changes{
                    rows.push(format!("{}: {} -> {}",change.path,value(&change.before),value(&change.after)));
                }
                rows.extend(diagnostics.iter().map(SettingsDiagnostic::render));
                if let Some(token)=confirmation{
                    rows.push("Full supported configuration write (not a sparse write).".into());
                    rows.push(format!("Current: {}",serde_json::to_string(before).unwrap_or_default()));
                    rows.push(format!("Candidate: {}",serde_json::to_string(candidate).unwrap_or_default()));
                    rows.push(format!("Confirmation: --confirm {token}"));
                }
                if let Some(actual)=readback{
                    rows.push(format!("Readback: {}",serde_json::to_string(actual).unwrap_or_default()));
                }
                rows.join("\n")
            },
            Self::InventoryIntent{action,intent,applied,pending,is_valid,diagnostics}=>{
                let mut rows=vec![
                    match action.as_str(){
                        "inventory.set"=>"Inventory intent updated",
                        "inventory.prepare"=>"Inventory prepared",
                        "inventory.start"=>"SDK inventory started",
                        "inventory.restart"=>"SDK inventory restarted",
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
                if let Some(diagnostics)=diagnostics{rows.extend(diagnostics.iter().map(SettingsDiagnostic::render));}
                rows.join("\n")
            },
            Self::SettingsValidation{action,is_valid,diagnostics}=>{
                let mut rows=vec![format!("{} validation: {}",action,if *is_valid{"valid"}else{"failed"})];
                rows.extend(diagnostics.iter().map(SettingsDiagnostic::render));
                rows.join("\n")
            },
            Self::InventoryStatus{status,intent,applied,pending,is_caller_authored,observed_managed_state,session_state,session_completed,dropped_reports,session_mode,session_ro_spec_id}=>{
                let flag=|value:Option<bool>|value.map_or("unknown",|v|if v{"yes"}else{"no"});
                let claim=is_caller_authored.map_or("none",|v|if v{"caller-authored plan"}else{"ordinary settings"});
                format!("Inventory status\nOperation: {} | Resource mode: {}\nObservation: {} | Foreign resources: {}\nApplied graph: {} | ROSpec: {} | Observed state: {}\nLocal session: {} | Completed: {} | Dropped reports: {}\nSession mode: {} | Session ROSpec: {}\nCurrent intent: {}\nApplied intent: {}\nPending changes: {}",
                    status.operation_state,status.resource_mode,status.observed_state,flag(status.has_foreign_resources),
                    claim,status.applied_ro_spec_id.map_or_else(||"none".into(),|n|n.to_string()),observed_managed_state.as_deref().unwrap_or("unknown"),
                    session_state.as_deref().unwrap_or("none"),flag(*session_completed),dropped_reports.map_or_else(||"unknown".into(),|n|n.to_string()),
                    session_mode.as_deref().unwrap_or("none"),session_ro_spec_id.map_or_else(||"none".into(),|n|n.to_string()),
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
    #[test]fn settings_validation_renders_all_diagnostics(){
        let line=br#"{"type":"result","id":1,"code":"failed","text":"first error only","data":{"kind":"settings_validation","action":"inventory.set","isValid":false,"diagnostics":[{"code":"SET-INV-009","severity":"Error","path":"inventory.antennaIds","message":"Unsupported antenna"},{"code":"SET-INV-033","severity":"Error","path":"inventory.modeIndex","message":"Unsupported mode"}]}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{code:ResultCode::Failed,data:Some(data),..}=event else{panic!("expected validation failure");};
        let text=data.status_text();
        assert!(text.contains("inventory.set validation: failed"));
        assert!(text.contains("Error [SET-INV-009] inventory.antennaIds: Unsupported antenna"));
        assert!(text.contains("Error [SET-INV-033] inventory.modeIndex: Unsupported mode"));
    }
    #[test]fn inventory_success_retains_warning_diagnostics(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"inventory_intent","action":"inventory.validate","intent":{"antennaIds":[1],"session":2,"tagPopulationEstimate":64,"modeIndex":0,"tari":0,"reportEveryNTags":1,"priority":0},"applied":null,"pending":true,"isValid":true,"diagnostics":[{"code":"TEST-WARN","severity":"Warning","path":"inventory","message":"Review settings"}]}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{code:ResultCode::Ok,data:Some(data),..}=event else{panic!("expected validation success");};
        let text=data.status_text();
        assert!(text.contains("Valid: yes"));
        assert!(text.contains("Warning [TEST-WARN] inventory: Review settings"));
    }
    #[test]fn advanced_inventory_fields_show_only_applicable_parameters(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"inventory_intent","action":"inventory.get","intent":{"antennaIds":[1],"session":2,"tagPopulationEstimate":64,"modeIndex":0,"tari":0,"reportEveryNTags":1,"priority":0,"advancedParameters":[{"option":"--start-trigger","value":"periodic","unit":null,"applicable":true},{"option":"--start-period-ms","value":"500","unit":"ms","applicable":true},{"option":"--start-gpi-port","value":"0","unit":null,"applicable":false}]},"applied":null,"pending":true,"isValid":null}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected inventory intent");};
        let text=data.status_text();
        assert!(text.contains("start-trigger=periodic"));
        assert!(text.contains("start-period-ms=500 ms"));
        assert!(!text.contains("start-gpi-port"));
    }
    #[test]fn capability_metadata_and_vendor_verification_are_rendered_without_inference(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"inventory_intent","action":"inventory.get","intent":{"antennaIds":[1],"session":2,"tagPopulationEstimate":64,"modeIndex":20,"tari":12500,"reportEveryNTags":1,"priority":0,"advancedParameters":[{"option":"--impinj-peak-rssi","value":"on","unit":null,"applicable":true,"verifiedSupport":true},{"option":"--impinj-population-estimation","value":"default","unit":null,"applicable":true,"verifiedSupport":false}],"basicParameters":[{"option":"--antennas","choices":["all","1","2"],"choiceSource":"reader","choicesComplete":true,"maxValue":2,"ranges":[]},{"option":"--mode","choices":["10","20"],"choiceSource":"reader","choicesComplete":true,"maxValue":65535,"ranges":[]},{"option":"--tari","choices":[],"choiceSource":"reader","choicesComplete":false,"maxValue":65535,"ranges":[{"min":6250,"max":25000,"step":6250}]}]},"applied":null,"pending":true,"isValid":null}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected inventory intent");};
        let text=data.status_text();
        assert!(text.contains("impinj-peak-rssi=on"));
        assert!(!text.contains("impinj-peak-rssi=on (unverified)"));
        assert!(text.contains("impinj-population-estimation=default (unverified)"));
        assert!(text.contains("Available antennas: 1-2 (or all)"));
        assert!(text.contains("Advertised RF modes: 10,20"));
        assert!(text.contains("Advertised Tari: 6250-25000 ns (step 6250)"));
    }
    #[test]fn ordered_filter_and_antenna_configuration_are_rendered_from_typed_rows(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"inventory_intent","action":"inventory.get","intent":{"antennaIds":[1],"session":2,"tagPopulationEstimate":64,"modeIndex":0,"tari":0,"reportEveryNTags":1,"priority":0,"antennaConfigurations":[{"antennaId":1,"receiverSensitivityIndex":2,"transmitPowerIndex":20,"hopTableId":1,"channelIndex":1}],"filters":[{"index":1,"memoryBank":2,"bitPointer":0,"maskHex":"ABCD","bitLength":13,"matchAction":"Select","nonMatchAction":"Unselect","stateAwareAction":{"target":"SelectedFlag","action":"NoOperationAndAssertSelectedOrStateA"}},{"index":2,"memoryBank":1,"bitPointer":32,"maskHex":"E2","bitLength":7,"matchAction":"Select","nonMatchAction":"Unselect","stateAwareAction":null}],"stateAwareSingulation":{"target":"StateB","selectedFlag":"Set"}},"applied":null,"pending":true,"isValid":null}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected inventory intent");};
        let text=data.status_text();
        assert!(text.contains("Antenna 1 RF: Rx=2 Tx=20 Hop=1 Channel=1"));
        assert!(text.contains("Filter 1: bank=2 pointer=0 mask=ABCD bits=13 action=SelectedFlag / NoOperationAndAssertSelectedOrStateA"));
        assert!(text.contains("Filter 2: bank=1 pointer=32 mask=E2 bits=7 action=Select/Unselect"));
        assert!(text.find("Filter 1:").unwrap()<text.find("Filter 2:").unwrap());
        assert!(text.contains("State-aware singulation: target=StateB SL=Set"));
    }
    #[test]fn successful_start_and_restart_render_validation_warnings(){
        for (action,heading) in [("inventory.start","SDK inventory started"),("inventory.restart","SDK inventory restarted")] {
            let line=format!(r#"{{"type":"result","id":1,"code":"ok","text":"ignored","data":{{"kind":"inventory_intent","action":"{action}","intent":{{"antennaIds":[1],"session":2,"tagPopulationEstimate":64,"modeIndex":0,"tari":0,"reportEveryNTags":1,"priority":0}},"applied":null,"pending":false,"isValid":true,"diagnostics":[{{"code":"TEST-WARN","severity":"Warning","path":"inventory","message":"Review settings"}}]}}}}"#);
            let event:HostEvent=serde_json::from_str(&line).unwrap();
            let HostEvent::Result{data:Some(data),..}=event else{panic!("expected inventory intent");};
            let text=data.status_text();
            assert!(text.contains(heading));
            assert!(text.contains("Warning [TEST-WARN] inventory: Review settings"));
        }
    }
    #[test]fn vendor_configuration_distinguishes_unreported_from_writable(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"configuration_read","settings":{},"capturedAtUtc":"2026-12-10T00:00:00Z","antennas":[],"gpis":[],"vendorStatusKeys":["impinj.facts"],"vendorParameters":[{"vendor":"impinj","field":"report-buffer","syntax":"MODE","value":null,"reported":false,"writable":true}]}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected configuration");};
        let text=data.status_text();
        assert!(text.contains("Vendor status keys: impinj.facts"));
        assert!(text.contains("impinj report-buffer: null | not reported | editable via SDK | MODE"));
    }
    #[test]fn plan_view_distinguishes_definition_from_deployment(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"plan","action":"plan.show","message":"Plan definition","plan":{"definition":{"protocolVersion":"Version101","roSpecType":"ROSpec","accessSpecCount":1,"roSpecHex":"00B10004","accessSpecHex":["00CF0004"]},"lifetime":null,"confirmedDeployment":false,"appliedRoSpecId":null,"operationState":"Idle"}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected Plan");};
        let text=data.status_text();
        assert!(text.contains("Confirmed deployment: no"));
        assert!(text.contains("Local Plan: Version101"));
        assert!(text.contains("ROSpec: 00B10004"));
        assert!(text.contains("AccessSpec 1: 00CF0004"));
    }
    #[test]fn plan_tree_renders_typed_fields(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"plan_tree","fields":[{"path":"rospec.CurrentState","type":"ROSpecState","kind":"enum","value":"Disabled","editable":true,"choices":["Disabled","Inactive","Active"],"childCount":null}],"truncated":true}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected Plan tree");};
        let text=data.status_text();
        assert!(text.contains("rospec.CurrentState"));
        assert!(text.contains("choices: Disabled, Inactive, Active"));
        assert!(text.contains("Tree truncated"));
    }
    #[test]fn expert_observation_session_is_explicit(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"expert_session","action":"detach","mode":"ObservationOnly","roSpecId":600,"state":"Running","completed":true,"message":"Observation detached; device execution unchanged"}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected expert session");};
        let text=data.status_text();
        assert!(text.contains("ROSpec 600: detach"));
        assert!(text.contains("Session mode: ObservationOnly"));
        assert!(text.contains("device execution unchanged"));
    }
    #[test]fn expert_resource_tree_has_observed_scope(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"expert_tree","scope":"observed","resource":"rospec","resourceId":700,"fields":[{"path":"rospec.Priority","type":"Byte","kind":"integer","value":"2","editable":false,"choices":[],"childCount":null}],"truncated":false}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected resource tree");};
        let text=data.status_text();
        assert!(text.contains("observed rospec parameter tree | ID: 700"));
        assert!(text.contains("rospec.Priority [Byte / integer] = 2"));
        assert!(!text.contains("[editable]"));
    }
    #[test]fn expert_review_renders_pending_target(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"expert_review","pending":{"resource":"ROSpec","id":700,"action":"add"},"reviewRequired":true,"observedState":"Synchronized","roSpecs":{"resource":"ROSpec","total":1,"items":[{"id":700,"roSpecId":null,"state":"Disabled","type":"ROSpec","managedOrReserved":false}]},"accessSpecs":{"resource":"AccessSpec","total":0,"items":[]},"message":"Inspect current resources"}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected expert review");};
        let text=data.status_text();
        assert!(text.contains("Review required: yes"));
        assert!(text.contains("Previous action: ROSpec 700 add"));
        assert!(text.contains("ROSpec 700: Disabled"));
    }
    #[test]fn tag_read_preserves_target_and_actual_result(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"tag_read","read":{"action":"read","selector":"tid:1234","bank":"User","word":0,"count":2,"requestedAntenna":0,"epc":"ABCD","tid":"","antenna":1,"opSpecId":1,"success":true,"readWords":[1,2],"totalWords":2,"readDataHex":"00010002","truncated":false,"error":null}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected tag read");};
        let text=data.status_text();
        assert!(text.contains("Target: tid:1234"));
        assert!(text.contains("Data: 00010002"));
        assert!(text.contains("Tag read: SUCCESS"));
    }
    #[test]fn tag_mutation_preview_displays_target_payload_and_confirmation(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"tag_mutation","mutation":{"action":"write","selector":"epc:1234","requestedAntenna":1,"outcome":"preview","confirmation":"TOKEN","requested":[{"index":1,"operation":"write","payload":"User word 0, data CAFE"}],"epc":null,"tid":null,"antenna":null,"expectedCount":1,"results":[],"reviewRequired":false,"message":"Review target and payload"}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected tag mutation");};
        let text=data.status_text();
        assert!(text.contains("epc:1234"));
        assert!(text.contains("User word 0, data CAFE"));
        assert!(text.contains("Confirmation: --confirm TOKEN"));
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
