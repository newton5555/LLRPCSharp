//! Centered dialog chrome from xai-grok-pager `views/modal_window.rs` (`render_modal_window`).
//! Square border, title on the top border, `[x]` on that border, shortcut line inside the bottom.
//! The live Grok CLI uses this for Commands, Keyboard Shortcuts, settings, and option pickers.
use ratatui::{
    buffer::Buffer,
    layout::Rect,
    style::{Modifier, Style},
    widgets::{Block, Borders, Clear, Widget},
};
use unicode_width::{UnicodeWidthChar, UnicodeWidthStr};
use super::Theme;

/// Sizing shared with Grok's modal window. Height is the screen minus `v_margin` on both ends.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct ModalSizing {
    pub width_pct: f32,
    pub max_width: u16,
    pub min_width: u16,
    pub v_margin: u16,
    pub h_pad: u16,
    pub v_pad: u16,
    pub footer_lines: u16,
}

impl ModalSizing {
    /// Match the recorded Commands/Pick model frames (about 70%, capped).
    pub const fn commands() -> Self {
        Self { width_pct: 0.70, max_width: 104, min_width: 44, v_margin: 4, h_pad: 2, v_pad: 1, footer_lines: 1 }
    }
    /// Shortcuts and parameter questions: about 70% wide, still capped at 80.
    pub const fn shortcuts() -> Self {
        Self { width_pct: 0.70, max_width: 80, min_width: 44, v_margin: 4, h_pad: 2, v_pad: 1, footer_lines: 2 }
    }
    /// Review and scrollback: wider, still a centered box that reaches the prompt.
    pub const fn result() -> Self {
        Self { width_pct: 0.90, max_width: 146, min_width: 44, v_margin: 2, h_pad: 1, v_pad: 0, footer_lines: 1 }
    }
    pub const fn wide() -> Self {
        Self { width_pct: 0.70, max_width: 110, min_width: 44, v_margin: 4, h_pad: 2, v_pad: 0, footer_lines: 1 }
    }
}

pub struct ModalFrame {
    pub outer: Rect,
    pub content: Rect,
    pub close: Rect,
}

/// Content rect inside the border, padding, and footer. `None` when it will not be painted.
pub fn content_rect(area: Rect, sizing: &ModalSizing) -> Option<Rect> {
    let outer = modal_rect(area, sizing)?;
    if outer.width < 2 || outer.height < 2 { return None; }
    let inner = Rect::new(outer.x + 1, outer.y + 1, outer.width - 2, outer.height - 2);
    let content_w = inner.width.saturating_sub(sizing.h_pad.saturating_mul(2));
    let content_h = inner.height.saturating_sub(sizing.v_pad.saturating_add(sizing.footer_lines));
    if content_w < 10 || content_h < 2 { return None; }
    Some(Rect::new(inner.x + sizing.h_pad, inner.y + sizing.v_pad, content_w, content_h))
}

/// Outer rect. `None` when the terminal cannot hold the frame. Does not paint.
pub fn modal_rect(area: Rect, sizing: &ModalSizing) -> Option<Rect> {
    if area.width < 20 || area.height < 6 { return None; }
    let max_width = area.width.saturating_sub(4).min(sizing.max_width);
    let preferred = (area.width as f32 * sizing.width_pct) as u16;
    if max_width < sizing.min_width { return None; }
    let width = preferred.max(sizing.min_width).min(max_width);
    let height = area.height.saturating_sub(sizing.v_margin.saturating_mul(2));
    if width < 20 || height < 6 { return None; }
    let x = area.x + (area.width - width) / 2;
    let y = area.y + (area.height - height) / 2;
    Some(Rect::new(x, y, width, height))
}

