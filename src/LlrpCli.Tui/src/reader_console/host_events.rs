//! Host event application is separate from terminal input and cannot submit commands.
use super::*;

impl ReaderConsole {
    fn localized_result(&self,key:&str,raw:&str,version:Option<&str>)->Option<result_layout::OutputBlock>{
        let mut block=result_layout::OutputBlock::default();
        match key{
            "help"=>{
                let rows=self.composer.parameters.operations.iter().map(|op|{
                    vec![op.path.clone(),self.hints.get(&op.path).cloned().unwrap_or_default()]
                }).collect();
                block.table(&["命令","用法与说明"],rows);
                block.preview_end=Some(block.sections.len());
                let parameters=self.composer.parameters.operations.iter().flat_map(|op|{
                    op.parameters.iter().map(move |p|vec![op.path.clone(),p.name.clone(),
                        crate::locale::parameters::hint(&op.path,p),p.choices.join(" | ")])
                }).collect::<Vec<_>>();
                if !parameters.is_empty(){
                    block.styled(result_layout::Role::Heading,"命令参数");
                    block.table(&["命令","参数","说明","候选值"],parameters);
                }
            },
            "reader.connect"|"reader.reconnect"=>{
                let version=match version{
                    Some("Version101")=>"1.0.1",Some("Version11")=>"1.1",Some("Version20")=>"2.0",
                    Some(v)=>v,None=>return None,
                };
                block.text(format!("已连接读卡器 {} | LLRP {version}",self.endpoint));
            },
            "inventory.clear.empty"=>block.text("本会话没有持有的盘点部署，未删除任何资源。可使用 inventory start 检查默认资源冲突。"),
            "reader.disconnect"=>block.text("SDK 已断开连接"),
            "inventory.stop"=>block.text("已停止盘点"),
            "exit"=>block.text("SDK 会话已关闭"),
            _=>return None,
        }
        block.preserve_original(raw.into());
        Some(block)
    }

