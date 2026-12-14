//! LLRP application-level console controller. Terminal startup and transport helpers stay in main.
use super::*;
use ratatui::widgets::Widget;

use grok_ui::telemetry::{draw_telemetry,LiveMonitor,MonitorAction};

mod focus;
mod commands;
mod render;
mod host_events;
mod observation;
mod input;
#[cfg(test)]
mod tests;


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
    inventory: inventory_view::InventoryView,
    output_log: OutputLog,
    capture:crate::capture::Capture,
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
    show_tags: bool,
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
            inventory: Default::default(),
            output_log: OutputLog::default(),
            capture:Default::default(),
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
            show_tags: false,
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
        if self.sdk && self.endpoint.is_empty(){return Some(msg!(ConnectTip));}
        if self.inventory.running{return Some(msg!(RunningTip));}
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
                if self.apply_host_event(event,t)?{return Ok(());}
            }
            if self.capture.available{
                if let Some(hex)=self.live_monitor.as_mut().and_then(LiveMonitor::decode_request){
                    send(input,json!({"view":"decode","hex":hex}))?;
                }
            }
            if let Some(query)=self.capture.request(self.live_monitor.as_ref().is_some_and(LiveMonitor::is_diagnostics),Instant::now()){
                send(input,query)?;
            }
            if self.live_monitor.as_ref().is_some_and(|m|m.tags_open()&&!m.is_diagnostics()){
                if let Some(query)=self.inventory.tracked.request(Instant::now(),self.inventory.running){
                    send(input,query)?;
                }
            }
            if self.dirty { self.draw(t)?; }
            if !event::poll(Duration::from_millis(50))? { continue; }
            if self.handle_input(event::read()?,t,input)? { return Ok(()); }
        }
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
