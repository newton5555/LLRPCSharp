//! Brand mark only. A cell-native wordmark, not a pseudo device illustration.
use ratatui::{buffer::Buffer,layout::Rect,style::{Modifier,Style}};
use unicode_width::UnicodeWidthStr;
use super::{Theme,truncate_str};
const WORDMARK:&str="LLRPCSharp V3";
pub fn draw(buf:&mut Buffer,area:Rect,theme:&Theme,fullscreen:bool)->u16{
    if area.width<14||area.height==0{return 0;}
    let large=area.width>=46&&area.height>=9;
    let height=if large{5}else{1};
    let top=if fullscreen{area.height.saturating_sub(height)/2}else{0};
    let centered=|buf:&mut Buffer,y:u16,text:&str,style:Style|{
        let text=truncate_str(text,area.width as usize);
        let x=area.x+(area.width.saturating_sub(text.width() as u16))/2;
        buf.set_stringn(x,y,&text,area.right().saturating_sub(x) as usize,style);
    };
    if large{
        let ascii=super::terminal_caps::TerminalCaps::detect().ascii;
        // Each row uses the same 21-cell grid. The tag and the two
        // wavefronts stay aligned even when the terminal uses an ASCII font.
        let rows = if ascii {
            [
                ("  /  / ", ".-----.", r" \  \  "),
                (" (  (  ", "|  o  |", "  )  ) "),
                (r"  \  \ ", "'-----'", " /  /  "),
            ]
        } else {
            [
                ("  ╱  ╱ ", "╭─────╮", " ╲  ╲  "),
                (" │  │  ", "│  ◉  │", "  │  │ "),
                ("  ╲  ╲ ", "╰─────╯", " ╱  ╱  "),
            ]
        };
        let x = area.x + (area.width - 21) / 2;
        let wave = theme.primary().fg(theme.accent_tool);
        let tag = theme.primary().add_modifier(Modifier::BOLD);
        for (i, (left, center, right)) in rows.iter().enumerate() {
            let y = area.y + top + i as u16;
            buf.set_string(x, y, *left, wave);
            buf.set_string(x + 7, y, *center, tag);
            buf.set_string(x + 14, y, *right, wave);
        }
    }
    centered(buf,area.y+top+height-1,WORDMARK,theme.primary().add_modifier(Modifier::BOLD));
    top+height
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn logo_fits_all_visible_sizes(){
        let theme=Theme::groknight();
        for w in [10,14,24,46,100]{for h in [0,1,4,9,20]{
            let a=Rect::new(3,7,w,h);
            let mut b=Buffer::empty(a);
            let used=draw(&mut b,a,&theme,true);
            assert!(used<=h);
            if w>=14&&h>0{
                let y=a.y+used-1;
                let line=(a.x..a.right()).map(|x|b.cell((x,y)).unwrap().symbol()).collect::<String>();
                assert!(line.contains(WORDMARK));
            }
        }}
    }
}
