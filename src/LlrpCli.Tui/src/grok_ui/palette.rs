//! Command palette adapter using the extracted Grok PickerState and input handler.
use std::collections::BTreeMap;
use crossterm::event::Event;
use ratatui::{buffer::Buffer, layout::Rect, style::Modifier,text::{Line,Span}};
use nucleo_matcher::{Config,Matcher,Utf32String,pattern::{CaseMatching,Normalization}};
use super::{Theme,truncate_str,history_pattern::MultiPattern,picker_core::*};
use unicode_width::UnicodeWidthStr;
#[derive(Clone,Debug,PartialEq,Eq)]
pub struct Entry {pub command:String,pub description:String}
pub struct Palette{
    pub state:PickerState,
    entries:Vec<Entry>,
    filtered:Vec<usize>,
    theme_mode:bool,
}
pub enum Outcome{Stay,Close,Choose(String)}
fn config()->PickerConfig<'static>{
    PickerConfig{title:Some("Commands"),show_search_hint:false,expandable:false,esc_clears_query:false,
        non_selectable:&[],non_selectable_clickable:&[],tabs:None,active_tab:0,filter_label:None,filter_key_hint:None,filter_active:false,
        header_note:None,action_keys:&[],disable_search:false,compact_bottom_bar:true,search_only_on_slash:false,vim_normal_first:false}
}
impl Palette{
    pub fn new(commands:&[String],hints:&BTreeMap<String,String>)->Self{
        let mut entries:Vec<Entry>=commands.iter().map(|c|Entry{command:c.clone(),description:hints.get(c).cloned().unwrap_or_default()}).collect();
        for action in super::action_registry::REGISTRY.all(){
            if let Some(command)=action.command{
                entries.push(Entry{command:command.into(),description:format!("{} ({})",action.description,action.keys())});
            }
        }
        entries.push(Entry{command:"/theme".into(),description:"List or switch session theme".into()});
        let filtered=(0..entries.len()).collect();
        Self{state:PickerState::input_active(),entries,filtered,theme_mode:false}
    }
    pub fn themes(manager:super::theme_manager::ThemeManager)->Self{
        use super::theme_manager::{ThemeKind,ColorLevel};
        let entries:Vec<Entry>=std::iter::once(&ThemeKind::Auto).chain(ThemeKind::ALL.iter())
            .filter(|k|!k.requires_truecolor()||manager.level==ColorLevel::TrueColor)
            .map(|k|Entry{command:k.display_name().into(),description:format!("{}{}",if *k==ThemeKind::Auto{"Follow system appearance".into()}else{k.aliases().join(", ")},if *k==manager.kind{" (active)"}else{""})}).collect();
        let filtered=(0..entries.len()).collect();
        let mut state=PickerState::input_active();
        state.selected=entries.iter().position(|e|e.command==manager.kind.display_name()).unwrap_or(0);
        Self{state,entries,filtered,theme_mode:true}
    }
    pub fn is_theme(&self)->bool{self.theme_mode}
    pub fn selected_theme(&self)->Option<super::theme_manager::ThemeKind>{
        if !self.theme_mode{return None;}
        self.filtered.get(self.state.selected).and_then(|&i|self.entries.get(i)).and_then(|e|super::theme_manager::ThemeKind::from_name(&e.command))
    }
    pub fn sync_catalog(&mut self,commands:&[String],hints:&BTreeMap<String,String>){if self.theme_mode{return;}self.entries=Self::new(commands,hints).entries;self.state.selected=0;self.state.scroll_offset=None;self.state.hit_areas=None;self.refresh();}
    fn refresh(&mut self){
        let query=self.state.query();
        if query.is_empty(){self.filtered=(0..self.entries.len()).collect();return;}
        let mut matcher=Matcher::new(Config::DEFAULT);
        let mut pattern=MultiPattern::new(1);
        pattern.reparse(0,query,CaseMatching::Smart,Normalization::Smart,false);
        let mut scores=Vec::new();
        for (i,e) in self.entries.iter().enumerate(){
            let text=Utf32String::from(format!("{} {}",e.command,e.description).as_str());
            if let Some(score)=pattern.score(std::slice::from_ref(&text),&mut matcher){scores.push((i,score));}
        }
        scores.sort_by(|a,b|b.1.cmp(&a.1).then(a.0.cmp(&b.0)));
        self.filtered=scores.into_iter().map(|(i,_)|i).collect();
        clamp_picker_selection(&mut self.state,self.filtered.len(),&[]);
    }
    pub fn handle(&mut self,event:&Event)->Outcome{
        match handle_picker_input(event,&mut self.state,self.filtered.len(),&config()){
            PickerOutcome::Closed=>Outcome::Close,
            PickerOutcome::Selected(i)=>self.filtered.get(i).and_then(|&i|self.entries.get(i)).map_or(Outcome::Stay,|e|Outcome::Choose(e.command.clone())),
            PickerOutcome::QueryChanged=>{self.refresh();Outcome::Stay},
            _=>Outcome::Stay,
        }
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme)->Option<(u16,u16)>{
        self.state.hit_areas=None;
        let frame=render_bordered_frame(buf,area,theme.prompt_border_active,theme.bg_base)?;
        let title=if self.theme_mode{" Theme picker "}else{" Command palette "};
        buf.set_string(frame.title_row.x,frame.title_row.y,title,theme.primary().add_modifier(Modifier::BOLD));
        let close=Rect::new(frame.title_row.right().saturating_sub(3),frame.title_row.y,3,1);
        buf.set_string(close.x,close.y,"[x]",theme.muted());
        let content=frame.content;
        let search=Rect::new(content.x,content.y,content.width,1);
        let query_width=content.width.saturating_sub(10) as usize;
        // PickerState keeps canonical edit buffer; render its visible query with the original single-line viewport.
        let view=self.state.query_viewport(query_width);
        let visible=self.state.query().get(view.visible_byte_range).unwrap_or("");
        buf.set_string(content.x,content.y," search: ",theme.muted());
        buf.set_string(content.x+9,content.y,visible,theme.primary());
        let rows=content.height.saturating_sub(2) as usize;
        let total=self.filtered.len();
        let start=self.state.scroll_offset.unwrap_or_else(||compute_scroll_offset(self.state.selected,total,rows,0)).min(total.saturating_sub(rows));
        let mut item_rects=Vec::new();let mut entry_indices=Vec::new();
        for (row,&index) in self.filtered.iter().skip(start).take(rows).enumerate(){
            let idx=start+row;
            let item=&self.entries[index];
            let y=content.y+1+row as u16;
            let rect=Rect::new(content.x,y,content.width,1);
            let selected=idx==self.state.selected;
            let bg=if selected{theme.bg_visual}else{theme.bg_base};
            let style=theme.primary().bg(bg);
            buf.set_style(rect,style);
            let label_w=(content.width/2).min(32).max(4) as usize;
            let label=truncate_str(&item.command,label_w.saturating_sub(2));
            let description=truncate_str(&item.description,(content.width as usize).saturating_sub(label_w));
            let prefix=if selected{super::prompt_arrow()}else{"  "};
            let label=format!("{prefix}{label}");
            let gap=" ".repeat(label_w.saturating_sub(label.width()));
            buf.set_line(content.x,y,&Line::from(vec![Span::styled(label,style.add_modifier(if selected{Modifier::BOLD}else{Modifier::empty()})),Span::styled(gap,style),Span::styled(description,theme.muted().bg(bg))]),content.width);
            item_rects.push(rect);entry_indices.push(idx);
        }
        if total==0&&rows>0{buf.set_string(content.x,content.y+1,if self.theme_mode{" No matching themes"}else{" No matching commands"},theme.muted());}
        let footer=content.bottom().saturating_sub(1);
        buf.set_string(content.x,footer,truncate_str(if self.theme_mode{" Enter apply | Esc restore | Up/Down preview"}else{" Enter select | Esc close | Up/Down nav"},content.width as usize),theme.muted());
        self.state.hit_areas=Some(PickerHitAreas{close_button:close,search_bar:search,item_rects,entry_indices,tab_rects:vec![],filter_rect:None});
        Some((content.x+9+view.cursor_display_column.min(query_width.saturating_sub(1)) as u16,content.y))
    }
}
#[cfg(test)]
mod tests{
    use super::*;
    use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
    fn key(c:KeyCode)->Event{Event::Key(KeyEvent::new(c,KeyModifiers::NONE))}
    #[test]fn fuzzy_command_and_select(){
        let mut p=Palette::new(&["inventory start".into(),"status".into()],&BTreeMap::new());
        for c in "invstr".chars(){p.handle(&key(KeyCode::Char(c)));}
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="inventory start"));
    }
    #[test]fn catalog_arrives_after_open(){
        let mut p=Palette::new(&[],&BTreeMap::new());
        for c in "status".chars(){p.handle(&key(KeyCode::Char(c)));}
        p.sync_catalog(&["status".into()],&BTreeMap::new());
        assert_eq!(p.state.query(),"status");
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="status"));
    }
    #[test]fn theme_selection_starts_at_current_and_filters_aliases(){
        use super::super::theme_manager::{ThemeManager,ThemeKind,ColorLevel};
        let mut p=Palette::themes(ThemeManager{kind:ThemeKind::GrokNight,level:ColorLevel::TrueColor});
        assert_eq!(p.selected_theme(),Some(ThemeKind::GrokNight));
        p.handle(&key(KeyCode::Down));assert_eq!(p.selected_theme(),Some(ThemeKind::GrokDay));
        for c in "rosepine".chars(){p.handle(&key(KeyCode::Char(c)));}
        assert_eq!(p.selected_theme(),Some(ThemeKind::RosePineMoon));
        assert!(matches!(p.handle(&key(KeyCode::Esc)),Outcome::Close));
    }
    #[test]fn empty_match_never_submits_query(){
        let mut p=Palette::new(&["status".into()],&BTreeMap::new());
        for c in "zzzzzzz".chars(){p.handle(&key(KeyCode::Char(c)));}
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Stay));
        assert!(matches!(p.handle(&key(KeyCode::Esc)),Outcome::Close));
    }
}
