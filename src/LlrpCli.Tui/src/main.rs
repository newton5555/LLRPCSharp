use std::{
    collections::{BTreeMap, BTreeSet},
    env,
    io::{self, BufReader, IsTerminal, Write},
    process::{Child, Stdio},
    sync::mpsc,
    thread,
    time::{Duration, Instant},
};
use crossterm::{
    event::{self, DisableBracketedPaste, EnableBracketedPaste, Event, KeyEventKind, EnableMouseCapture, DisableMouseCapture, MouseEventKind, MouseButton},
    execute,
    terminal::{disable_raw_mode, enable_raw_mode, EndSynchronizedUpdate},
};
use ratatui::{
    backend::CrosstermBackend,
    layout::{Constraint, Layout, Rect},
    style::{Color, Modifier, Style},
    
    widgets::{Paragraph, Row, Table, Wrap, StatefulWidgetRef},
    TerminalOptions, Viewport,
};
use serde_json::{json, Value};
use xai_ratatui_textarea::{TextArea, TextAreaState};
mod grok_ui;
mod protocol;
mod launcher;
use protocol::{HostEvent,ResultCode};
use grok_ui::{Theme, completion, prompt, history_panel, output_log::OutputLog, output_pane::{OutputPane,Route}, queue_pane::{CommandQueue,QueuePane,Route as QueueRoute}, shortcuts::{self,Global}, palette::{Palette,Outcome as PaletteOutcome}, modal::Modal, welcome, activity::{self,Activity}, composer::{Composer,Outcome}};
#[cfg(feature = "grok-inline")]
use xai_ratatui_inline::{emit_to_scrollback, with_synchronized_output, Terminal};
#[cfg(not(feature = "grok-inline"))]
use ratatui::{widgets::Widget, Terminal};

type Term = Terminal<CrosstermBackend<io::Stdout>>;
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
const MAX_MENU_ROWS: usize = completion::MAX_VISIBLE_ROWS as usize;
const MAX_COMMAND_CHARS: usize = 16384;
const MAX_TAG_ROWS: usize = 5;

#[derive(Clone, Debug, PartialEq, Eq)]
struct TagRow {
    epc: String,
    antenna: Option<u64>,
    reads: u64,
    rssi: Option<i64>,
}
fn tag_rows(value: &Value) -> Vec<TagRow> {
    value.as_array().into_iter().flatten().filter_map(|row| {
        let epc = row["epc"].as_str()?;
        if epc.is_empty() || epc.len() > 128 || !epc.bytes().all(|b| b.is_ascii_hexdigit()) { return None; }
        Some(TagRow {
            epc: epc.to_owned(),
            antenna: row["antenna"].as_u64(),
            reads: row["reads"].as_u64()?,
            rssi: row["rssi"].as_i64(),
        })
    }).take(MAX_TAG_ROWS).collect()
}
// Keep command editor and footer visible even on narrow-height terminals.
// Menu has priority over optional live telemetry.
fn view_rows(height: u16, matches: usize, tags: usize) -> (u16, u16) {
    let available = height.saturating_sub(5);
    let menu = (matches.min(MAX_MENU_ROWS) as u16).min(available);
    let rest = available.saturating_sub(menu);
    let table = if tags > 0 && rest >= 2 { (1 + tags.min(MAX_TAG_ROWS) as u16).min(rest) } else { 0 };
    (menu, table)
}

