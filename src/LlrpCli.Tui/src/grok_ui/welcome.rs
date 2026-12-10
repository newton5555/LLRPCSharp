//! Adapted Grok welcome hero box and original welcome/menu.rs.
use ratatui::{buffer::Buffer,layout::Rect,widgets::{Block,Borders,BorderType,Widget},style::Modifier};
use super::{Theme,truncate_str,welcome_menu};
pub fn draw(buf:&mut Buffer,area:Rect,theme:&Theme,sdk:bool,hovered:Option<usize>)->Vec<Rect>{
    if area.height<5||area.width<32{return vec![];}
    let width=area.width.min(120);
    let box_area=Rect::new(area.x+(area.width-width)/2,area.y,width,area.height);
    let block=Block::default().borders(Borders::ALL).border_type(BorderType::Rounded)
        .border_style(theme.muted()).style(theme.primary().bg(theme.bg_base));
    let inner=block.inner(box_area);block.render(box_area,buf);
    let title="LLRPCSharp V3";
    let subtitle=if sdk{"LLRP reader console · SDK mode"}else{"LLRP reader console · simulation"};
    let wide=inner.width>=86&&inner.height>=4;
    let menu=if wide{
        let split=(inner.width/2).min(48);
        buf.set_string(inner.x+2,inner.y+1,title,theme.primary().add_modifier(Modifier::BOLD));
        buf.set_string(inner.x+2,inner.y+2,truncate_str(subtitle,split.saturating_sub(3) as usize),theme.muted());
        Rect::new(inner.x+split,inner.y+1,inner.width-split,inner.height.saturating_sub(1))
    }else{
        buf.set_string(inner.x+1,inner.y,title,theme.primary().add_modifier(Modifier::BOLD));
        buf.set_string(inner.x+1,inner.y+1,truncate_str(subtitle,inner.width.saturating_sub(2) as usize),theme.muted());
        Rect::new(inner.x,inner.y+2,inner.width,inner.height.saturating_sub(2))
    };
    if menu.width<35{return vec![];}
    welcome_menu::render_menu(menu,buf,theme,&[("ctrl+p","Command palette"),("ctrl+r","Command history"),("F1","Keyboard shortcuts")],hovered,None,0)
}
