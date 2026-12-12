//! LLRP application-level console controller. Terminal startup and transport helpers stay in main.
use super::*;
use ratatui::widgets::Widget;

use grok_ui::telemetry::{draw_telemetry,LiveMonitor,RateTrend,MonitorAction};

/// Hit targets are published from the latest painted frame, never from a
/// separately recomputed layout. Clear all targets before each new draw.
#[derive(Default)]
struct FrameHitAreas {
    dashboard: Option<Rect>,
    output: Rect,
    aux: Rect,
    editor: Rect,
    menu: Rect,
    history: Rect,
    stop: Option<Rect>,
    dialog_close: Option<Rect>,
    dialog_outer: Option<Rect>,
}

/// Like Grok's KeyOwner, this is a ranking derived from current state,
/// not another mutable focus flag. Ordinary review cannot be parked.
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
enum KeyOwner {
    Closing,
    Review,
    HiddenModal,
    Picker,
    Question,
    Help,
    BlockViewer,
    OutputSearch,
    Output,
    History,
    Completion,
    Prompt,
}
impl KeyOwner {
    fn composer(self)->bool {
        matches!(self,Self::Prompt|Self::History|Self::Completion)
    }
    fn overlay(self)->bool {
        matches!(self,Self::History|Self::Completion)
    }
}
/// Esc applies to exactly one layer. Viewer/search details stay in their
/// own state machines; a strong authorization preview is not a blocking card.
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
enum EscStep { Delegate, DismissPreview, CancelHint, CloseHiddenModal }

/// Keep the existing inline terminal parked while a temporary alternate
/// screen is active. Drop restores the original screen even on an I/O error.
pub(super) struct AlternateGuard { active: bool }
impl AlternateGuard {
    pub(super) fn enter()->io::Result<Option<Self>> {
        let mut guard=Self{active:true};
        if execute!(io::stdout(),crossterm::terminal::EnterAlternateScreen).is_err(){
            guard.leave()?;
            return Ok(None);
        }
        Ok(Some(guard))
    }
    fn leave(&mut self)->io::Result<()> {
        if self.active {
            let sync=execute!(io::stdout(),EndSynchronizedUpdate);
            let leave=execute!(io::stdout(),crossterm::terminal::LeaveAlternateScreen);
            let cursor=execute!(io::stdout(),crossterm::cursor::Show);
            if leave.is_ok(){self.active=false;}
            leave?;
            sync?;
            cursor?;
        }
        Ok(())
    }
}
impl Drop for AlternateGuard {
    fn drop(&mut self){let _=self.leave();}
}
struct AlternateViewer {
    terminal: ratatui::Terminal<CrosstermBackend<io::Stdout>>,
    guard: AlternateGuard,
}
impl AlternateViewer {
    fn enter()->io::Result<Option<Self>>{
        let Some(mut guard)=AlternateGuard::enter()? else{return Ok(None);};
        match ratatui::Terminal::new(CrosstermBackend::new(io::stdout())){
            Ok(terminal)=>Ok(Some(Self{terminal,guard})),
            Err(_)=>{guard.leave()?;Ok(None)}
        }
    }
    fn leave(self)->io::Result<()> {
        let Self{terminal,mut guard}=self;
        drop(terminal);
        guard.leave()
    }
}

/// Presentation demand is a snapshot of the current application state.
#[derive(Clone,Copy)]
struct FramePlan {
    demand: grok_ui::console_layout::ConsoleDemand,
    show_welcome: bool,
    show_confirmation: bool,
}

