//! Typed v2 NDJSON boundary. No SDK or terminal rendering dependencies.
mod presentation;
use serde::Deserialize;
use std::{collections::BTreeMap,io::{self,BufRead,Read}};

pub const VERSION:u32=2;
const MAX_EVENT_BYTES:u64=1024*1024;

#[derive(Debug,Deserialize,PartialEq,Eq)]
#[serde(rename_all="snake_case")]
pub enum ResultCode{Ok,Cancelled,Busy,InvalidCommand,Failed}

#[derive(Debug,Deserialize,Clone)]
#[serde(rename_all="camelCase")]
pub struct CommandMetadata{
    pub path:String,pub aliases:Vec<String>,pub requires_connection:bool,
    #[serde(default)] pub risk_policy:String,
    #[serde(default)] pub parameters:Vec<ParameterMetadata>,
}
#[derive(Debug,Deserialize,Clone)]
#[serde(rename_all="camelCase")]
pub struct ParameterMetadata{
    pub name:String,pub kind:String,pub position:Option<usize>,pub takes_value:bool,
    pub choices:Vec<String>,pub completion_source:Option<String>,pub repeatable:bool,
    pub unit:Option<String>,
    #[serde(default)] pub when_first:Option<Vec<String>>,
}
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
    ResourceDeletion{deletion:ResourceDeletionView},
    ScopedClear{preview:ScopedClearPreview},
    BulkDeletion{deletion:BulkDeletionView},
    EmbeddedAccess{preview:EmbeddedAccessPreview},
    #[serde(rename_all="camelCase")]
    ExpertMutation{resource:String,action:String,id:u32,ro_spec_id:Option<u32>,managed_or_reserved:bool,observed_state:String,message:String},
    #[serde(rename_all="camelCase")]
    ExpertSession{action:String,mode:String,ro_spec_id:u32,state:String,completed:bool,message:String},
    #[serde(rename_all="camelCase")]
    ExpertTree{scope:String,resource:String,resource_id:Option<u32>,fields:Vec<PlanTreeField>,truncated:bool},
    ExpertDefinition{action:String,message:String,definition:ExpertDefinitionView},
    TagTargets{total:usize,candidates:Vec<TagCandidate>,live:bool},
    TagRead{read:TagReadView},
    ProtocolFrame{frame:ProtocolFrameView},
    ProtocolOnline{exchange:OnlineProtocolView},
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
pub struct OnlineProtocolView{action:String,outcome:String,request:ProtocolFrameView,response:Option<ProtocolFrameView>,confirmation:Option<String>,observation:String,review_required:bool,response_exact:bool,message:String,#[serde(default)] status:Option<ProtocolResponseStatus>,#[serde(default)] authorization:Option<String>,#[serde(default)] risk:Option<String>}
#[derive(Debug,Deserialize)]
pub struct ProtocolResponseStatus{code:u16,name:String,description:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ProtocolFrameView{action:String,protocol_version:String,message_type:u16,message_id:u32,message_length:u32,model:Option<String>,raw_hex:String,exact_roundtrip:Option<bool>,fields:Vec<PlanTreeField>,truncated:bool,message:String}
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
pub struct TagMutationView{action:String,selector:String,requested_antenna:u16,outcome:String,confirmation:Option<String>,requested:Vec<TagOperationPreview>,epc:Option<String>,tid:Option<String>,antenna:Option<u16>,expected_count:usize,results:Vec<TagOperationView>,review_required:bool,message:String,#[serde(default)] authorization:Option<String>,#[serde(default)] risk:Option<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct TagReadView{action:String,selector:String,bank:String,word:u16,count:u16,requested_antenna:u16,epc:String,tid:String,antenna:Option<u16>,op_spec_id:u16,success:bool,read_words:Vec<u16>,total_words:usize,read_data_hex:String,truncated:bool,error:Option<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct EmbeddedAccessRisk{id:u32,target:u32,risk:String,operations:Vec<String>}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct EmbeddedAccessPreview{action:String,risk:String,confirmation:String,authorization:Option<String>,resources:Vec<EmbeddedAccessRisk>,message:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct BulkDeletionView{outcome:String,resources:Vec<ExpertResourceRow>,confirmation:Option<String>,authorization:Option<String>,review_required:bool,message:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ScopedClearPreview{action:String,confirmation:String,resources:Vec<ExpertResourceRow>,related:Vec<ExpertResourceRow>,message:String}
#[derive(Debug,Deserialize)]
#[serde(rename_all="camelCase")]
pub struct ResourceDeletionView{outcome:String,target:ExpertResourceRow,related:Vec<ExpertResourceRow>,confirmation:Option<String>,message:String}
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
fn diagnostic_role(d:&SettingsDiagnostic)->crate::result_layout::Role{
    use crate::result_layout::Role;
    if d.severity.eq_ignore_ascii_case("error"){Role::Error}
    else if d.severity.eq_ignore_ascii_case("warning"){Role::Warning}else{Role::Plain}
}
impl ResultData{
    // Derive completion candidates from typed results, never from rendered console text.
    pub fn completion_sources(&self)->Vec<(&'static str,Vec<String>)>{
        match self{
            Self::Capabilities{capabilities:c}=>vec![
                ("antenna-id",(1..=c.max_number_of_antennas.min(256)).map(|v|v.to_string()).collect()),
                ("antenna-list",(1..=c.max_number_of_antennas.min(256)).map(|v|v.to_string()).collect()),
                ("rf-mode",c.rf_modes.iter().filter(|m|m.mode_identifier<=65535).take(256).map(|m|m.mode_identifier.to_string()).collect()),
                ("tx-power",c.tx_powers.iter().take(256).map(|p|p.index.to_string()).collect()),
                ("rx-sensitivity",c.rx_sensitivities.iter().take(256).map(|p|p.index.to_string()).collect()),
                ("hop-table",c.hop_tables.iter().take(256).map(|p|p.hop_table_id.to_string()).collect())],
            Self::ExpertResources{resource,items,..}=>vec![(if resource=="ROSpec"{"rospec-id"}else{"accessspec-id"},items.iter().map(|r|r.id.to_string()).collect())],
            Self::ExpertReview{ro_specs,access_specs,..}=>vec![("rospec-id",ro_specs.items.iter().map(|r|r.id.to_string()).collect()),
                ("accessspec-id",access_specs.items.iter().map(|r|r.id.to_string()).collect())],
            Self::GpioPorts{direction,ports,..} if direction.eq_ignore_ascii_case("gpo")=>vec![("gpo-port",ports.iter().map(|p|p.port.to_string()).collect())],
            Self::TagTargets{candidates,..}=>vec![("tag-selector",candidates.iter().map(|t|t.selector.clone()).collect())],
            Self::ConfigurationRead{vendor_parameters,..}=>vec![
                ("impinj-fields",vendor_parameters.iter().filter(|p|p.vendor=="impinj"&&p.writable).map(|p|p.field.clone()).collect()),
                ("zebra-fields",vendor_parameters.iter().filter(|p|p.vendor=="zebra"&&p.writable).map(|p|p.field.clone()).collect())],
            Self::PlanTree{fields,..}=>vec![("plan-path",fields.iter().map(|f|f.path.clone()).collect())],
            Self::ExpertTree{scope,resource,fields,..} if scope=="local"=>vec![(if resource=="ROSpec"{"rospec-draft-path"}else{"accessspec-draft-path"},fields.iter().map(|f|f.path.clone()).collect())],
            _=>vec![],
        }
    }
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
#[derive(Clone,Debug,PartialEq,Eq)]
pub struct TreeSnapshot{pub title:String,pub fields:Vec<(String,String)>,pub truncated:bool}
impl TreeSnapshot{
    pub fn sanitize(&mut self){
        self.title=crate::clean_paste(&self.title);
        for (path,line) in &mut self.fields{
            *path=crate::clean_paste(path);
            *line=crate::clean_paste(line);
        }
    }
    pub fn retained_bytes(&self)->usize{
        self.title.capacity()
            .saturating_add(self.fields.capacity().saturating_mul(std::mem::size_of::<(String,String)>()))
            .saturating_add(self.fields.iter().map(|(p,l)|p.capacity().saturating_add(l.capacity())).sum::<usize>())
    }
}
/// Structured JSON leaves retain paths, explicit nulls, and empty objects
/// and arrays. Do not parse previously formatted console text.
fn json_properties(value:&serde_json::Value)->Vec<Vec<String>>{
    fn visit(v:&serde_json::Value,path:String,out:&mut Vec<Vec<String>>){
        match v{
            serde_json::Value::Object(m) if !m.is_empty()=>for (k,v) in m{
                visit(v,if path.is_empty(){k.clone()}else{format!("{path}.{k}")},out);
            },
            serde_json::Value::Array(a) if !a.is_empty()=>for (i,v) in a.iter().enumerate(){visit(v,format!("{path}[{i}]"),out);},
            _=>out.push(vec![if path.is_empty(){"Value".into()}else{path},v.to_string()]),
        }
    }
    let mut rows=vec![];visit(value,String::new(),&mut rows);rows
}
fn tree_lines(fields:&[PlanTreeField])->Vec<String>{
    fields.iter().map(|field|{
        let mut line=format!("{} [{} / {}]",field.path,field.field_type,field.kind);
        if let Some(value)=&field.value{line.push_str(&format!(" = {value}"));}
        if let Some(count)=field.child_count{line.push_str(&format!(" ({count})"));}
        if field.editable{line.push_str(" [editable]");}
        if !field.choices.is_empty(){line.push_str(&format!(" choices: {}",field.choices.join(", ")));}
        line
    }).collect()
}
impl ResultData{
    pub fn tree_snapshot(&self)->Option<TreeSnapshot>{
        let (title,fields,truncated)=match self{
            Self::PlanTree{fields,truncated}=>("Local Plan".into(),fields,*truncated),
            Self::ExpertTree{scope,resource,fields,truncated,..}=>(format!("{scope} {resource}"),fields,*truncated),
            Self::ProtocolFrame{frame:f}=>(format!("Protocol {}",f.action),&f.fields,f.truncated),
            Self::ProtocolOnline{exchange:e}=>{
                let r=e.response.as_ref()?;
                ("Protocol response".into(),&r.fields,r.truncated)
            },
            _=>return None,
        };
        if fields.is_empty(){return None;}
        let lines=tree_lines(fields);
        Some(TreeSnapshot{title,fields:fields.iter().zip(lines).map(|(f,line)|(f.path.clone(),line)).collect(),truncated})
    }
    // Confirmation comes only from the typed response, never from console strings.
    pub fn confirmation(&self)->Option<(&str,Option<&str>)>{
        match self{
            Self::ConfigurationMutation{confirmation,..}|Self::GpioMutation{confirmation,..}=>Some((confirmation.as_deref()?,None)),
            Self::TagMutation{mutation:m}=>Some((m.confirmation.as_deref()?,m.authorization.as_deref())),
            Self::ProtocolOnline{exchange:e}=>Some((e.confirmation.as_deref()?,e.authorization.as_deref())),
            Self::ResourceDeletion{deletion:d}=>Some((d.confirmation.as_deref()?,None)),
            Self::ScopedClear{preview:p}=>Some((&p.confirmation,None)),
            Self::EmbeddedAccess{preview:p}=>Some((&p.confirmation,p.authorization.as_deref())),
            Self::BulkDeletion{deletion:d}=>Some((d.confirmation.as_deref()?,d.authorization.as_deref())),
            _=>None,
        }
    }
    pub fn resource_review(&self)->Option<(String,String,Vec<Vec<String>>)>{
        let Self::ScopedClear{preview:p}=self else{return None};
        let mut rows=Vec::new();
        for (items,action) in [(&p.resources,"Remove"),(&p.related,"Related, not owned")]{
            for r in items{
                rows.push(vec![r.resource_type.clone(),r.id.to_string(),r.state.clone(),action.into()]);
            }
        }
        Some((p.action.clone(),p.message.clone(),rows))
    }
    pub fn confirmation_summary(&self)->String{
        match self{
            Self::ScopedClear{preview:p}=>{
                let mut parts=p.resources.iter().take(3).map(|r|format!("{} {}: {}",r.resource_type,r.id,r.state)).collect::<Vec<_>>();
                if p.resources.len()>3{parts.push(format!("+{} more (see preview)",p.resources.len()-3));}
                parts.join(" | ")
            },
            Self::ResourceDeletion{deletion:d}=>format!("{} {}: {}",d.target.resource_type,d.target.id,d.target.state),
            Self::GpioMutation{port,before,requested,..}=>format!("GPO {port}: {} -> {}",before.map_or("unknown",|v|if v{"On"}else{"Off"}),if *requested{"On"}else{"Off"}),
            _=>String::new(),
        }
    }
    pub fn display_text(&self,width:usize)->String{
        self.output_block().render(width)
    }
    /// Preserve the semantic sections before choosing a terminal width.
    pub fn output_block(&self)->crate::result_layout::OutputBlock{
        use crate::result_layout::Column::{Text as Txt,Number as Num,Epc,Reads,ResourceId};
        use crate::result_layout::{OutputBlock,Role};
        let mut b=OutputBlock::default();
        let value=|v:Option<String>|v.unwrap_or_else(||"-".into());
        let resource_table=|b:&mut OutputBlock,items:&[ExpertResourceRow]|{
            b.typed_table(&[Txt,ResourceId,Txt,Num,Txt],&["Resource","ID","State","Target ROSpec","Managed/reserved"],items.iter().map(|r|vec![
                r.resource_type.clone(),r.id.to_string(),r.state.clone(),value(r.ro_spec_id.map(|n|n.to_string())),
                if r.managed_or_reserved{"yes"}else{"no"}.into()]).collect());
        };
        match self{
            Self::Status{simulated,connected,endpoint,inventory,frames}=>{
                b.styled(Role::Heading,if *simulated{"SIMULATED host | Reader status"}else if *connected{"SDK connected | Reader status"}else{"SDK disconnected | Reader status"});
                b.properties(vec![
                    vec!["Mode".into(),if *simulated{"Simulation"}else{"SDK"}.into()],
                    vec!["Connection".into(),if *simulated{"No device access"}else if *connected{"Connected"}else{"Disconnected"}.into()],
                    vec!["Reader".into(),if endpoint.is_empty(){"-".into()}else{endpoint.clone()}],
                    vec!["Inventory".into(),inventory.clone()],
                    vec!["Frame observation".into(),if *frames{"On"}else{"Off"}.into()],
                ]);
                b.preserve_original(self.status_text());
            },
            Self::Capabilities{capabilities:c}=>{
                b.styled(Role::Heading,"Reader capabilities");
                let yn=|v:bool|if v{"Yes".to_owned()}else{"No".to_owned()};
                b.properties(vec![
                    vec!["Max antennas".into(),c.max_number_of_antennas.to_string()],
                    vec!["Set antenna properties".into(),yn(c.can_set_antenna_properties)],
                    vec!["UTC clock".into(),yn(c.has_utc_clock_capability)],
                    vec!["Max Rx sensitivity".into(),value(c.maximum_receive_sensitivity_dbm.map(|v|format!("{v} dBm")))],
                    vec!["Max ROSpecs".into(),value(c.resource_limits.max_ro_specs.map(|v|v.to_string()))],
                    vec!["Max AccessSpecs".into(),value(c.resource_limits.max_access_specs.map(|v|v.to_string()))],
                    vec!["Max OpSpecs/AccessSpec".into(),value(c.resource_limits.max_op_specs.map(|v|v.to_string()))],
                    vec!["Max select filters".into(),value(c.resource_limits.max_select_filters.map(|v|v.to_string()))],
                    vec!["Additional parameters".into(),c.additional_parameter_count.to_string()],
                ]);
                b.text(format!("TX power {}  |  RX sensitivity {}  |  Frequencies {}",
                    c.tx_powers.len(),c.rx_sensitivities.len(),c.tx_frequencies.len()));
                b.text(format!("RF modes {}  |  Hop tables {}",c.rf_modes.len(),c.hop_tables.len()));
                b.preview_end=Some(b.sections.len());
                for (title,headers,rows) in [
                    ("Transmit power",vec!["Index","Power (dBm)"],c.tx_powers.iter().map(|v|vec![v.index.to_string(),format!("{:.2}",v.transmit_power_dbm)]).collect::<Vec<_>>()),
                    ("Receive sensitivity",vec!["Index","Offset (dB)"],c.rx_sensitivities.iter().map(|v|vec![v.index.to_string(),v.receive_sensitivity_db.to_string()]).collect()),
                    ("Frequencies",vec!["Frequency (MHz)"],c.tx_frequencies.iter().map(|v|vec![format!("{:.3}",*v as f64/1000.0)]).collect()),
                    ("RF modes",vec!["Mode ID"],c.rf_modes.iter().map(|v|vec![v.mode_identifier.to_string()]).collect()),
                ]{
                    b.styled(Role::Heading,title);
                    if rows.is_empty(){b.text("Not reported");}else{b.typed_table(if headers.len()==1{&[Num]}else{&[Num,Num]},&headers,rows);}
                }
                for hop in &c.hop_tables{
                    b.styled(Role::Heading,format!("Hop table {}",hop.hop_table_id));
                    b.typed_table(&[Num],&["Frequency (MHz)"],hop.frequencies.iter().map(|v|vec![format!("{:.3}",*v as f64/1000.0)]).collect());
                }
                b.preserve_original(self.status_text());
            },
            Self::GpioPorts{direction,captured_at_utc,ports}=>{
                b.styled(Role::Heading,format!("GPIO {direction} ports"));
                b.text(format!("Captured: {captured_at_utc}"));
                if ports.is_empty(){b.text("No ports reported; hardware availability unknown.");}
                b.typed_table(&[Num,Txt,Txt],&["Port","State","Configured"],ports.iter().map(|p|{
                    let state=p.state.as_bool().map_or_else(||p.state.as_str().unwrap_or("Unknown"),|v|if v{"On"}else{"Off"});
                    vec![p.port.to_string(),state.into(),p.configured.map_or("-",|v|if v{"Yes"}else{"No"}).into()]
                }).collect());
                b.preserve_original(self.status_text());
            },
            Self::ConfigurationRead{settings,captured_at_utc,antennas,gpis,vendor_status_keys,vendor_parameters}=>{
                b.styled(Role::Heading,"Reader configuration");
                b.text(format!("Captured: {captured_at_utc}"));
                b.properties(vec![
                    vec!["Observed antennas".into(),antennas.len().to_string()],
                    vec!["GPI status entries".into(),gpis.len().to_string()],
                    vec!["Vendor parameters".into(),vendor_parameters.len().to_string()],
                ]);
                b.text("Settings by domain");
                b.preview_end=Some(b.sections.len());
                presentation::settings(&mut b,settings);
                for (title,items) in [("Observed antennas",antennas),("GPI status",gpis)]{
                    b.styled(Role::Heading,title);
                    if items.is_empty(){b.text("Not reported");}
                    else if !presentation::records(&mut b,items){b.typed_table(&[Num,Txt,Txt],&["Index","Property","Value"],items.iter().enumerate().flat_map(|(i,v)|json_properties(v).into_iter().map(move |r|vec![i.to_string(),r[0].clone(),r[1].clone()])).collect());}
                }
                b.styled(Role::Heading,"Vendor status keys");
                b.text(if vendor_status_keys.is_empty(){"Not reported".into()}else{vendor_status_keys.join(", ")});
                if !vendor_parameters.is_empty(){
                    b.styled(Role::Heading,"Vendor parameters");
                    b.table(&["Vendor","Field","Value","Reported","Access","Syntax"],vendor_parameters.iter().map(|v|vec![
                        v.vendor.clone(),v.field.clone(),v.value.to_string(),if v.reported{"Yes"}else{"No"}.into(),
                        if v.writable{"Editable via SDK"}else{"Read-only"}.into(),v.syntax.clone()
                    ]).collect());
                }
                b.preserve_original(self.status_text());
            },
            Self::ConfigurationField{field,value}=>{
                b.styled(Role::Heading,format!("Configuration: {field}"));
                b.properties(json_properties(value));
                b.preserve_original(self.status_text());
            },
            Self::ExpertResources{resource,total,items,observed_state}=>{
                b.styled(Role::Heading,format!("{resource}: {total} item(s) | Observation: {observed_state}"));
                resource_table(&mut b,items);
                if items.len()<*total{b.styled(Role::Warning,"List truncated.");}
            },
            Self::ExpertReview{pending,review_required,observed_state,ro_specs,access_specs,message}=>{
                b.text(message.clone());b.styled(if *review_required{Role::Warning}else{Role::Plain},format!("Review required: {} | Observation: {observed_state}",if *review_required{"yes"}else{"no"}));
                if let Some(p)=pending{b.text(format!("Previous action: {} {} {}",p.resource,p.id,p.action));}
                for list in [ro_specs,access_specs]{
                    b.styled(Role::Heading,format!("{}: {} item(s)",list.resource,list.total));resource_table(&mut b,&list.items);
                    if list.items.len()<list.total{b.styled(Role::Warning,"List truncated.");}
                }
            },
            Self::TagTargets{total,candidates,live}=>{
                b.styled(Role::Heading,format!("Observed tag candidates: {total} | Live: {} | Uniqueness not proven; explicit target required",if *live{"yes"}else{"no"}));
                if !candidates.is_empty() && candidates.iter().all(|r|r.selector.strip_prefix("epc:")==Some(r.epc.as_str())){
                    b.typed_table(&[Txt,Num,Reads,Num],&["Selector","Ant","Reads","RSSI"],candidates.iter().map(|r|vec![
                        r.selector.clone(),value(r.antenna.map(|n|n.to_string())),r.reads.to_string(),value(r.rssi.map(|n|n.to_string()))]).collect());
                    b.preserve_original(self.status_text());
                }else{
                b.typed_table(&[Txt,Epc,Num,Reads,Num],&["Selector","EPC","Ant","Reads","RSSI"],candidates.iter().map(|r|vec![
                    r.selector.clone(),r.epc.clone(),value(r.antenna.map(|n|n.to_string())),r.reads.to_string(),value(r.rssi.map(|n|n.to_string()))]).collect());
                }
                if candidates.len()<*total{b.styled(Role::Warning,"Candidate list truncated.");}
            },
            Self::InventoryIntent{intent,applied,pending,is_valid,diagnostics,..}=>{
                use crate::locale::{tr,Key};
                let original=self.status_text();
                b.styled(Role::Heading,original.lines().next().unwrap_or("Inventory intent"));
                b.styled(if *pending{Role::Warning}else{Role::Plain},format!("{}: {}",tr(Key::PendingChangesLabel),if *pending{tr(Key::Yes)}else{tr(Key::No)}));
                if let Some(valid)=is_valid{b.styled(if *valid{Role::Plain}else{Role::Error},format!("{}: {}",tr(Key::Valid),if *valid{tr(Key::Yes)}else{tr(Key::No)}));}
                if let Some(diagnostics)=diagnostics{
                    for item in diagnostics{b.styled(diagnostic_role(item),item.render());}
                }
                let basic=|i:&InventoryIntent|vec![
                    if i.antenna_ids==[0]{"all".into()}else{i.antenna_ids.iter().map(u16::to_string).collect::<Vec<_>>().join(",")},
                    i.session.to_string(),i.tag_population_estimate.to_string(),i.mode_index.to_string(),i.tari.to_string(),
                    i.report_every_n_tags.to_string(),i.priority.to_string()];
                let current=basic(intent);
                let deployed=applied.as_ref().map(basic);
                let names=[tr(Key::Antenna),"Session",tr(Key::Population),"RF Mode","Tari",tr(Key::ReportEvery),tr(Key::Priority)];
                if deployed.is_none(){b.text(format!("{}: {}",tr(Key::AppliedIntent),tr(Key::None)));}
                b.table(&[tr(Key::Property),tr(Key::Current),tr(Key::Applied)],names.iter().enumerate().map(|(i,name)|vec![
                    (*name).into(),current[i].clone(),deployed.as_ref().map_or_else(||"-".into(),|v|v[i].clone())]).collect());
                let display=|p:&InventoryParameter|format!("{}{}{}",p.value,p.unit.as_ref().map_or(String::new(),|u|format!(" {u}")),if p.verified_support==Some(false){format!(" ({})",tr(Key::Unverified))}else{String::new()});
                let mut advanced=Vec::new();
                for p in intent.advanced_parameters.iter().filter(|p|p.applicable){
                    let other=applied.as_ref().and_then(|i|i.advanced_parameters.iter().find(|q|q.applicable&&q.option==p.option));
                    advanced.push(vec![p.option.clone(),display(p),other.map_or_else(||"-".into(),display)]);
                }
                if let Some(i)=applied{for p in i.advanced_parameters.iter().filter(|p|p.applicable){
                    if !intent.advanced_parameters.iter().any(|q|q.applicable&&q.option==p.option){advanced.push(vec![p.option.clone(),"-".into(),display(p)]);}
                }}
                if !advanced.is_empty(){
                    b.styled(Role::Heading,format!("{} ({})",tr(Key::AdvancedParameters),advanced.len()));
                    b.preview_end=Some(b.sections.len());
                    presentation::advanced(&mut b,advanced);
                }
                let start=b.sections.len();
                presentation::radio(&mut b,tr(Key::Current),intent);
                if let Some(i)=applied{presentation::radio(&mut b,tr(Key::Applied),i);}
                if b.sections.len()>start{b.preview_end.get_or_insert(start);}
                b.preserve_original(original);
            },
            Self::InventoryStatus{status,intent,applied,pending,is_caller_authored,observed_managed_state,session_state,session_completed,dropped_reports,session_mode,session_ro_spec_id}=>{
                use crate::locale::{tr,Key};
                let flag=|v:Option<bool>|v.map_or(tr(Key::Unknown),|v|if v{tr(Key::Yes)}else{tr(Key::No)});
                let claim=is_caller_authored.map_or(tr(Key::None),|v|if v{tr(Key::CallerPlan)}else{tr(Key::OrdinarySettings)});
                b.styled(Role::Heading,tr(Key::InventoryStatus));
                if *pending{b.styled(Role::Warning,tr(Key::PendingChanges));}
                b.properties(vec![
                    vec![tr(Key::Operation).into(),status.operation_state.clone()],
                    vec![tr(Key::ResourceMode).into(),status.resource_mode.clone()],
                    vec![tr(Key::Observation).into(),status.observed_state.clone()],
                    vec![tr(Key::ForeignResources).into(),flag(status.has_foreign_resources).into()],
                    vec![tr(Key::AppliedGraph).into(),claim.into()],
                    vec!["ROSpec ID".into(),status.applied_ro_spec_id.map_or_else(||tr(Key::None).into(),|n|n.to_string())],
                    vec![tr(Key::ObservedState).into(),observed_managed_state.as_deref().unwrap_or(tr(Key::Unknown)).into()],
                    vec![tr(Key::SessionState).into(),session_state.as_deref().unwrap_or(tr(Key::None)).into()],
                    vec![tr(Key::Completed).into(),flag(*session_completed).into()],
                    vec![tr(Key::DroppedReports).into(),dropped_reports.map_or_else(||tr(Key::Unknown).into(),|n|n.to_string())],
                    vec![tr(Key::SessionMode).into(),session_mode.as_deref().unwrap_or(tr(Key::None)).into()],
                    vec![tr(Key::SessionRospec).into(),session_ro_spec_id.map_or_else(||tr(Key::None).into(),|n|n.to_string())],
                    vec![tr(Key::PendingChangesLabel).into(),flag(Some(*pending)).into()],
                ]);
                b.preview_end=Some(b.sections.len());
                for (title,data,fallback) in [(Key::CurrentIntent,intent,Key::NotInitialized),(Key::AppliedIntent,applied,Key::None)]{
                    b.styled(Role::Heading,tr(title));
                    if let Some(i)=data{
                        presentation::intent(&mut b,i);
                        presentation::radio(&mut b,tr(title),i);
                    }else{b.text(tr(fallback));}
                }
                b.preserve_original(self.status_text());
            },
            Self::InventoryReports{total,reports}=>{
                b.styled(Role::Heading,format!("Reader reports: {total} returned; showing {} (separate from live telemetry)",reports.len()));
                b.typed_table(&[Epc,Txt,Num,Num,Num],&["EPC","TID","Ant","RSSI","Seen"],reports.iter().map(|r|vec![
                    r.epc.clone(),if r.tid.is_empty(){"-".into()}else{r.tid.clone()},value(r.antenna.map(|n|n.to_string())),
                    value(r.rssi.map(|n|n.to_string())),value(r.seen.map(|n|n.to_string()))]).collect());
            },
            Self::ConfigurationMutation{action,outcome,confirmation,before,candidate,changes,diagnostics,readback,message}=>{
                b.styled(Role::Heading,format!("{action}: {outcome}"));b.text(message.clone());
                let val=|v:&Option<serde_json::Value>|v.as_ref().map_or_else(||"<missing>".into(),|x|x.to_string());
                b.diff(changes.iter().map(|c|vec![c.path.clone(),val(&c.before),val(&c.after)]).collect());
                for d in diagnostics{b.styled(diagnostic_role(d),d.render());}
                if let Some(token)=confirmation{
                    b.styled(Role::Warning,"Full supported configuration write (not a sparse write).");
                    b.text(format!("Current: {}",serde_json::to_string(before).unwrap_or_default()));
                    b.text(format!("Candidate: {}",serde_json::to_string(candidate).unwrap_or_default()));
                    b.text(format!("Confirmation: --confirm {token}"));
                }
                if let Some(actual)=readback{
                    b.styled(Role::Heading,"Readback");
                    if confirmation.is_none(){b.preview_end=Some(b.sections.len());}
                    presentation::settings(&mut b,actual);
                    b.preserve_original(self.status_text());
                }
            },
            Self::ProtocolFrame{frame:f}=>{
                b.styled(Role::Heading,format!("Protocol {} | ID {}",f.action,f.message_id));
                b.text(f.message.clone());
                b.typed_table(&[Txt,Txt,Txt,Num,Num,Txt],presentation::FRAME_COLUMNS,vec![presentation::frame_row("LLRP",f)]);
                if let Some(exact)=f.exact_roundtrip{b.styled(if exact{Role::Plain}else{Role::Warning},format!("Exact roundtrip: {}",if exact{"yes"}else{"no"}));}
                if f.truncated{b.styled(Role::Warning,"Tree truncated; select a subtree path.");}
                if !f.fields.is_empty(){b.text(format!("{} fields | t tree in details",f.fields.len()));}
                b.preview_end=Some(b.sections.len());
                b.styled(Role::Heading,"Frame bytes");
                presentation::hex(&mut b,&f.raw_hex);
                if !f.fields.is_empty(){b.styled(Role::Heading,"Decoded fields");}
                for line in tree_lines(&f.fields){b.text(line);}
                b.preserve_original(self.status_text());
            },
            Self::ProtocolOnline{exchange:e} if e.confirmation.is_none()=>{
                b.styled(Role::Heading,format!("Protocol {}: {}",e.action,e.outcome));
                b.text(e.message.clone());
                let mut rows=vec![presentation::frame_row("TX",&e.request)];
                if let Some(r)=&e.response{
                    rows.push(presentation::frame_row(if e.response_exact{"RX exact"}else{"RX re-encoded"},r));
                    if r.truncated{b.styled(Role::Warning,"Response tree truncated");}
                }
                b.typed_table(&[Txt,Txt,Txt,Num,Num,Txt],presentation::FRAME_COLUMNS,rows);
                if let Some(status)=&e.status{b.text(format!("LLRPStatus: {} ({}) {}",status.name,status.code,status.description));}
                if let Some(risk)=&e.risk{b.styled(Role::Warning,format!("Risk: {risk}"));}
                b.text(format!("Observation: {}",e.observation));
                if e.review_required{b.styled(Role::Warning,"Resource review required.");}
                b.preview_end=Some(b.sections.len());
                for (label,frame) in [("TX",Some(&e.request)),("RX",e.response.as_ref())]{
                    if let Some(f)=frame{
                        b.styled(Role::Heading,format!("{label} bytes"));
                        presentation::hex(&mut b,&f.raw_hex);
                        for line in tree_lines(&f.fields){b.text(line);}
                    }
                }
                b.preserve_original(self.status_text());
            },
            Self::ProtocolOnline{exchange:e}=>{
                b.styled(Role::Heading,format!("Protocol {}: {}",e.action,e.outcome));
                b.text(e.message.clone());
                b.styled(Role::Heading,format!("TX | Type {} | ID {} | {} bytes",e.request.message_type,e.request.message_id,e.request.message_length));
                b.styled(Role::Payload,format!("TX hex: {}",e.request.raw_hex));
                if let Some(r)=&e.response{
                    b.styled(Role::Heading,format!("RX ({}) | Type {} | ID {} | {} bytes",if e.response_exact{"exact"}else{"re-encoded"},r.message_type,r.message_id,r.message_length));
                    b.styled(Role::Payload,format!("RX hex: {}",r.raw_hex));
                    for f in &r.fields{if let Some(v)=&f.value{b.text(format!("{} = {}",f.path,v));}}
                }
                if let Some(risk)=&e.risk{b.styled(Role::Warning,format!("Risk: {risk}"));}
                if let Some(c)=&e.confirmation{b.styled(Role::Warning,if let Some(a)=&e.authorization{format!("Strong confirmation: --authorize \"{a}\" --confirm {c}")}else{format!("Confirmation: --confirm {c}")});}
                if let Some(status)=&e.status{b.styled(Role::Heading,format!("LLRPStatus: {} ({}) {}",status.name,status.code,status.description));}
                b.text(format!("Observation: {}",e.observation));
                if e.review_required{b.styled(Role::Warning,"Resource review required.");}
            },
            Self::TagRead{read}=>{
                use crate::locale::{tr,Key};
                b.styled(if read.success{Role::Heading}else{Role::Error},format!("{} {}: {}",tr(Key::Tag),read.action,if read.success{tr(Key::Success)}else{tr(Key::Failed)}));
                if let Some(error)=&read.error{b.styled(Role::Error,format!("{}: {error}",tr(Key::Error)));}
                if read.truncated{b.styled(Role::Warning,tr(Key::ReadTruncated));}
                b.properties(vec![
                    vec![tr(Key::Target).into(),read.selector.clone()],
                    vec!["EPC".into(),read.epc.clone()],
                    vec!["TID".into(),if read.tid.is_empty(){"-".into()}else{read.tid.clone()}],
                    vec![tr(Key::Bank).into(),read.bank.clone()],
                    vec![tr(Key::Word).into(),read.word.to_string()],
                    vec![tr(Key::Count).into(),read.count.to_string()],
                    vec![tr(Key::RequestedAntenna).into(),read.requested_antenna.to_string()],
                    vec![tr(Key::Antenna).into(),value(read.antenna.map(|n|n.to_string()))],
                    vec!["OpSpec ID".into(),read.op_spec_id.to_string()],
                    vec![tr(Key::WordsReturned).into(),read.total_words.to_string()],
                    vec![tr(Key::WordsShown).into(),read.read_words.len().to_string()],
                ]);
                b.styled(Role::Heading,tr(Key::ReadData));
                presentation::hex(&mut b,&read.read_data_hex);
                b.preserve_original(self.status_text());
            },
            Self::SettingsValidation{action,is_valid,diagnostics}=>{
                b.styled(if *is_valid{Role::Heading}else{Role::Error},format!("{} validation: {}",action,if *is_valid{"valid"}else{"failed"}));
                b.table(&["Severity","Code","Field","Reason"],diagnostics.iter().map(|d|vec![
                    d.severity.clone(),d.code.clone(),d.path.clone(),d.message.clone()]).collect());
                b.preserve_original(self.status_text());
            },
            Self::TagMutation{mutation:m} if m.authorization.is_none()=>{
                b.styled(Role::Heading,format!("Tag {}: {}",m.action,m.outcome));
                b.text(m.message.clone());
                let mut target=vec![
                    vec!["Target".into(),m.selector.clone()],
                    vec!["Requested antenna".into(),m.requested_antenna.to_string()],
                ];
                if let Some(epc)=&m.epc{target.push(vec!["Actual EPC".into(),epc.clone()]);}
                if let Some(tid)=&m.tid{target.push(vec!["TID".into(),tid.clone()]);}
                if let Some(antenna)=m.antenna{target.push(vec!["Antenna".into(),antenna.to_string()]);}
                b.properties(target);
                b.typed_table(&[Num,Txt,Txt],&["Index","Operation","Payload"],m.requested.iter().map(|op|vec![
                    op.index.to_string(),op.operation.clone(),op.payload.clone()]).collect());
                if m.confirmation.is_some()||m.outcome=="dry_run"{
                    b.styled(Role::Warning,format!("Expected operations: {}",m.expected_count));
                }else if m.expected_count>0 || !m.results.is_empty(){
                    b.styled(Role::Heading,format!("Results: {}/{}",m.results.len(),m.expected_count));
                }
                b.typed_table(&[Num,Txt,Txt,Num,Num,Txt],&["OpSpec ID","Status","Read hex","Words","Written","Error"],m.results.iter().map(|op|vec![
                    op.op_spec_id.to_string(),if op.success{"SUCCESS"}else{"FAILED"}.into(),
                    format!("{}{}",op.read_data_hex,if op.truncated{" [truncated]"}else{""}),
                    op.total_words.to_string(),value(op.words_written.map(|n|n.to_string())),value(op.error.clone())]).collect());
                if let Some(risk)=&m.risk{b.styled(Role::Warning,format!("Risk: {risk}"));}
                if m.review_required{b.styled(Role::Warning,"Tag review required; inspect before retrying.");}
                b.preserve_original(self.status_text());
            },
            Self::PlanTree{fields,truncated}=>{
                b.styled(Role::Heading,"Local Plan parameter tree (zero-based collection indexes)");
                if *truncated{b.styled(Role::Warning,"Tree truncated; use plan tree <path> to inspect a subtree.");}
                for (index,line) in tree_lines(fields).into_iter().enumerate(){
                    if index==6{
                        b.text(format!("6 / {} fields",fields.len()));
                        b.preview_end=Some(b.sections.len());
                    }
                    b.text(line);
                }
                b.preserve_original(self.status_text());
            },
            Self::ExpertTree{scope,resource,resource_id,fields,truncated}=>{
                b.styled(Role::Heading,format!("{scope} {resource} parameter tree | ID: {}",resource_id.map_or_else(||"unknown".into(),|v|v.to_string())));
                if *truncated{b.styled(Role::Warning,"Tree truncated; select a subtree path.");}
                for (index,line) in tree_lines(fields).into_iter().enumerate(){
                    if index==6{
                        b.text(format!("6 / {} fields",fields.len()));
                        b.preview_end=Some(b.sections.len());
                    }
                    b.text(line);
                }
                b.preserve_original(self.status_text());
            },
            Self::GpioMutation{outcome,port,requested,before,readback,confirmation,message}=>{
                let state=|v:Option<bool>|v.map_or("Not reported",|b|if b{"On"}else{"Off"});
                b.styled(Role::Heading,format!("gpo.set: {outcome}"));
                b.text(message.clone());
                b.diff(vec![vec![format!("Port {port}"),state(*before).into(),state(Some(*requested)).into()]]);
                if let Some(token)=confirmation{b.styled(Role::Warning,format!("Confirmation: --confirm {token}"));}
                if readback.is_some(){b.text(format!("Readback: {}",state(*readback)));}
                b.preserve_original(self.status_text());
            },
            Self::Plan{action,message,plan}=>{
                b.styled(Role::Heading,format!("{action}: {message}"));
                b.properties(vec![
                    vec!["Operation".into(),plan.operation_state.clone()],
                    vec!["Confirmed deployment".into(),if plan.confirmed_deployment{"yes"}else{"no"}.into()],
                    vec!["Authority".into(),value(plan.authority.clone())],
                    vec!["Applied ROSpec".into(),value(plan.applied_ro_spec_id.map(|id|id.to_string()))],
                    vec!["Lifetime".into(),value(plan.lifetime.clone())],
                ]);
                if let Some(d)=&plan.definition{
                    b.styled(Role::Heading,format!("Local Plan: {} | {} | {} AccessSpecs",d.protocol_version,d.ro_spec_type,d.access_spec_count));
                    if action=="plan.show"{
                        b.preview_end=Some(b.sections.len());
                        b.styled(Role::Heading,"ROSpec bytes");
                        presentation::hex(&mut b,&d.ro_spec_hex);
                        for (n,h) in d.access_spec_hex.iter().enumerate(){
                            b.styled(Role::Heading,format!("AccessSpec {} bytes",n+1));
                            presentation::hex(&mut b,h);
                        }
                    }
                }else{b.text("No local Plan");}
                b.preserve_original(self.status_text());
            },
            Self::ExpertDefinition{action,message,definition:d}=>{
                b.styled(Role::Heading,format!("{} draft {action}: {message}",d.resource));
                b.properties(vec![
                    vec!["Protocol".into(),d.protocol_version.clone()],
                    vec!["Local definition ID".into(),value(d.id.map(|n|n.to_string()))],
                    vec!["Target ROSpec".into(),value(d.ro_spec_id.map(|n|n.to_string()))],
                    vec!["Definition bytes".into(),value(d.parameter_hex.as_ref().map(|h|(h.len()/2).to_string()))],
                ]);
                if d.id.is_none(){b.text("No local definition");}
                b.preserve_original(self.status_text());
            },
            Self::ExpertSession{action,mode,ro_spec_id,state,completed,message}=>{
                b.styled(Role::Heading,format!("ROSpec {ro_spec_id}: {action}"));
                b.text(message.clone());
                b.properties(vec![
                    vec!["Session mode".into(),mode.clone()],vec!["State".into(),state.clone()],
                    vec!["Completed".into(),if *completed{"yes"}else{"no"}.into()],
                ]);
                b.preserve_original(self.status_text());
            },
            Self::ExpertMutation{resource,action,id,ro_spec_id,managed_or_reserved,observed_state,message}=>{
                b.styled(Role::Heading,format!("{resource} {id}: {action}"));
                b.text(message.clone());
                b.properties(vec![vec!["Observation".into(),observed_state.clone()],
                    vec!["Target ROSpec".into(),value(ro_spec_id.map(|n|n.to_string()))]]);
                if *managed_or_reserved{b.styled(Role::Warning,"Managed/reserved resource; inspect SDK authority.");}
                b.preserve_original(self.status_text());
            },
            Self::ConfigurationSaved{file}=>{
                b.styled(Role::Heading,"Configuration saved");
                b.properties(vec![vec!["File".into(),file.clone()]]);
                b.preserve_original(self.status_text());
            },
            Self::ResourceDeletion{deletion:d}=>{
                b.styled(Role::Heading,format!("{} {} delete: {}",d.target.resource_type,d.target.id,d.outcome));
                b.text(d.message.clone());
                resource_table(&mut b,std::slice::from_ref(&d.target));
                if !d.related.is_empty(){b.styled(Role::Heading,"Related resources");resource_table(&mut b,&d.related);}
                b.preserve_original(self.status_text());
            },
            Self::BulkDeletion{deletion:d} if d.authorization.is_none()=>{
                b.styled(Role::Heading,format!("All standard resources: {}",d.outcome));
                b.text(d.message.clone());
                resource_table(&mut b,&d.resources);
                if d.review_required{b.styled(Role::Warning,"Resource review required.");}
                b.preserve_original(self.status_text());
            },
            // Retain verbatim authorization, scope, payload and risk for review.
            Self::ScopedClear{..}|Self::EmbeddedAccess{..}|
            Self::BulkDeletion{..}|Self::TagMutation{..}=>{
                let text=self.status_text();
                let (head,body)=text.split_once('\n').unwrap_or((&text,""));
                b.styled(Role::Heading,head);
                if text.contains('\n'){b.text(body);}
            },
        }
        b
    }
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
                if let Some(risk)=&m.risk{rows.push(format!("Risk: {risk}"));}
                if let Some(c)=&m.confirmation{
                    rows.push(if let Some(a)=&m.authorization{format!("Strong confirmation: --authorize \"{a}\" --confirm {c}")}else{format!("Confirmation: --confirm {c}")});
                }
                if m.review_required{rows.push("Tag review required; inspect before retrying.".into());}
                rows.join("\n")
            },
            Self::ProtocolOnline{exchange:e}=>{
                let mut rows=vec![format!("Protocol {}: {}",e.action,e.outcome),e.message.clone(),
                    format!("TX | Type {} | ID {} | {} bytes",e.request.message_type,e.request.message_id,e.request.message_length),
                    format!("TX hex: {}",e.request.raw_hex)];
                if let Some(r)=&e.response{
                    rows.push(format!("RX ({}) | Type {} | ID {} | {} bytes",if e.response_exact{"exact"}else{"re-encoded"},r.message_type,r.message_id,r.message_length));
                    rows.push(format!("RX hex: {}",r.raw_hex));
                    for f in &r.fields{if let Some(v)=&f.value{rows.push(format!("{} = {}",f.path,v));}}
                }
                if let Some(risk)=&e.risk{rows.push(format!("Risk: {risk}"));}
                if let Some(c)=&e.confirmation{rows.push(if let Some(a)=&e.authorization{format!("Strong confirmation: --authorize \"{a}\" --confirm {c}")}else{format!("Confirmation: --confirm {c}")});}
                if let Some(status)=&e.status{rows.push(format!("LLRPStatus: {} ({}) {}",status.name,status.code,status.description));}
                rows.push(format!("Observation: {}",e.observation));
                if e.review_required{rows.push("Resource review required.".into());}
                rows.join("\n")
            },
            Self::ProtocolFrame{frame:f}=>{
                let mut rows=vec![format!("Protocol {} | {} | Type {} | ID {} | {} bytes",f.action,f.protocol_version,f.message_type,f.message_id,f.message_length),f.message.clone()];
                if let Some(model)=&f.model{rows.push(format!("Model: {model}"));}
                if let Some(exact)=f.exact_roundtrip{rows.push(format!("Exact roundtrip: {}",if exact{"yes"}else{"no"}));}
                rows.push(format!("Hex: {}",f.raw_hex));
                rows.extend(tree_lines(&f.fields));
                if f.truncated{rows.push("Tree truncated; select a subtree path.".into());}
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
                rows.extend(tree_lines(fields));
                if *truncated{rows.push("Tree truncated; select a subtree path.".into());}
                rows.join("\n")
            },
            Self::ExpertSession{action,mode,ro_spec_id,state,completed,message}=>format!("ROSpec {ro_spec_id}: {action}\n{message}\nSession mode: {mode} | State: {state} | Completed: {}",if *completed{"yes"}else{"no"}),
            Self::EmbeddedAccess{preview:p}=>{
                let mut rows=vec![format!("{}: {} risk preview",p.action,p.risk),p.message.clone()];
                for r in &p.resources{rows.push(format!("AccessSpec {} | ROSpec {} | {} | {}",r.id,r.target,r.risk,r.operations.join(", ")));}
                rows.push(if let Some(a)=&p.authorization{format!("Strong confirmation: --authorize \"{a}\" --confirm {}",p.confirmation)}else{format!("Confirmation: --confirm {}",p.confirmation)});
                rows.join("\n")
            },
            Self::BulkDeletion{deletion:d}=>{
                let mut rows=vec![format!("All standard resources: {}",d.outcome),d.message.clone()];
                for r in &d.resources{rows.push(format!("{} {}: {} | Managed/reserved: {}",r.resource_type,r.id,r.state,r.managed_or_reserved));}
                if let (Some(a),Some(c))=(&d.authorization,&d.confirmation){rows.push(format!("Strong confirmation: --authorize \"{a}\" --confirm {c}"));}
                if d.review_required{rows.push("Resource review required.".into());}
                rows.join("\n")
            },
            Self::ScopedClear{preview:p}=>{
                let mut rows=vec![format!("{}: preview",p.action),p.message.clone()];
                for r in &p.resources{rows.push(format!("Remove {} {}: {}",r.resource_type,r.id,r.state));}
                for r in &p.related{rows.push(format!("Related, not owned: {} {}: {}",r.resource_type,r.id,r.state));}
                rows.push(format!("Confirmation: --confirm {}",p.confirmation));
                rows.join("\n")
            },
            Self::ResourceDeletion{deletion:d}=>{
                let mut rows=vec![format!("{} {} delete: {}",d.target.resource_type,d.target.id,d.outcome),
                    d.message.clone(),format!("State: {} | Managed/reserved: {}",d.target.state,d.target.managed_or_reserved)];
                if let Some(id)=d.target.ro_spec_id{rows.push(format!("Target ROSpec: {id}"));}
                for r in &d.related{rows.push(format!("Related {} {}: {} | Managed/reserved: {}",r.resource_type,r.id,r.state,r.managed_or_reserved));}
                if let Some(c)=&d.confirmation{rows.push(format!("Confirmation: --confirm {c}"));}
                rows.join("\n")
            },
            Self::ExpertMutation{resource,action,id,ro_spec_id,managed_or_reserved,observed_state,message}=>{
                let mut rows=vec![format!("{resource} {id}: {action}"),message.clone(),format!("Observation: {observed_state}")];
                if let Some(target)=ro_spec_id{rows.push(format!("Target ROSpec: {target}"));}
                if *managed_or_reserved{rows.push("Managed/reserved resource; inspect SDK authority.".into());}
                rows.join("\n")
            },
            Self::PlanTree{fields,truncated}=>{
                let mut rows=vec!["Local Plan parameter tree (zero-based collection indexes)".to_string()];
                rows.extend(tree_lines(fields));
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
    Hello{protocol:u32,simulated:bool,commands:Vec<String>,hints:BTreeMap<String,String>,#[serde(default)] operations:Option<Vec<CommandMetadata>>},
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
    #[test]fn expert_mutation_accepts_host_camel_case_fields(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"expert_mutation","resource":"ROSpec","action":"add","id":14150,"roSpecId":null,"managedOrReserved":true,"observedState":"Stale","message":"ROSpec 14150: add acknowledged"}}"#;
        let HostEvent::Result{data:Some(data),..}=serde_json::from_slice(line).unwrap() else{panic!("expected expert mutation");};
        assert!(data.status_text().contains("ROSpec 14150: add acknowledged"));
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
    #[test]fn offline_protocol_frame_renders_exact_bytes(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"protocol_frame","frame":{"action":"decode","protocolVersion":"Version101","messageType":26,"messageId":42,"messageLength":10,"model":"GET_ROSPECS","rawHex":"041A0000000A0000002A","exactRoundtrip":true,"fields":[],"truncated":false,"message":"Decoded locally"}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected frame");};
        let text=data.status_text();
        assert!(text.contains("Type 26 | ID 42"));
        assert!(text.contains("Hex: 041A0000000A0000002A"));
        assert!(text.contains("Exact roundtrip: yes"));
    }
    #[test]fn online_protocol_distinguishes_wire_response(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"protocol_online","exchange":{"action":"send","outcome":"sent","request":{"action":"inspect","protocolVersion":"Version101","messageType":26,"messageId":42,"messageLength":10,"model":null,"rawHex":"041A0000000A0000002A","exactRoundtrip":null,"fields":[],"truncated":false,"message":"Exact header"},"response":null,"confirmation":null,"observation":"Stale","reviewRequired":true,"responseExact":false,"message":"No response verified"}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected exchange");};
        let text=data.status_text();
        assert!(text.contains("TX hex: 041A0000000A0000002A"));
        assert!(text.contains("Resource review required"));
        assert!(!text.contains("RX ("));
    }
    #[test]fn online_protocol_renders_rejection_status(){
        let line=br#"{"type":"result","id":1,"code":"failed","text":"ignored","data":{"kind":"protocol_online","exchange":{"action":"transact","outcome":"error_response","request":{"action":"inspect","protocolVersion":"Version101","messageType":22,"messageId":42,"messageLength":14,"model":null,"rawHex":"04160000000E0000002A00000001","exactRoundtrip":null,"fields":[],"truncated":false,"message":"Exact header"},"response":null,"confirmation":null,"observation":"Stale","reviewRequired":true,"responseExact":false,"message":"Rejected","status":{"code":100,"name":"M_ParameterError","description":"test rejection"}}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected exchange");};
        let text=data.status_text();
        assert!(text.contains("LLRPStatus: M_ParameterError (100) test rejection"));
        assert!(text.contains("Resource review required"));
    }
    #[test]fn resource_deletion_displays_target_and_related_resources(){
        let line=br#"{"type":"result","id":1,"code":"ok","text":"ignored","data":{"kind":"resource_deletion","deletion":{"outcome":"preview","target":{"id":700,"roSpecId":null,"state":"Disabled","type":"ROSpec","managedOrReserved":false},"related":[{"id":701,"roSpecId":700,"state":"Disabled","type":"AccessSpec","managedOrReserved":false}],"confirmation":"TOKEN","message":"Review exact resource"}}}"#;
        let event:HostEvent=serde_json::from_slice(line).unwrap();
        let HostEvent::Result{data:Some(data),..}=event else{panic!("expected deletion");};
        let text=data.status_text();
        assert!(text.contains("ROSpec 700 delete: preview"));
        assert!(text.contains("Related AccessSpec 701"));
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

#[cfg(all(test,feature="grok-inline"))]
#[test]
#[ignore = "tools/Test-TuiCatalog.py supplies temporary loopback responses"]
fn catalog_replay(){
    let input=std::fs::read_to_string(std::env::var("LLRP_TUI_REPLAY").unwrap()).unwrap();
    let mut count=0;
    for line in input.lines(){
        let HostEvent::Result{data,text,..}=serde_json::from_str(line).unwrap() else{panic!()};
        let mut block=crate::result_layout::OutputBlock::default();
        let token=data.as_ref().and_then(|d|d.confirmation()).map(|c|c.0);
        if let Some(d)=data.as_ref(){block=d.output_block();}else{block.text(text);}
        block.sanitize(token);
        for width in [32,64,120,180]{
            let plain=block.render(width);
            let (rows,indices)=block.indexed_detail(width);
            assert_eq!(rows.len(),indices.len());
            if let Some(t)=token{
                assert!(!plain.contains(t)&&rows.iter().all(|r|!r.text.contains(t)));
            }
        }
        count+=1;
    }
    assert!(count>=81);
    println!("Replayed {count} responses at four widths");
}
