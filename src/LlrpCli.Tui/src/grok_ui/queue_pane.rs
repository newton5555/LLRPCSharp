//! Local queued-command model and original Grok ListPane adapter.
//! Stable IDs survive dequeue/reorder; edits apply to unsent commands only.
use std::collections::VecDeque;
use crossterm::event::{KeyCode,KeyEvent,MouseEvent,MouseEventKind};
#[cfg(test)]
use crossterm::event::KeyModifiers;
use ratatui::{buffer::Buffer,layout::Rect,text::Line,widgets::StatefulWidget};
use super::{Theme,truncate_str,line_editor::LineEditor,list_pane::{ListItem,ListPane,ListPaneState,ListPaneStyle,ListPaneConfig,WrapMode}};

#[derive(Debug)]
struct Command {id:u64,text:String}
#[derive(Debug,Default)]
pub struct CommandQueue { rows:VecDeque<Command>, next:u64 }
impl CommandQueue{
    pub fn len(&self)->usize{self.rows.len()}
    pub fn is_empty(&self)->bool{self.rows.is_empty()}
    pub fn clear(&mut self){self.rows.clear();}
    pub fn push_back(&mut self,text:String){self.next=self.next.checked_add(1).expect("queue id overflow");self.rows.push_back(Command{id:self.next,text});}
    pub fn pop_front(&mut self)->Option<String>{self.rows.pop_front().map(|c|c.text)}
}
struct Row {id:u64,prefix:Line<'static>,content:Line<'static>}
impl ListItem for Row{
    fn stable_id(&self)->u64{self.id}
    fn content(&self)->&Line<'_>{&self.content}
    fn prefix(&self)->Option<Line<'_>>{Some(self.prefix.clone())}
}
#[derive(Debug)]
pub struct QueuePane{
    state:ListPaneState,
    edit:Option<(u64,LineEditor)>,
    area:Rect,
}
impl Default for QueuePane{
    fn default()->Self{
        Self{state:ListPaneState::new_with_config(WrapMode::NoWrap,false,ListPaneConfig{wrap_toggle_enabled:false,..Default::default()}),edit:None,area:Rect::new(0,0,120,3)}
    }
}
#[derive(Debug,PartialEq,Eq)]
pub enum Route{Stay,Close}
impl QueuePane{
    pub fn editing(&self)->bool{self.edit.is_some()}
    pub fn height(&self,n:usize)->u16{1+n.clamp(1,3) as u16}
    fn rows(q:&CommandQueue)->Vec<Row>{
        q.rows.iter().enumerate().map(|(i,c)|Row{id:c.id,prefix:Line::from(format!("#{} ",i+1)),content:Line::from(c.text.clone())}).collect()
    }
    fn prepare(&mut self,rows:&[Row]){
        let old=self.state.selected_index().unwrap_or(0);
        let missing=self.state.selected_id().is_none_or(|id|!rows.iter().any(|r|r.id==id));
        self.state.prepare_layout(rows,self.area.width,self.area.height);
        if (missing||self.state.selected_index().is_none())&&!rows.is_empty(){
            self.state.select_at(old.min(rows.len()-1),rows);
        }
        self.state.reveal_selection();
    }
    pub fn sync(&mut self,q:&CommandQueue){
        if self.edit.as_ref().is_some_and(|(id,_)|!q.rows.iter().any(|c|c.id==*id)){self.edit=None;}
        self.prepare(&Self::rows(q));
    }
    pub fn paste(&mut self,text:&str){if let Some((_,e))=self.edit.as_mut(){e.insert_paste_with_byte_limit(text,16384);}}
    pub fn key(&mut self,k:KeyEvent,q:&mut CommandQueue)->Route{
        self.sync(q);
        let bare=k.modifiers.is_empty();
        if let Some((id,e))=self.edit.as_mut(){
            if bare&&k.code==KeyCode::Esc{self.edit=None;return Route::Stay;}
            if bare&&k.code==KeyCode::Enter{
                let text=e.text().trim();
                if !text.is_empty()&&text.len()<=16384{
                    if let Some(row)=q.rows.iter_mut().find(|c|c.id==*id){row.text=text.to_owned();}
                    self.edit=None;
                }
                return Route::Stay;
            }
            if e.text().len()<16384||!matches!(k.code,KeyCode::Char(_)){e.handle_key(&k);}
            return Route::Stay;
        }
        use super::action_registry::{REGISTRY,ActionId as A,When};
        let rows=Self::rows(q);
        let selected=self.state.selected_index();
        match REGISTRY.lookup(&k,When::QueueFocused){
            Some(A::Dismiss)=>return Route::Close,
            Some(A::Up)=>self.state.select_prev(&rows),
            Some(A::Down)=>{
                if selected.is_none_or(|i|i+1>=q.len()){return Route::Close;}
                self.state.select_next(&rows);
            },
            Some(A::PageUp)=>self.state.page_up(&rows),
            Some(A::PageDown)=>self.state.page_down(&rows),
            Some(A::QueueRemove)=>{if let Some(i)=selected{q.rows.remove(i);self.sync(q);}},
            Some(A::QueueEdit)=>{
                if let Some(c)=selected.and_then(|i|q.rows.get(i)){let mut e=LineEditor::default();e.set_text(&c.text);self.edit=Some((c.id,e));}
            },
            Some(A::QueueLater)=>{if let Some(i)=selected.filter(|i|i+1<q.len()){q.rows.swap(i,i+1);self.sync(q);}},
            Some(A::QueueEarlier)=>{if let Some(i)=selected.filter(|i|*i>0){q.rows.swap(i,i-1);self.sync(q);}},
            _=>{},
        }
        Route::Stay
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,q:&CommandQueue,theme:&Theme)->Option<(u16,u16)>{
        self.area=Rect::new(area.x,area.y.saturating_add(1),area.width,area.height.saturating_sub(1));
        if area.height==0||area.width<10{return None;}
        let header=format!(" Queued commands ({}) ",q.len());
        buf.set_string(area.x,area.y,truncate_str(&header,area.width as usize),theme.muted());
        let rows=Self::rows(q);
        self.prepare(&rows);
        if q.is_empty(){if self.area.height>0{buf.set_string(self.area.x,self.area.y,"  No queued commands",theme.muted());}return None;}
        let style=ListPaneStyle{selection_bg:theme.bg_highlight,visual_select_bg:theme.bg_visual,input_bar_bg:theme.bg_base,input_bar_prompt_fg:theme.command,input_bar_text_fg:theme.text_secondary,scrollbar_bg:theme.bg_base,scrollbar_fg:theme.scrollbar_fg,indicator_fg:theme.gray,follow_indicator_fg:theme.command,toast_fg:theme.accent_user,uniform_visual_bg:false,show_corner_indicators:false};
        buf.set_style(self.area,theme.primary().bg(theme.bg_light));
        ListPane::new(&rows).focused(true).style(style).render(self.area,buf,&mut self.state);
        if let Some((id,e))=self.edit.as_ref(){
            if let Some(i)=q.rows.iter().position(|c|c.id==*id){
                let offset=self.state.scroll_offset();
                if i>=offset&&i-offset<self.area.height as usize{
                    let y=self.area.y+(i-offset) as u16;
                    let prefix=format!("#{} ",i+1);
                    let width=self.state.scrollbar_area().map_or(self.area.width,|sb|sb.x.saturating_sub(self.area.x+1));
                    let w=width.saturating_sub(prefix.len() as u16) as usize;
                    if w==0{return None;}
                    let x=self.area.x+prefix.len() as u16;
                    let view=e.viewport(w);
                    let bg=theme.primary().bg(theme.bg_highlight);
                    buf.set_string(x,y," ".repeat(w),bg);
                    buf.set_string(x,y,e.text().get(view.visible_byte_range).unwrap_or(""),bg);
                    return Some((x+view.cursor_display_column.min(w-1) as u16,y));
                }
            }
        }
        None
    }
    pub fn mouse(&mut self,m:MouseEvent,q:&CommandQueue){
        if self.editing()||self.area.height==0{return;}
        let rows=Self::rows(q);self.prepare(&rows);
        if m.row<self.area.y||m.row>=self.area.bottom(){return;}
        match m.kind{
            MouseEventKind::ScrollUp=>self.state.handle_scroll_event(-1,m.column,m.row,&rows),
            MouseEventKind::ScrollDown=>self.state.handle_scroll_event(1,m.column,m.row,&rows),
            _=>{self.state.handle_mouse_event(m.kind,m.column,m.row,self.area,&rows);}
        }
    }
}
#[cfg(test)]
mod tests{
    use super::*;
    fn key(c:KeyCode)->KeyEvent{KeyEvent::new(c,KeyModifiers::NONE)}
    fn make(text:&[&str])->CommandQueue{let mut q=CommandQueue::default();for t in text{q.push_back((*t).into());}q}
    #[test]fn grok_queue_edit_reorder_delete(){
        let mut q=make(&["status","inventory start","inventory stop"]);let mut p=QueuePane::default();
        p.key(key(KeyCode::Char('J')),&mut q);
        assert_eq!(q.rows[0].text,"inventory start");assert_eq!(q.rows[1].text,"status");
        p.key(key(KeyCode::Char('e')),&mut q);assert!(p.editing());
        p.edit.as_mut().unwrap().1.set_text("help");
        p.key(key(KeyCode::Enter),&mut q);assert_eq!(q.rows[1].text,"help");
        p.key(key(KeyCode::Char('x')),&mut q);assert_eq!(q.len(),2);assert_eq!(q.rows[1].text,"inventory stop");
    }
    #[test]fn edit_escape_keeps_original(){
        let mut q=make(&["status"]);let mut p=QueuePane::default();
        p.key(key(KeyCode::Enter),&mut q);p.edit.as_mut().unwrap().1.set_text("exit");
        p.key(key(KeyCode::Esc),&mut q);assert_eq!(q.rows[0].text,"status");assert!(!p.editing());
    }
    #[test]fn duplicate_commands_keep_stable_selection_when_head_dispatches(){
        let mut q=make(&["status","status","help"]);let mut p=QueuePane::default();
        p.key(key(KeyCode::Down),&mut q);
        let selected=p.state.selected_id();assert_eq!(selected,Some(2));
        assert_eq!(q.pop_front().as_deref(),Some("status"));p.sync(&q);
        assert_eq!(p.state.selected_id(),selected);assert_eq!(p.state.selected_index(),Some(0));
        p.key(key(KeyCode::Char('x')),&mut q);assert_eq!(q.pop_front().as_deref(),Some("help"));
    }
    #[test]fn selected_deleted_falls_back_and_clear_does_not_reuse_id(){
        let mut q=make(&["a","b","c"]);let mut p=QueuePane::default();
        p.key(key(KeyCode::Down),&mut q);p.key(key(KeyCode::Char('x')),&mut q);
        assert_eq!(p.state.selected_id(),Some(3));q.clear();p.sync(&q);q.push_back("d".into());p.sync(&q);
        assert_eq!(p.state.selected_id(),Some(4));
    }
}
