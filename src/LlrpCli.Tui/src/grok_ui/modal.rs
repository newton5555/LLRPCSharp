//! Exclusive auxiliary focus owner. Grok's individual pane state machines stay independent.
use super::{palette::Palette,output_pane::OutputPane,composer::Composer};
#[derive(Default)]
pub enum Modal {
    #[default]
    None,
    Palette(Palette),
    Question(super::question::Question),
    Help(super::shortcuts::Help),
    Output(OutputPane),
}
impl Modal{
    pub fn active(&self)->bool{!matches!(self,Self::None)}
    pub fn usable(&self,area:ratatui::layout::Rect)->bool{
        let (w,h)=match self{
            Self::None=>return true,
            Self::Palette(_)=>(24,7),
            Self::Question(_)=>(32,6),
            Self::Help(_)=>(24,4),
            Self::Output(p)=>if p.viewing_block(){(20,4)}else{(16,3)},
        };
        area.width>=w&&area.height>=h
    }
    pub fn open(&mut self,next:Self,composer:&mut Composer){
        if composer.history.is_active(){composer.close_history(true);}
        composer.suggestions.invalidate_draft();
        *self=next;
    }
    pub fn close(&mut self){*self=Self::None;}
    pub fn question(&self)->Option<&super::question::Question>{if let Self::Question(q)=self{Some(q)}else{None}}
    pub fn question_mut(&mut self)->Option<&mut super::question::Question>{if let Self::Question(q)=self{Some(q)}else{None}}
    pub fn palette(&self)->Option<&Palette>{if let Self::Palette(p)=self{Some(p)}else{None}}
    pub fn palette_mut(&mut self)->Option<&mut Palette>{if let Self::Palette(p)=self{Some(p)}else{None}}
    pub fn output(&self)->Option<&OutputPane>{if let Self::Output(p)=self{Some(p)}else{None}}
    pub fn output_mut(&mut self)->Option<&mut OutputPane>{if let Self::Output(p)=self{Some(p)}else{None}}
    pub fn help(&self)->Option<&super::shortcuts::Help>{if let Self::Help(n)=self{Some(n)}else{None}}
    pub fn help_mut(&mut self)->Option<&mut super::shortcuts::Help>{if let Self::Help(n)=self{Some(n)}else{None}}
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn modal_is_exclusive_and_preserves_draft(){
        let mut c=Composer::new(xai_ratatui_textarea::TextArea::new());
        c.put("unfinished command");
        let mut modal=Modal::default();
        modal.open(Modal::Palette(Palette::new(&[],&std::collections::BTreeMap::new())),&mut c);
        assert!(modal.palette().is_some());
        modal.open(Modal::Help(Default::default()),&mut c);
        assert!(modal.palette().is_none());
        assert!(modal.help().is_some());
        assert!(modal.active());
        modal.close();
        assert!(!modal.active());
        assert_eq!(c.editor.text(),"unfinished command");
    }
    #[test]fn opening_modal_restores_history_draft(){
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let mut c=Composer::new(xai_ratatui_textarea::TextArea::new());
        c.remember("status".into());c.put("draft");
        c.key(KeyEvent::new(KeyCode::Char('r'),KeyModifiers::CONTROL),&[],&std::collections::BTreeMap::new(),true);
        assert!(c.history.is_active());
        let mut modal=Modal::default();
        modal.open(Modal::Help(Default::default()),&mut c);
        assert!(!c.history.is_active());
        assert_eq!(c.editor.text(),"draft");
    }
}
