//! Typed v2 NDJSON boundary. No SDK or terminal rendering dependencies.
mod catalog;
pub(crate) use catalog::catalog_result;
mod presentation;
mod results;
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
    #[serde(default)] pub usage:String,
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
            Self::GpioPorts{direction,ports,..} if direction=="output"||direction.eq_ignore_ascii_case("gpo")=>vec![("gpo-port",ports.iter().map(|p|p.port.to_string()).collect())],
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

}
#[derive(Debug,Deserialize)]
pub struct SimulatedFrame{pub name:String,pub direction:String,pub payload:String}
impl SimulatedFrame{
    pub fn block(&self,raw:&str)->crate::result_layout::OutputBlock{
        use crate::result_layout::{OutputBlock,Role};
        let mut b=OutputBlock::default();
        let zh=crate::locale::chinese();
        b.styled(Role::Heading,if zh{"模拟报文详情"}else{"Simulated frame detail"});
        b.properties(vec![vec![if zh{"消息"}else{"Message"}.into(),self.name.clone()],vec![if zh{"方向"}else{"Direction"}.into(),self.direction.clone()]]);
        b.styled(Role::Heading,if zh{"模拟数据"}else{"Simulated payload"});
        presentation::hex(&mut b,&self.payload);
        b.preserve_original(raw.to_owned());
        b
    }
}
#[derive(Debug,Deserialize)]
#[serde(tag="type",rename_all="snake_case")]
pub enum HostEvent{
    Hello{#[serde(default,rename="wireCapture")] wire_capture:bool,protocol:u32,simulated:bool,commands:Vec<String>,hints:BTreeMap<String,String>,#[serde(default)] operations:Option<Vec<CommandMetadata>>},
    Capture(crate::capture::Batch),
    DecodedView(crate::capture::Decoded),
    TagView(crate::inventory_view::TagPage),
    Inventory{running:bool,total:u64,unique:u64,rate:i64,tags:serde_json::Value,
        #[serde(default)] epoch:u64, #[serde(default)] revision:u64,
        #[serde(default)] untracked:u64, #[serde(default)] dropped:u64},
    Connection{connected:bool,endpoint:String},
    Monitor{frames:bool},
    Started{id:u64,text:String,cancellable:bool},
    Result{id:u64,code:ResultCode,text:String,data:Option<ResultData>,#[serde(default,rename="simulatedFrame")]simulated_frame:Option<SimulatedFrame>,#[serde(default,rename="messageId")]message_id:Option<String>,#[serde(default,rename="protocolVersion")]protocol_version:Option<String>},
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
    #[test]fn offline_sdk_status_localizes_the_inline_transcript(){
        let data=ResultData::Status{simulated:false,connected:false,endpoint:String::new(),inventory:"Idle".into(),frames:false};
        crate::locale::initialize(Some(crate::locale::Language::Chinese));
        assert_eq!(data.display_text(120),msg!(SdkInactive));
        assert_eq!(data.status_text(),"SDK disconnected");
        crate::locale::initialize(Some(crate::locale::Language::English));
        assert_eq!(data.display_text(120),"SDK disconnected");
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
    let hello=std::path::PathBuf::from(std::env::var("LLRP_TUI_REPLAY").unwrap()).with_file_name("hello.json");
    let HostEvent::Hello{operations:Some(ops),commands,hints,..}=serde_json::from_slice(&std::fs::read(hello).unwrap()).unwrap() else{panic!("missing Host operations")};
    for op in &ops{
        assert!(!op.usage.is_empty(),"missing syntax {}",op.path);
        assert!(crate::locale::description(&op.path).is_some(),"missing command {}",op.path);
        for p in &op.parameters{
            assert!(crate::locale::parameters::description(&op.path,&p.name).is_some(),"missing {} {}",op.path,p.name);
        }
    }
    println!("Checked {} operations and {} parameter descriptions",ops.len(),ops.iter().map(|op|op.parameters.len()).sum::<usize>());
    // This ignored, isolated replay is run in a dedicated test process.
    for language in [crate::locale::Language::English,crate::locale::Language::Chinese]{
      crate::locale::initialize(Some(language));
      for op in &ops{
          for p in &op.parameters{
              let hint=crate::locale::parameters::hint(&op.path,p);
              if crate::locale::chinese(){
                  assert!(hint.contains(crate::locale::parameters::description(&op.path,&p.name).unwrap()));
              }else{
                  assert!(hint.starts_with(&p.kind));
              }
          }
      }
      let mut catalog=crate::parameter_completion::ParameterCompletion::default();
      catalog.operations=ops.clone();
      let localized=catalog.annotate_hints(&hints);
      for op in &ops{
          for path in std::iter::once(&op.path).chain(op.aliases.iter()){
              let hint=&localized[path];
              assert!(hint.contains(&op.usage),"missing usage for {path}");
              if crate::locale::chinese(){
                  assert!(hint.contains(crate::locale::description(&op.path).unwrap()));
              }
          }
      }
      // A Chinese label and a mixed query must not move the caret into the counter.
      {
          use ratatui::{buffer::Buffer,layout::Rect};
          use unicode_width::UnicodeWidthStr;
          let mut picker=crate::grok_ui::picker_core::PickerState::default();
          picker.set_query("盘点RF");
          let area=Rect::new(4,2,36,1);
          let mut buf=Buffer::empty(area);
          let (hit,(x,y))=picker.draw_search(&mut buf,area,&crate::grok_ui::Theme::groknight(),Some("1/81"));
          assert_eq!(x,area.x+(msg!(SearchBox).width()+"盘点RF".width()) as u16);
          assert_eq!(y,area.y);
          assert!(x<hit.right());
          assert_eq!(buf.cell((hit.right()+1,y)).unwrap().symbol(),"1");
      }
      // Exercise translated loss labels in this isolated process. Language is global.
      for (untracked,dropped) in [(32,0),(0,8),(32,8)]{
          let status=crate::TelemetryStatus{running:true,unique:10000,reads:120000,rate:32,sample:32,untracked,dropped};
          for width in 12..=180{
              let text=crate::grok_ui::console_layout::status_text("",true,Some(status),"host",true,true,width);
              assert!(unicode_width::UnicodeWidthStr::width(text.as_str())<=width);
              assert!(text.contains(msg!(Loss)) || text.contains(&msg!(CompactLoss,untracked,dropped))
                  || text.contains(&msg!(LossCounts,untracked,dropped)), "{width}: {text}");
          }
      }
      // Include an owned conflict and a related resource even when the loopback
      // catalog run starts with an empty reader. The token stays out of both views.
      let token="A".repeat(64);
      let scope:ResultData=serde_json::from_value(serde_json::json!({
          "kind":"scoped_clear","preview":{"action":"inventory.start takeover","confirmation":token,
          "message":"Keep unrelated resources","resources":[{"type":"ROSpec","id":14150,"state":"Disabled","managedOrReserved":true}],
          "related":[{"type":"AccessSpec","id":7,"state":"Disabled","managedOrReserved":false}]}
      })).unwrap();
      let mut review=scope.output_block();
      review.sanitize(Some(&token));
      for width in [32,64,120,180]{
          let detail=review.detail_rows(width).into_iter().map(|r|r.text).collect::<Vec<_>>().join("\n");
          assert!(!detail.contains(&token)&&!review.render(width).contains(&token));
          if width>=120{
              assert!(detail.contains("14150")&&detail.contains("AccessSpec"));
              assert!(detail.contains(msg!(RemoveResource))&&detail.contains(msg!(RelatedOnly)));
          }
      }
      let mut count=0;
      for line in input.lines(){
        let HostEvent::Result{data,text,message_id,..}=serde_json::from_str(line).unwrap() else{panic!()};
        let mut block=crate::result_layout::OutputBlock::default();
        let token=data.as_ref().and_then(|d|d.confirmation()).map(|c|c.0);
        if let Some(d)=data.as_ref(){block=d.output_block();}
        else if message_id.as_deref()==Some("help"){
            block=catalog_result("help",&text,None,"",&commands,&localized,&catalog).unwrap();
            let sizes=block.sections.iter().filter_map(|s|match s{
                crate::result_layout::Section::Table{rows,..}=>Some(rows.len()),_=>None
            }).collect::<Vec<_>>();
            assert_eq!(sizes,[ops.len(),ops.iter().map(|op|op.parameters.len()).sum::<usize>()]);
        }else{block.text(text);}
        if let Some(d @ ResultData::GpioPorts{direction,ports,..})=data.as_ref(){
            if direction=="output"{
                let mut completion=crate::parameter_completion::ParameterCompletion::default();
                completion.connection(true);
                completion.operations=ops.clone();
                completion.observe(d);
                let candidates=completion.candidates("gpo set ");
                assert!(!ports.is_empty());
                assert!(candidates.iter().any(|(cmd,_)|cmd==&format!("gpo set {}",ports[0].port)));
                completion.connection(false);
                assert!(completion.candidates("gpo set ").is_empty());
            }else{assert!(d.completion_sources().is_empty());}
        }
        block.sanitize(token);
        for width in [32,64,120,180]{
            let plain=block.render(width);
            let (rows,indices)=block.indexed_detail(width);
            assert_eq!(rows.len(),indices.len());
            if width==64 && matches!(data.as_ref(),Some(ResultData::EmbeddedAccess{..})){
                assert!(block.detail_rows(44).iter().any(|row|row.text.contains("C1G2Write")));
            }
            if width==180 && crate::locale::chinese(){
                let visible=rows.iter().map(|r|r.text.as_str()).collect::<Vec<_>>().join("\n");
                let expected=match data.as_ref(){
                    Some(ResultData::Plan{action,plan,..}) if action=="plan.validate"=>{
                        if plan.operation_state=="Idle"{assert!(visible.contains("空闲"));}
                        if plan.authority.as_deref()==Some("none"){assert!(visible.contains("无")&&!visible.contains("none"));}
                        "编解码"
                    },
                    Some(ResultData::TagMutation{mutation:m}) if m.action=="review" && m.outcome=="reviewed"=>{
                        assert!(!visible.contains(msg!(RequestedAnt)));
                        "没有待复核的标签操作"
                    },
                    Some(ResultData::EmbeddedAccess{preview:p}) if p.authorization.is_none()=>{
                        for label in ["AccessSpec","ROSpec","需复核","重复执行"]{
                            assert!(visible.contains(label),"{label} missing in {visible}");
                        }
                        for r in &p.resources{
                            assert!(visible.contains(&r.id.to_string())&&visible.contains(&r.target.to_string()));
                            assert!(r.operations.iter().all(|op|visible.contains(op)));
                        }
                        "嵌入式标签访问预览"
                    },
                    Some(ResultData::ConfigurationMutation{outcome,..}) if outcome=="unchanged"=>"未发送写入请求",
                    Some(ResultData::GpioPorts{direction,..}) if direction=="input"=>"GPIO 输入端口",
                    Some(ResultData::GpioPorts{direction,..}) if direction=="output"=>{
                        assert!(!visible.contains("已配置"));
                        "GPIO 输出端口"
                    },
                    Some(ResultData::GpioMutation{outcome,..}) if outcome=="preview"=>"目标电平",
                    Some(ResultData::ResourceDeletion{deletion:d}) if d.outcome=="preview"=>"级联删除",
                    Some(ResultData::InventoryReports{..})=>"独立于实时监控",
                    Some(ResultData::ExpertReview{pending:None,review_required:false,..})=>"已刷新资源状态",
                    Some(ResultData::ProtocolFrame{..})=>"字节数",
                    Some(ResultData::TagMutation{mutation:m}) if m.outcome=="preview"=>"隔离目标标签",
                    Some(ResultData::ExpertDefinition{action,..}) if action=="new"=>"草稿",
                    _=>"",
                };
                assert!(visible.contains(expected),"missing {expected} in {visible}");
            }
            if let Some(t)=token{
                assert!(!plain.contains(t)&&rows.iter().all(|r|!r.text.contains(t)));
            }
        }
        count+=1;
      }
      assert!(count>=81);
      println!("Replayed {count} responses at four widths in {language:?}");
    }
}
