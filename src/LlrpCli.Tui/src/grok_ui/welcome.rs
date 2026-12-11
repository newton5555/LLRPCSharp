//! LLRP welcome hero, using Grok's side-by-side/stacked menu.
use ratatui::{buffer::Buffer,layout::Rect,widgets::{Block,Borders,BorderType,Widget},style::Modifier};
use super::{Theme,truncate_str,welcome_menu};
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum WelcomeAction{Connect,Discover,Simulation,Palette,History,Help}
pub const ACTIONS:[WelcomeAction;6]=[WelcomeAction::Connect,WelcomeAction::Discover,WelcomeAction::Simulation,WelcomeAction::Palette,WelcomeAction::History,WelcomeAction::Help];
pub fn draw(buf:&mut Buffer,area:Rect,theme:&Theme,sdk:bool,hovered:Option<usize>,ascii:bool)->Vec<Rect>{
    if area.height<4||area.width<24{return vec![];}
    let width=area.width.min(112);
    let box_area=Rect::new(area.x+(area.width-width)/2,area.y,width,area.height);
    let block=Block::default().borders(Borders::ALL).border_type(if ascii{BorderType::Plain}else{BorderType::Rounded})
        .border_style(theme.muted()).style(theme.primary().bg(theme.bg_base));
    let inner=block.inner(box_area);block.render(box_area,buf);
    if ascii{
        for x in box_area.x..box_area.right(){for y in [box_area.y,box_area.bottom()-1]{buf.set_string(x,y,if x==box_area.x||x==box_area.right()-1{"+"}else{"-"},theme.muted());}}
        for y in inner.y..inner.bottom(){buf.set_string(box_area.x,y,"|",theme.muted());buf.set_string(box_area.right()-1,y,"|",theme.muted());}
    }
    let title="LLRPCSharp V3";
    let subtitle=if sdk{"LLRP reader console / SDK"}else{"LLRP reader console / SIM"};
    let wide=inner.width>=86&&inner.height>=7;
    let menu=if wide{
        let split=(inner.width/2).min(48);
        let x=inner.x+2;let w=split.saturating_sub(3) as usize;
        buf.set_string(x,inner.y+1,title,theme.primary().add_modifier(Modifier::BOLD));
        buf.set_string(x,inner.y+2,truncate_str(subtitle,w),theme.muted());
        buf.set_string(x,inner.y+4,truncate_str(if sdk{"Connect explicitly. No automatic device access."}else{"Simulation / no device access"},w),theme.muted());
        Rect::new(inner.x+split,inner.y+1,inner.width-split,inner.height.saturating_sub(1))
    }else{
        let w=inner.width.saturating_sub(2) as usize;
        buf.set_string(inner.x+1,inner.y,truncate_str(title,w),theme.primary().add_modifier(Modifier::BOLD));
        if inner.height>1{buf.set_string(inner.x+1,inner.y+1,truncate_str(subtitle,w),theme.muted());}
        Rect::new(inner.x,inner.y+2,inner.width,inner.height.saturating_sub(2))
    };
    if menu.width<30||menu.height==0{return vec![];}
    let items=[("F6",if sdk{"Connect reader"}else{"Connect (SDK only)"}),("F7","Reader discovery info"),("F8",if sdk{"Simulation info"}else{"Start SIM inventory"}),("Ctrl+P","Command palette"),("Ctrl+R","Command history"),("F1","Keyboard shortcuts")];
    welcome_menu::render_menu(menu,buf,theme,&items,hovered,None,0)
}
/// Grok hero_box collapses the logo column to a small inset when hidden.
/// Use the same full-width menu and a measured one-third top spacer in
/// fullscreen; the compact inline fallback retains the existing renderer.
pub fn draw_fullscreen(buf:&mut Buffer,area:Rect,theme:&Theme,sdk:bool,hovered:Option<usize>,ascii:bool)->(Vec<Rect>,u16){
    if area.width<36||area.height<12{return (vec![],0);}
    let width=area.width.saturating_sub(6).min(120);
    let height=12;
    let top=area.height.saturating_sub(height+1)/3;
    let hero=Rect::new(area.x+(area.width-width)/2,area.y+top,width,height);
    let border=theme.primary().fg(theme.prompt_border_active);
    let b=Block::default().borders(Borders::ALL).border_type(if ascii{BorderType::Plain}else{BorderType::Rounded}).border_style(border).style(theme.primary().bg(theme.bg_base));
    b.render(hero,buf);
    if ascii{
        for x in hero.x..hero.right(){let ch=if x==hero.x||x==hero.right()-1{"+"}else{"-"};
            for y in [hero.y,hero.bottom()-1]{buf.set_string(x,y,ch,border);}}
        for y in hero.y+1..hero.bottom()-1{for x in [hero.x,hero.right()-1]{buf.set_string(x,y,"|",border);}}
    }
    let inner=Rect::new(hero.x+3,hero.y+2,hero.width-6,hero.height-4);
    buf.set_string(inner.x,inner.y,"LLRPCSharp V3",theme.primary().add_modifier(Modifier::BOLD));
    buf.set_string(inner.x,inner.y+1,truncate_str(if sdk{"LLRP reader console / SDK"}else{"LLRP reader console / SIM"},inner.width as usize),theme.primary());
    let items=[("F6",if sdk{"Connect reader"}else{"Connect (SDK only)"}),("F7","Reader discovery info"),("F8",if sdk{"Simulation info"}else{"Start SIM inventory"}),("Ctrl+P","Command palette"),("Ctrl+R","Command history"),("F1","Keyboard shortcuts")];
    let menu=Rect::new(inner.x,inner.y+2,inner.width,6);
    (welcome_menu::render_menu(menu,buf,theme,&items,hovered,None,menu.width),top+height)
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn welcome_hit_rows_match_visible_entries_at_all_sizes(){
        let theme=Theme::groknight();
        for w in [23,32,60,100,140]{for h in [3,4,7,10,12]{
            let area=Rect::new(3,4,w,h);
            let mut buf=Buffer::empty(area);
            let hits=draw(&mut buf,area,&theme,true,None,true);
            assert!(hits.len()<=ACTIONS.len());
            for r in hits{assert!(r.x>=area.x&&r.right()<=area.right()&&r.y>=area.y&&r.bottom()<=area.bottom());}
        }}
        let area=Rect::new(0,0,100,10);
        let mut buf=Buffer::empty(area);
        assert_eq!(draw(&mut buf,area,&theme,true,None,true).len(),6);
        assert_eq!(buf.cell((0,0)).unwrap().symbol(),"+");
    }
}
