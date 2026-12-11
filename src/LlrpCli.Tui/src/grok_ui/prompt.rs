// Copyright 2023-2026 xAI; Apache-2.0.
// Adapted from xai-grok-pager/src/views/prompt_widget/mod.rs (draw and chrome_caption_style).
// LLRP supplies title, info and command completion instead of agent/model state.
use ratatui::{buffer::Buffer, layout::Rect, style::Style};
use super::{Theme, truncate_str, blend_color};
use unicode_width::UnicodeWidthStr;

pub fn text_area(area: Rect) -> Rect {
    Rect { x: area.x.saturating_add(4), y: area.y.saturating_add(1),
        width: area.width.saturating_sub(5), height: area.height.saturating_sub(2) }
}
pub fn draw_chrome(buf: &mut Buffer, area: Rect, title: &str, info: &str, theme: &Theme, focused: bool) {
    if area.width < 6 || area.height < 3 { return; }
    draw_chrome_with_ascii(buf,area,title,info,theme,focused,super::terminal_caps::TerminalCaps::detect().ascii);
}
/// The recorded Build 1.0.106 fullscreen prompt has plain corners and
/// one bottom-right caption. Keep the legacy inline chrome unchanged.
pub fn draw_fullscreen_chrome(buf:&mut Buffer,area:Rect,info:&str,theme:&Theme,focused:bool,ascii:bool){
    draw_chrome_impl(buf,area,"",info,theme,focused,ascii,true);
}
fn draw_chrome_with_ascii(buf:&mut Buffer,area:Rect,title:&str,info:&str,theme:&Theme,focused:bool,ascii:bool){
    draw_chrome_impl(buf,area,title,info,theme,focused,ascii,false);
}
fn draw_chrome_impl(buf:&mut Buffer,area:Rect,title:&str,info:&str,theme:&Theme,focused:bool,ascii:bool,fullscreen:bool){
    if area.width<6||area.height<3{return;}
    let bg = theme.bg_base;
    let border_color = if focused { theme.prompt_border_active } else { theme.prompt_border };
    buf.set_style(area, Style::default().fg(theme.text_primary).bg(bg));
    let div_style = Style::default().fg(border_color).bg(bg);
    let left_x = area.x;
    let right_x = area.right().saturating_sub(1);
    let bottom = area.bottom().saturating_sub(1);
    for x in area.x..area.right() {
        let corners=if fullscreen{['\u{250c}','\u{2510}','\u{2514}','\u{2518}']}else{['\u{256d}','\u{256e}','\u{2570}','\u{256f}']};
        for (y, left, right) in [(area.y,corners[0],corners[1]),(bottom,corners[2],corners[3])] {
            if let Some(cell) = buf.cell_mut((x, y)) {
                let ch = if ascii {if x==left_x||x==right_x{'+'}else{'-'}}else if x == left_x { left } else if x == right_x { right } else { '\u{2500}' };
                cell.set_char(ch);
                cell.set_style(div_style);
            }
        }
    }
    for y in area.y + 1..bottom {
        for x in [left_x,right_x] {
            if let Some(cell) = buf.cell_mut((x,y)) { cell.set_char(if ascii{'|'}else{'\u{2502}'}); cell.set_style(div_style); }
        }
    }
    let content_right = right_x;
    let max_w = content_right.saturating_sub(area.x + 3) as usize;
    let caption_style = blend_color(bg, theme.text_secondary, 0.6)
        .map(|fg| Style::default().fg(fg).bg(bg))
        .unwrap_or_else(|| theme.muted_over_chrome().bg(bg));
    if max_w >= 6 && !title.is_empty() {
        let caption = truncate_str(&format!(" {title} "),max_w);
        buf.set_string(content_right.saturating_sub(caption.width() as u16),area.y,caption,caption_style);
    }
    if max_w >= 6 && !info.is_empty() {
        let caption = truncate_str(&format!(" {info} "),max_w);
        let x=if fullscreen{content_right.saturating_sub(caption.width() as u16+1)}else{area.x+2};
        buf.set_string(x,bottom,caption,caption_style);
    }
    buf.set_string(area.x+2,area.y+1,if ascii||fullscreen{"> "}else{"\u{276f} "},Style::default().fg(theme.accent_user).bg(bg));
}

pub fn draw_ghost(buf: &mut Buffer, area: Rect, cursor: (u16,u16), suffix: &str, theme: &Theme) {
    let (x,y)=cursor;
    if x>=area.x && x<area.right() && y>=area.y && y<area.bottom() {
        let avail=area.right().saturating_sub(x) as usize;
        buf.set_string(x,y,truncate_str(suffix,avail),theme.dim().add_modifier(ratatui::style::Modifier::ITALIC).bg(theme.bg_base));
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]fn ascii_prompt_preserves_geometry(){
        let a=Rect::new(0,0,50,3);
        let mut b=Buffer::empty(a);
        draw_chrome_with_ascii(&mut b,a,"LLRP","SDK",&Theme::groknight(),true,true);
        assert_eq!(b.cell((0,0)).unwrap().symbol(),"+");
        assert_eq!(b.cell((1,0)).unwrap().symbol(),"-");
        assert_eq!(b.cell((0,1)).unwrap().symbol(),"|");
        assert_eq!(b.cell((2,1)).unwrap().symbol(),">");
        assert_eq!(text_area(a),Rect::new(4,1,45,1));
    }
    #[test]
    fn fullscreen_prompt_has_square_border_and_right_caption(){
        let a=Rect::new(0,0,60,3);
        let mut b=Buffer::empty(a);
        draw_fullscreen_chrome(&mut b,a,"SDK", &Theme::groknight(),true,false);
        assert_eq!(b.cell((0,0)).unwrap().symbol(),"\u{250c}");
        assert_eq!(b.cell((59,2)).unwrap().symbol(),"\u{2518}");
        assert_eq!(b.cell((54,2)).unwrap().symbol(),"S");
    }
    #[test]
    fn grok_prompt_chrome_and_prefix() {
        let area=Rect::new(0,0,50,3);
        let mut b=Buffer::empty(area);
        let theme=Theme::groknight();
        draw_chrome_with_ascii(&mut b,area,"LLRP","SDK", &theme, true,false);
        assert_eq!(b.cell((0,0)).unwrap().symbol(),"\u{256d}");
        assert_eq!(b.cell((49,2)).unwrap().symbol(),"\u{256f}");
        assert_eq!(b.cell((2,1)).unwrap().symbol(),"\u{276f}");
        assert_eq!(text_area(area),Rect::new(4,1,45,1));
        assert_eq!(b.cell((0,0)).unwrap().fg,theme.prompt_border_active);
    }
}
