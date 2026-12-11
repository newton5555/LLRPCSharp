use super::{command_suggestions as suggest, history_search::{HistoryEntry,HistorySearchState}, suggestion_controller::{AcceptMode,SuggestionController,CompletionItemParsed,GhostSuggestionParsed,SuggestResponseParsed,SuggestionSource,TabAction}};
use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
use std::{collections::{BTreeMap,VecDeque}};
use xai_ratatui_textarea::TextArea;

const HISTORY_LIMIT:usize=500;
pub struct Composer {
    pub editor:TextArea,
    pub suggestions:SuggestionController,
    pub history:HistorySearchState,
    entries:VecDeque<String>,
    pub parameters:crate::parameter_completion::ParameterCompletion,
}
#[derive(Debug,PartialEq,Eq)]
pub enum Outcome { Changed, Submit(String), Cancel, Exit, ToggleTags, Ignored }
impl Composer {
    pub fn new(editor:TextArea)->Self{
        let mut suggestions=SuggestionController::new(); suggestions.enabled=true; Self{editor,suggestions,history:HistorySearchState::new(),entries:VecDeque::new(),parameters:Default::default()}
    }
    fn refresh(&mut self,commands:&[String],hints:&BTreeMap<String,String>,open:bool){
        let text=self.editor.text();
        let cursor=self.editor.cursor();
        let Some(prefix)=text.get(..cursor) else{return;};
        if text.contains(['"','\'','\n','\r']){
            self.suggestions.invalidate_draft();return;
        }
        let start=prefix.rfind(char::is_whitespace).map_or(0,|i|i+1);
        let end=cursor+text[cursor..].find(char::is_whitespace).unwrap_or(text.len()-cursor);
        let candidates=self.parameters.candidates_with_suffix(prefix,&text[end..]);
        if candidates.is_empty(){
            suggest::refresh(&mut self.suggestions,&self.editor,commands,hints,open);
            return;
        }
        // At the cap, do not assume the scan is exhaustive for Tab/LCP.
        let truncated=candidates.len()>=crate::parameter_completion::CANDIDATE_LIMIT;
        self.suggestions.invalidate_draft();
        let items:Vec<_>=candidates.into_iter().filter_map(|(line,description)|{
            let value=line.get(start..)?.to_owned();
            if value==text[start..end]{return None;}
            Some(CompletionItemParsed{display:value.clone(),description,insert_text:value.clone(),
                token_text:Some(value),replace_range:Some(start..end),source:SuggestionSource::PathExecutable,truncated,..Default::default()})
        }).collect();
        let ghost=if cursor==text.len(){items.first().and_then(|item|item.insert_text.strip_prefix(&text[start..cursor]))
            .filter(|s|!s.is_empty()).map(|s|GhostSuggestionParsed{suffix:s.into(),source:SuggestionSource::PathExecutable})}else{None};
        self.suggestions.on_suggestions_loaded(SuggestResponseParsed{ghost,completions:items,generation:self.suggestions.generation()},text,cursor);
        self.suggestions.set_last_request_text(text);
        self.suggestions.dropdown.open=open&&!self.suggestions.dropdown.items.is_empty();
    }
    /// Display only the suffix of the candidate that actually owns selection.
    /// A mid-token replacement is not an append and must not look like one.
    pub fn visible_ghost(&self)->Option<String>{
        let text=self.editor.text();
        if self.history.is_active()||self.editor.cursor()!=text.len(){return None;}
        if self.suggestions.dropdown.open{
            use super::suggestion_controller::CompletionSplice;
            let suffix=match self.suggestions.peek_completion_splice(text)?{
                CompletionSplice::WholeLine(value)=>value.strip_prefix(text)?.to_owned(),
                CompletionSplice::Token(range,value) if range.end==text.len()=>value.strip_prefix(text.get(range)?)?.to_owned(),
                _=>return None,
            };
            (!suffix.is_empty()).then_some(suffix)
        }else{self.suggestions.ghost_text().map(str::to_owned)}
    }
    fn accept_visible_ghost(&mut self,mode:AcceptMode,commands:&[String],hints:&BTreeMap<String,String>){
        if self.suggestions.dropdown.open{
            if let Some(suffix)=self.visible_ghost(){
                if matches!(mode,AcceptMode::Full){suggest::accept(&mut self.suggestions,&mut self.editor);}
                else{
                    let leading=suffix.len()-suffix.trim_start().len();
                    let word=suffix[leading..].find(char::is_whitespace).unwrap_or(suffix.len()-leading);
                    self.editor.insert_str_replacing_selection(&suffix[..leading+word]);
                    self.refresh(commands,hints,false);
                }
            }
        }else{suggest::ghost(&mut self.suggestions,&mut self.editor,mode);}
    }
    fn tab(&mut self,commands:&[String],hints:&BTreeMap<String,String>){
        if self.suggestions.dropdown.open&&!self.suggestions.dropdown.items.is_empty(){suggest::accept(&mut self.suggestions,&mut self.editor);return;}
        self.refresh(commands,hints,false);
        match self.suggestions.tab_decision(self.editor.text(),self.editor.cursor()){
            TabAction::InstaAccept=>{suggest::accept(&mut self.suggestions,&mut self.editor);},
            TabAction::Fill(range,text)=>{let end=range.start+text.len();self.editor.replace_range(range,&text);self.editor.set_cursor(end);self.refresh(commands,hints,false);},
            TabAction::Open=>self.suggestions.dropdown.open=true,
            TabAction::Nothing=>{},
        }
    }
    pub fn put(&mut self,text:&str){
        self.editor.set_text(text);self.editor.set_cursor(text.len());
        self.suggestions.invalidate_draft();
    }
    pub fn remember(&mut self,text:String){
        if self.entries.back()!=Some(&text){
            self.entries.push_back(text);
            if self.entries.len()>HISTORY_LIMIT{self.entries.pop_front();}
        }
    }
    fn start_history(&mut self,browse:bool){
        let entries:Vec<_>=self.entries.iter().rev().map(|text|HistoryEntry{text:text.clone()}).collect();
        if entries.is_empty(){return;}
        let saved=self.editor.text().to_owned();
        let activated=if browse{self.history.activate_browse(&entries,&saved)}else{self.history.activate(&entries,&saved)};
        if activated{
            self.suggestions.invalidate_draft();
            if browse{self.populate();}
            else{self.put("");}
        }
    }
    fn populate(&mut self){
        if let Some(text)=self.history.selected_text().map(str::to_owned){self.put(&text);}
    }
    pub fn poll(&mut self)->bool{
        if self.history.poll(){
            if self.history.is_browse(){self.populate();}
            true
        }else{false}
    }
    pub fn close_history(&mut self,restore:bool){
        let saved=self.history.saved_text().to_owned();
        self.history.deactivate();
        if restore{self.put(&saved);}
    }
    pub fn accept_history(&mut self){
        if let Some(text)=self.history.selected_text().map(str::to_owned){
            self.history.deactivate();self.put(&text);
        }else{self.close_history(true);}
    }
    pub fn move_history(&mut self,delta:isize){
        if delta<0 {if self.history.move_up()&&self.history.is_browse(){self.populate();}}
        else if self.history.move_down(){if self.history.is_browse(){self.populate();}}
        else{self.close_history(true);}
    }
    fn history_key(&mut self,k:KeyEvent,commands:&[String],hints:&BTreeMap<String,String>){
        let ctrl=k.modifiers==KeyModifiers::CONTROL;
        let bare=k.modifiers.is_empty();
        match k.code {
            KeyCode::Esc if bare=>self.close_history(true),
            KeyCode::Char('c') if ctrl=>self.close_history(true),
            KeyCode::Enter|KeyCode::Tab if bare=>self.accept_history(),
            KeyCode::Up if bare=>self.move_history(-1),
            KeyCode::Down if bare=>self.move_history(1),
            KeyCode::Char('p'|'k') if ctrl=>self.move_history(-1),
            KeyCode::Char('n'|'j') if ctrl=>self.move_history(1),
            KeyCode::PageUp|KeyCode::PageDown if bare=>{
                self.history.page_move(if k.code==KeyCode::PageUp{-1}else{1},8);
                if self.history.is_browse(){self.populate();}
            },
            KeyCode::Char('u'|'d') if ctrl=>{
                self.history.page_move(if k.code==KeyCode::Char('u'){-1}else{1},8);
                if self.history.is_browse(){self.populate();}
            },
            _=>{
                if self.history.is_browse(){self.close_history(false);self.editor.input(k);self.refresh(commands,hints,true);}
                else{self.editor.input(k);self.history.update_query(self.editor.text());}
            }
        }
    }
    pub fn paste(&mut self,text:&str,commands:&[String],hints:&BTreeMap<String,String>){
        if self.history.is_browse(){self.close_history(false);}
        self.editor.insert_str_replacing_selection(text);
        if self.history.is_active(){self.history.update_query(self.editor.text());}
        else{self.refresh(commands,hints,true);}
    }
    pub fn key(&mut self,k:KeyEvent,commands:&[String],hints:&BTreeMap<String,String>,top_row:bool)->Outcome{
        let ctrl=k.modifiers==KeyModifiers::CONTROL;
        let bare=k.modifiers.is_empty();
        if self.history.is_active(){self.history_key(k,commands,hints);return Outcome::Changed;}
        if self.suggestions.dropdown.open {
            let dropdown=&mut self.suggestions.dropdown;
            match k.code {
                KeyCode::Up if bare=>{dropdown.move_selection(-1);return Outcome::Changed;},
                KeyCode::Down if bare=>{dropdown.move_selection(1);return Outcome::Changed;},
                KeyCode::Char('p') if ctrl=>{dropdown.move_selection(-1);return Outcome::Changed;},
                KeyCode::Char('n') if ctrl=>{dropdown.move_selection(1);return Outcome::Changed;},
                KeyCode::BackTab|KeyCode::Tab if k.modifiers.contains(KeyModifiers::SHIFT)=>{dropdown.move_selection(-1);return Outcome::Changed;},
                KeyCode::PageUp if bare=>{dropdown.scroll_selection(-6);return Outcome::Changed;},
                KeyCode::PageDown if bare=>{dropdown.scroll_selection(6);return Outcome::Changed;},
                KeyCode::Esc if bare=>{self.editor.clear_selection();self.suggestions.invalidate_draft();return Outcome::Changed;},
                KeyCode::Tab|KeyCode::Enter if bare=>{
                    if !dropdown.items.is_empty(){suggest::accept(&mut self.suggestions,&mut self.editor);return Outcome::Changed;}
                },
                _=>{}
            }
        }
        use super::action_registry::{REGISTRY,ActionId as A,When};
        let action=if self.editor.text().is_empty(){REGISTRY.bubble(&k,&[When::PromptEmpty,When::PromptFocused])}else{REGISTRY.lookup(&k,When::PromptFocused)};
        match k.code {
            _ if action==Some(A::ToggleTags)=>Outcome::ToggleTags,
            _ if action==Some(A::History)=>{self.start_history(false);Outcome::Changed},
            KeyCode::Up if bare && top_row && self.editor.text().is_empty()=>{self.start_history(true);Outcome::Changed},
            _ if action==Some(A::Cancel)=>{
                if self.editor.text().is_empty(){Outcome::Cancel}
                else{self.put("");Outcome::Changed}
            },
            _ if action==Some(A::Exit)=>Outcome::Exit,
            _ if action==Some(A::Dismiss)=>{self.editor.clear_selection();self.suggestions.invalidate_draft();Outcome::Changed},
            _ if matches!(action,Some(A::Complete|A::FocusOutput))=>{self.editor.clear_selection();self.tab(commands,hints);Outcome::Changed},
            _ if matches!(action,Some(A::AcceptGhost|A::AcceptWord)) && self.visible_ghost().is_some()=>{
                let mode=if action==Some(A::AcceptWord){AcceptMode::OneWord}else{AcceptMode::Full};
                self.accept_visible_ghost(mode,commands,hints);Outcome::Changed
            },
            KeyCode::Enter if k.modifiers.intersects(KeyModifiers::SHIFT|KeyModifiers::ALT|KeyModifiers::SUPER)=>{
                self.editor.insert_str_replacing_selection("\n");self.suggestions.invalidate_draft();Outcome::Changed
            },
            _ if action==Some(A::Submit)=>{
                let text=self.editor.text().replace(['\r','\n']," ").trim().to_owned();
                if text.is_empty(){Outcome::Ignored}
                else if text.eq_ignore_ascii_case("/history"){self.start_history(false);Outcome::Changed}
                else{self.put("");Outcome::Submit(text)}
            },
            KeyCode::Char(_) if self.editor.text().chars().count()>=16384 && bare=>Outcome::Ignored,
            _=>{
                let before=self.editor.text().to_owned();
                let cursor=self.editor.cursor();
                self.editor.input(k);
                if self.editor.text()!=before{
                    self.refresh(commands,hints,!self.editor.text().is_empty());
                }else if cursor!=self.editor.cursor(){self.suggestions.invalidate_draft();}
                Outcome::Changed
            }
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    fn key(c:KeyCode)->KeyEvent{KeyEvent::new(c,KeyModifiers::NONE)}
    #[test]
    fn exact_command_submits_even_with_longer_command_candidates(){
        let mut c=Composer::new(TextArea::new());
        let cmds=vec!["status".into(),"status detail".into()];
        let h=BTreeMap::new();
        for ch in "status".chars(){c.key(key(KeyCode::Char(ch)),&cmds,&h,true);}
        assert!(!c.suggestions.dropdown.open);
        assert_eq!(c.key(key(KeyCode::Enter),&cmds,&h,true),Outcome::Submit("status".into()));
        c.put("status");
        assert_eq!(c.key(key(KeyCode::Tab),&cmds,&h,true),Outcome::Changed);
        assert_eq!(c.editor.text(),"status detail");
    }
    #[test]
    fn quoted_draft_suppresses_simple_token_completion(){
        let mut c=Composer::new(TextArea::new());
        let cmds=vec!["status detail".into()];
        let h=BTreeMap::new();
        c.put("status '");
        c.key(key(KeyCode::Tab),&cmds,&h,true);
        assert_eq!(c.editor.text(),"status '");
        assert!(!c.suggestions.dropdown.open);
    }
    #[test]
    fn selected_candidate_controls_ghost_and_right_acceptance(){
        let mut c=Composer::new(TextArea::new());
        let cmds=vec!["inventory start".into(),"inventory stop".into()];
        let h=BTreeMap::new();
        for ch in "inv".chars(){c.key(key(KeyCode::Char(ch)),&cmds,&h,true);}
        assert_eq!(c.visible_ghost().as_deref(),Some("entory start"));
        c.key(key(KeyCode::Down),&cmds,&h,true);
        assert_eq!(c.visible_ghost().as_deref(),Some("entory stop"));
        assert_eq!(c.key(key(KeyCode::Right),&cmds,&h,true),Outcome::Changed);
        assert_eq!(c.editor.text(),"inventory stop");
        assert_eq!(c.key(key(KeyCode::Enter),&cmds,&h,true),Outcome::Submit("inventory stop".into()));
    }
    #[test]
    fn selected_ghost_accepts_one_word_without_dispatch(){
        let mut c=Composer::new(TextArea::new());
        let cmds=vec!["inventory start".into(),"inventory stop".into()];
        let h=BTreeMap::new();
        for ch in "inv".chars(){c.key(key(KeyCode::Char(ch)),&cmds,&h,true);}
        c.key(key(KeyCode::Down),&cmds,&h,true);
        assert_eq!(c.key(KeyEvent::new(KeyCode::Right,KeyModifiers::CONTROL),&cmds,&h,true),Outcome::Changed);
        assert_eq!(c.editor.text(),"inventory");
    }
    #[test]
    fn enter_accepts_before_dispatch(){
        let mut c=Composer::new(TextArea::new());let commands=vec!["connect".to_string()];let h=BTreeMap::new();
        assert_eq!(c.key(key(KeyCode::Char('c')),&commands,&h,true),Outcome::Changed);
        assert_eq!(c.key(key(KeyCode::Enter),&commands,&h,true),Outcome::Changed);
        assert_eq!(c.editor.text(),"connect");
        assert_eq!(c.key(key(KeyCode::Enter),&commands,&h,true),Outcome::Submit("connect".into()));
    }
    #[test]
    fn parameter_completion_replaces_current_token_without_losing_suffix(){
        let mut c=Composer::new(TextArea::new());
        c.parameters.operations=serde_json::from_str(r#"[{"path":"inventory set","aliases":[],"requiresConnection":true,"parameters":[{"name":"--session","kind":"choice","position":null,"takesValue":true,"choices":["0","1","2","3"],"completionSource":null,"repeatable":false,"unit":null}]}]"#).unwrap();
        c.parameters.connection(true);
        c.put("inventory set --ses --mode 1000");
        c.editor.set_cursor("inventory set --ses".len());
        let cmds=Vec::new();let hints=BTreeMap::new();
        c.key(key(KeyCode::Tab),&cmds,&hints,true);
        assert_eq!(c.editor.text(),"inventory set --session --mode 1000");
        assert_eq!(c.editor.cursor(),"inventory set --session".len());
    }
    #[test]
    fn history_escape_restores_original_draft(){
        let mut c=Composer::new(TextArea::new());c.remember("status".into());c.put("inv");
        let cmds=Vec::new();let h=BTreeMap::new();
        c.key(KeyEvent::new(KeyCode::Char('r'),KeyModifiers::CONTROL),&cmds,&h,true);
        assert!(c.history.is_active());
        c.key(key(KeyCode::Esc),&cmds,&h,true);
        assert_eq!(c.editor.text(),"inv");assert!(!c.history.is_active());
    }
}
