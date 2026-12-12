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
    layout::Rect,
    style::{Color, Style},
    
    widgets::{Paragraph, StatefulWidgetRef},
    TerminalOptions, Viewport,
};
use serde_json::{json, Value};
use xai_ratatui_textarea::{TextArea, TextAreaState};
mod grok_ui;
mod locale;
mod protocol;
mod result_layout;
mod parameter_completion;
mod launcher;
mod reader_console;
use reader_console::{run, AlternateGuard};
use protocol::{HostEvent,ResultCode};
use grok_ui::{Theme, completion, prompt, history_panel, output_log::OutputLog, output_pane::{OutputPane,Route}, shortcuts::{self,Global}, palette::{Palette,Outcome as PaletteOutcome,TagDraftKind}, modal::Modal, welcome, activity::{self,Activity}, composer::{Composer,Outcome}};
#[cfg(feature = "grok-inline")]
use xai_ratatui_inline::{emit_to_scrollback, with_synchronized_output, Terminal};
#[cfg(not(feature = "grok-inline"))]
use ratatui::{widgets::Widget, Terminal};

type Term = Terminal<CrosstermBackend<io::Stdout>>;
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;
use grok_ui::console_layout::TelemetryStatus;
#[cfg(test)]
use grok_ui::console_layout::ConsoleLayout;
const MAX_COMMAND_CHARS: usize = 16384;
const MAX_TAG_ROWS: usize = 5;
const MAX_TAG_SAMPLE: usize = 32;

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
    }).take(MAX_TAG_SAMPLE).collect()
}
fn hidden_selection(history:bool,history_rows:u16,dropdown:bool,menu_rows:u16)->bool{
    (history&&history_rows==0)||(dropdown&&menu_rows==0)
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
        let _ = execute!(io::stdout(), EndSynchronizedUpdate);
        let _ = execute!(io::stdout(), DisableMouseCapture);
        let _ = execute!(io::stdout(), DisableBracketedPaste);
        let _ = execute!(io::stdout(), crossterm::cursor::Show);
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
fn history(t:&mut Term,log:&mut OutputLog,theme:&Theme,text:&str,color:Color,native:bool)->io::Result<()>{
    history_block(t,log,theme,text,color,None,native)
}
fn history_block(t:&mut Term,log:&mut OutputLog,theme:&Theme,text:&str,color:Color,block:Option<result_layout::OutputBlock>,native:bool)->io::Result<()>{
    let clean=clean_history(text);
    let rows=block.as_ref().map(|b|b.inline_rows(t.size().map_or(80,|s|s.width as usize)));
    // Fail closed to the exact original text if width changed between renders.
    let rows=rows.filter(|rows|rows.iter().map(|r|r.text.as_str()).collect::<Vec<_>>().join("\n")==clean);
    let command=color==Color::White && (clean.starts_with(grok_ui::prompt_arrow())||clean.starts_with("> "));
    log.push_presented(&clean,block,rows.as_deref(),color,command);
    if native { emit_history(t,theme,&clean,color,rows.as_deref()) } else { Ok(()) }
}
/// Native scrollback uses the terminal's own background and palette, not
/// the TUI panel background. Respect NO_COLOR and leave text copyable.
fn native_role_style(theme:&Theme,color:Color,role:result_layout::Role)->Style{
    use result_layout::Role;
    let fg=if theme.accent_error==Color::Reset{Color::Reset}else{
        match role{
            Role::Error=>Color::Red,
            Role::Warning=>Color::Yellow,
            _=>grok_ui::theme_manager::history_color(theme,color),
        }
    };
    let style=Style::default().fg(fg);
    if role==Role::Heading||role==Role::Error||role==Role::Warning{style.add_modifier(ratatui::style::Modifier::BOLD)}else{style}
}
#[cfg(feature = "grok-inline")]
fn emit_history(t:&mut Term,theme:&Theme,text:&str,color:Color,rows:Option<&[result_layout::DetailRow]>)->io::Result<()>{
    t.autoresize()?;
    let line=if let Some(rows)=rows{
        use std::fmt::Write as _;
        use crossterm::style::{SetAttribute,Attribute,SetForegroundColor};
        let mut out=String::new();
        for (i,row) in rows.iter().enumerate(){
            if i>0{out.push_str("\r\n");}
            let style=native_role_style(theme,color,row.role);
            let _=write!(out,"{}",SetForegroundColor(style.fg.unwrap_or(Color::Reset).into()));
            if style.add_modifier.contains(ratatui::style::Modifier::BOLD){let _=write!(out,"{}",SetAttribute(Attribute::Bold));}
            out.push_str(&row.text);
            out.push_str("\x1b[0m");
        }
        out
    }else{
        let clean=text.replace('\n',"\r\n");
        let fg=grok_ui::theme_manager::history_color(theme,color);
        format!("{}{clean}\x1b[0m",crossterm::style::SetForegroundColor(fg.into()))
    };
    with_synchronized_output(t,|terminal|emit_to_scrollback(terminal,&line))
}
#[cfg(not(feature = "grok-inline"))]
fn emit_history(t:&mut Term,theme:&Theme,text:&str,color:Color,rows:Option<&[result_layout::DetailRow]>)->io::Result<()>{
    for (i,line) in text.split('\n').enumerate(){
        let role=rows.and_then(|r|r.get(i)).map_or(result_layout::Role::Plain,|r|r.role);
        t.insert_before(1,|buf|Paragraph::new(line).style(native_role_style(theme,color,role)).render(buf.area,buf))?;
    }
    Ok(())
}
#[cfg(test)]
#[test]
fn native_roles_use_terminal_palette_and_respect_no_color(){
    use result_layout::Role;
    use ratatui::style::Modifier;
    let theme=Theme::groknight();
    assert_eq!(native_role_style(&theme,Color::Cyan,Role::Warning).fg,Some(Color::Yellow));
    assert!(native_role_style(&theme,Color::Cyan,Role::Heading).add_modifier.contains(Modifier::BOLD));
    let mut none=theme;none.accent_error=Color::Reset;
    assert_eq!(native_role_style(&none,Color::Red,Role::Error).fg,Some(Color::Reset));
}
fn main() -> Result<()> {
    let Some(options)=launcher::parse(env::args_os().skip(1)).map_err(io::Error::other)? else {
        println!("{}",launcher::USAGE);
        return Ok(());
    };
    locale::initialize(options.language);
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
    let mut caps=grok_ui::terminal_caps::TerminalCaps::detect();
    // Share the alternate-screen guard with temporary viewers. Failed entry
    // must be rolled back before treating the terminal as inline-only.
    enable_raw_mode()?;
    let raw = RawGuard;
    let alt = if caps.alternate { AlternateGuard::enter()? } else { None };
    let fullscreen=alt.is_some();
    if !fullscreen { caps.alternate=false; }
    println!("LLRPCSharp V3 / Reader Console ({}) [{}]", if sdk {"SDK, connect explicitly"} else {"simulated, no device access"}, if fullscreen { "Grok fullscreen" } else if cfg!(feature = "grok-inline") { "Grok inline" } else { "Ratatui inline" });
    execute!(io::stdout(), EnableBracketedPaste)?;
    if fullscreen && caps.mouse && execute!(io::stdout(), EnableMouseCapture).is_err() {
        // A partial enable must be undone before using keyboard-only input.
        execute!(io::stdout(), DisableMouseCapture)?;
        caps.mouse=false;
    }
    #[cfg(feature = "grok-inline")]
    let initial_height = crossterm::terminal::size()?.1.max(1).min(5);
    #[cfg(not(feature = "grok-inline"))]
    let initial_height = crossterm::terminal::size()?.1.max(1).min(12);
    let viewport=if fullscreen { Viewport::Fullscreen } else { Viewport::Inline(initial_height) };
    let mut terminal = Terminal::with_options(CrosstermBackend::new(io::stdout()), TerminalOptions { viewport })?;
    if fullscreen { terminal.clear()?; }
    let result = run(&mut terminal, &mut input, &rx, sdk, fullscreen, caps);
    let farewell=result.as_ref().ok().and_then(|line|line.clone());
    drop(input);
    drop(rx);
    let _ = terminal.clear();
    let _ = terminal.show_cursor();
    drop(terminal);
    drop(alt);
    drop(raw);
    let cleanup=child.finish(Duration::from_secs(30));
    // The alternate screen is gone. Inline left this line in native scrollback; print the same sentence here.
    if let Some(line)=farewell{
        for part in line.split('\n'){println!("{}",part.trim_end_matches('\r'));}
    }
    println!("LLRP console exited.");
    let result=result.map(|_|());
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
        rows.extend(std::iter::repeat_n(good, 40));
        let parsed=tag_rows(&json!(rows));
        assert_eq!(parsed.len(), MAX_TAG_SAMPLE);
        assert_eq!(parsed[0].rssi, Some(-42));
        assert_eq!(parsed[0].epc, "3008AB");
    }
    #[test]
    fn invisible_candidates_cannot_be_accepted(){
        assert!(hidden_selection(true,0,false,0));
        assert!(hidden_selection(false,0,true,0));
        assert!(!hidden_selection(true,1,false,0));
        assert!(!hidden_selection(false,0,true,1));
        assert!(!hidden_selection(false,0,false,0));
    }
    #[test]
    fn telemetry_never_displaces_editor() {
        assert_eq!(ConsoleLayout::calculate(20,120,0,0,0,false,12,5).menu,6);
        assert_eq!(ConsoleLayout::calculate(9,120,0,0,0,false,6,5).tags,0);
        assert_eq!(ConsoleLayout::calculate(7,120,0,0,0,false,0,5).tags,2);
        assert_eq!(ConsoleLayout::calculate(4,120,0,0,0,false,9,5).height(),0);
    }
}