/// Clear the box and draw its chrome. The area behind the box stays as it was.
pub fn render(
    buf: &mut Buffer,
    area: Rect,
    theme: &Theme,
    title: &str,
    footer: &str,
    sizing: ModalSizing,
    close_hovered: bool,
) -> Option<ModalFrame> {
    let outer = modal_rect(area, &sizing)?;
    let content = content_rect(area, &sizing)?;
    let border_style = Style::default().fg(theme.prompt_border_active).bg(theme.bg_base);
    let base = Style::default().fg(theme.text_primary).bg(theme.bg_base);
    let ascii=super::terminal_caps::TerminalCaps::detect().ascii;
    Clear.render(outer, buf);
    buf.set_style(outer, base);
    if ascii{
        for x in outer.x..outer.right(){
            let ch=if x==outer.x||x==outer.right()-1{"+"}else{"-"};
            buf.set_string(x,outer.y,ch,border_style);
            buf.set_string(x,outer.bottom()-1,ch,border_style);
        }
        for y in outer.y+1..outer.bottom()-1{
            buf.set_string(outer.x,y,"|",border_style);
            buf.set_string(outer.right()-1,y,"|",border_style);
        }
    }else{
        Block::default().borders(Borders::ALL).border_style(border_style).style(base).render(outer,buf);
    }
    if !title.is_empty(){
        let title=super::truncate_str(title,outer.width.saturating_sub(12) as usize);
        let label=format!(" {title} ");
        buf.set_string(outer.x+2,outer.y,label,base.add_modifier(Modifier::BOLD));
    }
    let close = paint_close(buf, outer, border_style, base, close_hovered);
    if sizing.footer_lines > 0 && !footer.is_empty() {
        let y = content.bottom();
        paint_footer(buf, Rect::new(content.x, y, content.width, sizing.footer_lines), footer, theme);
    }
    Some(ModalFrame { outer, content, close })
}

/// Grok paints shortcut hints centered on the last inner row. The token before
/// the first space is the key (bold). Pieces are joined with `  |  `.
fn paint_footer(buf: &mut Buffer, area: Rect, footer: &str, theme: &Theme) {
    if area.width == 0 || area.height == 0 || footer.is_empty() {
        return;
    }
    let mut parts: Vec<&str> = footer.split(" | ").filter(|part| !part.is_empty()).collect();
    if parts.is_empty() {
        return;
    }
    let separator = "  |  ";
    let avail = area.width as usize;
    let measure=|p:&[&str]|p.iter().map(|part|UnicodeWidthStr::width(*part)).sum::<usize>()
        + UnicodeWidthStr::width(separator)*p.len().saturating_sub(1);
    // Keep the closing affordance (last hint) intact on narrow frames.
    while parts.len()>1&&measure(&parts)>avail{parts.remove(parts.len()-2);}
    let total=measure(&parts);
    let y = area.bottom().saturating_sub(1);
    let mut x = if total >= avail { area.x } else { area.x + ((avail - total) / 2) as u16 };
    let end = area.right();
    let key_style = Style::default().fg(theme.text_secondary).bg(theme.bg_base).add_modifier(Modifier::BOLD);
    let label_style = theme.muted().bg(theme.bg_base);
    let sep_style = Style::default().fg(theme.gray_dim).bg(theme.bg_base);
    for (index, part) in parts.iter().enumerate() {
        if x >= end { break; }
        let (key, label) = match part.find(' ') {
            Some(split) => part.split_at(split),
            None => (*part, ""),
        };
        x = paint_clipped(buf, x, y, end, key, key_style);
        if !label.is_empty() {
            x = paint_clipped(buf, x, y, end, label, label_style);
        }
        if index + 1 < parts.len() {
            x = paint_clipped(buf, x, y, end, separator, sep_style);
        }
    }
}

fn paint_clipped(buf: &mut Buffer, x: u16, y: u16, end: u16, text: &str, style: Style) -> u16 {
    if x >= end || text.is_empty() {
        return x;
    }
    let slice = clip_to_width(text, (end - x) as usize);
    if slice.is_empty() {
        return x;
    }
    buf.set_string(x, y, slice, style);
    x + UnicodeWidthStr::width(slice) as u16
}

fn clip_to_width(text: &str, max_width: usize) -> &str {
    let mut width = 0;
    for (index, ch) in text.char_indices() {
        let cell = UnicodeWidthChar::width(ch).unwrap_or(0);
        if width + cell > max_width {
            return text.get(..index).unwrap_or("");
        }
        width += cell;
    }
    text
}

