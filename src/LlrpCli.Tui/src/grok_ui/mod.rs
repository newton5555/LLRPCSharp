// Copyright 2023-2026 xAI; Apache-2.0. Extracted presentation primitives.
// Local adapters contain no AI-agent dependencies.
pub mod completion;
pub mod prompt;
#[allow(dead_code)] // Retain the original theme API for subsequent UI migrations.
mod tokyonight;
mod groknight;
#[allow(dead_code)]
mod terminal_default;
pub use tokyonight::Theme;
use ratatui::{buffer::Buffer,layout::Rect,style::{Color,Style},text::Line};
use unicode_width::UnicodeWidthChar;

// RGB subset of upstream render/color.rs, sufficient for the original RGB palettes.
// ANSI/Reset falls back to the upstream muted style.
pub fn blend_color(base: Color, original: Color, opacity:f32)->Option<Color>{
    match (base,original){
        (Color::Rgb(br,bg,bb),Color::Rgb(r,g,b))=>{
            let blend=|a:u8,b:u8| (f32::from(a)+(f32::from(b)-f32::from(a))*opacity).round().clamp(0.0,255.0) as u8;
            Some(Color::Rgb(blend(br,r),blend(bg,g),blend(bb,b)))
        },_=>None
    }
}
pub fn prompt_arrow()->&'static str {
    // Windows Terminal supports U+276F; legacy Windows console uses ASCII.
    if cfg!(windows) && std::env::var_os("WT_SESSION").is_none() && std::env::var_os("TERM_PROGRAM").is_none() && std::env::var_os("TERM").is_none() { "> " } else {"\u{276f} "}
}
// From upstream util::byte_offset_at_width and truncate_to_width.
fn byte_offset_at_width(s:&str,max_width:usize)->usize {
    let mut width=0;
    for (i,ch) in s.char_indices(){ let cw=UnicodeWidthChar::width(ch).unwrap_or(0); if width+cw>max_width {return i;} width+=cw; }
    s.len()
}
pub fn truncate_str(s:&str,max_width:usize)->String {
    if byte_offset_at_width(s,max_width)==s.len(){return s.to_owned();}
    if max_width==0 {return String::new();}
    let end=byte_offset_at_width(s,max_width-1);
    format!("{}\u{2026}",s.get(..end).unwrap_or(s))
}
pub trait SafeBuf { fn set_line_safe(&mut self,x:u16,y:u16,line:&Line<'_>,width:u16); }
impl SafeBuf for Buffer {
    fn set_line_safe(&mut self,x:u16,y:u16,line:&Line<'_>,width:u16){
        if y>=self.area.y && y<self.area.bottom() && x>=self.area.x && x<self.area.right(){
            self.set_line(x,y,line,width.min(self.area.right().saturating_sub(x)));
        }
    }
}
use ratatui_core::{buffer::Buffer as CoreBuffer, layout::Rect as CoreRect, widgets::Widget as _};
use tui_scrollbar::{ScrollBar, ScrollLengths};
fn thumb_fill_style(thumb_style: Style) -> Style {
    match thumb_style.fg {
        Some(fg) => thumb_style.bg(fg),
        None => thumb_style,
    }
}
// Extracted from Grok render/scrollbar.rs. Global pager hide-state omitted.
pub fn render_scrollbar_styled(
    buf: &mut Buffer,
    scrollbar_area: Option<Rect>,
    total_lines: u16,
    viewport_lines: u16,
    offset: u16,
    track_style: Style,
    thumb_style: Style,
) {


    let Some(scrollbar_area) = scrollbar_area else {
        return;
    };

    if scrollbar_area.width == 0 || scrollbar_area.height == 0 {
        return;
    }

    if total_lines <= viewport_lines {
        return;
    }

    let lengths = ScrollLengths {
        content_len: total_lines as usize,
        viewport_len: viewport_lines as usize,
    };

    let scrollbar = ScrollBar::vertical(lengths).offset(offset as usize);

    // Render into ratatui-core scratch buffer
    let core_area = CoreRect {
        x: scrollbar_area.x,
        y: scrollbar_area.y,
        width: scrollbar_area.width,
        height: scrollbar_area.height,
    };
    let mut scratch = CoreBuffer::empty(core_area);
    (&scrollbar).render(core_area, &mut scratch);

    // Copy to ratatui buffer with custom styling
    let thumb_fill = thumb_fill_style(thumb_style);
    for row in 0..scrollbar_area.height {
        let x = scrollbar_area.x;
        let y = scrollbar_area.y + row;
        let Some(src) = scratch.cell((x, y)) else {
            continue;
        };
        let Some(dst) = buf.cell_mut((x, y)) else {
            continue;
        };
        if src.symbol() == " " {
            dst.set_symbol(" ");
            dst.set_style(track_style);
        } else {
            dst.set_symbol("\u{2588}");
            dst.set_style(thumb_fill);
        }
    }
}

#[allow(dead_code)]
pub mod suggestion_controller;
pub use suggestion_controller::{CompletionItemParsed, CompletionDropdownState};

#[allow(dead_code)]
pub mod history_search;
#[allow(dead_code,unused_imports)]
mod history_pattern;

pub mod command_suggestions;
pub mod history_panel;

pub mod composer;

pub mod activity;

#[allow(dead_code,unused_imports)]
mod search;
#[allow(dead_code)]
mod line_editor;
#[allow(dead_code)]
pub mod scrollback_search;
pub mod output_log;
pub mod output_pane;

pub mod queue_pane;
pub mod shortcuts;

#[allow(dead_code)]
pub mod picker_core;
pub mod palette;

mod welcome_menu;
pub mod welcome;

#[allow(dead_code)]
mod key_shortcut;
pub mod action_registry;

#[allow(dead_code,unused_imports)]
mod list_support;
#[allow(dead_code,unused_imports)]
pub mod list_pane;

pub mod block_viewer;

mod grokday;
mod rosepine;
mod oscura;
pub mod theme_manager;

pub mod modal;