    pub(super) fn apply_host_event(&mut self,event:HostEvent,t:&mut Term)->Result<bool>{
        // Passive updates must never dismiss an observer and expose the draft to its keys.
        let passive=matches!(&event,HostEvent::DecodedView(_)|HostEvent::Capture(_)|HostEvent::TagView(_)|HostEvent::Inventory{..}|HostEvent::Frame{..}|HostEvent::Monitor{..})
            ||matches!(&event,HostEvent::Result{id,..} if self.diagnostic==Some(*id));
        if self.viewing()&&!passive{self.leave_fullscreen(t)?;}
        if !self.ready && !matches!(event,HostEvent::Hello{..}){return Err("Host event before hello".into());}
        match event {
            HostEvent::Hello{wire_capture,protocol,simulated,commands:catalog,hints:descriptions,operations} => {
                if self.ready || protocol != protocol::VERSION || simulated != !self.sdk {return Err("Unexpected host protocol".into());}
                if catalog.len()>1024 || catalog.iter().any(|c|c.is_empty()||c.len()>1024||c.chars().any(char::is_control)){
                    return Err("Invalid host command catalog".into());
                }
                self.capture.available=self.sdk&&wire_capture;
                self.commands=catalog;self.base_hints=descriptions;
                // Local UI command; handled before any Host dispatch.
                if !self.commands.iter().any(|s|s=="/dashboard"){self.commands.push("/dashboard".into());}
                self.base_hints.insert("/dashboard".into(),"View current reader Dashboard".into());
                if !self.commands.iter().any(|s|s=="/diagnostics"){self.commands.push("/diagnostics".into());}
                self.base_hints.insert("/diagnostics".into(),"Open independent diagnostic event viewer".into());
                self.commands.push("/language".into());
                self.base_hints.insert("/language".into(),"Switch language and save preference [zh-CN|en-US]".into());
                self.ready=true;
                self.composer.parameters.operations=operations.unwrap_or_default();
                self.hints=self.composer.parameters.annotate_hints(&self.base_hints);
                self.stats=if self.sdk {msg!(SdkIdle)} else {msg!(SimIdle)}.to_string();
                if self.modal.question().is_some(){self.modal.close();}if let Some(p)=self.modal.palette_mut(){p.sync_operations(&self.commands,&self.hints,&self.composer.parameters.operations);}
            }
            HostEvent::DecodedView(view)=>{
                if let Some(m)=self.live_monitor.as_mut(){m.receive_decoded(view);}
            }
            HostEvent::Capture(batch)=>self.capture.apply(batch,&mut self.diagnostic_log)?,
            HostEvent::TagView(page)=>{
                if !self.inventory.tracked.receive(page)?{return Ok(false);}
                if let Some(m)=self.live_monitor.as_mut(){m.observe(self.inventory.dashboard_rows());}
            }
            HostEvent::Inventory{running,total,unique,rate,tags:rows,untracked,dropped,epoch,revision}=>{
                let new_epoch=self.inventory.tracked.observe(epoch,revision);
                if self.inventory.running!=running{
                    self.copy_feedback=None;
                    self.guidance=(!running).then_some("tag targets  |  inventory get  |  inventory status");
                }
                let status=TelemetryStatus{running,unique,reads:total,rate,sample:0,untracked,dropped};
                let changed=self.inventory.update(status,&rows,Instant::now());
                if let Some(m)=self.live_monitor.as_mut(){
                    if changed||new_epoch{m.reset_epoch();}
                    m.observe(self.inventory.dashboard_rows());
                }
            }
            HostEvent::Connection{connected,endpoint:address}=>{if self.capture.active{self.diagnostic_log.push_event("SDK",if connected{"Connected"}else{msg!(Offline)});}
                self.reader_changed(connected);self.confirmation_card=None;self.last_tree=None;self.inventory=Default::default();
                if self.modal.palette().is_some_and(|p|p.tag_kind().is_some()){self.modal.close();}
                if self.sdk{self.stats=if connected{msg!(SdkIdle).into()}else{msg!(SdkOff).into()};}if self.sdk&&!self.composer.editor.text().is_empty(){self.draft_context_changed=true;}self.composer.parameters.connection(connected);self.hints=self.composer.parameters.annotate_hints(&self.base_hints);if self.modal.question().is_some(){self.modal.close();}if let Some(p)=self.modal.palette_mut(){p.sync_operations(&self.commands,&self.hints,&self.composer.parameters.operations);}self.composer.suggestions.invalidate_draft();self.endpoint=if connected{clean_paste(&address)}else{String::new()};}
            HostEvent::Monitor{frames}=>self.running_monitor=frames,
            HostEvent::Started{id,text,cancellable}=>{
                if !self.pending.contains(&id){return Err("Unmatched host start".into());}
                if self.sdk{
                    if let Some(a)=self.activity.as_mut().filter(|a|a.id==id){a.host_started(cancellable);}
                }else{
                    self.diagnostic=Some(id);
                    self.diagnostic_log.push_event("Host",&clean_history(&text));
                    let mut a=Activity::new(id,"diagnostic".into(),false);a.host_started(cancellable);self.activity=Some(a);
                    self.record(t,&text,Color::Cyan)?;
                }
            }
            HostEvent::Result{id,code,text,data,message_id,protocol_version}=>{
                if !self.pending.remove(&id){return Err("Unmatched or duplicate host result".into());}
                if self.diagnostic==Some(id){
                    self.diagnostic_log.push_event("Host",&clean_history(&text));self.diagnostic=None;
                }
                let finished=if self.activity.as_ref().is_some_and(|a|a.id==id){self.cancel_hint=None;self.activity.take()}else{None};
                let ok=code==ResultCode::Ok;
                if !ok&&self.capture.active{self.diagnostic_log.push_event("SDK",&format!("Operation {id} {code:?}"));}
                // Historical and latest tree are observations, never
                // authorization previews. Keep them independent of live state.
                let observed_tree=data.as_ref().filter(|d|ok&&d.confirmation().is_none())
                    .and_then(|d|d.tree_snapshot()).map(|mut tree|{tree.sanitize();tree});
                if ok{if let Some(d)=&data{
                    self.composer.parameters.observe(d);
                }}
                if let Some(tree)=&observed_tree{self.last_tree=Some(tree.clone());}
                if self.sdk&&ok{
                    if let (Some(a),Some((token,phrase)))=(finished.as_ref(),data.as_ref().and_then(|d|d.confirmation())){
                        self.confirmation_card=grok_ui::confirmation::ConfirmationCard::new(&a.command,token,phrase,a.started)
                            .map(|card|card.with_summary(data.as_ref().map_or(String::new(),|d|d.confirmation_summary()))
                                .with_full_review(self.session_fullscreen));
                        if self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()){
                            self.modal.close();if self.composer.history.is_active(){self.composer.close_history(true);}
                            self.composer.suggestions.invalidate_draft();
                        }
                    }
                }
                let color=if !ok&&code!=ResultCode::Cancelled{Color::Red}else if self.confirmation_card.is_some(){Color::Yellow}else{Color::Cyan};
                // Failed typed results can carry partial tag data, exact RX bytes and diagnostics.
                // Render them as well as the authoritative result code; never infer success from text.
                let hidden_token=data.as_ref().and_then(|d|d.confirmation()).filter(|(_,phrase)|phrase.is_none()).map(|(token,_)|token.to_owned());
                // Strong previews keep their existing explicit transcript contract.
                // Do not retain a second semantic copy of their authorization token.
                let strong=data.as_ref().and_then(|d|d.confirmation()).is_some_and(|(_,p)|p.is_some());
                let width=t.size()?.width as usize;
                let outcome=activity::Outcome::from_result(&code,data.as_ref().is_some_and(|d|d.confirmation().is_some()));
                let text=if crate::locale::chinese()&&!ok{
                    if code==ResultCode::InvalidCommand{
                        let hint=finished.as_ref().and_then(|a|self.composer.parameters.command_path(&a.command))
                            .and_then(|path|self.hints.get(path));
                        match hint{
                            Some(usage)=>format!("{}\n{usage}\n{text}",msg!(InvalidUsage)),
                            None=>format!("{}\n{text}",msg!(UnknownUsage)),
                        }
                    }else{
                        let reason=message_id.as_deref().and_then(crate::locale::outcomes::session_failure);
                        format!("{}\n{text}",reason.unwrap_or_else(||outcome.label()))
                    }
                }else{text};
                let mut block=data.as_ref().map(|d|d.output_block());
                if crate::locale::chinese()&&ok&&data.is_none(){
                    if let Some(key)=message_id.as_deref(){
                        block=self.localized_result(key,&text,protocol_version.as_deref());
                    }
                }
                if let Some(b)=block.as_mut(){
                    if !ok{b.prepend_text(format!("{:?}: {text}",code));}
                    b.sanitize(hidden_token.as_deref());
                    if let Some(tree)=observed_tree{b.attach_tree(tree);}
                }
                if let Some(a)=finished.as_ref().filter(|a|a.started.elapsed()>=Duration::from_secs(1)||!ok){
                    let b=block.get_or_insert_with(||{let mut b=result_layout::OutputBlock::default();b.text(clean_history(&text));b});
                    let role=match outcome{
                        activity::Outcome::Failed|activity::Outcome::Rejected=>result_layout::Role::Error,
                        activity::Outcome::ReviewRequired|activity::Outcome::CancelledOrTimedOut=>result_layout::Role::Warning,
                        _=>result_layout::Role::Metadata,
                    };
                    b.styled(role,a.summary(outcome));
                    b.sanitize(hidden_token.as_deref());
                }
                let message=block.as_ref().map_or_else(||clean_history(&text),|b|b.render(width));
                if let Some(card)=self.confirmation_card.as_mut().filter(|c|c.ordinary()){card.set_details(&message);if let Some(d)=data.as_ref(){card.set_resources(d);}}
                if ok && self.confirmation_card.is_none(){
                    match data.as_ref(){
                        Some(protocol::ResultData::InventoryIntent{pending:true,..})=>
                            self.guidance=Some(msg!(PendingTip)),
                        _ if block.as_ref().is_some_and(|b|b.tree().is_some())=>
                            self.guidance=Some(msg!(OpenTree)),
                        _=>{}
                    }
                }
                self.record_block(t,&message,color,if strong{None}else{block})?;
                // Native scrollback received this preview before the card was drawn.
                // Fullscreen has no native scrollback, and the centered review covers the new rows.
                // Paint the committed log first, then let the following frame open the review.
                if self.session_fullscreen&&self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()){
                    let card=self.confirmation_card.take();
                    self.dirty=true;
                    self.draw(t)?;
                    self.confirmation_card=card;
                }
                if self.exiting.is_some_and(|(expected,_)|expected==id){
                    if ok{
                        // Inline already wrote this line into native scrollback.
                        // Fullscreen only has the app-owned log, and this return skips the frame after the match.
                        if self.session_fullscreen{
                            self.exit_notice=Some(message.clone());
                            self.dirty=true;
                            self.draw(t)?;
                        }
                        return Ok(true);
                    }
                    self.exiting=None;
                }
            }
            HostEvent::Notice{text}=>{
                // Keep notices in the normal command log as before.
                self.record(t,&text,Color::Cyan)?;
            }
            HostEvent::Frame{text}=>{
                let clean=clean_history(&text);
                self.diagnostic_log.push_event("Frame",&clean);
                // Native fallback cannot open a fullscreen view.
                if !self.session_fullscreen{self.record(t,&clean,Color::Cyan)?;}
            }
            HostEvent::Error{text}=>{self.record(t,&text,Color::Red)?;}
            HostEvent::ProtocolError{text}=>{return Err(format!("Host protocol error: {}",clean_history(&text)).into());}
        }
        self.dirty = true;
        Ok(false)
    }
}
