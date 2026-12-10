//! Activity presentation adapted from Grok views/turn_status.rs and glyphs.rs.
//! The command lifecycle and serialization are supplied by the LLRP host.
use std::time::Instant;
use ratatui::{buffer::Buffer, layout::Rect, style::Style};
use unicode_width::UnicodeWidthStr;
use super::{Theme, truncate_str};

pub struct Activity {
    pub id: u64,
    pub command: String,
    pub started: Instant,
    pub cancellable: bool,
    pub cancelling: bool,
}
impl Activity {
    pub fn new(id:u64, command:String, cancellable:bool)->Self {
        Self {id,command,started:Instant::now(),cancellable,cancelling:false}
    }
}
pub fn draw(buf:&mut Buffer,area:Rect,activity:&Activity,queued:usize,theme:&Theme)->Option<Rect>{
    if area.width<8 || area.height==0 {return None;}
    // Original Grok braille sequence, ~7.5 frames/s.
    const FANCY:&[&str]=&["\u{280b}","\u{2819}","\u{2839}","\u{2838}","\u{283c}","\u{2834}","\u{2826}","\u{2827}"];
    const FALLBACK:&[&str]=&["|","/","-","\\"];
    let frames=if super::prompt_arrow()=="> " {FALLBACK}else{FANCY};
    let elapsed=activity.started.elapsed();
    let spinner=frames[(elapsed.as_millis()/133) as usize%frames.len()];
    let timer=format!("{:.1}s",elapsed.as_secs_f64());
    let button=if activity.cancellable&&!activity.cancelling&&area.width>=28 {" [stop]"}else{""};
    let right=format!("{timer}{button}");
    let rw=right.width() as u16;
    let label=if activity.cancelling{"Cancelling...".into()}else{format!("Run {}",activity.command)};
    let queued_hint=if queued>0 {format!(" · {queued} queued")}else{String::new()};
    let left=truncate_str(&format!("{spinner} {label}{queued_hint}"),area.width.saturating_sub(rw+1) as usize);
    buf.set_style(area,theme.muted());
    buf.set_string(area.x,area.y,left,Style::default().fg(theme.accent_user));
    if rw<=area.width{buf.set_string(area.right()-rw,area.y,&right,theme.muted());}
    if !button.is_empty(){Some(Rect::new(area.right()-6,area.y,6,1))}else{None}
}
