//! Hints and help consume the same definitions used for dispatch.
use crossterm::event::{Event,KeyEvent,KeyCode,KeyEventKind};
use ratatui::{buffer::Buffer,layout::Rect,style::{Style,Modifier}};
use unicode_width::UnicodeWidthStr;
use super::picker_core::*;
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
pub fn footer(contexts:&[When])->String{
    REGISTRY.hints(contexts).iter()
        .filter(|a|REGISTRY.bubble(&a.default_key.to_key_event(),contexts)==Some(a.id))
        .map(|a|format!("{} {}",a.default_key.display_pretty(),a.label_local())).collect::<Vec<_>>().join(" | ")
}
// Adapted from Grok views/shortcuts_help.rs (registry categories, folds,
// filter and detail mode). All actions remain descriptive, never dispatched.
fn groups()->[&'static str;3]{[msg!(Essentials),msg!(Input),msg!(Scrollback)]}
fn category(when:When)->Option<usize>{
    match when{
        When::Always=>Some(0),
        When::PromptEmpty|When::PromptFocused=>Some(1),
        When::ScrollbackFocused=>Some(2),
        _=>None,
    }
}
/// Global help is a curated view of the actual registry. Context-specific
/// controls remain in their own panel footers, not in this list.
fn advertised(a:&super::action_registry::ActionDef)->bool{
    use ActionId::*;
    match a.context{
        When::Always=>matches!(a.id,Palette|Help),
        When::PromptEmpty=>matches!(a.id,FocusOutput|Exit),
        When::PromptFocused=>matches!(a.id,History|Find|Complete|LiveMonitor|Cancel|Submit|Dismiss),
        When::ScrollbackFocused=>matches!(a.id,FocusPrompt|OpenBlock),
        _=>false,
    }
}
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
enum HelpRow{Section(usize),Action(usize)}
pub struct Help{
    state:PickerState,
    collapsed:[bool;3],
    rows:Vec<HelpRow>,
    detail:Option<usize>,
}
impl Default for Help{
    fn default()->Self{
        let mut help=Self{state:PickerState::input_active(),collapsed:[false,false,false],rows:vec![],detail:None};
        help.refresh(None);
        help
    }
}
impl Help{
    fn refresh(&mut self,selected:Option<HelpRow>){
        self.rows.clear();
        let query=self.state.query().to_lowercase();
        let searching=!query.is_empty();
        for (g,title) in groups().iter().enumerate(){
            let mut seen=std::collections::BTreeSet::new();
            let matches=REGISTRY.all().iter().enumerate().filter(|(_,a)|{
                if category(a.context)!=Some(g)||!advertised(a){return false;}
                // Dedup exact descriptions in a context, but do not erase a
                // different binding just because its key is reused elsewhere.
                let key=format!("{}|{}",a.default_key.display_pretty(),a.description_local());
                let hay=format!("{title} {} {} {}",a.default_key.display_pretty(),a.label_local(),a.description_local()).to_lowercase();
                hay.contains(&query)&&seen.insert(key)
            }).map(|(i,_)|i).collect::<Vec<_>>();
            if matches.is_empty(){continue;}
            self.rows.push(HelpRow::Section(g));
            if searching||!self.collapsed[g]{self.rows.extend(matches.into_iter().map(HelpRow::Action));}
        }
        self.state.selected=selected.and_then(|r|self.rows.iter().position(|v|*v==r)).unwrap_or(0);
        self.state.scroll_offset=None;self.state.hovered=None;self.state.hit_areas=None;
    }
    fn config()->PickerConfig<'static>{
        PickerConfig{title:Some(msg!(HelpTitle)),show_search_hint:false,expandable:false,esc_clears_query:false,
            non_selectable:&[],non_selectable_clickable:&[],tabs:None,active_tab:0,filter_label:None,filter_key_hint:None,filter_active:false,
            header_note:None,action_keys:&[],disable_search:false,compact_bottom_bar:true,search_only_on_slash:false,vim_normal_first:false}
    }
    pub fn footer(&self)->&'static str{
        if self.detail.is_some(){msg!(Back)}
        else{msg!(NavDetails)}
    }
    /// Return true only when the help modal should close.
    pub fn handle(&mut self,event:&Event)->bool{
        if let Event::Key(k)=event{
            if k.kind==KeyEventKind::Release{return false;}
            if super::shortcuts::global(*k)==Some(Global::Help){return true;}
            if self.detail.is_some(){
                if k.code==KeyCode::Esc&&k.modifiers.is_empty(){self.detail=None;self.state.hit_areas=None;}
                return false;
            }
            if matches!(k.code,KeyCode::PageUp|KeyCode::PageDown)&&k.modifiers.is_empty(){
                let n=self.state.hit_areas.as_ref().map_or(5,|h|h.entry_indices.len()).max(1);
                self.state.selected=if k.code==KeyCode::PageUp{self.state.selected.saturating_sub(n)}
                    else{self.state.selected.saturating_add(n).min(self.rows.len().saturating_sub(1))};
                self.state.scroll_offset=None;self.state.hovered=None;
                return false;
            }
            if k.code==KeyCode::Enter&&k.modifiers.is_empty()
                && !self.state.hit_areas.as_ref().is_some_and(|h|h.entry_indices.contains(&self.state.selected)){
                self.state.scroll_offset=None;
                return false;
            }
        }
        if self.detail.is_some(){return false;}
        match handle_picker_input(event,&mut self.state,self.rows.len(),&Self::config()){
            PickerOutcome::Closed=>return true,
            PickerOutcome::QueryChanged=>self.refresh(None),
            PickerOutcome::Selected(i)=>match self.rows.get(i).copied(){
                Some(HelpRow::Section(g))=>{
                    // Filtering shows all matching sections; folding is a
                    // browse-mode action, not a hidden search filter.
                    if self.state.query().is_empty(){
                        self.collapsed[g]=!self.collapsed[g];
                        self.refresh(Some(HelpRow::Section(g)));
                    }
                },
                Some(HelpRow::Action(i))=>{self.detail=Some(i);self.state.hit_areas=None;},
                None=>{},
            },
            _=>{},
        }
        false
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme,heading:bool)->Option<(u16,u16)>{
        self.state.hit_areas=None;
        if area.width<24||area.height<4{return None;}
        let skip=u16::from(heading);
        if heading{buf.set_stringn(area.x,area.y," Keyboard shortcuts ",area.width as usize,theme.muted());}
        let area=Rect::new(area.x,area.y+skip,area.width,area.height-skip);
        if let Some(i)=self.detail{
            if let Some(a)=REGISTRY.all().get(i){
                let width=area.width as usize;
                let lines=[a.default_key.display_pretty(),a.description_local().to_owned(),msg!(KeysContext,groups()[category(a.context).unwrap_or(0)]),
                    a.command.map_or(String::new(),|c|format!("Command: {c}"))];
                let mut y=area.y;
                for (i,line) in lines.iter().enumerate(){
                    for part in textwrap::wrap(line,width.max(1)){
                        if y>=area.bottom(){break;}
                        buf.set_stringn(area.x,y,part.as_ref(),width,if i==0{theme.primary().add_modifier(Modifier::BOLD)}else{theme.primary()});
                        y+=1;
                    }
                    if y<area.bottom(){y+=1;}
                }
            }
            return None;
        }
        let search=Rect::new(area.x,area.y,area.width,1);
        let width=area.width.saturating_sub(10) as usize;
        let view=self.state.query_viewport(width);
        buf.set_string(area.x,area.y,msg!(SearchBox),theme.muted());
        buf.set_stringn(area.x+9,area.y,self.state.query().get(view.visible_byte_range).unwrap_or(""),width,theme.primary());
        let sep=if super::terminal_caps::TerminalCaps::detect().ascii{"-"}else{"\u{2500}"};
        buf.set_string(area.x,area.y+1,sep.repeat(area.width as usize),theme.muted());
        let count=area.height.saturating_sub(3) as usize;
        let total=self.rows.len();
        let start=self.state.scroll_offset.unwrap_or_else(||compute_scroll_offset(self.state.selected,total,count,0)).min(total.saturating_sub(count));
        self.state.scroll_offset=Some(start);
        let row_w=area.width.saturating_sub(if total>count{2}else{0});
        let mut item_rects=vec![];let mut entry_indices=vec![];
        for (offset,row) in self.rows.iter().skip(start).take(count).enumerate(){
            let i=start+offset;
            let rect=Rect::new(area.x,area.y+3+offset as u16,row_w,1);
            let y=rect.y;
            let selected=i==self.state.selected;
            match *row{
                HelpRow::Section(g)=>{
                    let folded=self.state.query().is_empty()&&self.collapsed[g];
                    let marker=if super::terminal_caps::TerminalCaps::detect().ascii{if folded{">"}else{"v"}}else if folded{"\u{25b8}"}else{"\u{25be}"};
                    let label=format!(" {marker} {} ",groups()[g]);
                    buf.set_stringn(rect.x,y,&label,row_w as usize,theme.primary().add_modifier(Modifier::BOLD));
                    let n=label.width().min(row_w as usize) as u16;
                    buf.set_string(rect.x+n,y,sep.repeat(row_w.saturating_sub(n) as usize),theme.muted());
                },
                HelpRow::Action(j)=>{
                    let a=&REGISTRY.all()[j];
                    let key=truncate_str(&a.default_key.display_pretty(),(row_w as usize/2).max(1));
                    let desc=truncate_str(a.description_local(),(row_w as usize).saturating_sub(key.width()+5));
                    buf.set_stringn(rect.x+2,y,desc,row_w.saturating_sub(2) as usize,theme.primary());
                    buf.set_string(rect.right().saturating_sub(key.width() as u16+1),y,key,theme.primary().add_modifier(Modifier::BOLD));
                }
            }
            if selected{buf.set_style(rect,theme.list_selection());}
            else if self.state.hovered==Some(i){buf.set_style(rect,theme.hover_overlay());}
            item_rects.push(rect);entry_indices.push(i);
        }
        if total>count&&count>0{super::render_scrollbar_styled(buf,Some(Rect::new(area.right()-1,area.y+3,1,count as u16)),total as u16,count as u16,start as u16,Style::default().bg(theme.bg_dark),Style::default().fg(theme.gray_dim));}
        if total==0&&count>0{buf.set_stringn(area.x,area.y+3," No matching shortcuts",area.width as usize,theme.muted());}
        self.state.hit_areas=Some(PickerHitAreas{close_button:Rect::default(),search_bar:search,item_rects,entry_indices,tab_rects:vec![],filter_rect:None});
        Some((area.x+9+view.cursor_display_column.min(width.saturating_sub(1)) as u16,area.y))
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn help_folds_filters_and_opens_read_only_detail(){
        let mut help=Help::default();
        let area=Rect::new(0,0,70,24);
        let theme=Theme::groknight();
        let key=|code|Event::Key(KeyEvent::new(code,crossterm::event::KeyModifiers::NONE));
        help.draw(&mut Buffer::empty(area),area,&theme,false);
        assert_eq!(help.rows[0],HelpRow::Section(0));
        assert!(!help.handle(&key(KeyCode::Enter)));
        assert!(help.collapsed[0]);
        help.state.set_query("dashboard");
        help.refresh(None);
        assert!(help.rows.iter().any(|r|matches!(r,HelpRow::Action(_))));
        help.state.selected=help.rows.iter().position(|r|matches!(r,HelpRow::Action(_))).unwrap();
        help.draw(&mut Buffer::empty(area),area,&theme,false);
        assert!(!help.handle(&key(KeyCode::Enter)));
        assert!(help.detail.is_some());
        assert!(!help.handle(&key(KeyCode::Esc)));
        assert!(help.detail.is_none());
        assert!(help.handle(&key(KeyCode::Esc)));
    }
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
