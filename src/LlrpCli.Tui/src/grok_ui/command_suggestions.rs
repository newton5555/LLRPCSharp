//! LLRP command-catalog adapter for Grok's original SuggestionController.
//! No ACP, AI or shell process execution. Candidates replace only the command prefix.
use super::suggestion_controller::{AcceptMode, CompletionItemParsed, CompletionSplice, GhostSuggestionParsed, SuggestResponseParsed, SuggestionController, SuggestionSource, TabAction};
use std::collections::BTreeMap;
use xai_ratatui_textarea::TextArea;

pub fn refresh(s: &mut SuggestionController, e: &TextArea, commands: &[String], hints: &BTreeMap<String,String>, open: bool) {
    s.invalidate_draft();
    if e.cursor()!=e.text().len() || e.text().contains('\n') { return; }
    let text=e.text();
    let prefix=text.to_ascii_lowercase();
    let items:Vec<_>=commands.iter().filter(|c|c.to_ascii_lowercase().starts_with(&prefix)&&!c.eq_ignore_ascii_case(text)).map(|c| CompletionItemParsed {
        display:if text.contains(' ') && c.starts_with(text) && c.rsplit_once(' ').is_some_and(|(head,_)|text.starts_with(head)){c.rsplit_once(' ').unwrap().1.to_owned()}else{c.clone()}, description:hints.get(c).cloned().unwrap_or_default(),
        insert_text:c.clone(), source:SuggestionSource::PathExecutable,
        replace_range:Some(0..text.len()), token_text:Some(c.clone()), ..Default::default()
    }).collect();
    let ghost=if !text.is_empty() {items.first().and_then(|item|item.insert_text.get(text.len()..)).filter(|suffix|!suffix.is_empty()).map(|suffix| GhostSuggestionParsed{suffix:suffix.to_string(),source:SuggestionSource::PathExecutable})} else {None};
    let generation=s.generation();
    s.on_suggestions_loaded(SuggestResponseParsed{ghost,completions:items,generation},text,e.cursor());
    s.set_last_request_text(text);
    s.dropdown.open=open&&!s.dropdown.items.is_empty()&&!commands.iter().any(|c|c.eq_ignore_ascii_case(text));
}
pub fn accept(s:&mut SuggestionController,e:&mut TextArea)->bool {
    let Some(splice)=s.accept_completion(e.text()) else{return false;};
    match splice {
        CompletionSplice::WholeLine(text)=>{e.set_text(&text);e.set_cursor(text.len());},
        CompletionSplice::Token(range,text)=>{let end=range.start+text.len();e.replace_range(range,&text);e.set_cursor(end);},
        CompletionSplice::Stale=>return false,
    }
    s.invalidate_draft();
    true
}
pub fn tab(s:&mut SuggestionController,e:&mut TextArea,commands:&[String],hints:&BTreeMap<String,String>){
    if s.dropdown.open && !s.dropdown.items.is_empty(){accept(s,e);return;}
    refresh(s,e,commands,hints,false);
    match s.tab_decision(e.text(),e.cursor()){
        TabAction::InstaAccept=>{accept(s,e);},
        TabAction::Fill(range,text)=>{let end=range.start+text.len();e.replace_range(range,&text);e.set_cursor(end);refresh(s,e,commands,hints,false);},
        TabAction::Open=>s.dropdown.open=true,
        TabAction::Nothing=>{},
    }
}
pub fn ghost(s:&mut SuggestionController,e:&mut TextArea,mode:AcceptMode)->bool{
    if e.cursor()!=e.text().len(){return false;}
    let Some(text)=s.accept_ghost(mode) else{return false;};
    e.insert_str_replacing_selection(&text);
    true
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn deterministic_tab_common_prefix_then_menu(){
        let mut e=TextArea::new();e.set_text("inv");e.set_cursor(3);
        let mut s=SuggestionController::new();s.enabled=true;
        let cmds=vec!["inventory start".to_string(),"inventory stop".to_string()];
        let hints=BTreeMap::new();
        tab(&mut s,&mut e,&cmds,&hints);
        assert_eq!(e.text(),"inventory st");
        assert!(!s.dropdown.open);
        tab(&mut s,&mut e,&cmds,&hints);
        assert!(s.dropdown.open);
        s.dropdown.move_selection(-1);
        assert!(accept(&mut s,&mut e));
        assert_eq!(e.text(),"inventory stop");
    }
    #[test]
    fn ghost_accept_one_word_then_rest(){
        let mut e=TextArea::new();e.set_text("inv");e.set_cursor(3);
        let mut s=SuggestionController::new();s.enabled=true;
        refresh(&mut s,&e,&["inventory start".into()],&BTreeMap::new(),true);
        assert!(ghost(&mut s,&mut e,AcceptMode::OneWord));
        assert_eq!(e.text(),"inventory");
        assert!(ghost(&mut s,&mut e,AcceptMode::Full));
        assert_eq!(e.text(),"inventory start");
    }
}
