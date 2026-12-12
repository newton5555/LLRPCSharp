//! Single priority order for modal ownership, Escape and acceptance of visible choices.
use super::*;

impl ReaderConsole {
    pub(super) fn key_owner_at(&self,aux:Rect)->KeyOwner {
        if self.exiting.is_some(){KeyOwner::Closing}
        else if self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()){KeyOwner::Review}
        else if !self.modal.usable(aux){KeyOwner::HiddenModal}
        else if self.modal.palette().is_some(){KeyOwner::Picker}
        else if self.modal.question().is_some(){KeyOwner::Question}
        else if self.modal.help().is_some(){KeyOwner::Help}
        else if self.modal.output().is_some_and(|p|p.viewing_block()){KeyOwner::BlockViewer}
        else if self.modal.output().is_some_and(|p|p.search_composing()){KeyOwner::OutputSearch}
        else if self.modal.output().is_some(){KeyOwner::Output}
        else if self.composer.history.is_active(){KeyOwner::History}
        else if self.composer.suggestions.dropdown.open{KeyOwner::Completion}
        else{KeyOwner::Prompt}
    }
    pub(super) fn key_owner(&self)->KeyOwner { self.key_owner_at(self.hit.aux) }
    /// The shared chrome owns its close target. Consume the click before
    /// any widget or underlying composer sees it. Review close is cancellation.
    pub(super) fn close_dialog_click(&mut self,ev:&Event)->Option<bool>{
        if !self.session_fullscreen||self.viewing(){return None;}
        let Event::Mouse(m)=ev else{return None;};
        if m.kind!=MouseEventKind::Down(MouseButton::Left)
            || !self.hit.dialog_close.is_some_and(|r|r.contains((m.column,m.row).into())){return None;}
        if self.confirmation_card.as_ref().is_some_and(|card|card.ordinary()){
            self.confirmation_card=None;
            Some(true)
        }else if self.modal.active(){
            self.modal.close();
            Some(false)
        }else{None}
    }
    pub(super) fn esc_step(&self,owner:KeyOwner)->EscStep {
        match owner {
            KeyOwner::HiddenModal=>EscStep::CloseHiddenModal,
            KeyOwner::Prompt if self.composer.editor.text().is_empty() && self.confirmation_card.is_some()=>EscStep::DismissPreview,
            KeyOwner::Prompt if self.activity.is_some()=>EscStep::CancelHint,
            _=>EscStep::Delegate,
        }
    }
    pub(super) fn selection_hidden(&self,owner:KeyOwner)->bool {
        match owner {
            KeyOwner::History=>hidden_selection(true,self.hit.history.height,false,0),
            KeyOwner::Completion=>hidden_selection(false,0,true,self.hit.menu.height),
            _=>false,
        }
    }
    pub(super) fn blocks_hidden_candidate(&self,owner:KeyOwner,k:crossterm::event::KeyEvent)->bool{
        use crossterm::event::{KeyCode,KeyModifiers};
        self.selection_hidden(owner)&&(
            (k.modifiers.is_empty()&&matches!(k.code,KeyCode::Enter|KeyCode::Tab))
            ||(owner==KeyOwner::Completion&&k.code==KeyCode::Right
                &&(k.modifiers.is_empty()||k.modifiers==KeyModifiers::CONTROL)))
    }
    /// The owner that receives keys also determines the contextual footer.
    /// Global activity hints must not mask a blocking card or a local Escape.
    pub(super) fn footer(&self,owner:KeyOwner,show_confirmation:bool)->String {
        use grok_ui::action_registry::When;
        let text=match owner {
            KeyOwner::Closing=>"Closing session...",
            KeyOwner::Review=>if self.confirmation_card.as_ref().is_some_and(|c|c.usable(self.hit.aux)){"F2 details | PgUp/PgDn | Left/Right select | Enter | Esc cancel"}else{"Resize terminal | Esc cancel"},
            KeyOwner::HiddenModal=>"Resize terminal or press Esc to close panel",
            KeyOwner::Picker=>if self.modal.palette().is_some_and(|p|p.tag_kind().is_some()){"Filter EPC | Enter prepare draft | Esc close"}else{"Type to filter | Enter insert | Esc close"},
            KeyOwner::Question=>"Answer inserts value only | Enter insert | Esc cancel",
            KeyOwner::Help=>self.modal.help().map_or("Esc close",|help|help.footer()),
            KeyOwner::BlockViewer=>if let Some(notice)=self.fullscreen_notice{notice}
                else if let Some(p)=self.modal.output(){p.viewer_footer(self.can_enter_fullscreen())}
                else{"Esc close"},
            KeyOwner::OutputSearch=>"Enter accept | Esc dismiss",
            KeyOwner::Output=>if self.modal.output().is_some_and(|p|p.has_search()){
                "Up/Down match | Enter open | Esc clear"
            }else{"Up/Down nav | Enter open | Esc close"},
            KeyOwner::History|KeyOwner::Completion if self.selection_hidden(owner)=>"Resize to see candidates | Esc dismiss",
            KeyOwner::History=>"Up/Down history | Enter insert | Esc restore draft",
            KeyOwner::Completion=>if self.composer.visible_ghost().is_some(){"Up/Down select | Tab/Enter insert | Right accept | Esc dismiss"}else{"Up/Down select | Tab/Enter insert | Esc dismiss"},
            KeyOwner::Prompt=>{
                if self.cancel_hint.is_some(){self.activity.as_ref().map_or("Waiting for Host result",|a|a.cancel_hint())}
                else if let Some(a)=self.activity.as_ref().filter(|_|self.sdk){a.editing_hint()}
                else if self.draft_context_changed{"Reader context changed | Review draft before Enter"}
                else if show_confirmation&&self.composer.editor.text().is_empty(){"/confirm prepare authorization draft | Esc dismiss"}
                else{return if self.composer.editor.text().is_empty(){shortcuts::footer(&[When::PromptEmpty,When::PromptFocused,When::Always])}else{shortcuts::footer(&[When::PromptFocused,When::Always])};}
            },
        };
        text.into()
    }
}
