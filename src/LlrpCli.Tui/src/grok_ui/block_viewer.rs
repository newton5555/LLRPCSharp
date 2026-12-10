//! LLRP block model adapter for the upstream Grok ListPane.
use std::{cell::RefCell,rc::Rc};
use crossterm::event::{KeyCode,KeyEvent,MouseEvent,MouseEventKind};
#[cfg(test)]
use crossterm::event::KeyModifiers;
use ratatui::{buffer::Buffer,layout::Rect,text::Line,widgets::StatefulWidget};
use xai_ratatui_textarea::ClipboardProvider;
use super::{Theme,truncate_str,output_log::OutputLog,list_pane::{ListItem,ListPane,ListPaneConfig,ListPaneState,ListPaneStyle,WrapMode}};

#[derive(Debug,Clone,Default)]
struct Capture(Rc<RefCell<Option<String>>>);
impl ClipboardProvider for Capture{
    fn get(&mut self)->Option<String>{self.0.borrow().clone()}
    fn set(&mut self,text:&str){*self.0.borrow_mut()=Some(text.to_owned());}
}
struct Row{ id:u64,text:String,line:Line<'static>,number:usize }
impl ListItem for Row{
    fn content(&self)->&Line<'_>{&self.line}
    fn stable_id(&self)->u64{self.id}
    fn search_text(&self)->&str{&self.text}
    fn copy_text(&self)->String{self.text.clone()}
    fn goto_line_number(&self)->Option<usize>{Some(self.number)}
    fn prefix(&self)->Option<Line<'_>>{Some(Line::from("  "))}
    fn prefix_cursor(&self)->Option<Line<'_>>{Some(Line::from(super::prompt_arrow()))}
}
pub struct BlockViewer{
    rows:Vec<Row>,state:ListPaneState,clipped:bool,column:usize,area:Rect,capture:Capture,status:Option<String>,
}
impl BlockViewer{
    pub fn new(log:OutputLog,selected:usize,clipped:bool)->Self{
        let rows:Vec<_>=log.iter_entries().enumerate().map(|(i,(id,text))|Row{id,text:text.to_owned(),line:Line::from(text.to_owned()),number:i+1}).collect();
        let capture=Capture::default();
        let mut state=ListPaneState::new_with_config(WrapMode::NoWrap,false,ListPaneConfig{
            search_enabled:true,filter_enabled:true,visual_select_enabled:true,copy_enabled:true,goto_line_enabled:true, ..ListPaneConfig::default()
        });
        state.set_clipboard_provider(Box::new(capture.clone()));
        if let Some(row)=rows.get(selected){state.select_by_id(row.id);}
        state.prepare_layout(&rows,120,15);state.reveal_selection();
        Self{rows,state,clipped,column:0,area:Rect::new(0,0,120,15),capture,status:None}
    }
    pub fn composing(&self)->bool{self.state.input_mode().is_some()}
    pub fn poll(&mut self)->bool{self.state.tick()}
    pub fn paste(&mut self,text:&str)->bool{
        // Keep regex queries bounded; clipboard content is not a device command.
        if !self.composing(){return false;}
        let room=16384usize.saturating_sub(self.state.input_text().len());
        let mut n=text.len().min(room);while !text.is_char_boundary(n){n-=1;}
        self.state.handle_paste(&text[..n],&self.rows)
    }
    fn prepare(&mut self){self.state.prepare_layout(&self.rows,self.area.width,self.area.height);}
    fn set_column(&mut self,col:usize){
        use unicode_width::UnicodeWidthChar;
        self.column=col;
        for row in &mut self.rows{
            let mut x=0usize;let mut start=row.text.len();
            for (i,c) in row.text.char_indices(){if x>=col{start=i;break;}x+=c.width().unwrap_or(0);}
            row.line=Line::from(row.text[start..].to_owned());
        }
        self.state.invalidate_layout();
        self.prepare();
    }
    /// Returns false only for a viewer-close chord after modal state declined it.
    pub fn key(&mut self,k:KeyEvent)->bool{
        use super::action_registry::{REGISTRY,ActionId};
        self.status=None;
        self.prepare();
        if !self.composing() && REGISTRY.matches_id(ActionId::CloseBlock,&k) && k.code!=KeyCode::Esc{return false;}
        if !self.composing() && k.modifiers.is_empty(){
            if matches!(k.code,KeyCode::Left|KeyCode::Right){
                if self.state.matcher().is_some(){self.status=Some("Clear search before panning".into());}
                else if self.state.wrap_mode()==WrapMode::Wrap{self.status=Some("Turn wrap off before panning".into());}
                else{
                    let col=if k.code==KeyCode::Left{self.column.saturating_sub(8)}else{(self.column+8).min(16384)};
                    self.set_column(col);
                }
                return true;
            }
            if matches!(k.code,KeyCode::Char('/'|'f'|'w')) && self.column!=0{self.set_column(0);}
            if k.code==KeyCode::Char('y'){
                if self.state.copy_selected(&self.rows){
                    let text=self.capture.0.borrow().clone().unwrap_or_default();
                    self.status=Some(if copy_system(&text){"Copied to clipboard".into()}else{"Copied internally; system clipboard unavailable".into()});
                }else{self.status=Some("No text selected".into());}
                self.state.exit_visual_mode();
                return true;
            }
        }
        let handled=self.state.handle_key_event(&k,&self.rows);
        self.prepare();
        if !handled && k.code==KeyCode::Esc && k.modifiers.is_empty(){return false;}
        true
    }
    pub fn mouse(&mut self,m:MouseEvent){
        if self.area.width==0||self.area.height==0{return;}
        let in_area=m.column>=self.area.x&&m.column<self.area.right()&&m.row>=self.area.y&&m.row<self.area.bottom();
        if !in_area&&!self.state.is_scrollbar_dragging(){return;}
        match m.kind{
            MouseEventKind::ScrollUp=>self.state.handle_scroll_event(-3,m.column,m.row,&self.rows),
            MouseEventKind::ScrollDown=>self.state.handle_scroll_event(3,m.column,m.row,&self.rows),
            _=>{self.state.handle_mouse_event(m.kind,m.column,m.row,self.area,&self.rows);}
        }
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme)->Option<(u16,u16)>{
        if area.width<12||area.height<2{return None;}
        self.area=Rect::new(area.x,area.y+1,area.width,area.height-1);self.prepare();
        let head=format!(" Block viewer | line {} / {} | col {}{}{} ",self.state.selected_id().and_then(|id|self.rows.iter().position(|r|r.id==id)).map_or(0,|i|i+1),self.rows.len(),self.column+1,if self.clipped{" | truncated index"}else{""},self.status.as_ref().map(|s|format!(" | {s}")).unwrap_or_default());
        buf.set_style(area,theme.primary().bg(theme.bg_light));
        buf.set_string(area.x,area.y,truncate_str(&head,area.width as usize),theme.muted().bg(theme.bg_base));
        let style=ListPaneStyle{selection_bg:theme.bg_highlight,visual_select_bg:theme.bg_visual,input_bar_bg:theme.bg_base,input_bar_prompt_fg:theme.command,input_bar_text_fg:theme.text_secondary,scrollbar_bg:theme.bg_base,scrollbar_fg:theme.scrollbar_fg,indicator_fg:theme.gray,follow_indicator_fg:theme.command,toast_fg:theme.accent_user,uniform_visual_bg:false,show_corner_indicators:true};
        ListPane::new(&self.rows).focused(true).style(style).render(self.area,buf,&mut self.state);
        self.state.cursor_position()
    }
}
// Explicit user copy action only; no clipboard access during startup or automated tests.
#[cfg(windows)]
fn copy_system(text:&str)->bool{
    use std::{io::Write,process::{Command,Stdio}};
    if cfg!(test)||std::env::var_os("LLRP_TUI_NO_SYSTEM_CLIPBOARD").is_some(){return false;}
    let Some(root)=std::env::var_os("SystemRoot") else{return false;};
    let path=std::path::PathBuf::from(root).join("System32").join("clip.exe");
    let Ok(mut child)=Command::new(path).stdin(Stdio::piped()).stdout(Stdio::null()).stderr(Stdio::null()).spawn()else{return false;};
    let bytes:Vec<u8>=std::iter::once(0xfeffu16).chain(text.encode_utf16()).flat_map(u16::to_le_bytes).collect();
    let written=child.stdin.take().is_some_and(|mut pipe|pipe.write_all(&bytes).is_ok());
    let exited=child.wait().is_ok_and(|s|s.success());
    written&&exited
}
#[cfg(not(windows))]
fn copy_system(_text:&str)->bool{false}
#[cfg(test)]
mod tests{
    use super::*;
    fn key(c:KeyCode)->KeyEvent{KeyEvent::new(c,KeyModifiers::NONE)}
    fn make()->BlockViewer{let mut log=OutputLog::default();log.push("frame\nbody\nend");BlockViewer::new(log,2,false)}
    #[test]fn original_list_selection_copy_and_navigation(){
        let mut v=make();v.key(key(KeyCode::Home));assert_eq!(v.state.selected_index(),Some(0));
        v.key(key(KeyCode::Char('v')));v.key(key(KeyCode::Down));v.key(key(KeyCode::Char('y')));
        assert_eq!(v.capture.0.borrow().as_deref(),Some("frame\nbody"));assert!(!v.state.visual_mode);
        v.key(key(KeyCode::Right));assert_eq!(v.column,8);
        assert!(!v.key(key(KeyCode::Esc)));
    }
    #[test]fn original_list_filter_and_wrap(){
        let mut v=make();v.key(key(KeyCode::Char('f')));for c in "body".chars(){v.key(key(KeyCode::Char(c)));}v.key(key(KeyCode::Enter));
        assert_eq!(v.state.match_count(),1);assert_eq!(v.state.visible_count(),1);
        assert!(v.key(key(KeyCode::Esc)));v.key(key(KeyCode::Char('w')));assert_eq!(v.state.wrap_mode(),WrapMode::Wrap);
    }
}