/// One application state for the reader session and all views. Host authority
/// remains outside this frontend; terminal/IPC handles are not stored here.
struct ReaderConsole {
    caps: grok_ui::terminal_caps::TerminalCaps,
    /// Grok `ScreenMode::Fullscreen`: this session owns the alternate screen.
    session_fullscreen: bool,
    /// Block viewer or monitor drawn in the same screen. Not a second alternate screen.
    owned_screen: bool,
    /// Cached, wrapped presentation of the bounded output log.
    transcript: grok_ui::transcript::Transcript,
    fullscreen: Option<AlternateViewer>,
    fullscreen_notice: Option<&'static str>,
    live_monitor: Option<LiveMonitor>,
    rate_trend: RateTrend,
    output_log: OutputLog,
    diagnostic_log: OutputLog,
    last_tree: Option<protocol::TreeSnapshot>,
    modal: Modal,
    dialog_close_hovered: bool,
    hit: FrameHitAreas,
    commands: Vec<String>,
    hints: BTreeMap<String,String>,
    base_hints: BTreeMap<String,String>,
    themes: grok_ui::theme_manager::ThemeManager,
    theme: Theme,
    composer: Composer,
    editor_state: TextAreaState,
    stats: String,
    endpoint: String,
    tags: Vec<TagRow>,
    show_tags: bool,
    inventory_running: bool,
    telemetry_status: Option<TelemetryStatus>,
    request_id: u64,
    running_monitor: bool,
    pending: BTreeSet<u64>,
    ready: bool,
    startup: Instant,
    guidance: Option<&'static str>,
    copy_feedback: Option<String>,
    diagnostic: Option<u64>,
    activity: Option<Activity>,
    confirmation_card: Option<grok_ui::confirmation::ConfirmationCard>,
    draft_context_changed: bool,
    welcome_visible: bool,
    cancel_hint: Option<Instant>,
    exiting: Option<(u64,Instant)>,
    /// Host exit line. Fullscreen never emits native scrollback, so `main` prints this after leaving the alternate screen.
    exit_notice: Option<String>,
    dirty: bool,
    mouse_captured: bool,
    sdk: bool,
}
impl ReaderConsole {
    fn new(sdk: bool) -> Self {
        let themes=grok_ui::theme_manager::ThemeManager::from_env();
        let theme=themes.theme();
        let composer=Composer::new(editor("",&theme));
        Self {
            caps:grok_ui::terminal_caps::TerminalCaps::detect(),
            session_fullscreen: false,
            owned_screen: false,
            transcript: grok_ui::transcript::Transcript::default(),
            fullscreen: None,
            fullscreen_notice: None,
            live_monitor: None,
            rate_trend: RateTrend::default(),
            output_log: OutputLog::default(),
            diagnostic_log: OutputLog::default(),
            last_tree: None,
            modal: Modal::default(),
            dialog_close_hovered: false,
            hit: FrameHitAreas::default(),
            commands: Vec::new(),
            hints: BTreeMap::new(),
            base_hints: BTreeMap::new(),
            themes: themes,
            theme: theme,
            composer,
            editor_state: TextAreaState::default(),
            stats: if sdk {"SDK host starting..."} else {"SIM host starting..."}.to_string(),
            endpoint: String::new(),
            tags: Vec::new(),
            show_tags: false,
            inventory_running: false,
            telemetry_status: None,
            request_id: 0,
            running_monitor: false,
            pending: BTreeSet::new(),
            ready: false,
            startup: Instant::now(),
            guidance: None,
            copy_feedback: None,
            diagnostic: None,
            activity: None,
            confirmation_card: None,
            draft_context_changed: false,
            welcome_visible: true,
            cancel_hint: None,
            exiting: None,
            exit_notice: None,
            dirty: true,
            mouse_captured: false,
            sdk: sdk,
        }
    }
    fn key_owner_at(&self,aux:Rect)->KeyOwner {
        if self.exiting.is_some(){KeyOwner::Closing}
        else if self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()){KeyOwner::Review}
        else if !self.modal.usable(aux){KeyOwner::HiddenModal}
        else if self.modal.palette().is_some(){KeyOwner::Picker}
        else if self.modal.question().is_some(){KeyOwner::Question}
        else if self.modal.help().is_some(){KeyOwner::Help}
        else if self.modal.output().is_some_and(|p|p.viewing_block()){KeyOwner::BlockViewer}
        else if self.modal.output().is_some_and(|p|p.search_composing()){KeyOwner::OutputSearch}
        else if self.modal.output().is_some(){KeyOwner::Output}
        else if self.composer.history.is_active(){KeyOwner::History}
        else if self.composer.suggestions.dropdown.open{KeyOwner::Completion}
        else{KeyOwner::Prompt}
    }
    fn key_owner(&self)->KeyOwner { self.key_owner_at(self.hit.aux) }
    /// The shared chrome owns its close target. Consume the click before
    /// any widget or underlying composer sees it. Review close is cancellation.
    fn close_dialog_click(&mut self,ev:&Event)->Option<bool>{
        if !self.session_fullscreen||self.viewing(){return None;}
        let Event::Mouse(m)=ev else{return None;};
        if m.kind!=MouseEventKind::Down(MouseButton::Left)
            || !self.hit.dialog_close.is_some_and(|r|r.contains((m.column,m.row).into())){return None;}
        if self.confirmation_card.as_ref().is_some_and(|card|card.ordinary()){
            self.confirmation_card=None;
            Some(true)
        }else if self.modal.active(){
            self.modal.close();
            Some(false)
        }else{None}
    }
    fn dialog_spec(&self)->(&'static str,String,grok_ui::modal_window::ModalSizing,bool){
        let nav=if self.caps.ascii{"Up/Down nav"}else{"\u{2191}/\u{2193} nav"};
        let hovered=self.dialog_close_hovered;
        if self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()){
            ("Confirm operation",String::new(),grok_ui::modal_window::ModalSizing::wide(),hovered)
        }else if let Some(p)=self.modal.palette(){
            (p.modal_title(),p.modal_footer().to_owned(),grok_ui::modal_window::ModalSizing::commands(),hovered)
        }else if self.modal.question().is_some(){
            ("Parameter",format!("{nav} | Enter insert | Esc cancel"),grok_ui::modal_window::ModalSizing::shortcuts(),hovered)
        }else if let Some(help)=self.modal.help(){
            ("Keyboard shortcuts",help.footer().into(),grok_ui::modal_window::ModalSizing::shortcuts(),hovered)
        }else{
            let owner=if self.modal.output().is_some_and(|p|p.viewing_block()){KeyOwner::BlockViewer}
                else if self.modal.output().is_some_and(|p|p.search_composing()){KeyOwner::OutputSearch}else{KeyOwner::Output};
            let hint=self.footer(owner,false);
            if owner==KeyOwner::BlockViewer{
                ("Result details",hint,grok_ui::modal_window::ModalSizing::result(),hovered)
            }else{
                ("scrollback (snapshot)",hint,grok_ui::modal_window::ModalSizing::wide(),hovered)
            }
        }
    }
    fn esc_step(&self,owner:KeyOwner)->EscStep {
        match owner {
            KeyOwner::HiddenModal=>EscStep::CloseHiddenModal,
            KeyOwner::Prompt if self.composer.editor.text().is_empty() && self.confirmation_card.is_some()=>EscStep::DismissPreview,
            KeyOwner::Prompt if self.activity.is_some()=>EscStep::CancelHint,
            _=>EscStep::Delegate,
        }
    }
    fn selection_hidden(&self,owner:KeyOwner)->bool {
        match owner {
            KeyOwner::History=>hidden_selection(true,self.hit.history.height,false,0),
            KeyOwner::Completion=>hidden_selection(false,0,true,self.hit.menu.height),
            _=>false,
        }
    }
    fn blocks_hidden_candidate(&self,owner:KeyOwner,k:crossterm::event::KeyEvent)->bool{
        use crossterm::event::{KeyCode,KeyModifiers};
        self.selection_hidden(owner)&&(
            (k.modifiers.is_empty()&&matches!(k.code,KeyCode::Enter|KeyCode::Tab))
            ||(owner==KeyOwner::Completion&&k.code==KeyCode::Right
                &&(k.modifiers.is_empty()||k.modifiers==KeyModifiers::CONTROL)))
    }
    fn frame_plan(&self,terminal_rows:u16) -> FramePlan {
        let matches=if self.composer.suggestions.dropdown.open {self.composer.suggestions.dropdown.items.len()} else {0};
        let history_height=history_panel::desired(&self.composer.history);
        let show_welcome=self.confirmation_card.is_none() && self.welcome_visible && self.composer.editor.text().is_empty() && self.activity.is_none() && !self.modal.active() && !self.composer.history.is_active() && !self.composer.suggestions.dropdown.open;
        let show_confirmation=self.confirmation_card.is_some()&&!self.modal.active()&&!self.composer.history.is_active()&&!self.composer.suggestions.dropdown.open&&self.activity.is_none();
        let output_height=if let Some(q)=self.modal.question(){q.desired_height()}else if self.modal.palette().is_some(){14}else if self.modal.output().is_some_and(|p|p.viewing_block()){16}else if self.modal.output().is_some(){10}else if self.modal.help().is_some(){14}else if show_confirmation{self.confirmation_card.as_ref().map_or(5,|c|c.desired_height())}else if show_welcome{10}else{0};
        let demand=grok_ui::console_layout::ConsoleDemand{panel:output_height,history:history_height,active:self.activity.is_some(),matches,tags:if self.show_tags{self.tags.len()}else{0},spacious:terminal_rows>16};
        FramePlan{demand,show_welcome,show_confirmation}
    }
    fn editor_extra(&self,width:u16)->u16 {
        self.composer.editor.desired_height(width.saturating_sub(5).max(1)).saturating_sub(1)
    }
    fn record(&mut self,t:&mut Term,text:&str,color:Color)->Result<()> {
        history(t,&mut self.output_log,&self.theme,text,color,!self.session_fullscreen)?;
        Ok(())
    }
    // Guidance belongs to a reader state. Editing/overlays mask it without consuming it.
    fn prompt_tip(&self)->Option<&str>{
        if !self.ready || self.activity.is_some() || !self.pending.is_empty()
            || self.confirmation_card.is_some() || self.exiting.is_some() || self.draft_context_changed
            || self.modal.active() || self.composer.history.is_active() || self.composer.suggestions.dropdown.open
            || !self.composer.editor.text().is_empty() || !self.transcript.following(){return None;}
        if let Some(message)=self.copy_feedback.as_deref(){return Some(message);}
        if self.sdk && self.endpoint.is_empty(){return Some("connect <host> [port]  |  Default port 5084");}
        if self.inventory_running{return Some("F2 dashboard  |  inventory status  |  inventory stop");}
        self.guidance
    }
    fn reader_changed(&mut self,connected:bool){
        self.copy_feedback=None;
        self.guidance=connected.then_some("status  |  caps  |  inventory get  |  inventory start");
    }
    fn record_block(&mut self,t:&mut Term,text:&str,color:Color,block:Option<result_layout::OutputBlock>)->Result<()> {
        history_block(t,&mut self.output_log,&self.theme,text,color,block,!self.session_fullscreen)?;
        Ok(())
    }
    fn alternate_supported(&self)->bool {
        self.caps.alternate
    }
    /// Alternate viewer or a layer drawn in the session's own screen.
    fn viewing(&self)->bool { self.fullscreen.is_some() || self.owned_screen }
    fn can_enter_fullscreen(&self)->bool {
        self.alternate_supported() && self.ready && self.pending.is_empty()
            && self.activity.is_none() && self.confirmation_card.is_none()
            && !self.running_monitor && self.exiting.is_none()
            && self.modal.output().is_some_and(|p|p.viewing_block()&&!p.search_composing())
    }
    fn can_enter_monitor(&self)->bool{
        self.alternate_supported()&&self.ready&&self.pending.is_empty()
            &&self.activity.is_none()&&self.confirmation_card.is_none()
            &&self.exiting.is_none()
            &&!self.modal.active()&&!self.composer.history.is_active()
    }
    fn open_monitor(&mut self,t:&mut Term,tags_first:bool)->Result<()>{
        self.open_observation(t,LiveMonitor::new_dashboard(tags_first))
    }
    fn open_observation(&mut self,t:&mut Term,view:LiveMonitor)->Result<()>{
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
    fn toggle_fullscreen(&mut self,t:&mut Term)->Result<()> {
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
    fn leave_fullscreen(&mut self,t:&mut Term)->Result<()> {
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
    fn render_fullscreen(&mut self,buf:&mut ratatui::buffer::Buffer,area:Rect)->Option<(u16,u16)> {
        self.hit=FrameHitAreas::default();
        buf.set_style(area,self.theme.primary().bg(self.theme.bg_base));
        if let Some(diagnostics)=self.live_monitor.as_ref().map(LiveMonitor::is_diagnostics){
            let mut area=grok_ui::console_layout::content_area(area);
            if !diagnostics{
                let screen=*buf.area();
                self.render_agent(buf,screen);
                self.hit=FrameHitAreas::default();
                let sizing=grok_ui::modal_window::ModalSizing{
                    width_pct:0.78,max_width:120,min_width:area.width.saturating_sub(4).min(64),
                    v_margin:(area.height/12).min(area.height.saturating_sub(15)/2),
                    h_pad:if area.width<50{1}else{2},v_pad:0,footer_lines:u16::from(!self.live_monitor.as_ref().unwrap().tags_open()),
                };
                let Some(frame)=grok_ui::modal_window::render(buf,area,&self.theme,"Dashboard",
                    self.live_monitor.as_ref().unwrap().footer(),sizing,false) else{
                    Paragraph::new("Resize terminal | Esc close").render(area,buf);return None;
                };
                self.hit.dialog_close=Some(frame.close);
                area=frame.content;
            }
            let monitor=self.live_monitor.as_mut().unwrap();
            monitor.draw_dashboard(buf,area,&self.theme,grok_ui::telemetry::DashboardContext{
                sdk:self.sdk,ready:self.ready,endpoint:&self.endpoint,status:self.telemetry_status,
                inventory_running:self.inventory_running,pending:self.pending.len(),frames:self.running_monitor,
                diagnostic:self.diagnostic.is_some(),tags:&self.tags,trend:&self.rate_trend,ascii:self.caps.ascii,
                diagnostic_log:&self.diagnostic_log,
            });
            self.hit.output=area;
            return None;
        }
        if area.width<20||area.height<6{
            Paragraph::new("Resize terminal | F3/Esc inline").render(area,buf);
            return None;
        }
        let area=grok_ui::console_layout::content_area(area);
        let status=Rect::new(area.x,area.y,area.width,1);
        let viewer=Rect::new(area.x,area.y+1,area.width,area.height-2);
        let footer=Rect::new(area.x,area.bottom()-1,area.width,1);
        draw_telemetry(buf,status,Rect::default(),&self.theme,&self.stats,self.sdk,self.telemetry_status,&self.endpoint,self.running_monitor,self.diagnostic.is_some(),self.inventory_running,&self.tags,self.show_tags);
        self.hit.aux=viewer;
        self.hit.output=viewer;
        let cursor=self.modal.output_mut().and_then(|p|p.draw(buf,viewer,&self.theme));
        let hints=format!("F3 inline | {}",self.footer(KeyOwner::BlockViewer,false));
        Paragraph::new(grok_ui::truncate_str(&hints,footer.width as usize)).style(self.theme.muted()).render(footer,buf);
        cursor
    }
    fn paint_transcript(&mut self,buf:&mut ratatui::buffer::Buffer,area:Rect,theme:&Theme){
        self.transcript.draw(&self.output_log,buf,area,theme);
    }
    /// Grok `AgentView::draw` subset: status, scrollback, turn status, prompt, shortcuts, then a centered popup.
    /// Dialogs do not take a layout row. The prompt rect stays where `agent_frame` put it.
    fn render_agent(&mut self,buf:&mut ratatui::buffer::Buffer,screen:Rect)->Option<(u16,u16)>{
        self.hit=FrameHitAreas::default();
        let theme=self.theme;
        buf.set_style(screen,theme.primary().bg(theme.bg_base));
        if screen.height<8||screen.width<12{
            Paragraph::new("Resize terminal").render(screen,buf);
            return None;
        }
        let area=grok_ui::console_layout::content_area(screen);
        let prompt_h=3+self.editor_extra(area.width.saturating_sub(u16::from(area.width>=40)*2)).min(4);
        let plan=self.frame_plan(screen.height);
        let tip=self.prompt_tip().filter(|_|area.height>=20 && area.width>=44).map(str::to_owned);
        let frame=grok_ui::console_layout::agent_frame(area,prompt_h,self.activity.is_some()||tip.is_some());
        if frame.prompt.height<3||frame.prompt.width<6{
            Paragraph::new("Resize terminal").render(screen,buf);return None;
        }
        let ordinary=self.confirmation_card.as_ref().is_some_and(|c|c.ordinary());
        let dialog=self.modal.active()||(plan.show_confirmation&&ordinary);
        let mut log_area=frame.scrollback;
        if plan.show_welcome&&log_area.height>=4{
            let reserve=if self.output_log.len()>0{2.min(log_area.height.saturating_sub(4))}else{0};
            let available=Rect::new(log_area.x,log_area.y,log_area.width,log_area.height.saturating_sub(reserve));
            let welcome_h=welcome::draw(buf,available,&theme,true);
            log_area.y=log_area.y.saturating_add(welcome_h);
            log_area.height=log_area.height.saturating_sub(welcome_h);
        }
        let strong=plan.show_confirmation&&self.confirmation_card.as_ref().is_some_and(|c|!c.ordinary());
        let strong_h=if strong{
            self.confirmation_card.as_ref().map(|c|c.desired_height()).unwrap_or(0).min(log_area.height)
        }else{0};
        let tag_h=if self.show_tags&&!self.tags.is_empty()&&!self.modal.active()&&!plan.show_confirmation&&!plan.show_welcome&&log_area.width>=24&&log_area.height>=2{
            (1+self.tags.len().min(5) as u16).min(log_area.height.saturating_sub(1))
        }else{0};
        let strong_area=if strong_h==0{Rect::default()}else{Rect::new(log_area.x,log_area.bottom()-strong_h,log_area.width,strong_h)};
        log_area.height=log_area.height.saturating_sub(strong_h);
        let tags_area=if tag_h==0{Rect::default()}else{Rect::new(log_area.x,log_area.bottom()-tag_h,log_area.width,tag_h)};
        log_area.height=log_area.height.saturating_sub(tag_h);
        let mut status=frame.status_bar;
        if self.can_enter_monitor()&&status.width>=42{
            let target=Rect::new(status.right()-11,status.y,11,1);
            status.width-=13;
            buf.set_string(target.x,target.y,"[Dashboard]",theme.primary());
            self.hit.dashboard=Some(target);
        }
        draw_telemetry(buf,status,tags_area,&theme,&self.stats,self.sdk,self.telemetry_status,&self.endpoint,self.running_monitor,self.diagnostic.is_some(),self.inventory_running,&self.tags,self.show_tags);
        self.paint_transcript(buf,log_area,&theme);
        self.hit.output=log_area;
        if strong_h>0{if let Some(card)=&mut self.confirmation_card{card.draw(buf,strong_area,&theme);}}
        if let Some(message)=tip{
            let a=frame.turn_status;
            if a.width>10 && a.height>0{
                buf.set_string(a.x+2,a.y,"Tip: ",theme.primary().add_modifier(ratatui::style::Modifier::BOLD));
                buf.set_string(a.x+7,a.y,grok_ui::truncate_str(&message,a.width.saturating_sub(9) as usize),theme.muted());
            }
        }
        if let Some(a)=self.activity.as_ref(){self.hit.stop=activity::draw(buf,frame.turn_status,a,&theme,self.caps.mouse);}
        let ta=prompt::text_area(frame.prompt);
        self.hit.editor=ta;
        let info=if !self.sdk{"SIM | no device access".to_owned()}else if self.endpoint.is_empty(){"SDK | disconnected".to_owned()}else{format!("SDK | {}",self.endpoint)};
        // The shortcut line is painted before the popup. Predict the content rect
        // so a fitted dialog is not announced as "resize" on the same frame.
        let mut dialog_spec=dialog.then(||self.dialog_spec());
        if let (Some(card),Some((_,_,sizing,_)))=(self.confirmation_card.as_ref().filter(|c|c.ordinary()),dialog_spec.as_mut()){
            card.fit(screen,sizing);
        }
        if let Some((_,_,sizing,_))=dialog_spec.as_ref(){
            self.hit.aux=grok_ui::modal_window::content_rect(screen,sizing).unwrap_or_default();
        }
        let owner=self.key_owner();
        let e=&self.composer.editor;
        let cursor={
            prompt::draw_fullscreen_chrome(buf,frame.prompt,&info,&theme,owner.composer(),self.caps.ascii);
            if self.composer.history.is_active()&&!self.composer.history.is_browse(){
                buf.set_string(frame.prompt.x+2,frame.prompt.y+1,"? ",theme.primary().bg(theme.bg_base));
            }
            e.render_ref(ta,buf,&mut self.editor_state);
            let cursor=e.cursor_pos_with_state(ta,self.editor_state);
            if owner.composer()&&!self.selection_hidden(owner)&&!self.composer.history.is_active()&&e.cursor()==e.text().len(){
                if let (Some(pos),Some(suffix))=(cursor,self.composer.visible_ghost()){
                    prompt::draw_ghost(buf,ta,pos,&suffix,&theme);
                }
            }
            cursor
        };
        let above=|height:u16|->Rect{
            let h=height.min(frame.prompt.y.saturating_sub(frame.scrollback.y));
            if h==0{Rect::default()}else{Rect::new(frame.prompt.x,frame.prompt.y-h,frame.prompt.width,h)}
        };
        if self.composer.history.is_active(){
            let overlay=above(history_panel::desired(&self.composer.history));
            if overlay.height>=3{
                ratatui::widgets::Clear.render(overlay,buf);
                history_panel::render(buf,overlay,&self.composer.history,&theme);
                self.hit.history=history_panel::items_area(overlay);
            }
        }else if self.composer.suggestions.dropdown.open{
            let overlay=above(completion::fullscreen_height(&self.composer.suggestions.dropdown));
            if overlay.height>0{
                ratatui::widgets::Clear.render(overlay,buf);
                self.hit.menu=completion::render_fullscreen(buf,overlay,&self.composer.suggestions.dropdown,&theme);
            }
        }
        let mut footer=self.footer(owner,plan.show_confirmation);
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion){
            if let Some(notice)=self.fullscreen_notice{footer=notice.into();}
            else if self.can_enter_monitor(){footer=format!("F2 dashboard | {footer}");}
        }
        // The normal idle dock has a small set of discoverable entry points.
        // Active/confirmation/dirty context notices retain their full text.
        if owner==KeyOwner::Prompt&&self.activity.is_none()&&self.cancel_hint.is_none()
            && !self.draft_context_changed&&!plan.show_confirmation&&self.fullscreen_notice.is_none(){
            footer=if self.composer.editor.text().is_empty(){
                self.transcript.position_hint().unwrap_or_else(||{
                    let base="Ctrl+P commands | F1 shortcuts";
                    if self.output_log.has_results(){format!("Ctrl+P commands | {}",crate::locale::tr(crate::locale::Key::LatestResult))}else{base.into()}
                })
            }else{"Enter submit | Tab complete | F1 shortcuts".into()};
            if self.can_enter_monitor(){footer=format!("F2 dashboard | {footer}");}
        }
        // The modal owns its own shortcut line. Do not repeat it beneath
        // the composer, except for the hidden-modal resize notice.
        let visible_dialog=self.hit.aux.width>0&&self.hit.aux.height>0;
        if !dialog||!visible_dialog||owner==KeyOwner::HiddenModal
            || (ordinary&&self.confirmation_card.as_ref().is_some_and(|c|!c.usable(self.hit.aux))){
            Paragraph::new(grok_ui::truncate_str(&footer,frame.shortcuts.width as usize)).style(theme.muted()).render(frame.shortcuts,buf);
        }
        let mut output_cursor=None;
        if let Some((title,hint,sizing,close_hovered))=dialog_spec{
            if let Some(frame)=grok_ui::modal_window::render(buf,screen,&theme,title,&hint,sizing,close_hovered){
                self.hit.aux=frame.content;
                self.hit.dialog_close=Some(frame.close);
                self.hit.dialog_outer=Some(frame.outer);
                if ordinary{if let Some(card)=&mut self.confirmation_card{card.draw(buf,frame.content,&theme);}}
                if self.modal.usable(frame.content){
                    output_cursor=if let Some(p)=self.modal.palette_mut(){p.draw_in_modal(buf,frame.content,frame.close,&theme)}
                    else if let Some(q)=self.modal.question_mut(){q.draw(buf,frame.content,&theme)}
                    else if let Some(help)=self.modal.help_mut(){help.draw(buf,frame.content,&theme,false)}
                    else{
                        let cursor=self.modal.output_mut().and_then(|p|p.draw(buf,frame.content,&theme));
                        if self.modal.output().is_some(){self.hit.output=frame.content;}
                        cursor
                    };
                }
            }
        }
        if owner.composer(){cursor}else if matches!(owner,KeyOwner::Picker|KeyOwner::Question|KeyOwner::Help|KeyOwner::Output|KeyOwner::OutputSearch|KeyOwner::BlockViewer){output_cursor}else{None}
    }
    fn draw(&mut self,t:&mut Term)->Result<()> {
        if let Some(mut screen)=self.fullscreen.take(){
            let result=screen.terminal.draw(|f|{
                let area=f.area();
                if let Some((x,y))=self.render_fullscreen(f.buffer_mut(),area){f.set_cursor_position((x,y));}
            }).map(|_|());
            self.fullscreen=Some(screen);
            result?;
            self.dirty=false;
            return Ok(());
        }
        if self.owned_screen{
            t.draw(|f|{
                let area=f.area();
                if let Some((x,y))=self.render_fullscreen(f.buffer_mut(),area){f.set_cursor_position((x,y));}
            })?;
            self.dirty=false;
            return Ok(());
        }
        if self.session_fullscreen{
            t.draw(|f|{
                let area=f.area();
                if let Some((x,y))=self.render_agent(f.buffer_mut(),area){f.set_cursor_position((x,y));}
            })?;
            self.dirty=false;
            return Ok(());
        }
        // Capture only while an overlay is open (or explicitly enabled); preserve native terminal selection/scrollback otherwise.
        let capture=self.caps.mouse&&(self.welcome_visible || env::var_os("LLRP_TUI_MOUSE").is_some() || self.composer.history.is_active() || self.composer.suggestions.dropdown.open || self.modal.active() || self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()) || self.activity.as_ref().is_some_and(|a|a.can_cancel()));
        if capture!=self.mouse_captured {
            if capture {
                match execute!(io::stdout(),EnableMouseCapture){
                    Ok(())=>self.mouse_captured=true,
                    Err(_)=>{
                        // Capture may be partly enabled. Only continue after reset.
                        execute!(io::stdout(),DisableMouseCapture)?;
                        self.caps.mouse=false;
                        self.mouse_captured=false;
                    }
                }
            }else{execute!(io::stdout(),DisableMouseCapture)?;self.mouse_captured=false;}
        }
        #[cfg(feature = "grok-inline")]
        t.autoresize()?;
        let size=t.size()?;
        let plan=self.frame_plan(size.height);
        #[cfg(feature = "grok-inline")]
        {
            let available = size.height.saturating_sub(1).max(1);
            let content=grok_ui::console_layout::content_area(Rect::new(0,0,size.width,available));
            let edit_extra=self.editor_extra(content.width);
            let layout=plan.demand.layout(content,edit_extra);
            let desired=layout.height().max(1).min(available);
            if desired != t.viewport_area().height { t.set_viewport_height(desired)?; }
        }
        t.draw(|f| {
            let area=f.area();
            if let Some((x,y))=self.render_frame(f.buffer_mut(),area,plan){
                f.set_cursor_position((x,y));
            }
        })?;
        self.dirty = false;
        Ok(())
    }
    // Pure terminal-buffer rendering: no terminal/Host I/O. The cursor and
    // hit areas correspond to the exact painted frame.
    fn render_frame(&mut self,buf:&mut ratatui::buffer::Buffer,area:Rect,plan:FramePlan)->Option<(u16,u16)> {
        self.hit=FrameHitAreas::default();
        buf.set_style(area,self.theme.primary().bg(self.theme.bg_base));
        if area.height < 5 || area.width < 12 {
            Paragraph::new("Resize terminal").render(area,buf);
            return None;
        }
        let area=grok_ui::console_layout::content_area(area);
        let edit_extra=self.editor_extra(area.width);
        let layout=plan.demand.layout(area,edit_extra);
        let regions=layout.regions(area);
        self.hit.output=if self.modal.output().is_some(){regions.panel}else{Rect::default()};
        self.hit.aux=regions.panel;
        draw_telemetry(buf,regions.status,regions.tags,&self.theme,&self.stats,self.sdk,self.telemetry_status,&self.endpoint,self.running_monitor,self.diagnostic.is_some(),self.inventory_running,&self.tags,self.show_tags);
        // Grok prompt chrome and real Grok textarea, with native cursor.
        let ta = prompt::text_area(regions.editor);
        self.hit.editor=ta;
        self.hit.menu=completion::item_area(regions.menu,&self.composer.suggestions.dropdown);
        self.hit.history=history_panel::items_area(regions.history);
        let info = if self.sdk { "LLRP SDK" } else { "simulation" };
        let title = if self.endpoint.is_empty() { "LLRPCSharp" } else { self.endpoint.as_str() };
        let owner=self.key_owner();
        let e=&self.composer.editor;
        let dropdown=&self.composer.suggestions.dropdown;
        let cursor = {
            if plan.show_welcome{welcome::draw(buf,regions.panel,&self.theme,false);}
            if plan.show_confirmation{if let Some(card)=&mut self.confirmation_card{card.draw(buf,regions.panel,&self.theme);}}
            let output_cursor=if !self.modal.usable(regions.panel){None}else if let Some(q)=self.modal.question_mut(){q.draw(buf,regions.panel,&self.theme)}else if let Some(p)=self.modal.palette_mut(){p.draw(buf,regions.panel,&self.theme)}else if let Some(help)=self.modal.help_mut(){help.draw(buf,regions.panel,&self.theme,true)}else{self.modal.output_mut().and_then(|p|p.draw(buf,regions.panel,&self.theme))};
            history_panel::render(buf,regions.history,&self.composer.history,&self.theme);
            if let Some(a)=self.activity.as_ref(){self.hit.stop=activity::draw(buf,regions.activity,a,&self.theme,self.caps.mouse);}
            prompt::draw_chrome(buf, regions.editor, title, info, &self.theme, owner.composer());
            if self.composer.history.is_active() && !self.composer.history.is_browse(){
                buf.set_string(regions.editor.x+2,regions.editor.y+1,"? ",self.theme.primary().bg(self.theme.bg_base));
            }
            e.render_ref(ta, buf, &mut self.editor_state);
            let cursor = e.cursor_pos_with_state(ta, self.editor_state);
            if owner.composer()&&!self.selection_hidden(owner)&&!self.composer.history.is_active()&&e.cursor()==e.text().len(){
                if let (Some(pos), Some(suffix)) = (cursor, self.composer.visible_ghost()) {
                    prompt::draw_ghost(buf, ta, pos, &suffix, &self.theme);
                }
            }
            completion::render_dropdown(buf, regions.menu, dropdown, &self.theme);
            if owner.composer(){cursor}else if matches!(owner,KeyOwner::Picker|KeyOwner::Question|KeyOwner::Help|KeyOwner::Output|KeyOwner::OutputSearch|KeyOwner::BlockViewer){output_cursor}else{None}
        };
        let mut footer=self.footer(owner,plan.show_confirmation);
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion){
            if let Some(notice)=self.fullscreen_notice{footer=notice.into();}
            else if self.can_enter_monitor(){footer=format!("F2 dashboard | {footer}");}
        }
        Paragraph::new(grok_ui::truncate_str(&footer,regions.footer.width as usize)).style(self.theme.muted()).render(regions.footer,buf);
        cursor
    }
    /// The owner that receives keys also determines the contextual footer.
    /// Global activity hints must not mask a blocking card or a local Escape.
    fn footer(&self,owner:KeyOwner,show_confirmation:bool)->String {
        use grok_ui::action_registry::When;
        let text=match owner {
            KeyOwner::Closing=>"Closing session...",
            KeyOwner::Review=>if self.confirmation_card.as_ref().is_some_and(|c|c.usable(self.hit.aux)){"F2 details | PgUp/PgDn | Left/Right select | Enter | Esc cancel"}else{"Resize terminal | Esc cancel"},
            KeyOwner::HiddenModal=>"Resize terminal or press Esc to close panel",
            KeyOwner::Picker=>if self.modal.palette().is_some_and(|p|p.tag_kind().is_some()){"Filter EPC | Enter prepare draft | Esc close"}else{"Type to filter | Enter insert | Esc close"},
            KeyOwner::Question=>"Answer inserts value only | Enter insert | Esc cancel",
            KeyOwner::Help=>self.modal.help().map_or("Esc close",|help|help.footer()),
            KeyOwner::BlockViewer=>if let Some(notice)=self.fullscreen_notice{notice}
                else if let Some(p)=self.modal.output(){p.viewer_footer(self.can_enter_fullscreen())}
                else{"Esc close"},
            KeyOwner::OutputSearch=>"Enter accept | Esc dismiss",
            KeyOwner::Output=>if self.modal.output().is_some_and(|p|p.has_search()){
                "Up/Down match | Enter open | Esc clear"
            }else{"Up/Down nav | Enter open | Esc close"},
            KeyOwner::History|KeyOwner::Completion if self.selection_hidden(owner)=>"Resize to see candidates | Esc dismiss",
            KeyOwner::History=>"Up/Down history | Enter insert | Esc restore draft",
            KeyOwner::Completion=>if self.composer.visible_ghost().is_some(){"Up/Down select | Tab/Enter insert | Right accept | Esc dismiss"}else{"Up/Down select | Tab/Enter insert | Esc dismiss"},
            KeyOwner::Prompt=>{
                if self.cancel_hint.is_some(){self.activity.as_ref().map_or("Waiting for Host result",|a|a.cancel_hint())}
                else if let Some(a)=self.activity.as_ref().filter(|_|self.sdk){a.editing_hint()}
                else if self.draft_context_changed{"Reader context changed | Review draft before Enter"}
                else if show_confirmation&&self.composer.editor.text().is_empty(){"/confirm prepare authorization draft | Esc dismiss"}
                else{return if self.composer.editor.text().is_empty(){shortcuts::footer(&[When::PromptEmpty,When::PromptFocused,When::Always])}else{shortcuts::footer(&[When::PromptFocused,When::Always])};}
            },
        };
        text.into()
    }
    fn run(&mut self,t:&mut Term,input:&mut impl Write,rx:&mpsc::Receiver<io::Result<HostEvent>>)->Result<()> {
        let appearances=(self.themes.kind==grok_ui::theme_manager::ThemeKind::Auto).then(grok_ui::theme_manager::appearance_updates);
        let mut appearance=None;
        loop {
            if !self.ready && self.startup.elapsed()>Duration::from_secs(15){return Err("Host hello timed out".into());}
            if let Some(next)=appearances.as_ref().and_then(|rx|rx.try_recv().ok()){if appearance!=next{appearance=next;self.dirty=true;}}
            let next_theme=self.themes.preview(self.themes.kind,appearance);
            if self.theme!=next_theme{
                self.theme=next_theme;
                self.composer.editor.selection_style=self.theme.selection_overlay();
                self.composer.editor.scrollbar_track_style=Style::default().bg(self.theme.scrollbar_bg);
                self.composer.editor.scrollbar_thumb_style=Style::default().fg(self.theme.gray_dim).bg(self.theme.scrollbar_bg);
                self.dirty=true;
            }
            if self.composer.editor.text().is_empty(){self.draft_context_changed=false;}
            if self.confirmation_card.as_ref().is_some_and(|card|card.expired()){
                self.leave_fullscreen(t)?;
                self.confirmation_card=None;self.record(t,"Confirmation expired; repeat the command for a fresh preview.",Color::Cyan)?;self.dirty=true;
            }
            if self.composer.poll(){self.dirty=true;}
            if self.composer.parameters.expire(){self.composer.suggestions.invalidate_draft();self.dirty=true;}
            if self.modal.output_mut().is_some_and(|p|p.poll()){self.dirty=true;}
            if self.activity.is_some(){self.dirty=true;}
            if self.cancel_hint.is_some_and(|at|at.elapsed()>Duration::from_secs(3)){self.cancel_hint=None;self.dirty=true;}
            if self.exiting.is_some_and(|(_, at)| at.elapsed() > Duration::from_secs(30)) {
                return Err("C# host exit acknowledgement timed out".into());
            }
            for _ in 0..64 {
                let event = match rx.try_recv() {
                    Ok(v) => v?,
                    Err(mpsc::TryRecvError::Empty) => break,
                    Err(mpsc::TryRecvError::Disconnected) => return Err("C# host disconnected".into()),
                };
                // Passive updates must never dismiss an observer and expose the draft to its keys.
                let passive=matches!(&event,HostEvent::Inventory{..}|HostEvent::Frame{..}|HostEvent::Monitor{..})
                    ||matches!(&event,HostEvent::Result{id,..} if self.diagnostic==Some(*id));
                if self.viewing()&&!passive{self.leave_fullscreen(t)?;}
                if !self.ready && !matches!(event,HostEvent::Hello{..}){return Err("Host event before hello".into());}
                match event {
                    HostEvent::Hello{protocol,simulated,commands:catalog,hints:descriptions,operations} => {
                        if self.ready || protocol != protocol::VERSION || simulated != !self.sdk {return Err("Unexpected host protocol".into());}
                        if catalog.len()>1024 || catalog.iter().any(|c|c.is_empty()||c.len()>1024||c.chars().any(char::is_control)){
                            return Err("Invalid host command catalog".into());
                        }
                        self.commands=catalog;self.base_hints=descriptions;
                        // Local UI command; handled before any Host dispatch.
                        if !self.commands.iter().any(|s|s=="/dashboard"){self.commands.push("/dashboard".into());}
                        self.base_hints.insert("/dashboard".into(),"View current reader Dashboard".into());
                        if !self.commands.iter().any(|s|s=="/diagnostics"){self.commands.push("/diagnostics".into());}
                        self.base_hints.insert("/diagnostics".into(),"Open independent diagnostic event viewer".into());
                        self.ready=true;
                        self.composer.parameters.operations=operations.unwrap_or_default();
                        self.hints=self.composer.parameters.annotate_hints(&self.base_hints);
                        self.stats=if self.sdk {"SDK inventory idle"} else {"SIM inventory idle"}.to_string();
                        if self.modal.question().is_some(){self.modal.close();}if let Some(p)=self.modal.palette_mut(){p.sync_operations(&self.commands,&self.hints,&self.composer.parameters.operations);}
                    }
                    HostEvent::Inventory{running,total,unique,rate,tags:rows,untracked,dropped}=>{
                        if self.inventory_running!=running{
                            self.copy_feedback=None;
                            self.guidance=(!running).then_some("tag targets  |  inventory get  |  inventory status");
                        }
                        self.inventory_running=running;
                        self.tags=tag_rows(&rows);
                        if let Some(m)=self.live_monitor.as_mut(){
                            if self.telemetry_status.is_some_and(|p|p.running!=running||total<p.reads){m.reset_epoch();}
                            m.observe(&self.tags);
                        }
                        let status=TelemetryStatus{running,unique,reads:total,rate,sample:self.tags.len(),untracked,dropped};self.rate_trend.observe(status,Instant::now());self.telemetry_status=Some(status);
                    }
                    HostEvent::Connection{connected,endpoint:address}=>{self.reader_changed(connected);self.confirmation_card=None;self.last_tree=None;self.tags.clear();self.inventory_running=false;self.telemetry_status=None;self.rate_trend.reset();
                        if self.modal.palette().is_some_and(|p|p.tag_kind().is_some()){self.modal.close();}
                        if self.sdk{self.stats=if connected{"SDK inventory idle".into()}else{"SDK disconnected".into()};}if self.sdk&&!self.composer.editor.text().is_empty(){self.draft_context_changed=true;}self.composer.parameters.connection(connected);self.hints=self.composer.parameters.annotate_hints(&self.base_hints);if self.modal.question().is_some(){self.modal.close();}if let Some(p)=self.modal.palette_mut(){p.sync_operations(&self.commands,&self.hints,&self.composer.parameters.operations);}self.composer.suggestions.invalidate_draft();self.endpoint=if connected{clean_paste(&address)}else{String::new()};}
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
                    HostEvent::Result{id,code,text,data}=>{
                        if !self.pending.remove(&id){return Err("Unmatched or duplicate host result".into());}
                        if self.diagnostic==Some(id){
                            self.diagnostic_log.push_event("Host",&clean_history(&text));self.diagnostic=None;
                        }
                        let finished=if self.activity.as_ref().is_some_and(|a|a.id==id){self.cancel_hint=None;self.activity.take()}else{None};
                        let ok=code==ResultCode::Ok;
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
                        let mut block=data.as_ref().map(|d|d.output_block());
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
                                    self.guidance=Some("Pending changes  |  inventory get  |  inventory validate"),
                                _ if block.as_ref().is_some_and(|b|b.tree().is_some())=>
                                    self.guidance=Some("F4 then t opens the parameter tree."),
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
                                return Ok(());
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
            }
            if self.dirty { self.draw(t)?; }
            if !event::poll(Duration::from_millis(50))? { continue; }
            if self.handle_input(event::read()?,t,input)? { return Ok(()); }
        }
    }
    /// Dispatch one terminal event. Returning true exits the session; all
    /// consumed events return false and never fall through the outer loop.
    fn cancel_active(&mut self,input:&mut impl Write)->io::Result<()>{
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
    fn handle_input(&mut self,ev:Event,t:&mut Term,input:&mut impl Write)->Result<bool> {
        if matches!(ev,Event::Resize(..)){
            self.hit=FrameHitAreas::default();
            self.dialog_close_hovered=false;
            if let Some(card)=self.confirmation_card.as_mut(){card.invalidate_review();}
            if let Some(m)=self.live_monitor.as_mut(){m.invalidate();}
            self.dirty=true;return Ok(false);
        }
        if matches!(&ev,Event::Key(k) if k.kind==KeyEventKind::Release){return Ok(false);}
        if matches!(&ev,Event::Key(_)|Event::Paste(_)) && self.copy_feedback.take().is_some(){self.dirty=true;}
        if !self.caps.mouse&&matches!(&ev,Event::Mouse(_)){return Ok(false);}
        let mut owner=self.key_owner();
        if owner==KeyOwner::Closing { return Ok(false); }
        let cancel_key=matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::Char('c') && k.modifiers==crossterm::event::KeyModifiers::CONTROL && k.kind!=KeyEventKind::Release);
        if cancel_key && self.activity.is_some(){
            self.leave_fullscreen(t)?;
            self.modal.close();
            self.cancel_active(input)?;
            self.dirty=true;return Ok(false);
        }
        if self.viewing()&&self.live_monitor.is_some(){
            let usable=self.hit.output.width>=24&&self.hit.output.height>=12;
            let action=match ev{
                Event::Key(k)=>self.live_monitor.as_mut().unwrap().dashboard_key(k,&self.tags,usable),
                Event::Paste(text)=>{self.live_monitor.as_mut().unwrap().dashboard_paste(&text,usable);MonitorAction::Stay},
                Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left)
                    &&self.hit.dialog_close.is_some_and(|r|r.contains((m.column,m.row).into()))=>MonitorAction::Close,
                Event::Mouse(m) if usable=>{
                    match m.kind{
                        MouseEventKind::Down(MouseButton::Left)=>self.live_monitor.as_mut().unwrap().click(self.hit.output,m.column,m.row),
                        MouseEventKind::ScrollUp=>{self.live_monitor.as_mut().unwrap().scroll(-3,&self.tags);MonitorAction::Stay},
                        MouseEventKind::ScrollDown=>{self.live_monitor.as_mut().unwrap().scroll(3,&self.tags);MonitorAction::Stay},
                        _=>MonitorAction::Stay,
                    }
                },
                _=>MonitorAction::Stay,
            };
            match action{
                MonitorAction::Stay=>{},
                MonitorAction::Close=>self.leave_fullscreen(t)?,
                MonitorAction::Export(text)=>{
                    let copied=grok_ui::block_viewer::copy_system(&text);
                    self.live_monitor.as_mut().unwrap().notice(if copied{"Filtered sample copied"}else{"System clipboard unavailable"});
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
                        let note=if self.inventory_running{"Sampled EPC selected; complete parameters and press Enter explicitly. Uniqueness not proven."}
                            else{"Sampled EPC selected from last sample; presence not verified. Complete parameters and press Enter explicitly. Uniqueness not proven."};
                        self.record(t,note,Color::Cyan)?;
                    }
                }
            }
            self.dirty=true;return Ok(false);
        }
        if self.viewing(){
            use crossterm::event::{KeyCode,KeyModifiers};
            use grok_ui::action_registry::{REGISTRY,ActionId,When};
            let visible=self.hit.output.width>=20&&self.hit.output.height>=4;
            match ev {
                Event::Key(k)=>{
                    if REGISTRY.lookup(&k,When::BlockViewer)==Some(ActionId::Fullscreen)
                        && !self.modal.output().is_some_and(|p|p.search_composing()){
                        self.leave_fullscreen(t)?;
                    }else if !visible {
                        if k.code==KeyCode::Esc&&k.modifiers==KeyModifiers::NONE{self.leave_fullscreen(t)?;}
                    }else if let Some(p)=self.modal.output_mut(){
                        p.key(k,self.hit.output.height.saturating_sub(2) as usize);
                        if !p.viewing_block(){self.leave_fullscreen(t)?;}
                    }
                },
                Event::Paste(text) if visible=>{if let Some(p)=self.modal.output_mut(){p.paste(&text);}},
                Event::Mouse(m) if visible&&self.hit.output.contains((m.column,m.row).into())=>{if let Some(p)=self.modal.output_mut(){p.mouse(m,self.hit.output);}},
                _=>{},
            }
            self.dirty=true;
            return Ok(false);
        }
        self.fullscreen_notice=None;
        if self.session_fullscreen&&owner==KeyOwner::Prompt&&self.composer.editor.text().is_empty(){
            if let Event::Key(k)=&ev{
                use crossterm::event::KeyCode;
                if k.modifiers.is_empty(){
                    match k.code{
                        KeyCode::PageUp|KeyCode::PageDown=>{
                            self.transcript.page(k.code==KeyCode::PageUp);
                            self.dirty=true;return Ok(false);
                        },
                        KeyCode::End if !self.transcript.following()=>{
                            self.transcript.follow();self.dirty=true;return Ok(false);
                        },
                        _=>{},
                    }
                }
            }
        }
        if owner==KeyOwner::BlockViewer
            && !self.modal.output().is_some_and(|p|p.search_composing())
            && matches!(&ev,Event::Key(k) if grok_ui::action_registry::REGISTRY.lookup(k,grok_ui::action_registry::When::BlockViewer)==Some(grok_ui::action_registry::ActionId::Fullscreen)){
            self.toggle_fullscreen(t)?;
            return Ok(false);
        }
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion)&&self.can_enter_monitor()
            &&matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left)
                &&self.hit.dashboard.is_some_and(|r|r.contains((m.column,m.row).into()))){
            self.open_monitor(t,false)?;return Ok(false);
        }
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion)
            &&matches!(&ev,Event::Key(k) if grok_ui::action_registry::REGISTRY.lookup(k,grok_ui::action_registry::When::PromptFocused)==Some(grok_ui::action_registry::ActionId::LiveMonitor)){
            let tags_first=matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::F(5));
            if !self.caps.alternate&&!tags_first{
                self.show_tags=!self.show_tags;self.dirty=true;
            }else{self.open_monitor(t,tags_first)?;}
            return Ok(false);
        }
        if self.session_fullscreen{
            if let Event::Mouse(m)=&ev{
                let hovered=self.hit.dialog_close.is_some_and(|r|r.contains((m.column,m.row).into()));
                if hovered!=self.dialog_close_hovered{self.dialog_close_hovered=hovered;self.dirty=true;}
            }
        }
        if let Some(cancelled_review)=self.close_dialog_click(&ev){
            if cancelled_review{self.record(t,"Confirmation cancelled; no request sent.",Color::Cyan)?;}
            self.dirty=true;return Ok(false);
        }
        // Ordinary confirmations have exclusive focus, including when clipped.
        // No key falls through to the draft editor, history, or another picker.
        if owner==KeyOwner::Review{
            use grok_ui::confirmation::Decision;
            let decision=self.confirmation_card.as_mut().unwrap().handle(&ev,self.hit.aux);
            match decision{
                Decision::Stay=>{},
                Decision::Cancel=>{
                    self.confirmation_card=None;
                    self.record(t,"Confirmation cancelled; no request sent.",Color::Cyan)?;
                },
                Decision::Approve=>{
                    let card=self.confirmation_card.take().unwrap();
                    if self.ready&&self.sdk&&self.pending.is_empty()&&self.activity.is_none()&&!self.endpoint.is_empty(){
                        if let Some((command,_))=card.prepare(){
                            let label=card.command().to_owned();
                            self.composer.parameters.dispatched();self.composer.suggestions.invalidate_draft();
                            self.record(t,&format!("Confirmed: {label}"),Color::White)?;
                            let id=request(input,&mut self.request_id,&command)?;self.pending.insert(id);
                            // Preserve the unsent draft and do not leak the token into history.
                            self.activity=Some(Activity::new(id,label,false));
                        }
                    }else{self.record(t,"Confirmation unavailable; request a fresh preview.",Color::Cyan)?;}
                }
            }
            self.dirty=true;return Ok(false);
        }
        // The explicit stop control must work even while a picker owns input.
        if matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left) && self.hit.stop.is_some_and(|a|a.contains((m.column,m.row).into())) && !self.hit.aux.contains((m.column,m.row).into())){
            if !self.hit.dialog_outer.is_some_and(|r|matches!(&ev,Event::Mouse(m) if r.contains((m.column,m.row).into())))
                && self.activity.as_ref().is_some_and(|a|a.can_cancel()){
                self.cancel_active(input)?;self.modal.close();self.dirty=true;return Ok(false);
            }
        }
        // A hidden/clipped modal must never accept an invisible selection.
        if owner==KeyOwner::HiddenModal{
            if self.esc_step(owner)==EscStep::CloseHiddenModal && matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::Esc && k.modifiers.is_empty()){
                self.modal.close();self.dirty=true;
            }
            return Ok(false);
        }
        // Fullscreen modal chrome consumes the background: a click or
        // wheel outside the box never reaches the composer or transcript.
        if self.session_fullscreen&&self.modal.active(){
            if let Event::Mouse(m)=&ev{
                if !self.hit.dialog_outer.is_some_and(|r|r.contains((m.column,m.row).into())){
                    return Ok(false);
                }
            }
        }
        if let Some(q)=self.modal.question_mut(){
            use grok_ui::question::Answer;
            match q.handle(&ev,self.hit.aux){
                Answer::Stay=>{},
                Answer::Close=>self.modal.close(),
                Answer::Insert(draft)=>{self.composer.put(&draft);self.modal.close();self.editor_state=TextAreaState::default();}
            }
            self.dirty=true;
            return Ok(false);
        }
        if !self.session_fullscreen && owner==KeyOwner::Picker && matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left) && self.hit.editor.contains((m.column,m.row).into()) && !self.hit.aux.contains((m.column,m.row).into())){
            self.modal.close();self.dirty=true;return Ok(false);
        }
        if let Some(p)=self.modal.palette_mut(){
            match p.handle(&ev){
                PaletteOutcome::Stay=>{},
                PaletteOutcome::Close=>{self.modal.close();},
                PaletteOutcome::Choose(text)=>{
                    self.welcome_visible=false;
                    if let Some(kind)=p.tag_kind(){
                        if self.endpoint.is_empty(){
                            self.modal.close();self.dirty=true;return Ok(false);
                        }
                        // A sampled EPC is an explicit target candidate, not proof of a unique physical tag.
                        self.composer.put(&kind.draft(&text));
                        self.record(t,"Sampled EPC selected; complete parameters and press Enter explicitly. Uniqueness not proven.",Color::Cyan)?;
                    }else{self.composer.put(&text);}
                    self.editor_state=TextAreaState::default();
                    self.modal.close();
                }
            }
            self.dirty=true;
            return Ok(false);
        }
        if let Some(help)=self.modal.help_mut(){
            if help.handle(&ev){self.modal.close();}
            self.dirty=true;return Ok(false);
        }
        match ev {
            Event::Resize(..) => { self.dirty = true; }
            Event::Paste(s) => {
                if self.modal.help().is_some(){return Ok(false);}
                if let Some(p)=self.modal.output_mut(){if p.paste(&s)||p.viewing_block()||self.session_fullscreen{self.dirty=true;return Ok(false);}self.modal.close();}
                let room=MAX_COMMAND_CHARS.saturating_sub(self.composer.editor.text().chars().count());
                self.composer.paste(&clean_paste(&s).chars().take(room).collect::<String>(),&self.commands,&self.hints);
                if !self.composer.editor.text().is_empty(){self.welcome_visible=false;}
                self.dirty=true;
            }
            Event::Mouse(m) => {
                let pos=(m.column,m.row);
                let inside=|a:Rect| pos.0>=a.x && pos.0<a.right() && pos.1>=a.y && pos.1<a.bottom();
                if self.session_fullscreen && !self.modal.active() && self.confirmation_card.is_none()
                    && inside(self.hit.output) && !inside(self.hit.history) && !inside(self.hit.menu){
                    match m.kind{
                        MouseEventKind::Down(MouseButton::Left)=>{
                            if let Some(message)=self.transcript.copy_at(&self.output_log,pos){
                                self.copy_feedback=Some(message);self.dirty=true;return Ok(false);
                            }
                        },
                        MouseEventKind::ScrollUp=>{self.transcript.scroll(-3);self.dirty=true;return Ok(false);},
                        MouseEventKind::ScrollDown=>{self.transcript.scroll(3);self.dirty=true;return Ok(false);},
                        _=>{},
                    }
                }
                let on_prompt=inside(self.hit.editor)&&!inside(self.hit.aux);
                if !self.session_fullscreen&&on_prompt&&m.kind==MouseEventKind::Down(MouseButton::Left)
                    && (self.modal.help().is_some()||self.modal.output().is_some()){
                    self.modal.close();self.dirty=true;return Ok(false);
                }
                if inside(self.hit.output) && self.modal.output().is_some(){
                    if let Some(p)=self.modal.output_mut(){p.mouse(m,self.hit.output);}
                } else if self.composer.history.is_active() && inside(self.hit.history){
                    let start=history_panel::offset(&self.composer.history,self.hit.history.height as usize);
                    let idx=start+(m.row-self.hit.history.y) as usize;
                    self.composer.history.set_hovered(Some(idx));
                    match m.kind{
                        MouseEventKind::Down(MouseButton::Left)=>{if self.composer.history.select_hovered(){self.composer.accept_history();}},
                        MouseEventKind::ScrollUp=>self.composer.move_history(-1),
                        MouseEventKind::ScrollDown=>self.composer.move_history(1),
                        _=>{},
                    }
                } else if self.composer.suggestions.dropdown.open && inside(self.hit.menu){
                    let dd=&mut self.composer.suggestions.dropdown;
                    let idx=completion::hit_index(self.hit.menu,dd,m.column,m.row);
                    dd.hovered=idx;
                    match m.kind{
                        MouseEventKind::Down(MouseButton::Left) if idx.is_some()=>{dd.selected=idx.unwrap();grok_ui::command_suggestions::accept(&mut self.composer.suggestions,&mut self.composer.editor);},
                        MouseEventKind::ScrollUp=>dd.scroll_selection(-1),
                        MouseEventKind::ScrollDown=>dd.scroll_selection(1),
                        _=>{},
                    }
                } else if !self.modal.active() && inside(self.hit.editor) && !inside(self.hit.aux){
                    let old=self.composer.editor.cursor();
                    self.composer.editor.handle_mouse(m,self.hit.editor,self.editor_state);
                    if self.composer.editor.cursor()!=old{self.composer.suggestions.invalidate_draft();}
                }else{
                    self.composer.suggestions.dropdown.hovered=None;
                    self.composer.history.set_hovered(None);
                }
                self.dirty=true;
            }
            Event::Key(k) if k.kind != KeyEventKind::Release => {
                use crossterm::event::KeyCode;
                if k.code==KeyCode::Esc&&k.modifiers.is_empty(){
                    match self.esc_step(owner){
                        EscStep::DismissPreview=>{
                            self.confirmation_card=None;self.record(t,"Confirmation cancelled; no request sent.",Color::Cyan)?;self.dirty=true;return Ok(false);
                        },
                        EscStep::CancelHint=>{self.cancel_hint=Some(Instant::now());self.dirty=true;return Ok(false);},
                        _=>{},
                    }
                }
                // Search editing gets first refusal: '?' is a regex quantifier, not a palette shortcut here.
                if matches!(owner,KeyOwner::OutputSearch|KeyOwner::BlockViewer){
                    if let Some(p)=self.modal.output_mut(){p.key(k,self.hit.output.height.saturating_sub(2) as usize);}
                    self.dirty=true;return Ok(false);
                }
                let global=shortcuts::global_for(k,!self.modal.active()&&self.composer.editor.text().is_empty(),self.modal.output().is_some(),owner.overlay());
                if let Some(action)=global{
                    match action{
                        Global::Palette=>{self.modal.open(Modal::Palette(Palette::catalog(&self.commands,&self.hints,&self.composer.parameters.operations)),&mut self.composer);},
                        Global::Help=>{self.modal.open(Modal::Help(Default::default()),&mut self.composer);},
                        _=>{}
                    }
                    self.dirty=true;return Ok(false);
                }
                if let Some(p)=self.modal.output_mut(){
                    match p.key(k,self.hit.output.height.saturating_sub(2) as usize){Route::Consumed=>{self.dirty=true;return Ok(false);},Route::Prompt=>{self.modal.close();self.dirty=true;return Ok(false);},Route::Forward=>{self.modal.close();owner=self.key_owner();}}
                }
                use grok_ui::action_registry::{REGISTRY,ActionId as A,When};
                let overlay=owner.overlay();
                let action=if self.composer.editor.text().is_empty(){REGISTRY.bubble(&k,&[When::PromptEmpty,When::PromptFocused])}else{REGISTRY.lookup(&k,When::PromptFocused)};
                if action==Some(A::Question)&&matches!(owner,KeyOwner::Prompt|KeyOwner::Completion){
                    let draft=self.composer.editor.text();
                    if self.confirmation_card.is_none()&&self.activity.is_none()&&self.pending.is_empty()&&self.composer.editor.cursor()==draft.len(){
                        if let Some(q)=self.composer.parameters.question(draft){
                            self.modal.open(Modal::Question(q),&mut self.composer);
                        }else{self.record(t,"No supported value at end of draft; type a parameter and space first.",Color::Cyan)?;}
                    }
                    self.dirty=true;return Ok(false);
                }
                if owner==KeyOwner::Prompt && self.confirmation_card.is_none() && action==Some(A::OpenBlock){
                    if let Some(p)=OutputPane::latest(&self.output_log){
                        self.modal.open(Modal::Output(p),&mut self.composer);
                        self.dirty=true;
                    }
                    return Ok(false);
                }
                if !overlay && matches!(action,Some(A::FocusOutput|A::Find)){
                    let mut p=OutputPane::open(&self.output_log);if action==Some(A::Find){p.start_search("");}self.modal.open(Modal::Output(p),&mut self.composer);self.dirty=true;return Ok(false);
                }
                let top=match (self.composer.editor.cursor_pos_with_state(self.hit.editor,self.editor_state),self.composer.editor.screen_position_of(0,self.hit.editor,self.editor_state)){
                    (Some((_,a)),Some((_,b)))=>a==b,
                    _=>self.composer.editor.text().is_empty(),
                };
                // No acceptance of hidden candidates, including ghost-word acceptance.
                if self.blocks_hidden_candidate(owner,k){
                    self.dirty=true;return Ok(false);
                }
                // Keep the exact input when a submission is refused. Do not create an implicit queue.
                let draft_before=if k.code==KeyCode::Enter&&k.modifiers.is_empty(){Some((self.composer.editor.text().to_owned(),self.composer.editor.cursor()))}else{None};
                match self.composer.key(k,&self.commands,&self.hints,top){
                    Outcome::Submit(text)=>{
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
                            if !self.sdk||self.endpoint.is_empty()||self.tags.is_empty(){
                                self.record(t,"No connected SDK tag sample. Start inventory or observe tags first.",Color::Cyan)?;
                            }else{
                                let entries=self.tags.iter().map(|tag|grok_ui::palette::Entry{
                                    command:tag.epc.clone(),description:format!("Ant {} | Reads {} | RSSI {} | {}",tag.antenna.map_or("-".into(),|v|v.to_string()),tag.reads,
                                        tag.rssi.map_or("-".into(),|v|v.to_string()),if self.inventory_running{"sample"}else{"last sample"})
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
                    },
                    Outcome::Cancel=>{
                        if self.activity.is_some(){self.cancel_active(input)?;}
                        else if self.running_monitor&&(!self.sdk||self.pending.is_empty()){self.confirmation_card=None;let id=request(input,&mut self.request_id,"monitor none")?;self.pending.insert(id);if self.sdk{self.activity=Some(Activity::new(id,"monitor none".into(),false));}}
                        else{self.record(t, "No active diagnostic or frame monitor; use exit to close",Color::Cyan)?;}
                    },
                    Outcome::Exit=>{
                        if !self.ready{return Ok(true);}
                        if self.sdk&&(!self.pending.is_empty()||self.activity.is_some()){
                            self.record(t,"Current operation still running; cancel when safe or exit after it finishes.",Color::Cyan)?;
                        }else{
                            self.confirmation_card=None;let id=request(input,&mut self.request_id,"exit")?;self.pending.insert(id);self.exiting=Some((id,Instant::now()));
                            if self.sdk{self.activity=Some(Activity::new(id,"exit".into(),false));}
                        }
                    },
                    Outcome::Changed|Outcome::Ignored=>{},
                }
                if !self.composer.editor.text().is_empty(){self.welcome_visible=false;}
                self.dirty=true;
            }
            _ => {}
        }
        Ok(false)
    }

}

pub(super) fn run(t: &mut Term, input: &mut impl Write, rx: &mpsc::Receiver<io::Result<HostEvent>>, sdk: bool, fullscreen: bool, caps: grok_ui::terminal_caps::TerminalCaps) -> Result<Option<String>> {
    let mut console=ReaderConsole::new(sdk);
    console.session_fullscreen=fullscreen;
    console.caps=caps;
    console.mouse_captured=fullscreen&&caps.mouse;
    let result=console.run(t,input,rx);
    if let Err(error)=&result{
        if !console.pending.is_empty(){
            let _=console.leave_fullscreen(t);
            let message=format!("{}; inspect reader state before retrying.",activity::Outcome::Unknown.label());
            if console.session_fullscreen{
                // Return the warning with the error. main restores the terminal
                // before returning it; the warning must survive the alternate screen.
                return Err(format!("{message} Host/session error: {error}").into());
            }
            let _=history(t,&mut console.output_log,&console.theme,&message,Color::Red,true);
        }
    }
    result.map(|()| console.exit_notice)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn live_monitor_entry_respects_review_and_command_state(){
        let mut c=ReaderConsole::new(false);
        c.caps.alternate=true;c.ready=true;
        assert!(c.can_enter_monitor()); // Overview is available before the first inventory sample.
        c.telemetry_status=Some(TelemetryStatus{running:true,unique:0,reads:0,rate:0,sample:0,untracked:0,dropped:0});
        c.composer.put("status");
        assert!(c.can_enter_monitor());
        c.pending.insert(1);assert!(!c.can_enter_monitor());c.pending.clear();
        c.running_monitor=true;assert!(c.can_enter_monitor());c.running_monitor=false; // passive frame observation is independent
        c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
        assert!(!c.can_enter_monitor());c.confirmation_card=None;
        c.modal=Modal::Help(Default::default());assert!(!c.can_enter_monitor());c.modal.close();
        c.live_monitor=Some(LiveMonitor::default());
        let a=Rect::new(0,0,100,20);
        c.render_fullscreen(&mut ratatui::buffer::Buffer::empty(a),a);
        assert_eq!(c.hit.editor,Rect::default());
        assert_eq!(c.composer.editor.text(),"status");
    }
    #[test]
    fn cancellation_is_single_request_and_never_targets_inventory(){
        let mut c=ReaderConsole::new(true);
        c.inventory_running=true;
        let mut sent=Vec::new();
        c.cancel_active(&mut sent).unwrap();assert!(sent.is_empty());
        c.activity=Some(Activity::new(42,"connect 127.0.0.1".into(),false));
        c.cancel_active(&mut sent).unwrap();assert!(sent.is_empty());
        c.activity.as_mut().unwrap().host_started(true);
        c.cancel_active(&mut sent).unwrap();
        c.cancel_active(&mut sent).unwrap();
        assert_eq!(sent.iter().filter(|&&b|b==b'\n').count(),1);
        assert_eq!(serde_json::from_slice::<serde_json::Value>(&sent).unwrap(),json!({"cancel":42}));
        assert!(c.inventory_running);
    }
    #[test]
    fn fullscreen_uses_entire_viewer_and_no_prompt_hit_area(){
        let mut c=ReaderConsole::new(false);
        c.ready=true;
        c.composer.put("unfinished");
        c.output_log.push("alpha result");
        let mut pane=OutputPane::open(&c.output_log);
        pane.key(crossterm::event::KeyEvent::new(crossterm::event::KeyCode::Enter,crossterm::event::KeyModifiers::NONE),8);
        c.modal=Modal::Output(pane);
        let area=Rect::new(0,0,100,30);
        let mut buf=ratatui::buffer::Buffer::empty(area);
        c.render_fullscreen(&mut buf,area);
        assert_eq!(c.hit.output,Rect::new(1,1,98,28));
        assert_eq!(c.hit.editor,Rect::default());
        assert_eq!(c.key_owner(),KeyOwner::BlockViewer);
        assert_eq!(c.composer.editor.text(),"unfinished");
        c.running_monitor=true;
        assert!(!c.can_enter_fullscreen());
        c.running_monitor=false;
        c.pending.insert(1);
        assert!(!c.can_enter_fullscreen());
        let area=Rect::new(0,0,10,3);
        let mut buf=ratatui::buffer::Buffer::empty(area);
        assert!(c.render_fullscreen(&mut buf,area).is_none());
        assert_eq!(c.hit.output,Rect::default());
    }
    #[test]
    fn hidden_completion_blocks_all_accept_keys(){
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let mut c=ReaderConsole::new(false);
        c.composer.suggestions.dropdown.open=true;
        for (key,mods) in [(KeyCode::Enter,KeyModifiers::NONE),(KeyCode::Tab,KeyModifiers::NONE),(KeyCode::Right,KeyModifiers::NONE),(KeyCode::Right,KeyModifiers::CONTROL)]{
            assert!(c.blocks_hidden_candidate(KeyOwner::Completion,KeyEvent::new(key,mods)));
        }
        assert!(!c.blocks_hidden_candidate(KeyOwner::Completion,KeyEvent::new(KeyCode::Esc,KeyModifiers::NONE)));
        c.hit.menu=Rect::new(0,0,20,1);
        assert!(!c.blocks_hidden_candidate(KeyOwner::Completion,KeyEvent::new(KeyCode::Right,KeyModifiers::CONTROL)));
    }
    #[test]
    fn footer_follows_owner_and_prioritizes_review() {
        let mut c=ReaderConsole::new(true);
        c.hit.aux=Rect::new(0,0,80,16);
        c.cancel_hint=Some(Instant::now());
        c.modal=Modal::Help(Default::default());
        assert_eq!(c.footer(c.key_owner(),false),"Up/Down nav | Enter details | Esc close");
        c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
        assert!(c.footer(c.key_owner(),true).contains("Esc cancel"));
        c.confirmation_card=None;
        c.modal.close();
        c.cancel_hint=None;
        c.output_log.push("result");
        let mut p=OutputPane::open(&c.output_log);
        p.start_search("");
        c.modal=Modal::Output(p);
        assert!(c.footer(c.key_owner(),false).contains("Esc dismiss"));
    }
    #[test]
    fn nested_output_escape_returns_one_layer_and_keeps_draft() {
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let k=|code|KeyEvent::new(code,KeyModifiers::NONE);
        let mut c=ReaderConsole::new(false);
        c.composer.put("unfinished");
        c.hit.aux=Rect::new(0,0,100,16);
        c.output_log.push("alpha result");
        c.modal.open(Modal::Output(OutputPane::open(&c.output_log)),&mut c.composer);
        let p=c.modal.output_mut().unwrap();
        assert_eq!(p.key(k(KeyCode::Enter),8),Route::Consumed);
        assert_eq!(p.key(k(KeyCode::Char('/')),8),Route::Consumed);
        assert!(p.search_composing());
        assert_eq!(p.key(k(KeyCode::Esc),8),Route::Consumed);
        assert!(p.viewing_block());
        assert!(!p.search_composing());
        assert_eq!(p.key(k(KeyCode::Esc),8),Route::Consumed);
        assert!(!p.viewing_block());
        assert_eq!(p.key(k(KeyCode::Esc),8),Route::Prompt);
        c.modal.close();
        assert_eq!(c.key_owner(),KeyOwner::Prompt);
        assert_eq!(c.composer.editor.text(),"unfinished");
    }
    #[test]
    fn key_owner_ranks_review_over_all_and_hidden_modal_over_composer() {
        let mut c=ReaderConsole::new(true);
        c.composer.suggestions.dropdown.open=true;
        assert_eq!(c.key_owner(),KeyOwner::Completion);
        assert!(c.selection_hidden(c.key_owner()));
        c.modal=Modal::Help(Default::default());
        assert_eq!(c.key_owner(),KeyOwner::HiddenModal);
        assert_eq!(c.esc_step(c.key_owner()),EscStep::CloseHiddenModal);
        c.hit.aux=Rect::new(0,0,80,8);
        assert_eq!(c.key_owner(),KeyOwner::Help);
        c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
        assert_eq!(c.key_owner(),KeyOwner::Review);
        c.exiting=Some((1,Instant::now()));
        assert_eq!(c.key_owner(),KeyOwner::Closing);
    }
    #[test]
    fn escape_unwinds_history_before_strong_preview_and_preserves_draft() {
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let mut c=ReaderConsole::new(true);
        c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory clear",&"A".repeat(64),Some("DELETE"),Instant::now());
        c.composer.remember("status".into());
        c.composer.put("draft");
        c.composer.key(KeyEvent::new(KeyCode::Char('r'),KeyModifiers::CONTROL),&[],&BTreeMap::new(),true);
        assert_eq!(c.key_owner(),KeyOwner::History);
        assert_eq!(c.composer.editor.text(),"");
        assert_eq!(c.esc_step(c.key_owner()),EscStep::Delegate);
        c.composer.key(KeyEvent::new(KeyCode::Esc,KeyModifiers::NONE),&[],&BTreeMap::new(),true);
        assert_eq!(c.composer.editor.text(),"draft");
        assert!(c.confirmation_card.is_some());
        c.composer.put("");
        assert_eq!(c.esc_step(c.key_owner()),EscStep::DismissPreview);
    }
    #[test]
    fn output_search_and_block_own_keys_before_prompt() {
        let mut c=ReaderConsole::new(false);
        c.hit.aux=Rect::new(0,0,80,16);
        c.output_log.push("result");
        let mut p=OutputPane::open(&c.output_log);
        p.start_search("");
        c.modal=Modal::Output(p);
        assert_eq!(c.key_owner(),KeyOwner::OutputSearch);
        assert!(!c.key_owner().composer());
        assert_eq!(c.esc_step(c.key_owner()),EscStep::Delegate);
        c.modal=Modal::Output(OutputPane::open(&c.output_log));
        assert_eq!(c.key_owner(),KeyOwner::Output);
        c.modal.output_mut().unwrap().key(crossterm::event::KeyEvent::new(crossterm::event::KeyCode::Enter,crossterm::event::KeyModifiers::NONE),8);
        assert_eq!(c.key_owner(),KeyOwner::BlockViewer);
    }
    #[test]
    fn roomy_console_has_grok_gutter_and_prompt_gap() {
        let mut console=ReaderConsole::new(false);
        console.welcome_visible=false;
        let area=Rect::new(0,0,100,24);
        let mut buf=ratatui::buffer::Buffer::empty(area);
        let plan=console.frame_plan(30);
        assert!(console.render_frame(&mut buf,area,plan).is_some());
        assert_eq!(console.hit.editor.x,5);
        assert_eq!(buf.cell((0,2)).unwrap().symbol()," ");
        assert_eq!(buf.cell((1,2)).unwrap().symbol(),if console.caps.ascii{"+"}else{"\u{256d}"});
        assert_eq!(buf.cell((1,1)).unwrap().symbol()," ");
        let narrow=Rect::new(0,0,39,12);
        let mut buf=ratatui::buffer::Buffer::empty(narrow);
        let plan=console.frame_plan(12);
        assert!(console.render_frame(&mut buf,narrow,plan).is_some());
        assert_eq!(console.hit.editor.x,4);
        assert_eq!(buf.cell((0,1)).unwrap().symbol(),if console.caps.ascii{"+"}else{"\u{256d}"});
    }
    #[test]
    fn frame_render_uses_actual_geometry_and_clears_hidden_targets() {
        let mut console=ReaderConsole::new(false);
        let area=Rect::new(3,7,100,24);
        let mut buf=ratatui::buffer::Buffer::empty(area);
        let plan=console.frame_plan(area.height);
        assert!(console.render_frame(&mut buf,area,plan).is_some());
        assert!(console.hit.editor.height>0);
        let text=(area.y..area.bottom()).flat_map(|y|(area.x..area.right()).map(move |x|(x,y))).map(|pos|buf.cell(pos).unwrap().symbol()).collect::<String>();
        assert!(text.contains("LLRPCSharp V3"));
        let narrow=Rect::new(0,0,10,3);
        let mut buf=ratatui::buffer::Buffer::empty(narrow);
        let plan=console.frame_plan(narrow.height);
        assert!(console.render_frame(&mut buf,narrow,plan).is_none());
        assert_eq!(console.hit.editor,Rect::default());
        assert_eq!(console.hit.aux,Rect::default());
    }
    #[test]
    fn fullscreen_close_target_consumes_click_and_preserves_draft(){
        use crossterm::event::{MouseEvent,KeyModifiers};
        let mut c=ReaderConsole::new(true);
        c.session_fullscreen=true;
        c.welcome_visible=false;
        c.composer.put("unfinished draft");
        c.modal=Modal::Help(Default::default());
        let area=Rect::new(0,0,100,32);
        c.render_agent(&mut ratatui::buffer::Buffer::empty(area),area);
        let close=c.hit.dialog_close.unwrap();
        let click=Event::Mouse(MouseEvent{kind:MouseEventKind::Down(MouseButton::Left),column:close.x,row:close.y,modifiers:KeyModifiers::NONE});
        assert_eq!(c.close_dialog_click(&click),Some(false));
        assert!(!c.modal.active());
        assert_eq!(c.composer.editor.text(),"unfinished draft");
        c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
        c.render_agent(&mut ratatui::buffer::Buffer::empty(area),area);
        let close=c.hit.dialog_close.unwrap();
        let click=Event::Mouse(MouseEvent{kind:MouseEventKind::Down(MouseButton::Left),column:close.x,row:close.y,modifiers:KeyModifiers::NONE});
        assert_eq!(c.close_dialog_click(&click),Some(true));
        assert!(c.confirmation_card.is_none());
        assert_eq!(c.composer.editor.text(),"unfinished draft");
    }
    #[test]
    fn dashboard_overlays_draft_without_exposing_background_targets(){
        let mut c=ReaderConsole::new(false);
        c.session_fullscreen=true;c.ready=true;c.welcome_visible=false;
        c.composer.put("unfinished draft");
        let screen=Rect::new(0,0,112,34);
        let mut buf=ratatui::buffer::Buffer::empty(screen);
        c.caps.alternate=true;
        c.render_agent(&mut buf,screen);
        assert_eq!(c.hit.dashboard.unwrap().width,11);
        c.live_monitor=Some(LiveMonitor::new_dashboard(false));
        c.owned_screen=true;
        c.render_fullscreen(&mut buf,screen);
        assert!(c.hit.dashboard.is_none()&&c.hit.dialog_close.is_some());
        assert!(c.hit.output.width<screen.width&&c.hit.output.x>10);
        assert_eq!(c.hit.editor,Rect::default());
        assert_eq!(c.composer.editor.text(),"unfinished draft");
        assert!(c.pending.is_empty());
    }
    #[test]
    fn state_guidance_shares_the_activity_slot_without_moving_the_prompt(){
        let mut c=ReaderConsole::new(true);
        c.session_fullscreen=true;c.ready=true;
        let a=Rect::new(0,0,100,32);
        let render=|c:&mut ReaderConsole|{
            let mut buf=ratatui::buffer::Buffer::empty(a);
            c.render_agent(&mut buf,a);
            let text=buf.content().iter().map(|v|v.symbol()).collect::<String>();
            (c.hit.editor,text.contains("Tip: "))
        };
        let (editor,visible)=render(&mut c);
        assert!(visible);
        c.composer.put("status");
        assert_eq!(render(&mut c),(editor,false));
        c.composer.put("");
        assert!(c.prompt_tip().unwrap().contains("connect <host>"));
        c.endpoint="reader:5084".into();c.reader_changed(true);
        assert!(c.prompt_tip().unwrap().contains("inventory get"));
        c.guidance=None;
        assert_eq!(render(&mut c),(editor,false));
        c.inventory_running=true;
        assert!(c.prompt_tip().unwrap().contains("inventory stop"));
        c.pending.insert(7);
        assert_eq!(c.prompt_tip(),None);
        c.pending.clear();c.inventory_running=false;
        c.endpoint.clear();c.reader_changed(false);
        assert_eq!(render(&mut c),(editor,true));
    }
    #[test]
    fn fullscreen_prompt_stays_when_a_dialog_opens(){
        let mut c=ReaderConsole::new(false);
        c.session_fullscreen=true;
        c.welcome_visible=false;
        c.ready=true;
        let area=Rect::new(0,0,100,32);
        let mut buf=ratatui::buffer::Buffer::empty(area);
        assert!(c.render_agent(&mut buf,area).is_some());
        let prompt=c.hit.editor;
        assert!(prompt.height>0);
        assert!(prompt.y+prompt.height+1>=area.height.saturating_sub(4));
        c.output_log.push("command result");
        c.render_agent(&mut buf,area);
        let mut text=String::new();
        for y in area.y..area.bottom(){for x in area.x..area.right(){text.push_str(buf.cell((x,y)).unwrap().symbol());}}
        assert!(text.contains("command result"));
        c.modal=Modal::Help(Default::default());
        c.render_agent(&mut buf,area);
        assert_eq!(c.hit.editor,prompt);
        assert!(c.hit.aux.width>=24&&c.hit.aux.height>=2);
        assert!(c.hit.aux.y>0&&c.hit.aux.bottom()<area.bottom());
        text.clear();
        for y in area.y..area.bottom(){for x in area.x..area.right(){text.push_str(buf.cell((x,y)).unwrap().symbol());}}
        assert!(text.contains("Keyboard shortcuts"));
        assert_eq!(c.key_owner(),KeyOwner::Help);
        assert!(text.contains("Esc close"));
        assert!(!text.contains("Resize terminal or press Esc"));
        let tiny=Rect::new(0,0,20,8);
        let mut buf=ratatui::buffer::Buffer::empty(tiny);
        c.render_agent(&mut buf,tiny);
        assert_eq!(c.hit.aux,Rect::default());
        assert_eq!(c.key_owner(),KeyOwner::HiddenModal);
    }
}
