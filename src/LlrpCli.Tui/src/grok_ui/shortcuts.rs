//! Hints and help consume the same definitions used for dispatch.
use crossterm::event::KeyEvent;
use ratatui::{buffer::Buffer,layout::Rect};
use super::{Theme,truncate_str,action_registry::{REGISTRY,ActionId,When}};
pub type Global=ActionId;
pub fn global(k:KeyEvent)->Option<Global>{REGISTRY.lookup(&k,When::Always)}
pub fn global_for(k:KeyEvent,empty:bool,scrollback:bool,overlay:bool)->Option<Global>{
    if overlay && REGISTRY.lookup(&k,When::Always)==Some(Global::Palette){return None;}
    if scrollback{
        if REGISTRY.lookup(&k,When::ScrollbackFocused)==Some(Global::Palette){return Some(Global::Palette);}
    }else if empty&&!overlay&&REGISTRY.lookup(&k,When::PromptEmpty)==Some(Global::Palette){return Some(Global::Palette);}
    global(k)
}
pub fn help_len()->usize{REGISTRY.all().len()}
pub fn footer(contexts:&[When])->String{
    REGISTRY.hints(contexts).iter()
        .filter(|a|REGISTRY.bubble(&a.default_key.to_key_event(),contexts)==Some(a.id))
        .map(|a|format!("{} {}",a.default_key.display_pretty(),a.label)).collect::<Vec<_>>().join(" | ")
}
pub fn draw_help(buf:&mut Buffer,area:Rect,offset:usize,theme:&Theme,heading:bool){
    if area.height==0{return;}
    let skip=if heading{
        buf.set_string(area.x,area.y,truncate_str(" Keyboard shortcuts ",area.width as usize),theme.muted());
        1
    }else{0};
    for (i,a) in REGISTRY.all().iter().skip(offset).take(area.height.saturating_sub(skip) as usize).enumerate(){
        let y=area.y+skip+i as u16;let w=area.width.min(35);
        buf.set_string(area.x,y,truncate_str(&a.keys(),w.saturating_sub(1) as usize),theme.primary());
        if area.width>w{buf.set_string(area.x+w,y,truncate_str(a.description,(area.width-w) as usize),theme.muted());}
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn empty_prompt_hint_has_only_one_tab_action(){
        let s=footer(&[When::PromptEmpty,When::PromptFocused,When::Always]);
        assert!(s.contains("Tab scrollback"));assert!(!s.contains("Tab complete"));
    }
    #[test]fn overlay_preserves_ctrl_p_navigation(){
        let key=crossterm::event::KeyEvent::new(crossterm::event::KeyCode::Char('p'),crossterm::event::KeyModifiers::CONTROL);
        assert_eq!(global_for(key,false,false,true),None);
        assert_eq!(global_for(key,false,false,false),Some(Global::Palette));
    }
}
