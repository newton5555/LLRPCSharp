//! Command palette adapter using the extracted Grok PickerState and input handler.
use std::collections::BTreeMap;
use crossterm::event::Event;
use ratatui::{buffer::Buffer, layout::Rect, style::{Modifier,Style},text::{Line,Span}};
use nucleo_matcher::{Config,Matcher,Utf32String,pattern::{CaseMatching,Normalization}};
use super::{Theme,truncate_str,history_pattern::MultiPattern,picker_core::*};
use unicode_width::UnicodeWidthStr;
#[derive(Clone,Debug,PartialEq,Eq)]
pub struct Entry {pub command:String,pub description:String}
#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum TagDraftKind{Read,Write}
impl TagDraftKind{
    pub fn draft(self,epc:&str)->String{
        format!("tag {} epc:{epc} ",match self{Self::Read=>"read",Self::Write=>"write"})
    }
}
pub struct Palette{
    pub state:PickerState,
    entries:Vec<Entry>,
    filtered:Vec<usize>,
    tag_mode:Option<TagDraftKind>,
}
pub enum Outcome{Stay,Close,Choose(String)}
// Adapt the grouped list used by Grok's command/shortcut pickers. The
// actual command string remains authoritative; category/label are presentation.
const GROUPS:[&str;8]=["Reader","Inventory","Tag Access","Configuration","Resources & Plans","Protocol & Diagnostics","Console","Other"];
fn group(command:&str)->usize{
    match command.split_whitespace().next().unwrap_or(""){
        "reader"|"connect"|"disconnect"|"caps"|"status"=>0,
        "inventory"=>1,
        "tag"|"/tags"=>2,
        "configuration"|"gpi"|"gpo"=>3,
        "rospec"|"accessspec"|"plan"|"resources"=>4,
        "protocol"|"frame"|"frames"|"diagnostics"|"expert"|"/diagnostics"=>5,
        c if c.starts_with('/')||matches!(c,"help"|"exit"|"quit")=>6,
        _=>7,
    }
}
fn command_label(command:&str)->String{
    match command{
        "connect"|"reader connect"=>"Connect reader".into(),
        "disconnect"|"reader disconnect"=>"Disconnect reader".into(),
        "caps"|"reader caps"=>"Reader capabilities".into(),
        "status"|"reader status"=>"Reader status".into(),
        "/commands"=>"Commands".into(),
        "/dashboard"=>"Dashboard".into(),
        "/diagnostics"=>"Diagnostics".into(),
        "/keys"=>"Keyboard shortcuts".into(),
        "/history"=>"Command history".into(),
        "/find"=>"Search output".into(),
        "/tags"=>"Choose tag for read".into(),
        "/tags write"=>"Choose tag for write".into(),
        "/tree"=>"Parameter tree".into(),
        "/confirm"=>"Prepare confirmation".into(),
        "/dismiss-confirmation"=>"Dismiss confirmation".into(),
        other=>{
            let mut text=other.trim_start_matches('/').replace('-', " ");
            if let Some(first)=text.get_mut(..1){first.make_ascii_uppercase();}
            text
        }
    }
}
#[derive(Clone,Copy)]
enum DisplayRow{Gap,Header(usize),Item(usize)}
fn config()->PickerConfig<'static>{
    PickerConfig{title:Some("Commands"),show_search_hint:false,expandable:false,esc_clears_query:false,
        non_selectable:&[],non_selectable_clickable:&[],tabs:None,active_tab:0,filter_label:None,filter_key_hint:None,filter_active:false,
        header_note:None,action_keys:&[],disable_search:false,compact_bottom_bar:true,search_only_on_slash:false,vim_normal_first:false}
}
impl Palette{
    pub fn catalog(commands:&[String],hints:&BTreeMap<String,String>,ops:&[crate::protocol::CommandMetadata])->Self{
        let mut p=Self::new(commands,hints);
        // Preserve SIM and legacy entries when no canonical path was advertised.
        for op in ops{
            if !commands.contains(&op.path){continue;}
            p.entries.retain(|e|e.command==op.path || !op.aliases.contains(&e.command));
            if let Some(entry)=p.entries.iter_mut().find(|e|e.command==op.path){
                for alias in &op.aliases{
                    if commands.contains(alias){entry.description.push(' ');entry.description.push_str(alias);}
                }
            }
        }
        p.refresh();
        p
    }
    pub fn new(commands:&[String],hints:&BTreeMap<String,String>)->Self{
        let mut entries:Vec<Entry>=commands.iter().map(|c|Entry{command:c.clone(),description:hints.get(c).cloned().unwrap_or_default()}).collect();
        for action in super::action_registry::REGISTRY.all(){
            if let Some(command)=action.command{
                entries.push(Entry{command:command.into(),description:format!("{} ({})",action.description,action.keys())});
            }
        }
        entries.push(Entry{command:"/tags".into(),description:"Choose observed EPC for a read draft".into()});
        entries.push(Entry{command:"/tags write".into(),description:"Choose observed EPC for a write draft (review required)".into()});
        entries.push(Entry{command:"/tree".into(),description:"Browse latest typed parameter tree snapshot".into()});
        entries.push(Entry{command:"/confirm".into(),description:"Prepare current confirmation draft; does not execute".into()});
        entries.push(Entry{command:"/dismiss-confirmation".into(),description:"Hide current confirmation helper".into()});
        // Stable order within categories retains Host order and canonical command identity.
        let mut seen=std::collections::BTreeSet::new();
        entries.retain(|e|seen.insert(e.command.clone()));
        entries.sort_by_key(|e|group(&e.command));
        let filtered=(0..entries.len()).collect();
        Self{state:PickerState::input_active(),entries,filtered,tag_mode:None}
    }
    pub fn tags(entries:Vec<Entry>,kind:TagDraftKind)->Self{
        let filtered=(0..entries.len()).collect();
        Self{state:PickerState::input_active(),entries,filtered,tag_mode:Some(kind)}
    }
    pub fn tag_kind(&self)->Option<TagDraftKind>{self.tag_mode}
    fn selected_command(&self)->Option<&str>{
        self.filtered.get(self.state.selected).and_then(|&i|self.entries.get(i)).map(|e|e.command.as_str())
    }
    #[cfg(test)]
    pub fn sync_catalog(&mut self,commands:&[String],hints:&BTreeMap<String,String>){
        self.sync_operations(commands,hints,&[]);
    }
    pub fn sync_operations(&mut self,commands:&[String],hints:&BTreeMap<String,String>,ops:&[crate::protocol::CommandMetadata]){
        if self.tag_mode.is_some(){return;}
        let selected=self.selected_command().map(str::to_owned);
        self.entries=Self::catalog(commands,hints,ops).entries;
        self.refresh();
        if let Some(command)=selected.filter(|_|!self.entries.iter().any(|e|e.command==self.state.query())){
            if let Some(i)=self.filtered.iter().position(|&i|self.entries[i].command==command){self.state.selected=i;}
        }
    }
    fn refresh(&mut self){
        self.state.selected=0;
        self.state.scroll_offset=None;
        self.state.hovered=None;
        self.state.hit_areas=None;
        let query=self.state.query();
        if query.is_empty(){self.filtered=(0..self.entries.len()).collect();return;}
        let mut matcher=Matcher::new(Config::DEFAULT);
        let mut pattern=MultiPattern::new(1);
        pattern.reparse(0,query,CaseMatching::Smart,Normalization::Smart,false);
        let mut scores=Vec::new();
        for (i,e) in self.entries.iter().enumerate(){
            let hay=if self.tag_mode.is_some(){format!("{} {}",e.command,e.description)}else{format!("{} {} {} {}",e.command,e.description,command_label(&e.command),GROUPS[group(&e.command)])};
            let text=Utf32String::from(hay.as_str());
            if let Some(score)=pattern.score(std::slice::from_ref(&text),&mut matcher){scores.push((i,score));}
        }
        scores.sort_by(|a,b|{
            let exact=|i:usize|self.entries[i].command.eq_ignore_ascii_case(query);
            exact(b.0).cmp(&exact(a.0)).then(b.1.cmp(&a.1)).then(a.0.cmp(&b.0))
        });
        self.filtered=scores.into_iter().map(|(i,_)|i).collect();
        clamp_picker_selection(&mut self.state,self.filtered.len(),&[]);
    }
    pub fn handle(&mut self,event:&Event)->Outcome{
        use crossterm::event::{KeyCode,KeyEventKind,KeyModifiers};
        // A wheel-scrolled or newly filtered list must not accept a row that
        // has not actually been painted. First Enter reveals, never dispatches.
        if matches!(event,Event::Key(k) if k.code==KeyCode::Enter&&k.modifiers==KeyModifiers::NONE&&k.kind!=KeyEventKind::Release)
            && !self.state.hit_areas.as_ref().is_some_and(|h|h.entry_indices.contains(&self.state.selected)){
            self.state.scroll_offset=None;
            self.state.hovered=None;
            return Outcome::Stay;
        }
        match handle_picker_input(event,&mut self.state,self.filtered.len(),&config()){
            PickerOutcome::Closed=>Outcome::Close,
            PickerOutcome::Selected(i)=>self.filtered.get(i).and_then(|&i|self.entries.get(i)).map_or(Outcome::Stay,|e|Outcome::Choose(e.command.clone())),
            PickerOutcome::QueryChanged=>{self.refresh();Outcome::Stay},
            _=>Outcome::Stay,
        }
    }
    pub fn modal_title(&self)->&'static str{
        match self.tag_mode{
            Some(TagDraftKind::Read)=>"Tag sample snapshot | Read draft",
            Some(TagDraftKind::Write)=>"Tag sample snapshot | Write draft",
            None=>"Command palette",
        }
    }
    pub fn modal_footer(&self)->&'static str{
        if self.tag_mode.is_some(){"Enter prepare draft | Esc close"}
        else if super::terminal_caps::TerminalCaps::detect().ascii{"Up/Down nav | Enter select | Esc close"}
        else{"\u{2191}/\u{2193} nav | Enter select | Esc close"}
    }
    /// Inline panel keeps the split header. Fullscreen dialogs use [`draw_in_modal`].
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme)->Option<(u16,u16)>{
        self.state.hit_areas=None;
        let frame=render_bordered_frame(buf,area,theme.prompt_border_active,theme.bg_base)?;
        let title=if let Some(kind)=self.tag_mode{
            match kind{TagDraftKind::Read=>" Tag sample snapshot | Read draft ",TagDraftKind::Write=>" Tag sample snapshot | Write draft "}
        }else{" Command palette "};
        let close=Rect::new(frame.title_row.right().saturating_sub(3),frame.title_row.y,3,1);
        let title=truncate_str(title,frame.title_row.width.saturating_sub(3) as usize);
        buf.set_string(frame.title_row.x,frame.title_row.y,title,theme.primary().add_modifier(Modifier::BOLD));
        buf.set_string(close.x,close.y,"[x]",if self.state.close_hovered{theme.primary().add_modifier(Modifier::BOLD)}else{theme.muted()});
        self.paint_entries(buf,frame.content,close,theme,true)
    }
    /// List only. The modal window already drew the border, title, close button, and footer.
    pub fn draw_in_modal(&mut self,buf:&mut Buffer,content:Rect,close:Rect,theme:&Theme)->Option<(u16,u16)>{
        self.state.hit_areas=None;
        if self.tag_mode.is_some(){self.paint_entries(buf,content,close,theme,false)}
        else{self.paint_grouped(buf,content,close,theme)}
    }
    /// The picker indices stay logical even when visual category headings
    /// consume additional rows. A heading is never a selectable/clickable item.
    fn display_rows(&self)->Vec<DisplayRow>{
        if !self.state.query().is_empty(){
            return (0..self.filtered.len()).map(DisplayRow::Item).collect();
        }
        let mut rows=Vec::new();
        for g in 0..GROUPS.len(){
            let items=self.filtered.iter().enumerate().filter(|(_,i)|group(&self.entries[**i].command)==g).map(|(i,_)|i).collect::<Vec<_>>();
            if !items.is_empty(){
                if !rows.is_empty(){rows.push(DisplayRow::Gap);}
                rows.push(DisplayRow::Header(g));
                rows.extend(items.into_iter().map(DisplayRow::Item));
            }
        }
        rows
    }
    fn paint_grouped(&mut self,buf:&mut Buffer,content:Rect,close:Rect,theme:&Theme)->Option<(u16,u16)>{
        if content.width<24||content.height<4{return None;}
        let search=Rect::new(content.x,content.y,content.width,1);
        let query_width=content.width.saturating_sub(20) as usize;
        let view=self.state.query_viewport(query_width);
        let query=self.state.query().get(view.visible_byte_range).unwrap_or("");
        buf.set_string(content.x,content.y," search: ",theme.muted());
        buf.set_stringn(content.x+9,content.y,query,query_width,theme.primary());
        let count=format!("{}/{}",self.filtered.len(),self.entries.len());
        buf.set_string(content.right().saturating_sub(count.width() as u16+1),content.y,count,theme.muted());
        let line=if super::terminal_caps::TerminalCaps::detect().ascii{"-"}else{"\u{2500}"};
        buf.set_string(content.x,content.y+1,line.repeat(content.width as usize),theme.muted());
        let visual=self.display_rows();
        let height=content.height.saturating_sub(3) as usize;
        let selected_visual=visual.iter().position(|r|matches!(r,DisplayRow::Item(i) if *i==self.state.selected)).unwrap_or(0);
        let start=self.state.scroll_offset.unwrap_or_else(||compute_scroll_offset(selected_visual,visual.len(),height,0)).min(visual.len().saturating_sub(height));
        self.state.scroll_offset=Some(start);
        let width=content.width.saturating_sub(if visual.len()>height{2}else{0});
        let mut item_rects=Vec::new();
        let mut entry_indices=Vec::new();
        for (offset,row) in visual.iter().skip(start).take(height).enumerate(){
            let y=content.y+3+offset as u16;
            let rect=Rect::new(content.x,y,width,1);
            match *row{
                DisplayRow::Gap=>{},
                DisplayRow::Header(g)=>{
                    let heading=format!(" {} ",GROUPS[g]);
                    buf.set_stringn(rect.x,y,&heading,width as usize,theme.primary().add_modifier(Modifier::BOLD));
                    let n=heading.width().min(width as usize) as u16;
                    buf.set_string(rect.x+n,y,line.repeat(width.saturating_sub(n) as usize),theme.muted());
                }
                DisplayRow::Item(i)=>{
                    let e=&self.entries[self.filtered[i]];
                    let selected=i==self.state.selected;
                    let hovered=self.state.hovered==Some(i)&&!selected;
                    let base=theme.primary().bg(theme.bg_base);
                    buf.set_style(rect,base);
                    let key=truncate_str(&e.command,(width as usize/2).max(1));
                    let label=truncate_str(&command_label(&e.command),(width as usize).saturating_sub(key.width()+5));
                    let marker=if super::terminal_caps::TerminalCaps::detect().ascii{"* "}else{"\u{25c6} "};
                    buf.set_stringn(rect.x+1,y,format!("{marker}{label}"),width.saturating_sub(1) as usize,base);
                    buf.set_string(rect.right().saturating_sub(key.width() as u16+1),y,key,theme.muted());
                    if selected{buf.set_style(rect,theme.list_selection());}
                    else if hovered{buf.set_style(rect,theme.hover_overlay());}
                    item_rects.push(rect);entry_indices.push(i);
                }
            }
        }
        if visual.len()>height{
            super::render_scrollbar_styled(buf,Some(Rect::new(content.right()-1,content.y+3,1,height as u16)),visual.len().min(u16::MAX as usize) as u16,height as u16,start.min(u16::MAX as usize) as u16,Style::default().bg(theme.bg_dark),Style::default().fg(theme.gray_bright).bg(theme.bg_dark));
        }
        if visual.is_empty(){buf.set_stringn(content.x,content.y+3," No matching commands",content.width as usize,theme.muted());}
        self.state.hit_areas=Some(PickerHitAreas{close_button:close,search_bar:search,item_rects,entry_indices,tab_rects:vec![],filter_rect:None});
        Some((content.x+9+view.cursor_display_column.min(query_width.saturating_sub(1)) as u16,content.y))
    }
    fn paint_entries(&mut self,buf:&mut Buffer,content:Rect,close:Rect,theme:&Theme,footer:bool)->Option<(u16,u16)>{
        let search=Rect::new(content.x,content.y,content.width,1);
        let total=self.filtered.len();
        let counter=format!("{}/{}",total,self.entries.len());
        let reserve=if content.width>=32{counter.width() as u16+2}else{0};
        let query_width=content.width.saturating_sub(10+reserve) as usize;
        // Same canonical query editor and viewport as upstream Grok.
        let view=self.state.query_viewport(query_width);
        let visible=self.state.query().get(view.visible_byte_range).unwrap_or("");
        buf.set_string(content.x,content.y," search: ",theme.muted());
        buf.set_string(content.x+9,content.y,visible,theme.primary());
        if reserve>0{buf.set_string(content.right()-reserve+1,content.y,&counter,theme.muted());}
        // Optional divider, reclaim its row at minimal usable height.
        let divider=u16::from(content.height>=5);
        if divider>0{
            let glyph=if super::terminal_caps::TerminalCaps::detect().ascii{"-"}else{"\u{2500}"};
            buf.set_string(content.x,content.y+1,glyph.repeat(content.width as usize),theme.muted());
        }
        let footer_rows=u16::from(footer);
        let rows=content.height.saturating_sub(1+divider+footer_rows) as usize;
        let start=self.state.scroll_offset.unwrap_or_else(||compute_scroll_offset(self.state.selected,total,rows,0)).min(total.saturating_sub(rows));
        // Anchor subsequent wheel events to the viewport that was painted.
        self.state.scroll_offset=Some(start);
        let scrollbar=total>rows&&rows>0;
        let row_width=content.width.saturating_sub(if scrollbar{2}else{0});
        let longest=self.filtered.iter().map(|&i|self.entries[i].command.width()).max().unwrap_or(0)+2;
        let label_w=if row_width<34{row_width as usize}else if self.tag_mode.is_some(){(row_width as usize*2/3).min(longest.max(12))}else{(row_width as usize*3/5).min(42).min(longest.max(12))};
        let mut item_rects=Vec::new();let mut entry_indices=Vec::new();
        for (row,&index) in self.filtered.iter().skip(start).take(rows).enumerate(){
            let idx=start+row;
            let item=&self.entries[index];
            let y=content.y+1+divider+row as u16;
            let rect=Rect::new(content.x,y,row_width,1);
            let selected=idx==self.state.selected;
            let hovered=self.state.hovered==Some(idx)&&!selected;
            let bg=if selected{theme.bg_visual}else if hovered{theme.bg_hover}else{theme.bg_base};
            let style=theme.primary().bg(bg);
            buf.set_style(rect,style);
            let budget=label_w.saturating_sub(2);
            let label=if self.tag_mode.is_some()&&item.command.is_ascii()&&item.command.len()>budget&&budget>=9{
                // EPC is validated ASCII hex. Preserve both ends to distinguish similar identifiers.
                let first=(budget-1)/2;let last=budget-1-first;
                format!("{}\u{2026}{}",&item.command[..first],&item.command[item.command.len()-last..])
            }else{truncate_str(&item.command,budget)};
            let description=truncate_str(&item.description,(row_width as usize).saturating_sub(label_w+2));
            let prefix=if selected{super::prompt_arrow()}else{"  "};
            let label=format!("{prefix}{label}");
            let gap=" ".repeat(label_w.saturating_sub(label.width())+if description.is_empty(){0}else{2});
            buf.set_line(content.x,y,&Line::from(vec![Span::styled(label,style.add_modifier(if selected{Modifier::BOLD}else{Modifier::empty()})),Span::styled(gap,style),Span::styled(description,theme.muted().bg(bg))]),row_width);
            if selected{buf.set_style(rect,theme.list_selection());}else if hovered{buf.set_style(rect,theme.hover_overlay());}
            item_rects.push(rect);entry_indices.push(idx);
        }
        if scrollbar{
            super::render_scrollbar_styled(buf,Some(Rect::new(content.right()-1,content.y+1+divider,1,rows as u16)),total.min(u16::MAX as usize) as u16,rows as u16,start.min(u16::MAX as usize) as u16,Style::default().bg(theme.bg_dark),Style::default().fg(theme.gray_bright).bg(theme.bg_dark));
        }
        if total==0&&rows>0{buf.set_string(content.x,content.y+1+divider,if self.tag_mode.is_some(){" No matching sampled EPCs"}else{" No matching commands"},theme.muted());}
        if footer && content.height>=3{
            let footer_y=content.bottom().saturating_sub(1);
            buf.set_string(content.x,footer_y,truncate_str(if self.tag_mode.is_some(){" Enter prepare draft | Esc close | EPC match not proof of uniqueness"}else{" Enter select | Esc close | Up/Down nav"},content.width as usize),theme.muted());
        }
        self.state.hit_areas=Some(PickerHitAreas{close_button:close,search_bar:search,item_rects,entry_indices,tab_rects:vec![],filter_rect:None});
        Some((content.x+9+view.cursor_display_column.min(query_width.saturating_sub(1)) as u16,content.y))
    }
}
#[cfg(test)]
mod tests{
    use super::*;
    use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
    fn key(c:KeyCode)->Event{Event::Key(KeyEvent::new(c,KeyModifiers::NONE))}
    fn paint(p:&mut Palette,area:Rect){
        let mut b=Buffer::empty(area);
        p.draw(&mut b,area,&Theme::groknight());
    }
    #[test]fn advertised_alias_is_searchable_without_a_duplicate_row(){
        let ops=serde_json::from_str::<Vec<crate::protocol::CommandMetadata>>(r#"[{"path":"reader capabilities","aliases":["caps"],"requiresConnection":true}]"#).unwrap();
        let mut p=Palette::catalog(&["caps".into(),"reader capabilities".into()],&BTreeMap::new(),&ops);
        assert_eq!(p.entries.iter().filter(|e|!e.command.starts_with('/')).count(),1);
        for c in "caps".chars(){p.handle(&key(KeyCode::Char(c)));}
        assert_eq!(p.selected_command(),Some("reader capabilities"));
    }
    #[test]fn wheel_scrolled_hidden_selection_requires_reveal_before_accept(){
        use crossterm::event::{MouseEvent,MouseEventKind};
        let cmds=(0..30).map(|i|format!("reader command {i:02}")).collect::<Vec<_>>();
        let mut p=Palette::new(&cmds,&BTreeMap::new());
        let a=Rect::new(0,0,80,14);
        paint(&mut p,a);
        let wheel=Event::Mouse(MouseEvent{kind:MouseEventKind::ScrollDown,column:4,row:6,modifiers:KeyModifiers::NONE});
        for _ in 0..3{p.handle(&wheel);paint(&mut p,a);}
        assert!(!p.state.hit_areas.as_ref().unwrap().entry_indices.contains(&0));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Stay));
        paint(&mut p,a);
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="reader command 00"));
    }
    #[test]fn grouped_headings_never_become_picker_targets(){
        let mut p=Palette::new(&["inventory start".into(),"status".into()],&BTreeMap::new());
        let area=Rect::new(0,0,80,24);
        let mut b=Buffer::empty(area);
        p.draw_in_modal(&mut b,area,Rect::default(),&Theme::groknight());
        let hit=p.state.hit_areas.as_ref().unwrap();
        assert!(hit.item_rects.iter().all(|r|r.y!=3));
        assert_eq!(p.selected_command(),Some("status"));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="status"));
    }
    #[test]fn catalog_refresh_preserves_identity_but_requires_repaint(){
        let mut p=Palette::new(&["status".into(),"inventory start".into()],&BTreeMap::new());
        p.handle(&key(KeyCode::Down));
        paint(&mut p,Rect::new(0,0,80,14));
        p.sync_catalog(&["connect".into(),"status".into(),"inventory start".into()],&BTreeMap::new());
        assert_eq!(p.selected_command(),Some("inventory start"));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Stay));
        paint(&mut p,Rect::new(0,0,80,14));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="inventory start"));
    }
    #[test]fn minimal_visible_picker_has_one_row_and_clipped_picker_none(){
        let mut p=Palette::new(&["status".into()],&BTreeMap::new());
        paint(&mut p,Rect::new(0,0,24,6));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Stay));
        paint(&mut p,Rect::new(0,0,24,7));
        assert_eq!(p.state.hit_areas.as_ref().unwrap().item_rects.len(),1);
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="status"));
    }
    #[test]fn fuzzy_command_and_select(){
        let mut p=Palette::new(&["inventory start".into(),"status".into()],&BTreeMap::new());
        for c in "invstr".chars(){p.handle(&key(KeyCode::Char(c)));}
        paint(&mut p,Rect::new(0,0,80,14));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="inventory start"));
    }
    #[test]fn catalog_arrives_after_open(){
        let mut p=Palette::new(&[],&BTreeMap::new());
        for c in "status".chars(){p.handle(&key(KeyCode::Char(c)));}
        p.sync_catalog(&["status".into()],&BTreeMap::new());
        assert_eq!(p.state.query(),"status");
        paint(&mut p,Rect::new(0,0,80,14));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="status"));
    }
    #[test]fn command_palette_excludes_interactive_theme_switching(){
        let p=Palette::new(&["status".into()],&BTreeMap::new());
        assert!(!p.entries.iter().any(|e|e.command=="/theme"||e.command=="/t"));
    }
    #[test]fn tag_picker_preserves_snapshot_and_prepares_only_explicit_target(){
        let mut p=Palette::tags(vec![Entry{command:"AABB".into(),description:"Ant 1 | 5 reads".into()},Entry{command:"CCDD".into(),description:"Ant 2 | 9 reads".into()}],TagDraftKind::Write);
        p.handle(&key(KeyCode::Down));
        p.sync_catalog(&["status".into()],&BTreeMap::new());
        paint(&mut p,Rect::new(0,0,80,14));
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Choose(ref c) if c=="CCDD"));
        assert_eq!(p.tag_kind().unwrap().draft("CCDD"),"tag write epc:CCDD ");
        assert_eq!(TagDraftKind::Read.draft("AABB"),"tag read epc:AABB ");
    }
    #[test]fn empty_match_never_submits_query(){
        let mut p=Palette::new(&["status".into()],&BTreeMap::new());
        for c in "zzzzzzz".chars(){p.handle(&key(KeyCode::Char(c)));}
        assert!(matches!(p.handle(&key(KeyCode::Enter)),Outcome::Stay));
        assert!(matches!(p.handle(&key(KeyCode::Esc)),Outcome::Close));
    }
}