struct ChildGuard(Child);
impl ChildGuard {
    fn finish(&mut self, timeout:Duration)->io::Result<()> {
        // Closing stdin signals EOF, even on abnormal frontend exit.
        drop(self.0.stdin.take());
        let until=Instant::now()+timeout;
        loop{
            if let Some(status)=self.0.try_wait()?{
                return if status.success(){Ok(())}else{Err(io::Error::other(format!("Host exited with {status}")))};
            }
            if Instant::now()>=until{
                self.0.kill()?;
                self.0.wait()?;
                return Err(io::Error::other("Host did not exit gracefully; terminated"));
            }
            thread::sleep(Duration::from_millis(25));
        }
    }
}
impl Drop for ChildGuard {
    fn drop(&mut self) {
        if matches!(self.0.try_wait(),Ok(None)){
            let _=self.finish(Duration::from_secs(30));
        }
    }
}
struct RawGuard;
impl Drop for RawGuard {
    fn drop(&mut self) {
        let _ = execute!(io::stdout(), EndSynchronizedUpdate, DisableMouseCapture, DisableBracketedPaste, crossterm::cursor::Show);
        let _ = disable_raw_mode();
    }
}
fn editor(text: &str,theme:&Theme) -> TextArea {
    let mut e = TextArea::new();
    e.set_text(text);
    e.set_cursor(text.len());
    e.clear_history();

    e.selection_style = theme.selection_overlay();
    e.scrollbar_track_style = Style::default().bg(theme.scrollbar_bg);
    e.scrollbar_thumb_style = Style::default().fg(theme.gray_dim).bg(theme.scrollbar_bg);
    e
}
#[cfg(test)]
fn candidates<'a>(commands: &'a [String], text: &str) -> Vec<&'a str> {
    let prefix = text.to_ascii_lowercase();
    commands.iter().filter(|s| s.to_ascii_lowercase().starts_with(&prefix) && !s.eq_ignore_ascii_case(text)).map(String::as_str).collect()
}
#[cfg(test)]
fn scroll_offset(count: usize, selected: usize, visible: usize) -> usize {
    selected.saturating_sub(visible / 2).min(count.saturating_sub(visible))
}
fn clean_history(text: &str) -> String {
    text.replace("\r\n", "\n").chars().map(|c| if c.is_control() && c != '\n' { ' ' } else { c }).collect()
}
fn clean_paste(text: &str) -> String {
    text.chars().map(|c| if c.is_control() { ' ' } else { c }).collect()
}
#[cfg(feature = "grok-inline")]
fn history(t: &mut Term, log: &mut OutputLog, theme:&Theme, text: &str, color: Color) -> io::Result<()> {
    log.push(&clean_history(text));
    t.autoresize()?;
    let clean = clean_history(text).replace('\n', "\r\n");
    let fg=grok_ui::theme_manager::history_color(theme,color);
    let line = format!("{}{clean}\x1b[0m",crossterm::style::SetForegroundColor(fg.into()));
    with_synchronized_output(t, |terminal| emit_to_scrollback(terminal, &line))
}
#[cfg(not(feature = "grok-inline"))]
fn history(t: &mut Term, log: &mut OutputLog, theme:&Theme, text: &str, color: Color) -> io::Result<()> {
    log.push(&clean_history(text));
    for line in clean_history(text).split('\n') {
        t.insert_before(1, |buf| Paragraph::new(line).style(Style::default().fg(grok_ui::theme_manager::history_color(theme,color))).render(buf.area, buf))?;
    }
    Ok(())
}
fn main() -> Result<()> {
    let Some(options)=launcher::parse(env::args_os().skip(1)).map_err(io::Error::other)? else {
        println!("{}",launcher::USAGE);
        return Ok(());
    };
    let sdk=options.sdk;
    let host=launcher::resolve_host(&env::current_exe()?,options.host.as_deref())?;
    if !io::stdin().is_terminal() || !io::stdout().is_terminal() {
        return Err("Interactive terminal required; existing CLI handles redirected output".into());
    }
    let mut command=launcher::command(&host,sdk);
    let mut child=ChildGuard(command.stdin(Stdio::piped()).stdout(Stdio::piped()).stderr(Stdio::piped())
        .spawn().map_err(|e|io::Error::other(format!("Could not start Host {}: {e}",host.display())))?);
    // Drain diagnostics without allowing the child to write over the inline UI.
    let stderr=child.0.stderr.take().ok_or("missing child stderr")?;
    let diagnostics=std::sync::Arc::new(std::sync::Mutex::new(Vec::<u8>::new()));
    let capture=diagnostics.clone();
    thread::spawn(move||{
        use std::io::Read;
        let mut reader=BufReader::new(stderr);
        let mut chunk=[0u8;1024];
        while let Ok(n)=reader.read(&mut chunk){
            if n==0{break;}
            if let Ok(mut bytes)=capture.lock(){
                bytes.extend_from_slice(&chunk[..n]);
                let excess=bytes.len().saturating_sub(8192);
                bytes.drain(..excess);
            }
        }
    });
    let mut input = child.0.stdin.take().ok_or("missing child stdin")?;
    let output = child.0.stdout.take().ok_or("missing child stdout")?;
    let (tx, rx) = mpsc::sync_channel::<io::Result<HostEvent>>(256);
    thread::spawn(move || {
        let mut reader=BufReader::new(output);
        loop{
            match protocol::read_event(&mut reader){
                Ok(Some(event))=>if tx.send(Ok(event)).is_err(){return;},
                Ok(None)=>return,
                Err(e)=>{let _=tx.send(Err(e));return;}
            }
        }
    });
    println!("LLRPCSharp V3 / INLINE LAB ({}) [{}]", if sdk {"SDK, connect explicitly"} else {"simulated, no device access"}, if cfg!(feature = "grok-inline") { "Grok inline" } else { "Ratatui inline" });
    enable_raw_mode()?;
    let raw = RawGuard;
    execute!(io::stdout(), EnableBracketedPaste)?;
    #[cfg(feature = "grok-inline")]
    let initial_height = crossterm::terminal::size()?.1.max(1).min(5);
    #[cfg(not(feature = "grok-inline"))]
    let initial_height = crossterm::terminal::size()?.1.max(1).min(12);
    let mut terminal = Terminal::with_options(CrosstermBackend::new(io::stdout()), TerminalOptions { viewport: Viewport::Inline(initial_height) })?;
    let result = run(&mut terminal, &mut input, &rx, sdk);
    drop(input);
    drop(rx);
    let _ = terminal.clear();
    let _ = terminal.show_cursor();
    drop(terminal);
    drop(raw);
    let cleanup=child.finish(Duration::from_secs(30));
    println!("LLRP prototype exited.");
    if result.is_err()||cleanup.is_err(){
        if let Ok(bytes)=diagnostics.lock(){
            if !bytes.is_empty(){eprintln!("Host diagnostic: {}",clean_history(&String::from_utf8_lossy(&bytes)));}
        }
    }
    result?;
    cleanup?;
    Ok(())
}
fn send(input: &mut impl Write, message: Value) -> io::Result<()> {
    writeln!(input, "{message}")?;
    input.flush()
}
fn request(input: &mut impl Write, id: &mut u64, command: &str) -> io::Result<u64> {
    *id = id.checked_add(1).filter(|v|*v<=i64::MAX as u64).ok_or_else(||io::Error::other("Request ID exhausted"))?;
    send(input, json!({"id":*id,"command":command}))?;
    Ok(*id)
}
fn run(t: &mut Term, input: &mut impl Write, rx: &mpsc::Receiver<io::Result<HostEvent>>, sdk: bool) -> Result<()> {
    let mut output_log=OutputLog::default();
    let mut modal=Modal::default();
    let mut last_output_area=Rect::default();
    let mut commands = Vec::new();
    let mut hints = BTreeMap::<String, String>::new();
    let mut themes=grok_ui::theme_manager::ThemeManager::from_env();
    let mut theme=themes.theme();
    let appearances=grok_ui::theme_manager::appearance_updates();
    let mut appearance=None;
    let mut composer = Composer::new(editor("",&theme));
    let mut editor_state = TextAreaState::default();

    let mut stats = if sdk {"SDK host starting..."} else {"SIM host starting..."}.to_string();
    let mut endpoint = String::new();
    let mut tags = Vec::<TagRow>::new();
    let mut show_tags = true;
    let mut request_id = 0u64;
    let mut running_monitor = false;
    let mut pending = BTreeSet::<u64>::new();
    let mut ready=false;
    let startup=Instant::now();
    let mut diagnostic = None;
    let mut activity:Option<Activity>=None;
    let mut queued=CommandQueue::default();
    let mut welcome_visible=true;
    let mut welcome_hovered=None;
    let mut welcome_menu=Vec::<Rect>::new();
    let mut last_aux_area=Rect::default();
    let mut cancel_hint:Option<Instant>=None;
    let mut stop_area:Option<Rect>=None;
    let mut exiting: Option<(u64, Instant)> = None;
    let mut dirty = true;
    let mut last_editor_area=Rect::default();
    let mut last_menu_area=Rect::default();
    let mut last_history_area=Rect::default();
    let mut mouse_captured=false;
    loop {
        if !ready && startup.elapsed()>Duration::from_secs(15){return Err("Host hello timed out".into());}
        if let Ok(next)=appearances.try_recv(){if appearance!=next{appearance=next;dirty=true;}}
        let displayed_kind=modal.palette().and_then(|p|p.selected_theme()).unwrap_or(themes.kind);
        let next_theme=themes.preview(displayed_kind,appearance);
        if theme!=next_theme{
            theme=next_theme;
            composer.editor.selection_style=theme.selection_overlay();
            composer.editor.scrollbar_track_style=Style::default().bg(theme.scrollbar_bg);
            composer.editor.scrollbar_thumb_style=Style::default().fg(theme.gray_dim).bg(theme.scrollbar_bg);
            dirty=true;
        }
        if composer.poll(){dirty=true;}
        if modal.output_mut().is_some_and(|p|p.poll()){dirty=true;}
        if activity.is_some(){dirty=true;}
        if cancel_hint.is_some_and(|at|at.elapsed()>Duration::from_secs(3)){cancel_hint=None;dirty=true;}
        if exiting.is_some_and(|(_, at)| at.elapsed() > Duration::from_secs(30)) {
            return Err("C# host exit acknowledgement timed out".into());
        }
        for _ in 0..64 {
            let event = match rx.try_recv() {
                Ok(v) => v?,
                Err(mpsc::TryRecvError::Empty) => break,
                Err(mpsc::TryRecvError::Disconnected) => return Err("C# host disconnected".into()),
            };
            if !ready && !matches!(event,HostEvent::Hello{..}){return Err("Host event before hello".into());}
            match event {
                HostEvent::Hello{protocol,simulated,commands:catalog,hints:descriptions} => {
                    if ready || protocol != protocol::VERSION || simulated != !sdk {return Err("Unexpected host protocol".into());}
                    if catalog.len()>1024 || catalog.iter().any(|c|c.is_empty()||c.len()>1024||c.chars().any(char::is_control)){
                        return Err("Invalid host command catalog".into());
                    }
                    commands=catalog;hints=descriptions;ready=true;
                    stats=if sdk {"SDK inventory idle"} else {"SIM inventory idle"}.to_string();
                    if let Some(p)=modal.palette_mut(){p.sync_catalog(&commands,&hints);}
                }
                HostEvent::Inventory{running,total,unique,rate,tags:rows,untracked,dropped}=>{
                    stats=format!("{} | {} | tags {unique} | reads {total} | {rate}/s",if sdk{"SDK"}else{"SIM"},if running{"running"}else{"stopped"});
                    if untracked>0||dropped>0{stats.push_str(&format!(" | untracked {untracked} / dropped {dropped}"));}
                    tags=tag_rows(&rows);
                }
                HostEvent::Connection{connected,endpoint:address}=>{endpoint=if connected{clean_paste(&address)}else{String::new()};}
                HostEvent::Monitor{frames}=>running_monitor=frames,
                HostEvent::Started{id,text,cancellable}=>{
                    if !pending.contains(&id){return Err("Unmatched host start".into());}
                    if sdk{
                        if let Some(a)=activity.as_mut().filter(|a|a.id==id){a.cancellable=cancellable;}
                    }else{
                        diagnostic=Some(id);
                        activity=Some(Activity::new(id,"diagnostic".into(),cancellable));
                        history(t,&mut output_log,&theme,&text,Color::Cyan)?;
                    }
                }
                HostEvent::Result{id,code,text,data}=>{
                    if !pending.remove(&id){return Err("Unmatched or duplicate host result".into());}
                    if diagnostic==Some(id){diagnostic=None;}
                    if activity.as_ref().is_some_and(|a|a.id==id){activity=None;cancel_hint=None;}
                    let ok=code==ResultCode::Ok;
                    let color=if !ok&&code!=ResultCode::Cancelled{Color::Red}else{Color::Cyan};
                    let message=if ok || matches!(&data,Some(protocol::ResultData::SettingsValidation{..}|protocol::ResultData::ConfigurationMutation{..}|protocol::ResultData::GpioMutation{..})){data.map_or(text,|d|d.status_text())}else{text};
                    history(t,&mut output_log,&theme,&message,color)?;
                    if sdk&&!ok&&!queued.is_empty(){queued.clear();modal.close_queue();history(t,&mut output_log,&theme,"Queued commands discarded after unsuccessful operation.",Color::Cyan)?;}
                    if exiting.is_some_and(|(expected,_)|expected==id){
                        if ok{return Ok(());}
                        exiting=None;
                    }
                }
                HostEvent::Notice{text}|HostEvent::Frame{text}=>{history(t,&mut output_log,&theme,&text,Color::Cyan)?;}
                HostEvent::Error{text}=>{history(t,&mut output_log,&theme,&text,Color::Red)?;}
                HostEvent::ProtocolError{text}=>{return Err(format!("Host protocol error: {}",clean_history(&text)).into());}
            }
            dirty = true;
        }
        if ready && sdk && activity.is_none() && exiting.is_none() && modal.queue().is_none_or(|p|!p.editing()){
            if let Some(text)=queued.pop_front(){
                history(t, &mut output_log, &theme, &format!("{}{}",grok_ui::prompt_arrow(),text),Color::White)?;
                let id=request(input,&mut request_id,&text)?;
                if text.eq_ignore_ascii_case("exit"){exiting=Some((id,Instant::now()));queued.clear();}
                pending.insert(id);
                if let Some(p)=modal.queue_mut(){p.sync(&queued);}
                activity=Some(Activity::new(id,text,false));
                dirty=true;
            }
        }
        if dirty {
            // Capture only while an overlay is open (or explicitly enabled); preserve native terminal selection/scrollback otherwise.
            let capture=welcome_visible || env::var_os("LLRP_TUI_MOUSE").is_some() || composer.history.is_active() || composer.suggestions.dropdown.open || modal.active() || activity.as_ref().is_some_and(|a|a.cancellable);
            if capture!=mouse_captured {
                if capture{execute!(io::stdout(),EnableMouseCapture)?;}else{execute!(io::stdout(),DisableMouseCapture)?;}
                mouse_captured=capture;
            }
            stop_area=None;
            welcome_menu.clear();
            last_output_area=Rect::default();
            last_aux_area=Rect::default();
            last_editor_area=Rect::default();
            last_menu_area=Rect::default();
            last_history_area=Rect::default();
            let e=&composer.editor;
            let dropdown=&composer.suggestions.dropdown;
            let matches=if dropdown.open {dropdown.items.len()} else {0};
            let history_height=history_panel::desired(&composer.history);
            let show_welcome=welcome_visible && !modal.active() && !composer.history.is_active() && !composer.suggestions.dropdown.open;
            let output_height=if modal.palette().is_some(){14}else if modal.output().is_some_and(|p|p.viewing_block()){16}else if modal.output().is_some(){10}else if modal.help().is_some(){14}else if let Some(p)=modal.queue(){p.height(queued.len())}else if show_welcome{8}else{0};
            let activity_height=u16::from(activity.is_some());
            #[cfg(feature = "grok-inline")]
            {
                t.autoresize()?;
                let size = t.size()?;
                let available = size.height.saturating_sub(1).max(1);
                let edit_extra = e.desired_height(size.width.saturating_sub(5).max(1)).saturating_sub(1).min(4).min(available.saturating_sub(5));
                let output_rows=output_height.min(available.saturating_sub(5+edit_extra+activity_height));
                let history_rows=history_height.min(available.saturating_sub(5+edit_extra+activity_height+output_rows));
                let (menu, table) = view_rows(available.saturating_sub(edit_extra+history_rows+activity_height+output_rows), matches, if show_tags { tags.len() } else { 0 });
                let desired = (5 + edit_extra + menu + table+history_rows+activity_height+output_rows).min(available);
                if desired != t.viewport_area().height { t.set_viewport_height(desired)?; }
            }
            t.draw(|f| {
                let area = f.area();
                f.buffer_mut().set_style(area,theme.primary().bg(theme.bg_base));
                if area.height < 5 || area.width < 12 {
                    f.render_widget(Paragraph::new("Resize terminal"), area);
                    return;
                }
                let edit_extra = e.desired_height(area.width.saturating_sub(5).max(1)).saturating_sub(1).min(4).min(area.height.saturating_sub(5));
                let output_rows=output_height.min(area.height.saturating_sub(5+edit_extra+activity_height));
                let history_rows=history_height.min(area.height.saturating_sub(5+edit_extra+activity_height+output_rows));
                let (menu_height, table_height) = view_rows(area.height.saturating_sub(edit_extra+history_rows+activity_height+output_rows), matches, if show_tags { tags.len() } else { 0 });
                let rows = Layout::vertical([Constraint::Length(output_rows),Constraint::Length(1), Constraint::Length(table_height), Constraint::Length(history_rows), Constraint::Length(activity_height.min(area.height.saturating_sub(5+edit_extra))), Constraint::Length(3+edit_extra), Constraint::Length(menu_height), Constraint::Min(1)]).split(area);
                last_output_area=if modal.output().is_some(){rows[0]}else{Rect::default()};
                last_aux_area=rows[0];
                let status = format!("{stats}{}{}{}", if endpoint.is_empty() { String::new() } else { format!(" | {endpoint}") }, if running_monitor {" | frames ON"} else {""}, if diagnostic.is_some() {" | diagnostic running"} else {""});
                f.render_widget(Paragraph::new(status).style(theme.muted()), rows[1]);
                if table_height > 0 {
                    let table_rows = tags.iter().take(table_height.saturating_sub(1) as usize).map(|tag|
                        Row::new([tag.epc.clone(), tag.antenna.map_or("-".into(), |v| v.to_string()), tag.reads.to_string(), tag.rssi.map_or("-".into(), |v| v.to_string())]));
                    let table = Table::new(table_rows, [Constraint::Min(12), Constraint::Length(7), Constraint::Length(8), Constraint::Length(8)])
                        .header(Row::new(["EPC (sample)", "Ant", "Reads", "RSSI"]).style(Style::default().fg(theme.text_secondary).add_modifier(Modifier::BOLD)))
                        .column_spacing(1);
                    f.render_widget(table, rows[2]);
                }
                // Grok prompt chrome and real Grok textarea, with native cursor.
                let ta = prompt::text_area(rows[5]);
                last_editor_area=ta;
                last_menu_area=rows[6];
                last_history_area=history_panel::items_area(rows[3]);
                let info = if sdk { "LLRP SDK" } else { "simulation" };
                let title = if endpoint.is_empty() { "LLRPCSharp" } else { endpoint.as_str() };
                let cursor = {
                    let buf = f.buffer_mut();
                    if show_welcome{welcome_menu=welcome::draw(buf,rows[0],&theme,sdk,welcome_hovered);}
                    let output_cursor=if !modal.usable(rows[0]){None}else if let Some(p)=modal.palette_mut(){p.draw(buf,rows[0],&theme)}else if let Some(offset)=modal.help(){shortcuts::draw_help(buf,rows[0],offset,&theme);None}else if let Some(p)=modal.queue_mut(){p.draw(buf,rows[0],&queued,&theme)}else{modal.output_mut().and_then(|p|p.draw(buf,rows[0],&theme))};
                    history_panel::render(buf,rows[3],&composer.history,&theme);
                    if let Some(a)=activity.as_ref(){stop_area=activity::draw(buf,rows[4],a,queued.len(),&theme);}
                    prompt::draw_chrome(buf, rows[5], title, info, &theme, !modal.active());
                    if composer.history.is_active() && !composer.history.is_browse(){
                        buf.set_string(rows[5].x+2,rows[5].y+1,"? ",theme.primary().bg(theme.bg_base));
                    }
                    e.render_ref(ta, buf, &mut editor_state);
                    let cursor = e.cursor_pos_with_state(ta, editor_state);
                    if !composer.history.is_active() && e.cursor() == e.text().len() {
                        if let (Some(pos), Some(suffix)) = (cursor, composer.suggestions.ghost_text()) {
                            prompt::draw_ghost(buf, ta, pos, suffix, &theme);
                        }
                    }
                    completion::render_dropdown(buf, rows[6], dropdown, &theme);
                    if modal.active(){output_cursor}else{cursor}
                };
                if let Some((x,y)) = cursor { f.set_cursor_position((x,y)); }
                let dynamic_footer;
                let footer = if exiting.is_some() {"Closing session..."} else if cancel_hint.is_some() {if activity.as_ref().is_some_and(|a|a.cancellable){"Press Ctrl+C to cancel"}else{"Waiting for device operation to finish safely"}} else if !modal.usable(last_aux_area) {"Resize terminal or press Esc to close panel"} else if modal.palette().is_some_and(|p|p.is_theme()) {"Up/Down preview | Enter apply | Esc restore"} else if modal.palette().is_some() {"Type to filter | Enter insert | Esc close"} else if modal.help().is_some() {"Up/Down scroll | Esc close"} else if modal.queue().is_some_and(|p|p.editing()) {"Enter save | Esc discard edit"} else if modal.queue().is_some() {dynamic_footer=shortcuts::footer(&[grok_ui::action_registry::When::QueueFocused]);dynamic_footer.as_str()} else if modal.output().is_some_and(|p|p.viewing_block()) {"j/k nav | / search | f filter | v select | y copy | w wrap | Esc/q close"} else if modal.output().is_some() {"Enter view | Tab prompt | Up/Down navigate | Ctrl+F find | n/N next/prev | Esc close"} else {use grok_ui::action_registry::When;
                    dynamic_footer=if composer.editor.text().is_empty(){shortcuts::footer(&[When::PromptEmpty,When::PromptFocused,When::Always])}else{shortcuts::footer(&[When::PromptFocused,When::Always])};
                    dynamic_footer.as_str()};
                f.render_widget(Paragraph::new(footer).style(theme.muted()).wrap(Wrap { trim: true }), rows[7]);
            })?;
            dirty = false;
        }
        if !event::poll(Duration::from_millis(50))? { continue; }
        let ev = event::read()?;
        if matches!(ev,Event::Resize(..)){dirty=true;continue;}
        if matches!(&ev,Event::Key(k) if k.kind==KeyEventKind::Release){continue;}
        if exiting.is_some() { continue; }
        let cancel_key=matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::Char('c') && k.modifiers==crossterm::event::KeyModifiers::CONTROL && k.kind!=KeyEventKind::Release);
        if cancel_key && activity.is_some(){modal.close();dirty=true;}
        // The explicit stop control must work even while a picker owns input.
        if matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left) && stop_area.is_some_and(|a|a.contains((m.column,m.row).into()))){
            if let Some(a)=activity.as_mut().filter(|a|a.cancellable&&!a.cancelling){
                send(input,json!({"cancel":a.id}))?;
                a.cancelling=true;queued.clear();modal.close();dirty=true;continue;
            }
        }
        // A hidden/clipped modal must never accept an invisible selection.
        if !modal.usable(last_aux_area){
            if matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::Esc && k.modifiers.is_empty()){
                modal.close();dirty=true;
            }
            continue;
        }
        if modal.palette().is_some() && matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left) && last_editor_area.contains((m.column,m.row).into())){
            modal.close();dirty=true;continue;
        }
        if let Some(p)=modal.palette_mut(){
            match p.handle(&ev){
                PaletteOutcome::Stay=>{},
                PaletteOutcome::Close=>{modal.close();},
                PaletteOutcome::Choose(text)=>{
                    welcome_visible=false;
                    if p.is_theme(){
                        let message=match themes.change(&text){
                            Ok(())=>match grok_ui::theme_manager::persist(themes.kind){Ok(())=>format!("Theme: {}",themes.kind.display_name()),Err(e)=>e},
                            Err(e)=>e,
                        };
                        history(t,&mut output_log,&theme,&message,Color::Cyan)?;
                        modal.close();dirty=true;continue;
                    }
                    composer.put(&text);
                    editor_state=TextAreaState::default();
                    modal.close();
                }
            }
            dirty=true;
            continue;
        }
        match ev {
            Event::Resize(..) => { dirty = true; }
            Event::Paste(s) => {
                if modal.help().is_some(){continue;}if let Some(p)=modal.queue_mut(){p.paste(&s);dirty=true;continue;}
                if let Some(p)=modal.output_mut(){if p.paste(&s)||p.viewing_block(){dirty=true;continue;}modal.close();}
                let room=MAX_COMMAND_CHARS.saturating_sub(composer.editor.text().chars().count());
                composer.paste(&clean_paste(&s).chars().take(room).collect::<String>(),&commands,&hints);
                dirty=true;
            }
            Event::Mouse(m) => {
                let pos=(m.column,m.row);
                let inside=|a:Rect| pos.0>=a.x && pos.0<a.right() && pos.1>=a.y && pos.1<a.bottom();
                if let Some(index)=welcome_menu.iter().position(|a|inside(*a)){
                    welcome_hovered=Some(index);
                    if m.kind==MouseEventKind::Down(MouseButton::Left){
                        match index{
                            0=>{modal.open(Modal::Palette(Palette::new(&commands,&hints)),&mut composer);},
                            1=>{composer.key(crossterm::event::KeyEvent::new(crossterm::event::KeyCode::Char('r'),crossterm::event::KeyModifiers::CONTROL),&commands,&hints,true);},
                            2=>{modal.open(Modal::Help(0),&mut composer);},
                            _=>{},
                        }
                    }
                    dirty=true;continue;
                }else if welcome_hovered.take().is_some(){dirty=true;}
                if inside(last_aux_area) && modal.queue().is_some(){modal.queue_mut().unwrap().mouse(m,&queued);dirty=true;continue;}
                if (modal.queue().is_some() || modal.help().is_some()) && inside(last_editor_area) && m.kind==MouseEventKind::Down(MouseButton::Left){if modal.queue().is_some_and(|p|p.editing()){continue;}modal.close();}
                if modal.output().is_some() && inside(last_editor_area) && m.kind==MouseEventKind::Down(MouseButton::Left){modal.close();}
                if inside(last_output_area) && modal.output().is_some(){
                    if let Some(p)=modal.output_mut(){p.mouse(m,last_output_area);}
                } else if composer.history.is_active() && inside(last_history_area){
                    let start=history_panel::offset(&composer.history,last_history_area.height as usize);
                    let idx=start+(m.row-last_history_area.y) as usize;
                    composer.history.set_hovered(Some(idx));
                    match m.kind{
                        MouseEventKind::Down(MouseButton::Left)=>{if composer.history.select_hovered(){composer.accept_history();}},
                        MouseEventKind::ScrollUp=>composer.move_history(-1),
                        MouseEventKind::ScrollDown=>composer.move_history(1),
                        _=>{},
                    }
                } else if composer.suggestions.dropdown.open && inside(last_menu_area){
                    let dd=&mut composer.suggestions.dropdown;
                    let visible=last_menu_area.height as usize;
                    let start=dd.selected.saturating_sub(visible/2).min(dd.items.len().saturating_sub(visible));
                    let idx=start+(m.row-last_menu_area.y) as usize;
                    dd.hovered=(idx<dd.items.len()).then_some(idx);
                    match m.kind{
                        MouseEventKind::Down(MouseButton::Left) if idx<dd.items.len()=>{dd.selected=idx;grok_ui::command_suggestions::accept(&mut composer.suggestions,&mut composer.editor);},
                        MouseEventKind::ScrollUp=>dd.scroll_selection(-1),
                        MouseEventKind::ScrollDown=>dd.scroll_selection(1),
                        _=>{},
                    }
                } else if !modal.active() && inside(last_editor_area){
                    let old=composer.editor.cursor();
                    composer.editor.handle_mouse(m,last_editor_area,editor_state);
                    if composer.editor.cursor()!=old{composer.suggestions.invalidate_draft();}
                }else{
                    composer.suggestions.dropdown.hovered=None;
                    composer.history.set_hovered(None);
                }
                dirty=true;
            }
            Event::Key(k) if k.kind != KeyEventKind::Release => {
                use crossterm::event::{KeyCode,KeyModifiers};
                if let Some(offset)=modal.help_mut(){
                    match k.code{
                        KeyCode::Esc=>modal.close(),
                        KeyCode::Up=>*offset=offset.saturating_sub(1),
                        KeyCode::Down=>*offset=(*offset+1).min(shortcuts::help_len().saturating_sub(1)),
                        KeyCode::PageUp=>*offset=offset.saturating_sub(8),
                        KeyCode::PageDown=>*offset=(*offset+8).min(shortcuts::help_len().saturating_sub(1)),
                        _=>{if shortcuts::global(k)==Some(Global::Help){modal.close();}}
                    }
                    dirty=true;continue;
                }
                if modal.queue().is_some_and(|p|p.editing()){
                    modal.queue_mut().unwrap().key(k,&mut queued);dirty=true;continue;
                }
                // Search editing gets first refusal: '?' is a regex quantifier, not a palette shortcut here.
                let cancelling=k.code==KeyCode::Char('c') && k.modifiers==KeyModifiers::CONTROL && activity.is_some();
                if !cancelling && modal.output().is_some_and(|p|p.search_composing()||p.viewing_block()){
                    if let Some(p)=modal.output_mut(){p.key(k,last_output_area.height.saturating_sub(2) as usize);}
                    dirty=true;continue;
                }
                let global=shortcuts::global_for(k,!modal.active()&&composer.editor.text().is_empty(),modal.output().is_some(),composer.history.is_active()||composer.suggestions.dropdown.open);
                if let Some(action)=global{
                    match action{
                        Global::Palette=>{modal.open(Modal::Palette(Palette::new(&commands,&hints)),&mut composer);},
                        Global::Queue=>{if modal.queue().is_some(){modal.close();}else{modal.open(Modal::Queue(QueuePane::default()),&mut composer);}},
                        Global::Help=>{modal.open(Modal::Help(0),&mut composer);},
                        _=>{}
                    }
                    dirty=true;continue;
                }
                if let Some(p)=modal.queue_mut(){
                    if p.key(k,&mut queued)==QueueRoute::Close{modal.close_queue();}
                    dirty=true;continue;
                }
                if let Some(p)=modal.output_mut(){
                    match p.key(k,last_output_area.height.saturating_sub(2) as usize){Route::Consumed=>{dirty=true;continue;},Route::Prompt=>{modal.close();dirty=true;continue;},Route::Forward=>{modal.close();}}
                }
                use grok_ui::action_registry::{REGISTRY,ActionId as A,When};
                let overlay=composer.history.is_active()||composer.suggestions.dropdown.open;
                let action=if composer.editor.text().is_empty(){REGISTRY.bubble(&k,&[When::PromptEmpty,When::PromptFocused])}else{REGISTRY.lookup(&k,When::PromptFocused)};
                if !overlay && matches!(action,Some(A::FocusOutput|A::Find)){
                    let mut p=OutputPane::open(&output_log);if action==Some(A::Find){p.start_search("");}modal.open(Modal::Output(p),&mut composer);dirty=true;continue;
                }
                let top=match (composer.editor.cursor_pos_with_state(last_editor_area,editor_state),composer.editor.screen_position_of(0,last_editor_area,editor_state)){
                    (Some((_,a)),Some((_,b)))=>a==b,
                    _=>composer.editor.text().is_empty(),
                };
                if k.code==crossterm::event::KeyCode::Esc && k.modifiers.is_empty() && activity.is_some() && !composer.history.is_active() && !composer.suggestions.dropdown.open {cancel_hint=Some(Instant::now());dirty=true;continue;}
                match composer.key(k,&commands,&hints,top){
                    Outcome::ToggleTags=>show_tags=!show_tags,
                    Outcome::Submit(text)=>{
                        if !ready{composer.put(&text);dirty=true;continue;}
                        if text.encode_utf16().count()>MAX_COMMAND_CHARS || text.chars().any(char::is_control){
                            composer.put(&text);
                            history(t,&mut output_log,&theme,"Command too long or contains control characters; draft retained.",Color::Red)?;
                            dirty=true;continue;
                        }
                        welcome_visible=false;
                        if text=="/theme" || text=="/t" || text.starts_with("/theme ") || text.starts_with("/t "){
                            let name=text.split_once(' ').map_or("",|(_,n)|n.trim());
                            if name.is_empty(){modal.open(Modal::Palette(Palette::themes(themes)),&mut composer);dirty=true;continue;}
                            let message=match themes.change(name){
                                Ok(())=>match grok_ui::theme_manager::persist(themes.kind){Ok(())=>format!("Theme: {}",themes.kind.display_name()),Err(e)=>e},
                                Err(e)=>e,
                            };
                            history(t,&mut output_log,&theme,&message,Color::Cyan)?;
                            dirty=true;continue;
                        }
                        if text=="/commands"{modal.open(Modal::Palette(Palette::new(&commands,&hints)),&mut composer);dirty=true;continue;}
                        if text=="/queue"{modal.open(Modal::Queue(QueuePane::default()),&mut composer);dirty=true;continue;}
                        if text=="/keys"{modal.open(Modal::Help(0),&mut composer);dirty=true;continue;}
                        if text=="/find" || text.starts_with("/find "){let mut p=OutputPane::open(&output_log);p.start_search(text.strip_prefix("/find").unwrap_or("").trim());modal.open(Modal::Output(p),&mut composer);dirty=true;continue;}
                        if sdk{
                            if queued.len()>=16{composer.put(&text);history(t, &mut output_log, &theme, "Command queue is full; draft retained. Wait for current operation.",Color::Cyan)?;}
                            else{queued.push_back(text);}
                            editor_state=TextAreaState::default();dirty=true;continue;
                        }
                        history(t, &mut output_log, &theme, &format!("{}{}",grok_ui::prompt_arrow(),text),Color::White)?;
                        let id=request(input,&mut request_id,&text)?;
                        if text.eq_ignore_ascii_case("exit"){exiting=Some((id,Instant::now()));}pending.insert(id);
                        editor_state=TextAreaState::default();
                    },
                    Outcome::Cancel=>{
                        if let Some(a)=activity.as_mut(){
                            if !queued.is_empty(){queued.clear();modal.close_queue();history(t, &mut output_log, &theme, "Queued commands cleared.",Color::Cyan)?;}
                            if a.cancellable&&!a.cancelling{send(input,json!({"cancel":a.id}))?;a.cancelling=true;}else{cancel_hint=Some(Instant::now());}
                        }
                        else if running_monitor{let id=request(input,&mut request_id,"monitor none")?;pending.insert(id);}
                        else{history(t, &mut output_log, &theme, "No active diagnostic or frame monitor; use exit to close",Color::Cyan)?;}
                    },
                    Outcome::Exit=>{if !ready{return Ok(());}if sdk{queued.clear();modal.close_queue();queued.push_back("exit".into());}else{let id=request(input,&mut request_id,"exit")?;pending.insert(id);exiting=Some((id,Instant::now()));}},
                    Outcome::Changed|Outcome::Ignored=>{},
                }
                dirty=true;
            }
            _ => {}
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn completion_filters_and_omits_exact_match() {
        let commands = vec!["inventory start".to_string(), "inventory stop".to_string(), "status".to_string()];
        assert_eq!(candidates(&commands, "INVENTORY s"), vec!["inventory start", "inventory stop"]);
        assert!(candidates(&commands, "status").is_empty());
    }
    #[test]
    fn terminal_controls_are_removed_from_backend_output() {
        assert_eq!(clean_history("A\x1b[2J\r\nB"), "A [2J\nB");
        assert_eq!(clean_paste("a\x1b\nB"), "a  B");
    }
    #[test]
    fn completion_scroll_keeps_selection_visible() {
        for i in 0..20 { let start=scroll_offset(20,i,6); assert!(i>=start && i<start+6); }
        assert_eq!(scroll_offset(2,1,6),0);
    }
    #[test]
    fn telemetry_rows_are_validated_and_bounded() {
        let good = json!({"epc":"3008AB", "antenna":2, "reads":99, "rssi":-42});
        let bad = json!({"epc":"not hex", "antenna":2, "reads":99, "rssi":-42});
        let mut rows=vec![bad];
        rows.extend(std::iter::repeat_n(good, 12));
        let parsed=tag_rows(&json!(rows));
        assert_eq!(parsed.len(), MAX_TAG_ROWS);
        assert_eq!(parsed[0].rssi, Some(-42));
        assert_eq!(parsed[0].epc, "3008AB");
    }
    #[test]
    fn telemetry_never_displaces_editor() {
        assert_eq!(view_rows(20, 12, 5), (6, 6));
        assert_eq!(view_rows(9, 6, 5), (4, 0));
        assert_eq!(view_rows(7, 0, 5), (0, 2));
        assert_eq!(view_rows(4, 9, 5), (0, 0));
    }
}
