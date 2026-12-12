//! LLRP block model adapter for the upstream Grok ListPane.
use std::{cell::RefCell,rc::Rc,collections::BTreeSet};
use crate::{protocol::TreeSnapshot,result_layout::Role};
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
#[derive(Clone)]
struct Row{ id:u64,text:String,line:Line<'static>,number:usize,path:Option<String>,role:Role }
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
    tree:Option<TreeState>,
    semantic:Option<std::sync::Arc<crate::result_layout::OutputBlock>>,
    direct:bool, details_on_open:bool, projected_width:u16,
    sections:Vec<usize>, sorted:bool, copy_menu:Option<usize>,
    original:Option<(Vec<Row>,bool,Option<u64>)>,
}
struct TreeState{title:String,all:Vec<Row>,folded:BTreeSet<String>}
fn descendant(path:&str,parent:&str)->bool{
    path.strip_prefix(parent).is_some_and(|rest|rest.starts_with('.')||rest.starts_with('['))
}
fn clean(s:&str)->String{s.chars().map(|c|if c.is_control(){' '}else{c}).collect()}
impl BlockViewer{
    pub fn new(log:OutputLog,selected:usize,clipped:bool)->Self{
        let semantic=log.semantic_at(0);
        let rows:Vec<_>=log.iter_entries().enumerate().map(|(i,(id,text))|Row{id,text:text.to_owned(),line:Line::from(text.to_owned()),number:i+1,path:None,role:Role::Plain}).collect();
        let capture=Capture::default();
        let mut state=ListPaneState::new_with_config(WrapMode::NoWrap,false,ListPaneConfig{
            search_enabled:true,filter_enabled:true,visual_select_enabled:true,copy_enabled:true,goto_line_enabled:true, ..ListPaneConfig::default()
        });
        state.set_clipboard_provider(Box::new(capture.clone()));
        if let Some(row)=rows.get(selected){state.select_by_id(row.id);}
        state.prepare_layout(&rows,120,15);state.reveal_selection();
        Self{rows,state,clipped,column:0,area:Rect::new(0,0,120,15),capture,status:None,tree:None,semantic,direct:false,details_on_open:false,projected_width:0,sections:Vec::new(),sorted:false,copy_menu:None,original:None}
    }
    pub fn from_tree(snapshot:&TreeSnapshot)->Self{
        let mut viewer=Self::new(OutputLog::default(),0,snapshot.truncated);
        let all=snapshot.fields.iter().enumerate().map(|(i,(path,line))|{
            let text=clean(line);
            Row{id:(i+1) as u64,text:text.clone(),line:Line::from(text),number:i+1,path:Some(clean(path)),role:Role::Plain}
        }).collect();
        viewer.tree=Some(TreeState{title:clean(&snapshot.title),all,folded:BTreeSet::new()});
        viewer.rebuild_tree(Some(1));
        viewer
    }
    pub(super) fn show_details(&mut self){
        self.direct=true;
        self.details_on_open=true;
    }
    fn toggle_semantic(&mut self){self.project(false);}
    fn project(&mut self,sort:bool){
        if self.state.matcher().is_some()||self.state.visual_mode{
            self.status=Some("Clear search/selection before reflow".into());return;
        }
        let Some(block)=&self.semantic else{return;};
        let selection=if let Some((rows,clipped,selected))=self.original.take(){
            self.rows=rows;self.clipped=clipped;selected
        }else{
            // Keep role metadata alongside the bounded rendered rows.
            let sorted;
            let block=if sort{sorted=block.sorted();&sorted}else{block.as_ref()};
            let (detail,sections)=block.indexed_detail(self.area.width.saturating_sub(4) as usize);
            self.projected_width=self.area.width;
            self.sections=sections;
            self.sorted=sort;
            let text=detail.iter().map(|r|r.text.as_str()).collect::<Vec<_>>().join("\n");
            let mut log=OutputLog::default();log.push(&text);
            let rows=log.iter_entries().enumerate().map(|(i,(id,text))|Row{id,text:text.to_owned(),line:Line::from(text.to_owned()),number:i+1,path:None,role:detail.get(id.saturating_sub(1) as usize).map_or(Role::Plain,|r|r.role)}).collect();
            let clipped=log.block_at(0).is_some_and(|(_,_,c)|c);
            let selected=self.state.selected_id();
            self.original=Some((std::mem::replace(&mut self.rows,rows),self.clipped,selected));
            self.clipped=clipped;
            self.rows.first().map(|r|r.id)
        };
        self.column=0;
        // Saved original rows may have been horizontally panned. Restore the
        // canonical text rather than retaining a sliced Line at column zero.
        for row in &mut self.rows{row.line=Line::from(row.text.clone());}
        self.state=ListPaneState::new_with_config(WrapMode::NoWrap,false,ListPaneConfig{
            search_enabled:true,filter_enabled:true,visual_select_enabled:true,copy_enabled:true,goto_line_enabled:true,..ListPaneConfig::default()
        });
        self.state.set_clipboard_provider(Box::new(self.capture.clone()));
        if let Some(id)=selection{self.state.select_by_id(id);}
        self.prepare();self.state.reveal_selection();
    }
    pub fn has_historical_tree(&self)->bool{
        self.tree.is_none()&&self.semantic.as_ref().is_some_and(|b|b.tree().is_some())
    }
    pub fn historical_tree(&mut self)->Option<Self>{
        if !self.has_historical_tree(){return None;}
        if self.composing()||self.state.matcher().is_some()||self.state.visual_mode{
            self.status=Some("Clear search/selection before opening tree".into());return None;
        }
        Some(Self::from_tree(self.semantic.as_ref()?.tree()?))
    }
    pub fn is_tree(&self)->bool{self.tree.is_some()}
    fn rebuild_tree(&mut self,selected:Option<u64>){
        let Some(tree)=&self.tree else{return;};
        self.rows=tree.all.iter().filter(|r|{
            let path=r.path.as_deref().unwrap_or("");
            !tree.folded.iter().any(|p|descendant(path,p))
        }).cloned().collect();
        // Host fields are in preorder. Only indent under an actual loaded ancestor.
        let ascii=super::terminal_caps::TerminalCaps::detect().ascii;
        let mut stack:Vec<usize>=vec![];
        let mut parents=vec![None;self.rows.len()];
        let mut last=std::collections::BTreeMap::new();
        for (i,row) in self.rows.iter().enumerate(){
            let path=row.path.as_deref().unwrap_or_default();
            while let Some(&j)=stack.last(){
                if descendant(path,self.rows[j].path.as_deref().unwrap_or_default()){break;}
                stack.pop();
            }
            parents[i]=stack.last().copied();
            last.insert(parents[i],i);
            stack.push(i);
        }
        for i in 0..self.rows.len(){
            let mut guides=String::new();
            let mut chain=vec![];
            let mut cursor=i;
            while let Some(parent)=parents[cursor]{chain.push(cursor);cursor=parent;}
            for &j in chain.iter().rev(){
                let end=last.get(&parents[j])==Some(&j);
                guides.push_str(match (j==i,end,ascii){
                    (true,true,true)=>r"\- ",(true,false,true)=>"+- ",
                    (true,true,false)=>"└─ ",(true,false,false)=>"├─ ",
                    (false,true,_)=>"   ",(false,false,true)=>"|  ",_=>"│  ",
                });
            }
            let row=&self.rows[i];
            let path=row.path.as_deref().unwrap_or_default();
            let name=parents[i].and_then(|j|path.strip_prefix(self.rows[j].path.as_deref()?))
                .map_or(path,|s|s.trim_start_matches('.'));
            let mark=if tree.folded.contains(path){"[+] "}else if last.contains_key(&Some(i)){"[-] "}else{""};
            let label=row.text.strip_prefix(path).map_or_else(||row.text.clone(),|tail|format!("{name}{tail}"));
            self.rows[i].line=Line::from(format!("{guides}{mark}{label}"));
        }
        self.column=0;self.state.exit_visual_mode();self.state.invalidate_layout();
        if let Some(id)=selected{self.state.select_by_id(id);}
        self.prepare();self.state.reveal_selection();
    }
    fn toggle_branch(&mut self){
        if self.state.matcher().is_some(){self.status=Some("Clear search/filter before folding".into());return;}
        let Some(id)=self.state.selected_id()else{return;};
        let Some(path)=self.rows.iter().find(|r|r.id==id).and_then(|r|r.path.clone())else{return;};
        let Some(tree)=self.tree.as_mut()else{return;};
        if !tree.all.iter().any(|r|descendant(r.path.as_deref().unwrap_or(""),&path)){
            self.status=Some("No loaded children".into());return;
        }
        if !tree.folded.remove(&path){tree.folded.insert(path);}
        self.rebuild_tree(Some(id));
    }
    pub fn footer(&self,fullscreen:bool,direct:bool)->&'static str{
        if self.copy_menu.is_some(){return "Esc cancel";}
        if self.composing(){return "Enter accept | Esc cancel";}
        if self.state.visual_mode{return "y copy | Esc cancel";}
        if self.state.matcher().is_some(){return "n next | Esc clear";}
        if self.tree.is_some(){return "Space fold | p copy path | Esc back";}
        if self.original.is_some(){
            if self.state.selected_index().and_then(|i|self.rows.get(i)).is_some_and(|r|r.role==Role::Payload){
                return "c copy hex | / search | Esc back";
            }
            if self.has_historical_tree(){return "t tree | / search | Esc back";}
            if self.table_index().is_some(){return if direct{"[ ] groups | c copy table | Esc close"}else{"[ ] groups | c copy table | Esc back"};}
            return if direct{"[ ] groups | / search | Esc close"}else{"[ ] groups | / search | Esc back"};
        }
        if fullscreen{"F3 fullscreen | / search | Esc back"}else{"/ search | Esc back"}
    }
    pub fn composing(&self)->bool{self.copy_menu.is_some()||self.state.input_mode().is_some()}
    fn section(&self)->Option<usize>{
        if self.original.is_none(){return None;}
        self.sections.get(self.state.selected_id()?.checked_sub(1)? as usize).copied()
    }
    fn table_index(&self)->Option<usize>{
        use crate::result_layout::Section;
        let block=self.semantic.as_ref()?;
        let i=self.section()?;
        match &block.sections[i]{
            Section::Table{..}|Section::Diff{..}=>Some(i),
            Section::Styled{role:Role::Heading,..} if matches!(block.sections.get(i+1),Some(Section::Table{..}|Section::Diff{..}))=>Some(i+1),
            _=>None,
        }
    }
    fn export_table(&mut self,i:usize,format:super::table_copy::Format){
        let Some(b)=&self.semantic else{return;};
        let sorted;
        let block=if self.sorted{sorted=b.sorted();&sorted}else{b.as_ref()};
        if let Some((text,count))=format.export(&block.sections[i]){
            let dest=if format.copy(&text){"clipboard"}else{"internal only"};
            self.status=Some(format!("{} | {count} rows | {dest}",format.name()));
            *self.capture.0.borrow_mut()=Some(text);
        }
    }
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
        if col==0 && self.tree.is_some(){self.rebuild_tree(self.state.selected_id());return;}
        self.state.invalidate_layout();
        self.prepare();
    }
    /// Returns false only for a viewer-close chord after modal state declined it.
    pub fn key(&mut self,k:KeyEvent)->bool{
        use super::action_registry::{REGISTRY,ActionId};
        self.status=None;
        self.prepare();
        if let Some(i)=self.copy_menu.take(){
            use super::table_copy::Format;
            match k.code{
                KeyCode::Char('1')=>self.export_table(i,Format::Tsv),
                KeyCode::Char('2')=>self.export_table(i,Format::Markdown),
                KeyCode::Char('3')=>self.export_table(i,Format::Csv),
                KeyCode::Char('4')=>self.export_table(i,Format::Html),
                KeyCode::Esc=>{},
                _=>self.copy_menu=Some(i),
            }
            return true;
        }
        if !self.composing() && REGISTRY.matches_id(ActionId::CloseBlock,&k) && k.code!=KeyCode::Esc{return false;}
        if !self.composing() && k.modifiers.is_empty(){
            if k.code==KeyCode::Char('c') && self.original.is_some() && !self.state.visual_mode{
                if self.state.matcher().is_some(){self.status=Some("Clear search/filter before copying a whole table".into());}
                else if let Some(i)=self.table_index(){self.copy_menu=Some(i);}
                else if let Some(bytes)=self.section().and_then(|i|self.semantic.as_ref()?.hex_at(i)){
                    let dest=if copy_system(&bytes){"clipboard"}else{"internal only"};
                    self.status=Some(format!("Hex | {} bytes | {dest}",bytes.len()/2));
                    *self.capture.0.borrow_mut()=Some(bytes);
                }
                else{self.status=Some("Move to a table or hex row to copy".into());}
                return true;
            }
            if self.original.is_some() && matches!(k.code,KeyCode::Char('['|']'))
                && self.state.matcher().is_none() && !self.state.visual_mode {
                let current=self.state.selected_index().unwrap_or_default();
                // A heading and the header/rule below it form one navigable group.
                let mut groups=(0..self.rows.len()).filter(|&i|self.rows[i].role==Role::Heading
                    && (i==0 || self.rows[i-1].role!=Role::Heading));
                let target=if k.code==KeyCode::Char(']'){groups.find(|&i|i>current)}
                    else{groups.rfind(|&i|i<current)};
                if let Some(i)=target{
                    if self.column!=0{self.set_column(0);}
                    self.state.select_by_id(self.rows[i].id);
                    self.prepare();
                    if self.state.wrap_mode()==WrapMode::NoWrap{
                        self.state.set_scroll_offset(i.min(self.rows.len().saturating_sub(self.area.height as usize)));
                    }
                    self.state.reveal_selection();
                }
                return true;
            }
            if k.code==KeyCode::Char('s')&&self.semantic.as_ref().is_some_and(|b|b.sortable()){
                if self.original.is_some() && self.state.matcher().is_none() && !self.state.visual_mode{self.project(false);}
                self.project(true);
                if self.original.is_some()&&self.status.is_none(){self.status=Some("Sorted by reads / ID / EPC | r original".into());}
                return true;
            }
            if k.code==KeyCode::Char('r')&&self.semantic.is_some(){self.toggle_semantic();return true;}
            if self.tree.is_some() && matches!(k.code,KeyCode::Left|KeyCode::Right)
                && self.state.matcher().is_none() && !self.state.visual_mode{
                if let Some(i)=self.state.selected_index(){
                    let path=self.rows[i].path.as_deref().unwrap_or_default();
                    let child=self.rows.get(i+1).filter(|r|descendant(r.path.as_deref().unwrap_or_default(),path));
                    let right=k.code==KeyCode::Right;
                    if (right && self.tree.as_ref().unwrap().folded.contains(path)) || (!right && child.is_some()){
                        self.toggle_branch();
                    }else{
                        let target=if right{child}else{self.rows[..i].iter().rev().find(|r|descendant(path,r.path.as_deref().unwrap_or_default()))};
                        if let Some(row)=target{
                            self.state.select_by_id(row.id);self.prepare();self.state.reveal_selection();
                        }
                    }
                }
                return true;
            }
            if self.tree.is_some()&&k.code==KeyCode::Char(' '){self.toggle_branch();return true;}
            if self.tree.is_some()&&k.code==KeyCode::Char('p'){
                if let Some(path)=self.state.selected_id().and_then(|id|self.rows.iter().find(|r|r.id==id)).and_then(|r|r.path.as_ref()){
                    self.status=Some(if copy_system(path){"Path copied to clipboard".into()}else{"Path copied internally; system clipboard unavailable".into()});
                    *self.capture.0.borrow_mut()=Some(path.clone());
                }
                return true;
            }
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
    fn apply_roles(&mut self,theme:&Theme){
        use ratatui::style::{Style,Modifier};
        for row in &mut self.rows{
            let style=match row.role{
                Role::Plain=>Style::default(),
                Role::Metadata=>theme.muted(),
                Role::Heading=>theme.primary().fg(theme.accent_verify).add_modifier(Modifier::BOLD),
                Role::Warning=>theme.primary().fg(theme.warning),
                Role::Error|Role::Before=>theme.primary().fg(theme.accent_error),
                Role::After=>theme.primary().fg(theme.accent_success),
                Role::Payload=>theme.primary().fg(theme.accent_tool),
            };
            row.line.style=style;
        }
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme)->Option<(u16,u16)>{
        if area.width<12||area.height<2{return None;}
        self.area=Rect::new(area.x,area.y+1,area.width,area.height-1);
        if std::mem::take(&mut self.details_on_open){self.project(false);}
        if self.original.is_some() && self.projected_width!=area.width && self.copy_menu.is_none()
            && !self.composing() && self.state.matcher().is_none() && !self.state.visual_mode
            && self.state.wrap_mode()==WrapMode::NoWrap{
            // Anchor the same source section across modal resize and fullscreen changes.
            let section=self.section();
            let selected=self.state.selected_id().map(|n|n.saturating_sub(1) as usize).unwrap_or(0);
            let offset=selected.saturating_sub(self.sections.partition_point(|s|Some(*s)<section));
            let sort=self.sorted;
            self.project(false);
            self.project(sort);
            let start=self.sections.partition_point(|s|Some(*s)<section);
            let end=self.sections.partition_point(|s|Some(*s)<=section);
            if start<end{
                self.state.select_by_id((start+offset).min(end-1) as u64+1);
                self.prepare();self.state.reveal_selection();
            }
        }
        self.apply_roles(theme);self.prepare();
        let pos=self.state.selected_index().map_or(0,|i|i+1);
        let count=self.rows.len();
        let warning=if self.clipped{" | truncated index"}else{""};
        let head=if self.copy_menu.is_some(){
            if area.width<72{" 1 TSV  2 MD  3 CSV  4 HTML".into()}else{" Copy whole table    1 Excel / TSV    2 Markdown    3 CSV    4 HTML".into()}
        }else if let Some(status)=&self.status{format!(" {status}")}
        else if let Some(tree)=&self.tree{
            let path=self.state.selected_index().and_then(|i|self.rows.get(i)).and_then(|r|r.path.as_deref()).unwrap_or(&tree.title);
            format!(" Parameter tree snapshot: {} | {pos} / {count}{warning} | {path}",tree.title)
        }
        else if self.direct && self.original.is_some(){
            format!(" {pos} / {count}   r original{warning}")
        }else{
            let title=if self.original.is_some(){"Block viewer | reflowed (r original)"}
                else if self.has_historical_tree(){"Block viewer | t tree"}
                else if self.semantic.is_some(){"Block viewer | r reflow"}
                else{"Block viewer"};
            let pan=if self.column==0{String::new()}else{format!(" | col {}",self.column+1)};
            format!(" {title} | {pos} / {count}{pan}{warning}")
        };
        buf.set_style(area,theme.primary().bg(theme.bg_light));
        buf.set_string(area.x,area.y,truncate_str(&head,area.width as usize),theme.muted().bg(theme.bg_base));
        let style=ListPaneStyle{selection_bg:theme.bg_highlight,visual_select_bg:theme.bg_visual,input_bar_bg:theme.bg_base,input_bar_prompt_fg:theme.command,input_bar_text_fg:theme.text_secondary,scrollbar_bg:theme.bg_base,scrollbar_fg:theme.scrollbar_fg,indicator_fg:theme.gray,follow_indicator_fg:theme.command,toast_fg:theme.accent_user,uniform_visual_bg:false,show_corner_indicators:true};
        ListPane::new(&self.rows).focused(true).style(style).render(self.area,buf,&mut self.state);
        self.state.cursor_position()
    }
}
// Explicit user copy action only; no clipboard access during startup or automated tests.
#[cfg(windows)]
pub(crate) fn copy_system(text:&str)->bool{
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
pub(crate) fn copy_system(_text:&str)->bool{false}
#[cfg(test)]
mod tests{
    use super::*;
    fn key(c:KeyCode)->KeyEvent{KeyEvent::new(c,KeyModifiers::NONE)}
    fn make()->BlockViewer{let mut log=OutputLog::default();log.push("frame\nbody\nend");BlockViewer::new(log,2,false)}
    #[test]fn expanded_diff_colors_follow_theme_without_changing_copy(){
        let mut b=crate::result_layout::OutputBlock::default();
        b.diff(vec![vec!["field".into(),"before".into(),"after".into()]]);
        let mut log=OutputLog::default();log.push_block(&b.render(80),Some(b));
        let mut v=BlockViewer::new(log,0,false);
        v.area.width=40;
        v.key(key(KeyCode::Char('r')));
        let theme=Theme::groknight();
        v.apply_roles(&theme);
        let before=v.rows.iter().find(|r|r.role==Role::Before).unwrap();
        assert_eq!(before.line.style.fg,Some(theme.accent_error));
        assert_eq!(before.copy_text(),"- Before: before");
        let after=v.rows.iter().find(|r|r.role==Role::After).unwrap();
        assert_eq!(after.line.style.fg,Some(theme.accent_success));
        v.set_column(8);v.apply_roles(&theme);
        assert_eq!(v.rows.iter().find(|r|r.role==Role::Before).unwrap().copy_text(),"- Before: before");
    }
    #[test]fn sorted_resource_view_restores_original_order(){
        let mut block=crate::result_layout::OutputBlock::default();
        block.typed_table(&[crate::result_layout::Column::Text,crate::result_layout::Column::ResourceId],&["Resource","编号"],vec![vec!["first".into(),"10".into()],vec!["second".into(),"2".into()]]);
        let mut log=OutputLog::default();
        log.push_block(&block.render(80),Some(block));
        let mut v=BlockViewer::new(log,0,false);
        let first=|v:&BlockViewer|v.rows.iter().find(|r|r.text.contains("first")||r.text.contains("second")).unwrap().text.clone();
        assert!(first(&v).contains("first"));
        v.key(key(KeyCode::Char('s')));
        assert!(first(&v).contains("second"));
        v.key(key(KeyCode::Char('r')));
        assert!(first(&v).contains("first"));
    }
    #[test]fn copy_whole_table_from_wrapped_cell_uses_only_selected_section(){
        let mut b=crate::result_layout::OutputBlock::default();
        b.table(&["Other"],vec![vec!["Not this".into()]]);
        b.table(&["Tag"],vec![vec!["12345678901234567890".into()],vec!["Last".into()]]);
        let mut log=OutputLog::default();log.push_block("raw",Some(b));
        let mut v=BlockViewer::new(log,0,false);v.area.width=18;v.toggle_semantic();
        v.key(key(KeyCode::End));v.key(key(KeyCode::Up));v.key(key(KeyCode::Char('c')));
        assert!(v.composing());v.key(key(KeyCode::Char('1')));
        assert_eq!(v.capture.0.borrow().as_deref(),Some("Tag\r\n12345678901234567890\r\nLast"));
        v.key(key(KeyCode::Char('c')));assert!(v.key(key(KeyCode::Esc)));assert!(!v.composing());
    }
    #[test]fn heading_navigation_skips_column_rules(){
        let mut b=crate::result_layout::OutputBlock::default();
        for name in ["Power","Sensitivity"]{
            b.styled(Role::Heading,name);
            b.table(&["Index"],vec![vec!["1".into()]]);
        }
        let mut log=OutputLog::default();
        log.push_block("raw",Some(b));
        let mut v=BlockViewer::new(log,0,false);
        v.toggle_semantic();
        for (ch,title) in [(']',"Sensitivity"),('[',"Power")]{
            v.key(key(KeyCode::Char(ch)));
            assert_eq!(v.rows[v.state.selected_index().unwrap()].text,title);
        }
    }
    #[test]fn semantic_reflow_preserves_original_rows_and_selection(){
        let mut b=crate::result_layout::OutputBlock::default();
        b.table(&["Identifier","Value"],vec![vec!["123456789".into(),"ABCDEFGHIJK".into()]]);
        let mut log=OutputLog::default();
        log.push_block(&b.render(80),Some(b));
        let mut v=BlockViewer::new(log,2,false);
        let original=v.rows.iter().map(|r|r.text.clone()).collect::<Vec<_>>();
        v.area=Rect::new(0,0,20,10);
        v.key(key(KeyCode::Char('r')));
        assert!(v.original.is_some());
        assert!(v.rows.iter().all(|r|r.text.len()<=16));
        assert!(v.rows.iter().map(|r|r.text.as_str()).collect::<String>().contains("Value: ABCDEFGHIJK"));
        v.key(key(KeyCode::Char('r')));
        assert_eq!(v.rows.iter().map(|r|r.text.clone()).collect::<Vec<_>>(),original);
        assert_eq!(v.state.selected_index(),Some(2));
    }
    #[test]fn original_list_selection_copy_and_navigation(){
        let mut v=make();v.key(key(KeyCode::Home));assert_eq!(v.state.selected_index(),Some(0));
        v.key(key(KeyCode::Char('v')));v.key(key(KeyCode::Down));v.key(key(KeyCode::Char('y')));
        assert_eq!(v.capture.0.borrow().as_deref(),Some("frame\nbody"));assert!(!v.state.visual_mode);
        v.key(key(KeyCode::Right));assert_eq!(v.column,8);
        assert!(!v.key(key(KeyCode::Esc)));
    }
    #[test]fn typed_tree_folds_only_descendants_and_copies_full_path(){
        let snap=TreeSnapshot{title:"Plan".into(),fields:vec![
            ("rospec".into(),"rospec [ROSpec]".into()),
            ("rospec.Items.0".into(),"rospec.Items.0 = A".into()),
            ("rospec.Items.01".into(),"rospec.Items.01 = B".into()),
            ("accessspec".into(),"accessspec [AccessSpec]".into())],truncated:false};
        let mut v=BlockViewer::from_tree(&snap);
        assert_eq!(v.rows.len(),4);
        assert!(v.rows[1].line.to_string().ends_with("Items.0 = A"));
        assert!(!v.rows[1].line.to_string().contains("rospec."));
        v.key(key(KeyCode::Right));assert_eq!(v.state.selected_index(),Some(1));
        v.key(key(KeyCode::Left));assert_eq!(v.state.selected_index(),Some(0));
        v.key(key(KeyCode::Char(' ')));assert_eq!(v.rows.len(),2);
        v.key(key(KeyCode::Char(' ')));assert_eq!(v.rows.len(),4);
        v.key(key(KeyCode::Down));v.key(key(KeyCode::Char('p')));
        assert_eq!(v.capture.0.borrow().as_deref(),Some("rospec.Items.0"));
        assert!(!descendant("root.10","root.1"));
    }
    #[test]fn original_list_filter_and_wrap(){
        let mut v=make();v.key(key(KeyCode::Char('f')));for c in "body".chars(){v.key(key(KeyCode::Char(c)));}v.key(key(KeyCode::Enter));
        assert_eq!(v.state.match_count(),1);assert_eq!(v.state.visible_count(),1);
        assert!(v.key(key(KeyCode::Esc)));v.key(key(KeyCode::Char('w')));assert_eq!(v.state.wrap_mode(),WrapMode::Wrap);
    }
}