fn paint_close(buf: &mut Buffer, outer: Rect, border: Style, base: Style, hovered: bool) -> Rect {
    let cells = [" ", "[", "x", "]", " "];
    let width = cells.len() as u16;
    let rect = Rect::new(
        outer.x + outer.width.saturating_sub(width + 2),
        outer.y,
        width,
        1,
    );
    let mark = if hovered { base.add_modifier(Modifier::BOLD) } else { border };
    for (i, sym) in cells.iter().enumerate() {
        let x = rect.x + i as u16;
        if let Some(cell) = buf.cell_mut((x, rect.y)) {
            cell.set_symbol(sym);
            cell.set_style(if sym.trim().is_empty() { border } else { mark });
        }
    }
    rect
}

#[cfg(test)]
mod tests {
    use super::*;
    use ratatui::style::Color;

    #[test]
    fn commands_box_matches_reference_width_and_reaches_toward_the_prompt() {
        let area = Rect::new(0, 0, 120, 32);
        let popup = modal_rect(area, &ModalSizing::commands()).unwrap();
        assert_eq!(popup.width, 84);
        assert_eq!(popup.height, 24);
        assert_eq!(popup.x, 18);
        assert_eq!(popup.y, 4);
        assert!(modal_rect(Rect::new(0, 0, 20, 8), &ModalSizing::commands()).is_none());
        assert!(modal_rect(Rect::new(0, 0, 47, 32), &ModalSizing::commands()).is_none());
        let narrow=modal_rect(Rect::new(0,0,48,32),&ModalSizing::commands()).unwrap();
        assert_eq!(narrow.width,44);
        assert_eq!(narrow.x,2);
    }

    #[test]
    fn frame_keeps_the_background_and_puts_the_title_on_the_border() {
        let area = Rect::new(0, 0, 100, 30);
        let mut buf = ratatui::buffer::Buffer::empty(area);
        let history = Color::Rgb(200, 200, 200);
        buf.set_string(0, 0, "history", Style::default().fg(history).bg(Color::Rgb(30, 30, 40)));
        let theme = Theme::groknight();
        let frame = render(&mut buf, area, &theme, "Command palette", "Esc close", ModalSizing::commands(), false).unwrap();
        assert_eq!(buf.cell((0, 0)).unwrap().symbol(), "h");
        assert_eq!(buf.cell((0, 0)).unwrap().fg, history);
        assert_eq!(buf.cell((frame.outer.x, frame.outer.y)).unwrap().symbol(),
            if super::super::terminal_caps::TerminalCaps::detect().ascii{"+"}else{"\u{250c}"});
        let mut top = String::new();
        for x in frame.outer.x..frame.outer.right() {
            top.push_str(buf.cell((x, frame.outer.y)).unwrap().symbol());
        }
        assert!(top.contains("Command palette"));
        assert!(top.contains("[x]"));
        assert!(frame.content.y > frame.outer.y);
        assert!(frame.content.bottom() < frame.outer.bottom());
        let footer_y = frame.content.bottom();
        assert_eq!(buf.cell((frame.content.x, footer_y)).unwrap().symbol(), " ");
        let key = buf.cell((frame.content.x + (frame.content.width-9)/2, footer_y)).unwrap();
        assert_eq!(key.symbol(), "E");
        assert!(key.style().add_modifier.contains(Modifier::BOLD));
    }

    #[test]
    fn footer_centers_the_shortcut_line_and_bolds_each_key() {
        let area = Rect::new(0, 0, 120, 30);
        let mut buf = Buffer::empty(area);
        let theme = Theme::groknight();
        let frame = render(
            &mut buf,
            area,
            &theme,
            "Keyboard shortcuts",
            "Up/Down nav | Enter select | Esc close",
            ModalSizing::commands(),
            false,
        ).unwrap();
        let y = frame.content.bottom();
        assert_eq!(buf.cell((frame.content.x, y)).unwrap().symbol(), " ");
        let mut row = String::new();
        for x in frame.content.x..frame.content.right() {
            row.push_str(buf.cell((x, y)).unwrap().symbol());
        }
        let enter = row.find("Enter").expect("key");
        assert!(row.contains("  |  "));
        let cell = buf.cell((frame.content.x + enter as u16, y)).unwrap();
        assert!(cell.style().add_modifier.contains(Modifier::BOLD));
        let label = buf.cell((frame.content.x + enter as u16 + 5, y)).unwrap();
        assert_eq!(label.symbol(), " ");
        assert!(!label.style().add_modifier.contains(Modifier::BOLD));
    }
}
