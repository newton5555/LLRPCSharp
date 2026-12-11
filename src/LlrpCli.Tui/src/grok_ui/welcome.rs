//! Minimal brand-only startup mark. No hit targets or device actions.
//! Character art works in ordinary terminals, including ASCII fallback.
use ratatui::{buffer::Buffer,layout::Rect,style::Modifier};
use unicode_width::UnicodeWidthStr;
use super::{Theme,truncate_str};

const MARK:[&str;5]=[
    "   +------+   ) ) ) ",
    "   | +--+ |  ) )    ",
    "   | |  | | )       ",
    "   | +--+ |         ",
    "   +------+         ",
];
const WORDMARK:&str="LLRPCSharp V3";
pub fn draw(buf:&mut Buffer,area:Rect,theme:&Theme,fullscreen:bool)->u16{
    if area.width<14||area.height==0{return 0;}
    let large=area.width>=24&&area.height>=8;
    let height=if large{7}else{1};
    let top=if fullscreen{area.height.saturating_sub(height)/3}else{0};
    let centered=|buf:&mut Buffer,y:u16,text:&str,style|{
        let text=truncate_str(text,area.width as usize);
        let x=area.x+(area.width.saturating_sub(text.width() as u16))/2;
        buf.set_stringn(x,y,&text,area.right().saturating_sub(x) as usize,style);
    };
    if large{
        for (i,row) in MARK.iter().enumerate(){
            centered(buf,area.y+top+i as u16,row,theme.primary());
        }
    }
    centered(buf,area.y+top+height-1,WORDMARK,theme.primary().add_modifier(Modifier::BOLD));
    top+height
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn logo_fits_all_visible_sizes_without_hit_targets(){
        let theme=Theme::groknight();
        for w in [10,14,24,40,100]{for h in [0,1,4,8,20]{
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
