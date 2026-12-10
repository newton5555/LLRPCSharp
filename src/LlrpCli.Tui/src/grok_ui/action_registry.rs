//! Extracted Grok actions/mod.rs registry methods; LLRP supplies its own definitions.
use super::key_shortcut::KeyShortcut;
use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
use std::sync::LazyLock;
#[derive(Debug,Clone,Copy,PartialEq,Eq,Hash)]
pub enum ActionId {Palette,Queue,Help,History,Find,FocusOutput,FocusPrompt,Complete,AcceptGhost,AcceptWord,ToggleTags,Exit,Cancel,Submit,Dismiss,OpenBlock,CloseBlock,Up,Down,PageUp,PageDown,HalfUp,HalfDown,Top,Bottom,PanLeft,PanRight,NextMatch,PrevMatch,QueueEdit,QueueRemove,QueueEarlier,QueueLater}
#[derive(Debug,Clone,Copy,PartialEq,Eq)]
pub enum When {Always,PromptFocused,PromptEmpty,ScrollbackFocused,BlockViewer,QueueFocused,SearchResults}
#[derive(Debug,Clone)]
pub struct ActionDef{
 pub id:ActionId,pub label:&'static str,pub description:&'static str,
 pub default_key:KeyShortcut,pub alt_keys:Vec<KeyShortcut>,pub context:When,
 pub hint_priority:Option<u8>,pub command:Option<&'static str>,
}
pub struct ActionRegistry{actions:Vec<ActionDef>}
impl ActionRegistry{
    pub fn new(actions: Vec<ActionDef>) -> Self {
        Self { actions }
    }
    pub fn lookup(&self, event: &KeyEvent, context: When) -> Option<ActionId> {
        for def in &self.actions {
            if def.context != context {
                continue;
            }
            if def.default_key.matches(event) {
                return Some(def.id);
            }
            if def.alt_keys.iter().any(|alt| alt.matches(event)) {
                return Some(def.id);
            }
        }
        None
    }
    pub fn matches_id(&self, id: ActionId, event: &KeyEvent) -> bool {
        let Some(def) = self.find(id) else {
            return false;
        };
        def.default_key.matches(event) || def.alt_keys.iter().any(|k| k.matches(event))
    }
    pub fn find(&self, id: ActionId) -> Option<&ActionDef> {
        self.actions.iter().find(|d| d.id == id)
    }
    pub fn hints(&self, contexts: &[When]) -> Vec<&ActionDef> {
        let mut hints: Vec<&ActionDef> = self
            .actions
            .iter()
            .filter(|def| def.hint_priority.is_some() && contexts.contains(&def.context))
            .collect();
        hints.sort_by_key(|def| def.hint_priority.unwrap_or(255));
        hints
    }
    pub fn all(&self) -> &[ActionDef] {
        &self.actions
    }
 pub fn bubble(&self,event:&KeyEvent,contexts:&[When])->Option<ActionId>{
  contexts.iter().find_map(|&context|self.lookup(event,context))
 }
}
use ActionId::*;
use When::*;
use KeyCode::{Char,F,Tab,Right,Left,Enter,Esc,Home,End,Delete,Backspace};
fn k(code:KeyCode)->KeyShortcut{KeyShortcut::key(code)}
fn c(code:KeyCode)->KeyShortcut{KeyShortcut::ctrl(code)}
fn a(id:ActionId,context:When,keys:&[KeyShortcut],label:&'static str,description:&'static str,priority:Option<u8>,command:Option<&'static str>)->ActionDef{
 ActionDef{id,context,label,description,default_key:keys[0],alt_keys:keys[1..].to_vec(),hint_priority:priority,command}
}
pub static REGISTRY:LazyLock<ActionRegistry>=LazyLock::new(||ActionRegistry::new(vec![
 a(Palette,Always,&[c(Char('p'))],"commands","Search command palette; Enter inserts command",Some(5),Some("/commands")),
 a(Palette,PromptEmpty,&[k(Char('?')),KeyShortcut::new(Char('?'),KeyModifiers::SHIFT)],"commands","Open command palette",None,None),
 a(Palette,ScrollbackFocused,&[k(Char('?')),KeyShortcut::new(Char('?'),KeyModifiers::SHIFT)],"commands","Open command palette",None,None),
 a(Queue,Always,&[c(Char(';')),c(Char('\''))],"queue","Manage unsent commands",None,Some("/queue")),
 a(Help,Always,&[k(F(1)),c(Char('.')),c(Char('x'))],"keys","Keyboard shortcuts",Some(4),Some("/keys")),
 a(History,PromptFocused,&[c(Char('r'))],"history","Search command history",Some(2),Some("/history")),
 a(Find,PromptFocused,&[c(Char('f'))],"find","Search terminal output",None,Some("/find")),
 a(Find,ScrollbackFocused,&[c(Char('f'))],"find","Search terminal output",Some(2),None),
 a(Find,BlockViewer,&[k(Char('/'))],"search","Search current output block",Some(2),None),
 a(FocusOutput,PromptEmpty,&[k(Tab)],"scrollback","Focus output from empty input",Some(0),None),
 a(FocusPrompt,ScrollbackFocused,&[k(Tab),k(Char(' ')),k(Esc)],"prompt","Return to prompt",Some(1),None),
 a(Complete,PromptFocused,&[k(Tab)],"complete","Complete command",Some(0),None),
 a(AcceptGhost,PromptFocused,&[k(Right)],"accept","Accept ghost text",Some(1),None),
 a(AcceptWord,PromptFocused,&[c(Right)],"word","Accept one word of ghost text",None,None),
 a(ToggleTags,PromptFocused,&[k(F(2))],"tags","Toggle live tag table (LLRP)",Some(3),None),
 a(Exit,PromptEmpty,&[c(Char('d'))],"exit","Exit on empty input",None,None),
 a(Cancel,PromptFocused,&[c(Char('c'))],"cancel","Clear draft, then cancel supported operation",None,None),
 a(Submit,PromptFocused,&[k(Enter)],"send","Submit command or accept candidate",None,None),
 a(Dismiss,PromptFocused,&[k(Esc)],"close","Dismiss overlay or show cancel hint",None,None),
 a(OpenBlock,ScrollbackFocused,&[k(Enter)],"view","Open selected output block",Some(0),None),
 a(CloseBlock,BlockViewer,&[k(Esc),k(Char('q')),c(Char('f'))],"close","Return from block viewer",Some(4),None),
 a(PanLeft,BlockViewer,&[k(Left)],"pan left","Pan long lines left",Some(1),None),
 a(PanRight,BlockViewer,&[k(Right)],"pan right","Pan long lines right",None,None),
 a(NextMatch,SearchResults,&[k(Char('n')),k(KeyCode::Down)],"next","Next search match",Some(3),None),
 a(PrevMatch,SearchResults,&[k(Char('N')),k(KeyCode::Up)],"prev","Previous search match",None,None),
 a(Up,ScrollbackFocused,&[k(KeyCode::Up),c(Char('k'))],"up","Previous output line",Some(3),None),
 a(Down,ScrollbackFocused,&[k(KeyCode::Down),c(Char('j'))],"down","Next output line",None,None),
 a(Up,BlockViewer,&[k(Char('k')),k(KeyCode::Up),c(Char('k'))],"up","Previous detail line",Some(0),None),
 a(Down,BlockViewer,&[k(Char('j')),k(KeyCode::Down),c(Char('j'))],"down","Next detail line",None,None),
 a(ActionId::PageUp,ScrollbackFocused,&[k(KeyCode::PageUp)],"page up","Previous page",None,None),
 a(ActionId::PageDown,ScrollbackFocused,&[k(KeyCode::PageDown)],"page down","Next page",None,None),
 a(HalfUp,ScrollbackFocused,&[c(Char('u'))],"half up","Previous half page",None,None),
 a(HalfDown,ScrollbackFocused,&[c(Char('d'))],"half down","Next half page",None,None),
 a(Top,ScrollbackFocused,&[k(Home)],"top","First output line",None,None),
 a(Bottom,ScrollbackFocused,&[k(End)],"bottom","Last output line",None,None),
 a(Top,BlockViewer,&[k(Char('g')),k(Home)],"top","First detail line",None,None),
 a(Bottom,BlockViewer,&[k(Char('G')),k(End)],"bottom","Last detail line",None,None),
 a(Dismiss,QueueFocused,&[k(Esc),k(Tab)],"close","Close queue",Some(4),None),
 a(Up,QueueFocused,&[k(KeyCode::Up),k(Char('k'))],"select","Previous queued command",Some(0),None),
 a(Down,QueueFocused,&[k(KeyCode::Down),k(Char('j'))],"down","Next queued command",None,None),
 a(ActionId::PageUp,QueueFocused,&[k(KeyCode::PageUp)],"page up","Previous queue page",None,None),
 a(ActionId::PageDown,QueueFocused,&[k(KeyCode::PageDown)],"page down","Next queue page",None,None),
 a(QueueEdit,QueueFocused,&[k(Char('e')),k(Enter)],"edit","Edit unsent command",Some(1),None),
 a(QueueRemove,QueueFocused,&[k(Char('x')),k(Delete),k(Backspace)],"remove","Remove unsent command",Some(2),None),
 a(QueueEarlier,QueueFocused,&[k(Char('K'))],"earlier","Move command earlier",Some(3),None),
 a(QueueLater,QueueFocused,&[k(Char('J'))],"later","Move command later",None,None),
]));
impl ActionDef{
 pub fn keys(&self)->String{std::iter::once(&self.default_key).chain(self.alt_keys.iter()).map(|k|k.display_pretty()).collect::<Vec<_>>().join(" / ")}
}
#[cfg(test)]
mod tests{
 use super::*;
 #[test]fn exact_context_and_bubbling(){
  let r=&*REGISTRY;let tab=k(Tab).to_key_event();
  assert_eq!(r.lookup(&tab,Always),None);assert_eq!(r.bubble(&tab,&[PromptEmpty,PromptFocused,Always]),Some(FocusOutput));
  assert_eq!(r.bubble(&tab,&[PromptFocused,Always]),Some(Complete));
  assert_eq!(r.lookup(&c(Char('d')).to_key_event(),ScrollbackFocused),Some(HalfDown));
 }
 #[test]fn unique_bindings_per_context(){
  for (i,a) in REGISTRY.all().iter().enumerate(){for b in &REGISTRY.all()[i+1..]{
   if a.context==b.context{for k in std::iter::once(&a.default_key).chain(a.alt_keys.iter()){assert!(!std::iter::once(&b.default_key).chain(b.alt_keys.iter()).any(|v|v==k),"{:?} {:?}",a.id,b.id);}}
  }}
 }
 #[test]fn normalizes_shift_and_ignores_release(){
  let r=&*REGISTRY;
  assert_eq!(r.lookup(&KeyEvent::new(Char('k'),KeyModifiers::SHIFT),QueueFocused),Some(QueueEarlier));
  assert_eq!(r.lookup(&KeyEvent::new(Char('K'),KeyModifiers::NONE),QueueFocused),Some(QueueEarlier));
 }
}
