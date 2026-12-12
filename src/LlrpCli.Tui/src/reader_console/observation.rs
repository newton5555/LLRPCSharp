//! Dashboard lifecycle and input. Operations can only prepare drafts.
use super::*;

impl ReaderConsole {
    pub(super) fn alternate_supported(&self)->bool {
        self.caps.alternate
    }
    /// Alternate viewer or a layer drawn in the session's own screen.
    pub(super) fn viewing(&self)->bool { self.fullscreen.is_some() || self.owned_screen }
    pub(super) fn can_enter_fullscreen(&self)->bool {
        self.alternate_supported() && self.ready && self.pending.is_empty()
            && self.activity.is_none() && self.confirmation_card.is_none()
            && !self.running_monitor && self.exiting.is_none()
            && self.modal.output().is_some_and(|p|p.viewing_block()&&!p.search_composing())
    }
    pub(super) fn can_enter_monitor(&self)->bool{
        self.alternate_supported()&&self.ready&&self.pending.is_empty()
            &&self.activity.is_none()&&self.confirmation_card.is_none()
            &&self.exiting.is_none()
            &&!self.modal.active()&&!self.composer.history.is_active()
    }
    pub(super) fn open_monitor(&mut self,t:&mut Term,tags_first:bool)->Result<()>{
        self.open_observation(t,LiveMonitor::new_dashboard(tags_first))
    }
    pub(super) fn open_observation(&mut self,t:&mut Term,view:LiveMonitor)->Result<()>{
        let active_diagnostic=view.is_diagnostics()&&self.alternate_supported()&&self.ready
            &&self.diagnostic.is_some_and(|id|self.pending.len()==1&&self.pending.contains(&id))
            &&self.confirmation_card.is_none()&&self.exiting.is_none()&&!self.modal.active()&&!self.composer.history.is_active();
        if !self.can_enter_monitor()&&!active_diagnostic{
            self.fullscreen_notice=Some("Dashboard unavailable during active command, review or unsupported terminal");
            self.dirty=true;return Ok(());
        }
        let size=t.size()?;
        if size.width<24||size.height<12{
            self.fullscreen_notice=Some("Resize terminal for Dashboard");
            self.dirty=true;return Ok(());
        }
        if self.session_fullscreen {
            self.owned_screen=true;
            self.live_monitor=Some(view);
            self.fullscreen_notice=None;
            self.hit=FrameHitAreas::default();self.dirty=true;
            return Ok(());
        }
        self.fullscreen=AlternateViewer::enter()?;
        if self.fullscreen.is_none(){
            self.caps.alternate=false;
            self.fullscreen_notice=Some("Fullscreen unavailable; continuing inline");
            t.autoresize()?;t.clear()?;
        }else{
            self.live_monitor=Some(view);
            self.fullscreen_notice=None;
        }
        self.hit=FrameHitAreas::default();self.dirty=true;
        Ok(())
    }
    pub(super) fn toggle_fullscreen(&mut self,t:&mut Term)->Result<()> {
        if self.viewing(){return self.leave_fullscreen(t);}
        if !self.can_enter_fullscreen() {
            self.fullscreen_notice=Some("Fullscreen unavailable during review, activity, frame stream or unsupported terminal");
            self.dirty=true;
            return Ok(());
        }
        let size=t.size()?;
        if size.width<20||size.height<6{
            self.fullscreen_notice=Some("Resize terminal for fullscreen");
            self.dirty=true;
            return Ok(());
        }
        if self.session_fullscreen {
            self.owned_screen=true;
            self.fullscreen_notice=None;
            self.hit=FrameHitAreas::default();
            self.dirty=true;
            return Ok(());
        }
        self.fullscreen=AlternateViewer::enter()?;
        if self.fullscreen.is_none(){
            self.caps.alternate=false;
            self.fullscreen_notice=Some("Fullscreen unavailable; continuing inline");
            t.autoresize()?;
            t.clear()?;
        }else{self.fullscreen_notice=None;}
        self.hit=FrameHitAreas::default();
        self.dirty=true;
        Ok(())
    }
    pub(super) fn leave_fullscreen(&mut self,t:&mut Term)->Result<()> {
        let was=self.owned_screen||self.fullscreen.is_some()||self.live_monitor.is_some();
        self.live_monitor=None;
        self.owned_screen=false;
        if let Some(screen)=self.fullscreen.take() {
            screen.leave()?;
            // Restore the parked inline viewport, not the native scrollback.
            t.autoresize()?;
            t.clear()?;
        }
        if was {
            self.hit=FrameHitAreas::default();
            self.dirty=true;
        }
        Ok(())
    }
    pub(super) fn monitor_input(&mut self,ev:Event,t:&mut Term)->Result<bool>{
        let usable=self.hit.output.width>=24&&self.hit.output.height>=12;
        let action=match ev{
            Event::Key(k)=>self.live_monitor.as_mut().unwrap().dashboard_key(k,self.inventory.dashboard_rows(),usable),
            Event::Paste(text)=>{self.live_monitor.as_mut().unwrap().dashboard_paste(&text,usable);MonitorAction::Stay},
            Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left)
                &&self.hit.dialog_close.is_some_and(|r|r.contains((m.column,m.row).into()))=>MonitorAction::Close,
            Event::Mouse(m) if usable=>{
                match m.kind{
                    MouseEventKind::Down(MouseButton::Left)=>self.live_monitor.as_mut().unwrap().click(self.hit.output,m.column,m.row,self.inventory.dashboard_rows()),
                    MouseEventKind::ScrollUp=>{self.live_monitor.as_mut().unwrap().scroll(-3,self.inventory.dashboard_rows());MonitorAction::Stay},
                    MouseEventKind::ScrollDown=>{self.live_monitor.as_mut().unwrap().scroll(3,self.inventory.dashboard_rows());MonitorAction::Stay},
                    _=>MonitorAction::Stay,
                }
            },
            _=>MonitorAction::Stay,
        };
        match action{
            MonitorAction::Capture(clear)=>self.capture.control(clear),
            MonitorAction::Stay=>{},
            MonitorAction::Close=>self.leave_fullscreen(t)?,
            MonitorAction::Export(format,text)=>{
                let copied=format.copy(&text);
                self.live_monitor.as_mut().unwrap().notice(if copied{"Filtered tags copied"}else{"System clipboard unavailable"});
            },
            MonitorAction::Copy(epc)=>{
                let copied=grok_ui::block_viewer::copy_system(&epc);
                self.live_monitor.as_mut().unwrap().notice(if copied{"EPC copied to clipboard"}else{"System clipboard unavailable; EPC not copied"});
            },
            MonitorAction::Draft(draft)=>{
                if !self.sdk||self.endpoint.is_empty(){self.live_monitor.as_mut().unwrap().notice("Tag operations require connected SDK mode");}
                else if !self.composer.editor.text().is_empty(){self.live_monitor.as_mut().unwrap().notice("Existing draft preserved; clear it in prompt first");}
                else if !self.pending.is_empty()||self.activity.is_some()||self.confirmation_card.is_some(){self.live_monitor.as_mut().unwrap().notice("Operation pending; draft unavailable");}
                else{
                    self.leave_fullscreen(t)?;
                    self.composer.put(&draft);self.editor_state=TextAreaState::default();
                    self.draft_context_changed=false;
                    let note=if self.inventory.running{"Tracked EPC selected; complete parameters and press Enter explicitly. Uniqueness not proven."}
                        else{"Tracked EPC selected from previous inventory; presence not verified. Complete parameters and press Enter explicitly. Uniqueness not proven."};
                    self.record(t,note,Color::Cyan)?;
                }
            }
        }
        self.dirty=true;return Ok(false);
    }
}
