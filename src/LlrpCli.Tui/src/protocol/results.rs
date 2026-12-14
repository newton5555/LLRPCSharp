//! Convert decoded payloads to semantic output and retained native text.
use super::*;
use crate::locale::outcomes::{summary,review,workflow,Workflow};

impl ResultData {
    pub fn removes_before_start(&self)->bool{
        matches!(self,Self::ScopedClear{preview:p} if p.action.starts_with("inventory.start")&&!p.resources.is_empty())
    }
    pub fn confirmation_summary(&self)->String{
        match self{
            Self::ScopedClear{preview:p}=>{
                let mut parts=p.resources.iter().take(3).map(|r|format!("{} {}: {}",r.resource_type,r.id,crate::locale::state(&r.state))).collect::<Vec<_>>();
                if p.resources.len()>3{parts.push(msg!(OtherResources,p.resources.len()-3));}
                parts.join(" | ")
            },
            Self::ResourceDeletion{deletion:d}=>format!("{} {}: {}",d.target.resource_type,d.target.id,crate::locale::state(&d.target.state)),
            Self::GpioMutation{port,before,requested,..}=>format!("GPO {port}: {} -> {}",before.map_or(msg!(Unknown),|v|if v{msg!(On)}else{msg!(Off)}),if *requested{msg!(On)}else{msg!(Off)}),
            _=>String::new(),
        }
    }
    pub fn display_text(&self,width:usize)->String{
        self.output_block().render(width)
    }
    /// Preserve the semantic sections before choosing a terminal width.
    pub fn output_block(&self)->crate::result_layout::OutputBlock{
        use crate::locale::state as local_state;
        use crate::result_layout::Column::{Text as Txt,Number as Num,Epc,Reads,ResourceId};
        use crate::result_layout::{OutputBlock,Role};
        let mut b=OutputBlock::default();
        let value=|v:Option<String>|v.unwrap_or_else(||"-".into());
        let resource_table=|b:&mut OutputBlock,items:&[ExpertResourceRow]|{
            b.typed_table(&[Txt,ResourceId,Txt,Num,Txt],&[msg!(Resource),"ID",msg!(State),msg!(TargetRo),msg!(Managed)],items.iter().map(|r|vec![
                r.resource_type.clone(),r.id.to_string(),local_state(&r.state).to_owned(),value(r.ro_spec_id.map(|n|n.to_string())),
                if r.managed_or_reserved{msg!(YesSmall)}else{msg!(NoSmall)}.into()]).collect());
        };
        match self{
            Self::Status{simulated,connected,endpoint,inventory,frames}=>{
                b.styled(Role::Heading,if *simulated{msg!(SimStatus)}else if *connected{msg!(SdkStatus)}else{msg!(SdkInactive)});
                b.properties(vec![
                    vec![msg!(Mode).into(),if *simulated{msg!(SimMode)}else{"SDK"}.into()],
                    vec![msg!(Connection).into(),if *simulated{msg!(NoDevice)}else if *connected{msg!(Connected)}else{msg!(Offline)}.into()],
                    vec![msg!(Reader).into(),if endpoint.is_empty(){"-".into()}else{endpoint.clone()}],
                    vec![msg!(Inventory).into(),local_state(&inventory).to_owned()],
                    vec![msg!(Observe).into(),if *frames{msg!(On)}else{msg!(Off)}.into()],
                ]);
                // The inline transcript renders the native text before typed detail rows.
                let inline=if !*simulated&& !*connected&&crate::locale::chinese(){
                    msg!(SdkInactive).into()
                }else{self.status_text()};
                b.preserve_original(inline);
            },
            Self::Capabilities{capabilities:c}=>{
                b.styled(Role::Heading,msg!(ReaderCaps));
                let yn=|v:bool|if v{msg!(Yes).to_owned()}else{msg!(No).to_owned()};
                b.properties(vec![
                    vec![msg!(MaxAnt).into(),c.max_number_of_antennas.to_string()],
                    vec![msg!(SetAnt).into(),yn(c.can_set_antenna_properties)],
                    vec![msg!(Clock).into(),yn(c.has_utc_clock_capability)],
                    vec![msg!(MaxRx).into(),value(c.maximum_receive_sensitivity_dbm.map(|v|format!("{v} dBm")))],
                    vec![msg!(MaxRo).into(),value(c.resource_limits.max_ro_specs.map(|v|v.to_string()))],
                    vec![msg!(MaxAccess).into(),value(c.resource_limits.max_access_specs.map(|v|v.to_string()))],
                    vec![msg!(MaxOps).into(),value(c.resource_limits.max_op_specs.map(|v|v.to_string()))],
                    vec![msg!(MaxFilters).into(),value(c.resource_limits.max_select_filters.map(|v|v.to_string()))],
                    vec![msg!(Additional).into(),c.additional_parameter_count.to_string()],
                ]);
                b.text(msg!(CapBins,
                    c.tx_powers.len(),c.rx_sensitivities.len(),c.tx_frequencies.len()));
                b.text(msg!(RfBins,c.rf_modes.len(),c.hop_tables.len()));
                b.preview_end=Some(b.sections.len());
                for (title,headers,rows) in [
                    (msg!(TxPower),vec![msg!(Index),msg!(Power)],c.tx_powers.iter().map(|v|vec![v.index.to_string(),format!("{:.2}",v.transmit_power_dbm)]).collect::<Vec<_>>()),
                    (msg!(Sensitivity),vec![msg!(Index),msg!(Offset)],c.rx_sensitivities.iter().map(|v|vec![v.index.to_string(),v.receive_sensitivity_db.to_string()]).collect()),
                    (msg!(Frequencies),vec![msg!(Frequency)],c.tx_frequencies.iter().map(|v|vec![format!("{:.3}",*v as f64/1000.0)]).collect()),
                    (msg!(RfModes),vec![msg!(ModeId)],c.rf_modes.iter().map(|v|vec![v.mode_identifier.to_string()]).collect()),
                ]{
                    b.styled(Role::Heading,title);
                    if rows.is_empty(){b.text(msg!(NotReported));}else{b.typed_table(if headers.len()==1{&[Num]}else{&[Num,Num]},&headers,rows);}
                }
                for hop in &c.hop_tables{
                    b.styled(Role::Heading,msg!(Hop,hop.hop_table_id));
                    b.typed_table(&[Num],&[msg!(Frequency)],hop.frequencies.iter().map(|v|vec![format!("{:.3}",*v as f64/1000.0)]).collect());
                }
                b.preserve_original(self.status_text());
            },
            Self::GpioPorts{direction,captured_at_utc,ports}=>{
                b.styled(Role::Heading,match direction.as_str(){
                    "input"=>msg!(InputPorts).to_owned(),
                    "output"=>msg!(OutputPorts).to_owned(),
                    _=>format!("GPIO {direction} ports"),
                });
                b.text(msg!(Captured,captured_at_utc));
                if ports.is_empty(){b.text(msg!(NoPorts));}
                let output=direction=="output";
                let rows=ports.iter().map(|p|{
                    let state=match &p.state{
                        serde_json::Value::Bool(true)=>msg!(On),
                        serde_json::Value::Bool(false)=>msg!(Off),
                        serde_json::Value::String(v)=>match v.as_str(){
                            "High"=>msg!(HighLevel),"Low"=>msg!(LowLevel),_=>local_state(v),
                        },
                        _=>msg!(Unknown),
                    };
                    let mut row=vec![p.port.to_string(),state.into()];
                    if !output{row.push(p.configured.map_or("-",|v|if v{msg!(Yes)}else{msg!(No)}).into());}
                    row
                }).collect();
                if output{b.typed_table(&[Num,Txt],&[msg!(Port),msg!(State)],rows);}
                else{b.typed_table(&[Num,Txt,Txt],&[msg!(Port),msg!(State),msg!(Configured)],rows);}
                b.preserve_original(self.status_text());
            },
            Self::ConfigurationRead{settings,captured_at_utc,antennas,gpis,vendor_status_keys,vendor_parameters}=>{
                b.styled(Role::Heading,msg!(ReaderConfig));
                b.text(msg!(Captured,captured_at_utc));
                b.properties(vec![
                    vec![msg!(ObservedAnt).into(),antennas.len().to_string()],
                    vec![msg!(GpiEntries).into(),gpis.len().to_string()],
                    vec![msg!(VendorParams).into(),vendor_parameters.len().to_string()],
                ]);
                b.text(msg!(SettingsDomain));
                b.preview_end=Some(b.sections.len());
                presentation::settings(&mut b,settings);
                for (title,items) in [(msg!(ObservedAnt),antennas),(msg!(GpiStatus),gpis)]{
                    b.styled(Role::Heading,title);
                    if items.is_empty(){b.text(msg!(NotReported));}
                    else if !presentation::records(&mut b,items){b.typed_table(&[Num,Txt,Txt],&[msg!(Index),msg!(Property),msg!(Value)],items.iter().enumerate().flat_map(|(i,v)|json_properties(v).into_iter().map(move |r|vec![i.to_string(),r[0].clone(),r[1].clone()])).collect());}
                }
                b.styled(Role::Heading,msg!(VendorKeys));
                b.text(if vendor_status_keys.is_empty(){msg!(NotReported).into()}else{vendor_status_keys.join(", ")});
                if !vendor_parameters.is_empty(){
                    b.styled(Role::Heading,msg!(VendorParams));
                    b.table(&[msg!(Vendor),msg!(Field),msg!(Value),msg!(Reported),msg!(Access),msg!(Syntax)],vendor_parameters.iter().map(|v|vec![
                        v.vendor.clone(),v.field.clone(),v.value.to_string(),if v.reported{msg!(Yes)}else{msg!(No)}.into(),
                        if v.writable{msg!(Editable)}else{msg!(ReadOnly)}.into(),v.syntax.clone()
                    ]).collect());
                }
                b.preserve_original(self.status_text());
            },
            Self::ConfigurationField{field,value}=>{
                b.styled(Role::Heading,msg!(ConfigField,field));
                b.properties(json_properties(value));
                b.preserve_original(self.status_text());
            },
            Self::ExpertResources{resource,total,items,observed_state}=>{
                b.styled(Role::Heading,msg!(ResourceCount,resource,total,local_state(observed_state)));
                resource_table(&mut b,items);
                if items.len()<*total{b.styled(Role::Warning,msg!(Truncated));}
            },
            Self::ExpertReview{pending,review_required,observed_state,ro_specs,access_specs,message}=>{
                let key=match (pending.is_some(),*review_required){
                    (false,false)=>"review.clear",(true,true)=>"review.pending",
                    (true,false)=>"review.ack",_=>"",
                };
                b.text(summary(key,message));b.styled(if *review_required{Role::Warning}else{Role::Plain},msg!(NeedsReviewState,if *review_required{msg!(YesSmall)}else{msg!(NoSmall)},local_state(observed_state)));
                b.preserve_original(self.status_text());
                if let Some(p)=pending{b.text(msg!(LastAction,p.resource,p.id,p.action));}
                for list in [ro_specs,access_specs]{
                    b.styled(Role::Heading,msg!(Items,list.resource,list.total));resource_table(&mut b,&list.items);
                    if list.items.len()<list.total{b.styled(Role::Warning,msg!(Truncated));}
                }
            },
            Self::TagTargets{total,candidates,live}=>{
                b.styled(Role::Heading,msg!(TagCands,total,if *live{msg!(YesSmall)}else{msg!(NoSmall)}));
                if !candidates.is_empty() && candidates.iter().all(|r|r.selector.strip_prefix("epc:")==Some(r.epc.as_str())){
                    b.typed_table(&[Txt,Num,Reads,Num],&[msg!(Selector),msg!(Ant),msg!(Reads),"RSSI"],candidates.iter().map(|r|vec![
                        r.selector.clone(),value(r.antenna.map(|n|n.to_string())),r.reads.to_string(),value(r.rssi.map(|n|n.to_string()))]).collect());
                    b.preserve_original(self.status_text());
                }else{
                b.typed_table(&[Txt,Epc,Num,Reads,Num],&[msg!(Selector),"EPC",msg!(Ant),msg!(Reads),"RSSI"],candidates.iter().map(|r|vec![
                    r.selector.clone(),r.epc.clone(),value(r.antenna.map(|n|n.to_string())),r.reads.to_string(),value(r.rssi.map(|n|n.to_string()))]).collect());
                }
                if candidates.len()<*total{b.styled(Role::Warning,msg!(Candidates));}
            },
            Self::InventoryIntent{action,intent,applied,pending,is_valid,diagnostics,..}=>{
                use crate::locale::{tr,Key};
                let original=self.status_text();
                let heading=if crate::locale::chinese(){match action.as_str(){
                    "inventory.set"=>"盘点参数已修改",
                    "inventory.prepare"=>"盘点资源已准备",
                    "inventory.start"=>"已开始盘点",
                    "inventory.restart"=>"已重新开始盘点",
                    "inventory.reset"=>"盘点参数已重置",
                    "inventory.clear"=>"已清除托管盘点资源，保留本地参数",
                    "inventory.load"=>"已加载盘点参数",
                    "inventory.save"=>"已保存盘点参数",
                    "inventory.validate"=>"盘点参数校验",
                    _=>msg!(Intent),
                }}else{original.lines().next().unwrap_or(msg!(Intent))};
                b.styled(Role::Heading,heading);
                b.styled(if *pending{Role::Warning}else{Role::Plain},format!("{}: {}",tr(Key::PendingChangesLabel),if *pending{tr(Key::Yes)}else{tr(Key::No)}));
                if let Some(valid)=is_valid{b.styled(if *valid{Role::Plain}else{Role::Error},format!("{}: {}",tr(Key::Valid),if *valid{tr(Key::Yes)}else{tr(Key::No)}));}
                if let Some(diagnostics)=diagnostics{
                    for item in diagnostics{b.styled(diagnostic_role(item),item.render());}
                }
                let basic=|i:&InventoryIntent|vec![
                    if i.antenna_ids==[0]{msg!(AllAnt).into()}else{i.antenna_ids.iter().map(u16::to_string).collect::<Vec<_>>().join(",")},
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
                    vec![tr(Key::Operation).into(),local_state(&status.operation_state).to_owned()],
                    vec![tr(Key::ResourceMode).into(),local_state(&status.resource_mode).to_owned()],
                    vec![tr(Key::Observation).into(),local_state(&status.observed_state).to_owned()],
                    vec![tr(Key::ForeignResources).into(),flag(status.has_foreign_resources).into()],
                    vec![tr(Key::AppliedGraph).into(),claim.into()],
                    vec!["ROSpec ID".into(),status.applied_ro_spec_id.map_or_else(||tr(Key::None).into(),|n|n.to_string())],
                    vec![tr(Key::ObservedState).into(),observed_managed_state.as_deref().map(local_state).unwrap_or(tr(Key::Unknown)).into()],
                    vec![tr(Key::SessionState).into(),session_state.as_deref().map(local_state).unwrap_or(tr(Key::None)).into()],
                    vec![tr(Key::Completed).into(),flag(*session_completed).into()],
                    vec![tr(Key::DroppedReports).into(),dropped_reports.map_or_else(||tr(Key::Unknown).into(),|n|n.to_string())],
                    vec![tr(Key::SessionMode).into(),session_mode.as_deref().map(local_state).unwrap_or(tr(Key::None)).into()],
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
                b.styled(Role::Heading,msg!(ReaderReports,total,reports.len()));
                b.typed_table(&[Epc,Txt,Num,Num,Num],&["EPC","TID",msg!(Ant),"RSSI",msg!(Seen)],reports.iter().map(|r|vec![
                    r.epc.clone(),if r.tid.is_empty(){"-".into()}else{r.tid.clone()},value(r.antenna.map(|n|n.to_string())),
                    value(r.rssi.map(|n|n.to_string())),value(r.seen.map(|n|n.to_string()))]).collect());
            },
            Self::ConfigurationMutation{action,outcome,confirmation,before,candidate,changes,diagnostics,readback,message}=>{
                b.styled(Role::Heading,format!("{action}: {}",local_state(outcome)));b.text(workflow(Workflow::Configuration,outcome,false,message));
                let val=|v:&Option<serde_json::Value>|v.as_ref().map_or_else(||msg!(MissingField).into(),|x|x.to_string());
                b.diff(changes.iter().map(|c|vec![c.path.clone(),val(&c.before),val(&c.after)]).collect());
                for d in diagnostics{b.styled(diagnostic_role(d),d.render());}
                if let Some(token)=confirmation{
                    b.styled(Role::Warning,msg!(FullWrite));
                    b.text(msg!(Current,serde_json::to_string(before).unwrap_or_default()));
                    b.text(msg!(Candidate,serde_json::to_string(candidate).unwrap_or_default()));
                    b.text(msg!(ConfirmToken,token));
                }
                if let Some(actual)=readback{
                    b.styled(Role::Heading,msg!(Readback));
                    if confirmation.is_none(){b.preview_end=Some(b.sections.len());}
                    presentation::settings(&mut b,actual);
                    b.preserve_original(self.status_text());
                }
            },
            Self::ProtocolFrame{frame:f}=>{
                b.styled(Role::Heading,msg!(ProtocolId,f.action,f.message_id));
                let key=match (f.action.as_str(),f.model.as_deref()){
                    ("inspect",_)=>"frame.inspect",
                    (_,Some("UnknownMessage"|"RawCustomMessage"))=>"frame.unknown",
                    ("edit",Some(_))=>"frame.edit",
                    ("decode"|"tree"|"validate"|"encode",Some(_))=>"frame.local",
                    _=>"",
                };
                b.text(summary(key,&f.message));
                b.typed_table(&[Txt,Txt,Txt,Num,Num,Txt],&presentation::frame_columns(),vec![presentation::frame_row("LLRP",f)]);
                if let Some(exact)=f.exact_roundtrip{b.styled(if exact{Role::Plain}else{Role::Warning},msg!(Roundtrip,if exact{msg!(YesSmall)}else{msg!(NoSmall)}));}
                if f.truncated{b.styled(Role::Warning,msg!(ShortTree));}
                if !f.fields.is_empty(){b.text(msg!(TreeFields,f.fields.len()));}
                b.preview_end=Some(b.sections.len());
                b.styled(Role::Heading,msg!(FrameBytes));
                presentation::hex(&mut b,&f.raw_hex);
                if !f.fields.is_empty(){b.styled(Role::Heading,msg!(Decoded));}
                for line in tree_lines(&f.fields){b.text(line);}
                b.preserve_original(self.status_text());
            },
            Self::ProtocolOnline{exchange:e} if e.confirmation.is_none()=>{
                b.styled(Role::Heading,msg!(ProtocolAction,e.action,local_state(&e.outcome)));
                b.text(match (e.action.as_str(),e.outcome.as_str(),e.response_exact){
                    ("request","response",false)=>summary("protocol.typed",&e.message).to_owned(),
                    ("transact","response",true)=>summary("protocol.exact",&e.message).to_owned(),
                    _=>workflow(Workflow::Protocol,&e.outcome,e.review_required,&e.message),
                });
                let mut rows=vec![presentation::frame_row("TX",&e.request)];
                if let Some(r)=&e.response{
                    rows.push(presentation::frame_row(if e.response_exact{msg!(Exact)}else{msg!(Reencoded)},r));
                    if r.truncated{b.styled(Role::Warning,msg!(ResponseTree));}
                }
                b.typed_table(&[Txt,Txt,Txt,Num,Num,Txt],&presentation::frame_columns(),rows);
                if let Some(status)=&e.status{b.text(format!("LLRPStatus: {} ({}) {}",status.name,status.code,status.description));}
                if let Some(risk)=&e.risk{b.styled(Role::Warning,msg!(Risk,risk));}
                b.text(msg!(ObservationValue,e.observation));
                if e.review_required{b.styled(Role::Warning,msg!(ReviewResources));}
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
                b.styled(Role::Heading,msg!(ProtocolAction,e.action,local_state(&e.outcome)));
                b.text(review("protocol",&e.message));
                b.styled(Role::Heading,msg!(TxId,e.request.message_type,e.request.message_id,e.request.message_length));
                b.styled(Role::Payload,format!("TX hex: {}",e.request.raw_hex));
                if let Some(r)=&e.response{
                    b.styled(Role::Heading,msg!(RxId,if e.response_exact{"exact"}else{"re-encoded"},r.message_type,r.message_id,r.message_length));
                    b.styled(Role::Payload,format!("RX hex: {}",r.raw_hex));
                    for f in &r.fields{if let Some(v)=&f.value{b.text(format!("{} = {}",f.path,v));}}
                }
                if let Some(risk)=&e.risk{b.styled(Role::Warning,msg!(Risk,risk));}
                if let Some(c)=&e.confirmation{b.styled(Role::Warning,if let Some(a)=&e.authorization{msg!(AuthorizeToken,a,c)}else{msg!(ConfirmToken,c)});}
                if let Some(status)=&e.status{b.styled(Role::Heading,format!("LLRPStatus: {} ({}) {}",status.name,status.code,status.description));}
                b.text(msg!(ObservationValue,e.observation));
                if e.review_required{b.styled(Role::Warning,msg!(ReviewResources));}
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
                b.styled(if *is_valid{Role::Heading}else{Role::Error},msg!(Validation,action,if *is_valid{msg!(ValidStatus)}else{msg!(FailStatus)}));
                b.table(&[msg!(Severity),msg!(Code),msg!(Field),msg!(Reason)],diagnostics.iter().map(|d|vec![
                    local_state(&d.severity).to_owned(),d.code.clone(),d.path.clone(),d.message.clone()]).collect());
                b.preserve_original(self.status_text());
            },
            Self::TagMutation{mutation:m} if m.authorization.is_none()=>{
                b.styled(Role::Heading,msg!(TagAction,m.action,local_state(&m.outcome)));
                let empty_review=m.action=="review" && m.outcome=="reviewed" && m.selector.is_empty() && m.results.is_empty() && m.requested.is_empty() && !m.review_required;
                b.text(workflow(if empty_review{Workflow::TagReview}else{Workflow::Tag},&m.outcome,m.review_required,&m.message));
                if empty_review{
                    b.preserve_original(self.status_text());
                    return b;
                }
                let mut target=vec![
                    vec![msg!(Target).into(),m.selector.clone()],
                    vec![msg!(RequestedAnt).into(),m.requested_antenna.to_string()],
                ];
                if let Some(epc)=&m.epc{target.push(vec![msg!(ActualEpc).into(),epc.clone()]);}
                if let Some(tid)=&m.tid{target.push(vec!["TID".into(),tid.clone()]);}
                if let Some(antenna)=m.antenna{target.push(vec![msg!(Antenna).into(),antenna.to_string()]);}
                b.properties(target);
                b.typed_table(&[Num,Txt,Txt],&[msg!(Index),msg!(Operation),msg!(Payload)],m.requested.iter().map(|op|vec![
                    op.index.to_string(),op.operation.clone(),op.payload.clone()]).collect());
                if m.confirmation.is_some()||m.outcome=="dry_run"{
                    b.styled(Role::Warning,msg!(Expected,m.expected_count));
                }else if m.expected_count>0 || !m.results.is_empty(){
                    b.styled(Role::Heading,msg!(ResultCount,m.results.len(),m.expected_count));
                }
                b.typed_table(&[Num,Txt,Txt,Num,Num,Txt],&["OpSpec ID",msg!(Status),msg!(ReadHex),msg!(Words),msg!(Written),msg!(Error)],m.results.iter().map(|op|vec![
                    op.op_spec_id.to_string(),if op.success{msg!(Success)}else{msg!(Failed)}.into(),
                    format!("{}{}",op.read_data_hex,if op.truncated{msg!(TruncatedData)}else{""}),
                    op.total_words.to_string(),value(op.words_written.map(|n|n.to_string())),value(op.error.clone())]).collect());
                if let Some(risk)=&m.risk{b.styled(Role::Warning,msg!(Risk,risk));}
                if m.review_required{b.styled(Role::Warning,msg!(ReviewTag));}
                b.preserve_original(self.status_text());
            },
            Self::PlanTree{fields,truncated}=>{
                b.styled(Role::Heading,msg!(PlanTree));
                if *truncated{b.styled(Role::Warning,msg!(Subtree));}
                for (index,line) in tree_lines(fields).into_iter().enumerate(){
                    if index==6{
                        b.text(msg!(SixFields,fields.len()));
                        b.preview_end=Some(b.sections.len());
                    }
                    b.text(line);
                }
                b.preserve_original(self.status_text());
            },
            Self::ExpertTree{scope,resource,resource_id,fields,truncated}=>{
                b.styled(Role::Heading,format!("{scope} {resource} parameter tree | ID: {}",resource_id.map_or_else(||"unknown".into(),|v|v.to_string())));
                if *truncated{b.styled(Role::Warning,msg!(ShortTree));}
                for (index,line) in tree_lines(fields).into_iter().enumerate(){
                    if index==6{
                        b.text(msg!(SixFields,fields.len()));
                        b.preview_end=Some(b.sections.len());
                    }
                    b.text(line);
                }
                b.preserve_original(self.status_text());
            },
            Self::GpioMutation{outcome,port,requested,before,readback,confirmation,message}=>{
                let state=|v:Option<bool>|v.map_or(msg!(NotReported),|b|if b{msg!(On)}else{msg!(Off)});
                b.styled(Role::Heading,format!("gpo.set: {}",local_state(outcome)));
                b.text(workflow(Workflow::Gpo,outcome,false,message));
                b.diff(vec![vec![format!("{} {port}",msg!(FieldPort)),state(*before).into(),state(Some(*requested)).into()]]);
                if let Some(token)=confirmation{b.styled(Role::Warning,msg!(ConfirmToken,token));}
                if readback.is_some(){b.text(msg!(ReadbackValue,state(*readback)));}
                b.preserve_original(self.status_text());
            },
            Self::Plan{action,message,plan}=>{
                b.styled(Role::Heading,format!("{action}: {}",summary(action,message)));
                b.properties(vec![
                    vec![msg!(Operation).into(),local_state(&plan.operation_state).into()],
                    vec![msg!(Deployment).into(),if plan.confirmed_deployment{msg!(YesSmall)}else{msg!(NoSmall)}.into()],
                    vec![msg!(Authority).into(),value(plan.authority.as_deref().map(|code|local_state(code).to_owned()))],
                    vec![msg!(AppliedRo).into(),value(plan.applied_ro_spec_id.map(|id|id.to_string()))],
                    vec![msg!(Lifetime).into(),value(plan.lifetime.as_deref().map(|code|local_state(code).to_owned()))],
                ]);
                if let Some(d)=&plan.definition{
                    b.styled(Role::Heading,msg!(LocalPlan,d.protocol_version,d.ro_spec_type,d.access_spec_count));
                    if action=="plan.show"{
                        b.preview_end=Some(b.sections.len());
                        b.styled(Role::Heading,msg!(RospecBytes));
                        presentation::hex(&mut b,&d.ro_spec_hex);
                        for (n,h) in d.access_spec_hex.iter().enumerate(){
                            b.styled(Role::Heading,msg!(AccessSize,n+1));
                            presentation::hex(&mut b,h);
                        }
                    }
                }else{b.text(msg!(NoPlan));}
                b.preserve_original(self.status_text());
            },
            Self::ExpertDefinition{action,message,definition:d}=>{
                b.styled(Role::Heading,format!("{} {} {action}: {}",d.resource,msg!(DraftLabel),summary(&format!("draft.{action}"),message)));
                b.properties(vec![
                    vec![msg!(ProtocolLabel).into(),d.protocol_version.clone()],
                    vec![msg!(LocalId).into(),value(d.id.map(|n|n.to_string()))],
                    vec![msg!(TargetRo).into(),value(d.ro_spec_id.map(|n|n.to_string()))],
                    vec![msg!(DefBytes).into(),value(d.parameter_hex.as_ref().map(|h|(h.len()/2).to_string()))],
                ]);
                if d.id.is_none(){b.text(msg!(NoDef));}
                b.preserve_original(self.status_text());
            },
            Self::ExpertSession{action,mode,ro_spec_id,state,completed,message}=>{
                b.styled(Role::Heading,format!("ROSpec {ro_spec_id}: {action}"));
                b.text(summary(&format!("session.{action}"),message));
                b.properties(vec![
                    vec![msg!(SessionMode).into(),mode.clone()],vec![msg!(State).into(),state.clone()],
                    vec![msg!(Completed).into(),if *completed{msg!(YesSmall)}else{msg!(NoSmall)}.into()],
                ]);
                b.preserve_original(self.status_text());
            },
            Self::ExpertMutation{resource,action,id,ro_spec_id,managed_or_reserved,observed_state,message}=>{
                b.styled(Role::Heading,format!("{resource} {id}: {action}"));
                b.text(if *managed_or_reserved{review("managed",message)}else if observed_state.eq_ignore_ascii_case("stale"){summary("resource.stale",message).to_owned()}else{summary("resource.ack",message).to_owned()});
                b.properties(vec![vec![msg!(Observation).into(),observed_state.clone()],
                    vec![msg!(TargetRo).into(),value(ro_spec_id.map(|n|n.to_string()))]]);
                if *managed_or_reserved{b.styled(Role::Warning,msg!(ManageHint));}
                b.preserve_original(self.status_text());
            },
            Self::ConfigurationSaved{file}=>{
                b.styled(Role::Heading,msg!(ConfigSaved));
                b.properties(vec![vec![msg!(File).into(),file.clone()]]);
                b.preserve_original(self.status_text());
            },
            Self::ResourceDeletion{deletion:d}=>{
                b.styled(Role::Heading,msg!(ResourceDelete,d.target.resource_type,d.target.id,local_state(&d.outcome)));
                b.text(workflow(Workflow::Resource,&d.outcome,false,&d.message));
                resource_table(&mut b,std::slice::from_ref(&d.target));
                if !d.related.is_empty(){b.styled(Role::Heading,msg!(Related));resource_table(&mut b,&d.related);}
                b.preserve_original(self.status_text());
            },
            Self::BulkDeletion{deletion:d} if d.authorization.is_none()=>{
                b.styled(Role::Heading,msg!(ResourcesAll,local_state(&d.outcome)));
                b.text(workflow(Workflow::Bulk,&d.outcome,d.review_required,&d.message));
                resource_table(&mut b,&d.resources);
                if d.review_required{b.styled(Role::Warning,msg!(ReviewResources));}
                b.preserve_original(self.status_text());
            },
            Self::ScopedClear{preview:p}=>{
                let takeover=matches!(p.action.as_str(),"inventory.start takeover"|"inventory.prepare takeover");
                b.styled(Role::Heading,if takeover{msg!(Takeover,p.action.trim_end_matches(" takeover").replace('.'," "))}else{format!("{}: {}",p.action,local_state("preview"))});
                if crate::locale::chinese()&&takeover{
                    b.styled(Role::Warning,"默认盘点资源已被占用。请复核下列冲突资源及关联的 AccessSpec。确认后仅停止并移除列出的冲突资源，然后继续所请求的盘点操作。其他资源保留。");
                }
                b.styled(Role::Warning,if takeover{p.message.clone()}else{review("clear",&p.message)});
                let mut rows=Vec::new();
                for (items,action) in [(&p.resources,msg!(RemoveResource)),(&p.related,msg!(RelatedOnly))]{
                    for r in items{
                        rows.push(vec![r.resource_type.clone(),r.id.to_string(),local_state(&r.state).into(),action.into()]);
                    }
                }
                b.table(&[msg!(Resource),"ID",msg!(State),msg!(Action)],rows);
                b.preserve_original(self.status_text());
            },
            Self::EmbeddedAccess{preview:p} if p.authorization.is_none()=>{
                b.styled(Role::Heading,format!("{} | {} | {}",msg!(AccessReview),p.action,msg!(Risk,crate::locale::access_risk(&p.risk))));
                b.styled(Role::Warning,review("embedded",&p.message));
                if p.resources.iter().any(|r|r.operations.len()>=128){
                    b.styled(Role::Warning,msg!(AccessOpLimit));
                }
                let rows=p.resources.iter().map(|r|{
                    let target=if r.target==0{msg!(AllRospecs).to_owned()}else{r.target.to_string()};
                    let ops=if r.operations.is_empty(){msg!(UnspecifiedOp).to_owned()}else{r.operations.join(", ")};
                    vec![r.id.to_string(),target,crate::locale::access_risk(&r.risk).into(),ops]
                }).collect();
                // Keep the Host's review order and retain repeated OpSpecs.
                b.table(&["AccessSpec","ROSpec",msg!(AccessRisk),msg!(Operation)],rows);
                b.preserve_original(self.status_text());
            },
            // Retain verbatim authorization, scope, payload and risk for review.
            Self::EmbeddedAccess{..}|
            Self::BulkDeletion{..}|Self::TagMutation{..}=>{
                let text=self.status_text();
                let (head,body)=text.split_once('\n').unwrap_or((&text,""));
                let kind=match self{Self::TagMutation{mutation:m} if m.outcome=="preview"=>"tag",Self::BulkDeletion{..}=>"bulk",Self::EmbeddedAccess{..}=>"embedded",_=>""};
                b.styled(Role::Heading,review(kind,head));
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
                let mut rows=vec![format!("{}: {} item(s) | Observation: {}",resource,total,observed_state)];
                for item in items{
                    let target=item.ro_spec_id.map_or_else(String::new,|id|format!(" | ROSpec {id}"));
                    rows.push(format!("{} {}: {}{}{}",item.resource_type,item.id,item.state,target,if item.managed_or_reserved{" | managed/reserved"}else{""}));
                }
                if items.len()<*total{rows.push("List truncated.".into());}
                rows.join("\n")
            },
            Self::ExpertReview{pending,review_required,observed_state,ro_specs,access_specs,message}=>{
                let mut rows=vec![message.clone(),format!("Review required: {} | Observation: {}",if *review_required{"yes"}else{"no"},observed_state)];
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
                let mut rows=vec![format!("Observed tag candidates: {} | Live: {} | Uniqueness not proven; explicit target required",total,if *live{"yes"}else{"no"})];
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
                if let Some(risk)=&m.risk{rows.push(format!("Risk: {}",risk));}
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
                if let Some(risk)=&e.risk{rows.push(format!("Risk: {}",risk));}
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
                let mut rows=vec![format!("GPIO {direction} ports"),format!("Captured: {}",captured_at_utc)];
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
