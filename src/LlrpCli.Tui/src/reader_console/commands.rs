//! Only an explicit submission reaches this gate. Busy operations never queue drafts.
use super::*;

impl ReaderConsole {
    pub(super) fn cancel_active(&mut self,input:&mut impl Write)->io::Result<()>{
        if let Some(a)=self.activity.as_mut(){
            if a.can_cancel(){
                send(input,json!({"cancel":a.id}))?;
                a.cancel_requested();
                self.cancel_hint=None;
            }else{
                a.cancel_unavailable();
                self.cancel_hint=Some(Instant::now());
            }
        }
        Ok(())
    }
    pub(super) fn submit(&mut self,text:String,draft_before:Option<(String,usize)>,t:&mut Term,input:&mut impl Write)->Result<bool>{
        if !self.ready{self.composer.put(&text);self.dirty=true;return Ok(false);}
        // Some terminals deliver pasted table rows as independent Enter events.
        if text.trim_start().starts_with(['|','│','┃','┌','├','└']){
            self.record(t,"Table row ignored. Paste a command to run it.",Color::Yellow)?;
            self.dirty=true;return Ok(false);
        }
        if text.encode_utf16().count()>MAX_COMMAND_CHARS || text.chars().any(char::is_control){
            self.composer.put(&text);
            self.record(t,"Command too long or contains control characters; draft retained.",Color::Red)?;
            self.dirty=true;return Ok(false);
        }
        self.welcome_visible=false;
        if text.split_whitespace().next()==Some("/language"){
            use crate::locale::{self,Language};
            let mut args=text.split_whitespace().skip(1);
            let next=match args.next(){
                None=>Some(if locale::chinese(){Language::English}else{Language::Chinese}),
                Some(code)=>Language::parse(code),
            };
            if let Some(lang)=next.filter(|_|args.next().is_none()){
                let saved=locale::switch(lang);
                self.hints=self.composer.parameters.annotate_hints(&self.base_hints);
                self.composer.suggestions.invalidate_draft();
                self.stats=if self.sdk{if self.endpoint.is_empty(){msg!(SdkOff)}else{msg!(SdkIdle)}}else{msg!(SimIdle)}.into();
                self.copy_feedback=None;
                self.record(t,match (locale::chinese(),saved){
                    (true,true)=>"界面语言已保存为简体中文",
                    (true,false)=>"已切换为简体中文，无法保存偏好",
                    (false,true)=>"Language saved: English",
                    (false,false)=>"English active. Could not save preference.",
                },Color::Cyan)?;
            }else{self.record(t,"/language [zh-CN|en-US]",Color::Yellow)?;}
            self.dirty=true;return Ok(false);
        }
        // Former local UI commands must not fall through to the reader.
        if matches!(text.split_whitespace().next(),Some("/theme"|"/t")){
            self.record(t,"Interactive theme switching removed; appearance follows startup configuration.",Color::Cyan)?;
            self.dirty=true;return Ok(false);
        }
        if text=="/commands"{self.modal.open(Modal::Palette(Palette::catalog(&self.commands,&self.hints,&self.composer.parameters.operations)),&mut self.composer);self.dirty=true;return Ok(false);}
        if text=="/dashboard"{self.open_monitor(t,false)?;return Ok(false);}
        if text=="/diagnostics"{self.open_observation(t,LiveMonitor::new_diagnostics())?;return Ok(false);}
        if text=="/confirm"{
            if let Some((draft,cursor))=self.confirmation_card.as_ref().and_then(|card|card.prepare()){
                self.composer.put(&draft);self.composer.editor.set_cursor(cursor);
                self.record(t,"Confirmation draft prepared; review and press Enter explicitly.",Color::Cyan)?;
            }else{self.record(t,"No current confirmation preview; request a fresh preview.",Color::Cyan)?;}
            self.dirty=true;return Ok(false);
        }
        if text=="/dismiss-confirmation"{
            self.confirmation_card=None;self.dirty=true;return Ok(false);
        }
        if text=="/keys"{self.modal.open(Modal::Help(Default::default()),&mut self.composer);self.dirty=true;return Ok(false);}
        if text=="/tags"||text=="/tags write"{
            if !self.sdk||self.endpoint.is_empty()||self.inventory.sample.is_empty(){
                self.record(t,"No connected SDK tag sample. Start inventory or observe tags first.",Color::Cyan)?;
            }else{
                let entries=self.inventory.sample.iter().map(|tag|grok_ui::palette::Entry{
                    command:tag.epc.clone(),description:format!("Ant {} | Reads {} | RSSI {} | {}",tag.antenna.map_or("-".into(),|v|v.to_string()),tag.reads,
                        tag.rssi.map_or("-".into(),|v|v.to_string()),if self.inventory.running{"sample"}else{"last sample"})
                }).collect();
                self.modal.open(Modal::Palette(Palette::tags(entries,if text.ends_with(" write"){TagDraftKind::Write}else{TagDraftKind::Read})),&mut self.composer);
            }
            self.dirty=true;return Ok(false);
        }
        if text=="/tree"{
            if let Some(tree)=&self.last_tree{self.modal.open(Modal::Output(OutputPane::open_tree(&self.output_log,tree)),&mut self.composer);}
            else{self.record(t,"No parameter tree snapshot. Run a tree or protocol decode command first.",Color::Cyan)?;}
            self.dirty=true;return Ok(false);
        }
        if text=="/find" || text.starts_with("/find "){let mut p=OutputPane::open(&self.output_log);p.start_search(text.strip_prefix("/find").unwrap_or("").trim());self.modal.open(Modal::Output(p),&mut self.composer);self.dirty=true;return Ok(false);}
        if self.sdk&&(!self.pending.is_empty()||self.activity.is_some()){
            let (draft,cursor)=draft_before.unwrap_or((text.clone(),text.len()));
            self.composer.put(&draft);self.composer.editor.set_cursor(cursor);
            self.record(t,"Current operation still running; draft retained. Press Enter when it finishes.",Color::Cyan)?;
            self.dirty=true;return Ok(false);
        }
        if self.sdk&&self.draft_context_changed{
            let (draft,cursor)=draft_before.unwrap_or((text.clone(),text.len()));
            self.composer.put(&draft);self.composer.editor.set_cursor(cursor);
            let stale=text.to_ascii_lowercase().contains("--confirm");
            if !stale{self.draft_context_changed=false;}
            self.record(t,if stale{"Reader context changed. Remove the old confirmation and request a fresh preview."}else{"Reader context changed; review the draft and press Enter again to execute."},Color::Cyan)?;
            self.dirty=true;return Ok(false);
        }
        self.guidance=None;
        self.composer.remember(text.clone());
        if self.sdk{self.confirmation_card=None;self.composer.parameters.dispatched();self.composer.suggestions.invalidate_draft();}
        self.record(t, &format!("{}{}",grok_ui::prompt_arrow(),text),Color::White)?;
        let id=request(input,&mut self.request_id,&text)?;
        if text.eq_ignore_ascii_case("exit"){self.exiting=Some((id,Instant::now()));}self.pending.insert(id);
        if self.sdk{self.activity=Some(Activity::new(id,text,false));}
        self.editor_state=TextAreaState::default();
        self.dirty=true;
        Ok(false)
    }
}
