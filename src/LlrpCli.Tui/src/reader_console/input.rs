//! Route terminal events through the current focus before forwarding to the prompt.
use super::*;

impl ReaderConsole {
    pub(super) fn handle_input(&mut self,ev:Event,t:&mut Term,input:&mut impl Write)->Result<bool> {
        if matches!(ev,Event::Resize(..)){
            self.hit=FrameHitAreas::default();
            self.dialog_close_hovered=false;
            if let Some(card)=self.confirmation_card.as_mut(){card.invalidate_review();}
            if let Some(m)=self.live_monitor.as_mut(){m.invalidate();}
            self.dirty=true;return Ok(false);
        }
        if matches!(&ev,Event::Key(k) if k.kind==KeyEventKind::Release){return Ok(false);}
        if matches!(&ev,Event::Key(_)|Event::Paste(_)) && self.copy_feedback.take().is_some(){self.dirty=true;}
        if !self.caps.mouse&&matches!(&ev,Event::Mouse(_)){return Ok(false);}
        let owner=self.key_owner();
        if owner==KeyOwner::Closing { return Ok(false); }
        let cancel_key=matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::Char('c') && k.modifiers==crossterm::event::KeyModifiers::CONTROL && k.kind!=KeyEventKind::Release);
        if cancel_key && self.activity.is_some(){
            self.leave_fullscreen(t)?;
            self.modal.close();
            self.cancel_active(input)?;
            self.dirty=true;return Ok(false);
        }
        if self.viewing()&&self.live_monitor.is_some(){return self.monitor_input(ev,t);}
        if self.viewing(){
            use crossterm::event::{KeyCode,KeyModifiers};
            use grok_ui::action_registry::{REGISTRY,ActionId,When};
            let visible=self.hit.output.width>=20&&self.hit.output.height>=4;
            match ev {
                Event::Key(k)=>{
                    if REGISTRY.lookup(&k,When::BlockViewer)==Some(ActionId::Fullscreen)
                        && !self.modal.output().is_some_and(|p|p.search_composing()){
                        self.leave_fullscreen(t)?;
                    }else if !visible {
                        if k.code==KeyCode::Esc&&k.modifiers==KeyModifiers::NONE{self.leave_fullscreen(t)?;}
                    }else if let Some(p)=self.modal.output_mut(){
                        p.key(k,self.hit.output.height.saturating_sub(2) as usize);
                        if !p.viewing_block(){self.leave_fullscreen(t)?;}
                    }
                },
                Event::Paste(text) if visible=>{if let Some(p)=self.modal.output_mut(){p.paste(&text);}},
                Event::Mouse(m) if visible&&self.hit.output.contains((m.column,m.row).into())=>{if let Some(p)=self.modal.output_mut(){p.mouse(m,self.hit.output);}},
                _=>{},
            }
            self.dirty=true;
            return Ok(false);
        }
        self.fullscreen_notice=None;
        if self.session_fullscreen&&owner==KeyOwner::Prompt&&self.composer.editor.text().is_empty(){
            if let Event::Key(k)=&ev{
                use crossterm::event::KeyCode;
                if k.modifiers.is_empty(){
                    match k.code{
                        KeyCode::PageUp|KeyCode::PageDown=>{
                            self.transcript.page(k.code==KeyCode::PageUp);
                            self.dirty=true;return Ok(false);
                        },
                        KeyCode::End if !self.transcript.following()=>{
                            self.transcript.follow();self.dirty=true;return Ok(false);
                        },
                        _=>{},
                    }
                }
            }
        }
        if owner==KeyOwner::BlockViewer
            && !self.modal.output().is_some_and(|p|p.search_composing())
            && matches!(&ev,Event::Key(k) if grok_ui::action_registry::REGISTRY.lookup(k,grok_ui::action_registry::When::BlockViewer)==Some(grok_ui::action_registry::ActionId::Fullscreen)){
            self.toggle_fullscreen(t)?;
            return Ok(false);
        }
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion)&&self.can_enter_monitor()
            &&matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left)
                &&self.hit.dashboard.is_some_and(|r|r.contains((m.column,m.row).into()))){
            self.open_monitor(t,false)?;return Ok(false);
        }
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion)
            &&matches!(&ev,Event::Key(k) if grok_ui::action_registry::REGISTRY.lookup(k,grok_ui::action_registry::When::PromptFocused)==Some(grok_ui::action_registry::ActionId::LiveMonitor)){
            let tags_first=matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::F(5));
            if !self.caps.alternate&&!tags_first{
                self.show_tags=!self.show_tags;self.dirty=true;
            }else{self.open_monitor(t,tags_first)?;}
            return Ok(false);
        }
        if self.session_fullscreen{
            if let Event::Mouse(m)=&ev{
                let hovered=self.hit.dialog_close.is_some_and(|r|r.contains((m.column,m.row).into()));
                if hovered!=self.dialog_close_hovered{self.dialog_close_hovered=hovered;self.dirty=true;}
            }
        }
        if let Some(cancelled_review)=self.close_dialog_click(&ev){
            if cancelled_review{self.record(t,msg!(CancelNoSend),Color::Cyan)?;}
            self.dirty=true;return Ok(false);
        }
        // Ordinary confirmations have exclusive focus, including when clipped.
        // No key falls through to the draft editor, history, or another picker.
        if owner==KeyOwner::Review{
            use grok_ui::confirmation::Decision;
            let decision=self.confirmation_card.as_mut().unwrap().handle(&ev,self.hit.aux);
            match decision{
                Decision::Stay=>{},
                Decision::Cancel=>{
                    self.confirmation_card=None;
                    self.record(t,msg!(CancelNoSend),Color::Cyan)?;
                },
                Decision::Approve=>{
                    let card=self.confirmation_card.take().unwrap();
                    if self.ready&&self.sdk&&self.pending.is_empty()&&self.activity.is_none()&&!self.endpoint.is_empty(){
                        if let Some((command,_))=card.prepare(){
                            let label=card.command().to_owned();
                            self.composer.parameters.dispatched();self.composer.suggestions.invalidate_draft();
                            self.record(t,&format!("{}: {label}",msg!(ConfirmedLabel)),Color::White)?;
                            let id=request(input,&mut self.request_id,&command)?;self.pending.insert(id);
                            // Preserve the unsent draft and do not leak the token into history.
                            self.activity=Some(Activity::new(id,label,false));
                        }
                    }else{self.record(t,msg!(PreviewAgain),Color::Cyan)?;}
                }
            }
            self.dirty=true;return Ok(false);
        }
        // The explicit stop control must work even while a picker owns input.
        if matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left) && self.hit.stop.is_some_and(|a|a.contains((m.column,m.row).into())) && !self.hit.aux.contains((m.column,m.row).into())){
            if !self.hit.dialog_outer.is_some_and(|r|matches!(&ev,Event::Mouse(m) if r.contains((m.column,m.row).into())))
                && self.activity.as_ref().is_some_and(|a|a.can_cancel()){
                self.cancel_active(input)?;self.modal.close();self.dirty=true;return Ok(false);
            }
        }
        // A hidden/clipped modal must never accept an invisible selection.
        if owner==KeyOwner::HiddenModal{
            if self.esc_step(owner)==EscStep::CloseHiddenModal && matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::Esc && k.modifiers.is_empty()){
                self.modal.close();self.dirty=true;
            }
            return Ok(false);
        }
        // Fullscreen modal chrome consumes the background: a click or
        // wheel outside the box never reaches the composer or transcript.
        if self.session_fullscreen&&self.modal.active(){
            if let Event::Mouse(m)=&ev{
                if !self.hit.dialog_outer.is_some_and(|r|r.contains((m.column,m.row).into())){
                    return Ok(false);
                }
            }
        }
        if let Some(q)=self.modal.question_mut(){
            use grok_ui::question::Answer;
            match q.handle(&ev,self.hit.aux){
                Answer::Stay=>{},
                Answer::Close=>self.modal.close(),
                Answer::Insert(draft)=>{self.composer.put(&draft);self.modal.close();self.editor_state=TextAreaState::default();}
            }
            self.dirty=true;
            return Ok(false);
        }
        if !self.session_fullscreen && owner==KeyOwner::Picker && matches!(&ev,Event::Mouse(m) if m.kind==MouseEventKind::Down(MouseButton::Left) && self.hit.editor.contains((m.column,m.row).into()) && !self.hit.aux.contains((m.column,m.row).into())){
            self.modal.close();self.dirty=true;return Ok(false);
        }
        if let Some(p)=self.modal.palette_mut(){
            if p.can_open_tracked() && matches!(&ev,Event::Key(k) if k.code==crossterm::event::KeyCode::F(5)&&k.modifiers.is_empty()&&k.kind==KeyEventKind::Press){
                if let Some(view)=LiveMonitor::filtered_tags(p.state.query()){
                    self.modal.close();
                    self.open_observation(t,view)?;
                }
                return Ok(false);
            }
            match p.handle(&ev){
                PaletteOutcome::Stay=>{},
                PaletteOutcome::Close=>{self.modal.close();},
                PaletteOutcome::Choose(text)=>{
                    self.welcome_visible=false;
                    if let Some(kind)=p.tag_kind(){
                        if self.endpoint.is_empty(){
                            self.modal.close();self.dirty=true;return Ok(false);
                        }
                        // A sampled EPC is an explicit target candidate, not proof of a unique physical tag.
                        self.composer.put(&kind.draft(&text));
                        self.record(t,msg!(SampleChosen),Color::Cyan)?;
                    }else{self.composer.put(&text);}
                    self.editor_state=TextAreaState::default();
                    self.modal.close();
                }
            }
            self.dirty=true;
            return Ok(false);
        }
        if let Some(help)=self.modal.help_mut(){
            if help.handle(&ev){self.modal.close();}
            self.dirty=true;return Ok(false);
        }
        match ev {
            Event::Resize(..) => { self.dirty = true; }
            Event::Paste(s) => {
                if self.modal.help().is_some(){return Ok(false);}
                if let Some(p)=self.modal.output_mut(){if p.paste(&s)||p.viewing_block()||self.session_fullscreen{self.dirty=true;return Ok(false);}self.modal.close();}
                let room=MAX_COMMAND_CHARS.saturating_sub(self.composer.editor.text().chars().count());
                self.composer.paste(&clean_paste(&s).chars().take(room).collect::<String>(),&self.commands,&self.hints);
                if !self.composer.editor.text().is_empty(){self.welcome_visible=false;}
                self.dirty=true;
            }
            Event::Mouse(m)=>return self.pointer(m),
            Event::Key(k)=>return self.prompt_key(k,owner,t,input),
            _=>{}
        }
        Ok(false)
    }
    fn pointer(&mut self,m:crossterm::event::MouseEvent)->Result<bool>{
        let pos=(m.column,m.row);
        let inside=|a:Rect| pos.0>=a.x && pos.0<a.right() && pos.1>=a.y && pos.1<a.bottom();
        if self.session_fullscreen && !self.modal.active() && self.confirmation_card.is_none()
            && inside(self.hit.output) && !inside(self.hit.history) && !inside(self.hit.menu){
            match m.kind{
                MouseEventKind::Down(MouseButton::Left)=>{
                    if let Some(message)=self.transcript.copy_at(&self.output_log,pos){
                        self.copy_feedback=Some(message);self.dirty=true;return Ok(false);
                    }
                },
                MouseEventKind::ScrollUp=>{self.transcript.scroll(-3);self.dirty=true;return Ok(false);},
                MouseEventKind::ScrollDown=>{self.transcript.scroll(3);self.dirty=true;return Ok(false);},
                _=>{},
            }
        }
        let on_prompt=inside(self.hit.editor)&&!inside(self.hit.aux);
        if !self.session_fullscreen&&on_prompt&&m.kind==MouseEventKind::Down(MouseButton::Left)
            && (self.modal.help().is_some()||self.modal.output().is_some()){
            self.modal.close();self.dirty=true;return Ok(false);
        }
        if inside(self.hit.output) && self.modal.output().is_some(){
            if let Some(p)=self.modal.output_mut(){p.mouse(m,self.hit.output);}
        } else if self.composer.history.is_active() && inside(self.hit.history){
            let start=history_panel::offset(&self.composer.history,self.hit.history.height as usize);
            let idx=start+(m.row-self.hit.history.y) as usize;
            self.composer.history.set_hovered(Some(idx));
            match m.kind{
                MouseEventKind::Down(MouseButton::Left)=>{if self.composer.history.select_hovered(){self.composer.accept_history();}},
                MouseEventKind::ScrollUp=>self.composer.move_history(-1),
                MouseEventKind::ScrollDown=>self.composer.move_history(1),
                _=>{},
            }
        } else if self.composer.suggestions.dropdown.open && inside(self.hit.menu){
            let dd=&mut self.composer.suggestions.dropdown;
            let idx=completion::hit_index(self.hit.menu,dd,m.column,m.row);
            dd.hovered=idx;
            match m.kind{
                MouseEventKind::Down(MouseButton::Left) if idx.is_some()=>{dd.selected=idx.unwrap();grok_ui::command_suggestions::accept(&mut self.composer.suggestions,&mut self.composer.editor);},
                MouseEventKind::ScrollUp=>dd.scroll_selection(-1),
                MouseEventKind::ScrollDown=>dd.scroll_selection(1),
                _=>{},
            }
        } else if !self.modal.active() && inside(self.hit.editor) && !inside(self.hit.aux){
            let old=self.composer.editor.cursor();
            self.composer.editor.handle_mouse(m,self.hit.editor,self.editor_state);
            if self.composer.editor.cursor()!=old{self.composer.suggestions.invalidate_draft();}
        }else{
            self.composer.suggestions.dropdown.hovered=None;
            self.composer.history.set_hovered(None);
        }
        self.dirty=true;
        Ok(false)
    }
    fn prompt_key(&mut self,k:crossterm::event::KeyEvent,mut owner:KeyOwner,t:&mut Term,input:&mut impl Write)->Result<bool>{
        use crossterm::event::KeyCode;
        if k.code==KeyCode::Esc&&k.modifiers.is_empty(){
            match self.esc_step(owner){
                EscStep::DismissPreview=>{
                    self.confirmation_card=None;self.record(t,msg!(CancelNoSend),Color::Cyan)?;self.dirty=true;return Ok(false);
                },
                EscStep::CancelHint=>{self.cancel_hint=Some(Instant::now());self.dirty=true;return Ok(false);},
                _=>{},
            }
        }
        // Search editing gets first refusal: '?' is a regex quantifier, not a palette shortcut here.
        if matches!(owner,KeyOwner::OutputSearch|KeyOwner::BlockViewer){
            if let Some(p)=self.modal.output_mut(){p.key(k,self.hit.output.height.saturating_sub(2) as usize);}
            self.dirty=true;return Ok(false);
        }
        let global=shortcuts::global_for(k,!self.modal.active()&&self.composer.editor.text().is_empty(),self.modal.output().is_some(),owner.overlay());
        if let Some(action)=global{
            match action{
                Global::Palette=>{self.modal.open(Modal::Palette(Palette::catalog(&self.commands,&self.hints,&self.composer.parameters.operations,!self.sdk)),&mut self.composer);},
                Global::Help=>{self.modal.open(Modal::Help(Default::default()),&mut self.composer);},
                _=>{}
            }
            self.dirty=true;return Ok(false);
        }
        if let Some(p)=self.modal.output_mut(){
            match p.key(k,self.hit.output.height.saturating_sub(2) as usize){Route::Consumed=>{self.dirty=true;return Ok(false);},Route::Prompt=>{self.modal.close();self.dirty=true;return Ok(false);},Route::Forward=>{self.modal.close();owner=self.key_owner();}}
        }
        use grok_ui::action_registry::{REGISTRY,ActionId as A,When};
        let overlay=owner.overlay();
        let action=if self.composer.editor.text().is_empty(){REGISTRY.bubble(&k,&[When::PromptEmpty,When::PromptFocused])}else{REGISTRY.lookup(&k,When::PromptFocused)};
        if action==Some(A::Question)&&matches!(owner,KeyOwner::Prompt|KeyOwner::Completion){
            let draft=self.composer.editor.text();
            if self.confirmation_card.is_none()&&self.activity.is_none()&&self.pending.is_empty()&&self.composer.editor.cursor()==draft.len(){
                if let Some(q)=self.composer.parameters.question(draft){
                    self.modal.open(Modal::Question(q),&mut self.composer);
                }else{self.record(t,msg!(NoValue),Color::Cyan)?;}
            }
            self.dirty=true;return Ok(false);
        }
        if owner==KeyOwner::Prompt && self.confirmation_card.is_none() && action==Some(A::OpenBlock){
            if let Some(p)=OutputPane::latest(&self.output_log){
                self.modal.open(Modal::Output(p),&mut self.composer);
                self.dirty=true;
            }
            return Ok(false);
        }
        if !overlay && matches!(action,Some(A::FocusOutput|A::Find)){
            let mut p=OutputPane::open(&self.output_log);if action==Some(A::Find){p.start_search("");}self.modal.open(Modal::Output(p),&mut self.composer);self.dirty=true;return Ok(false);
        }
        let top=match (self.composer.editor.cursor_pos_with_state(self.hit.editor,self.editor_state),self.composer.editor.screen_position_of(0,self.hit.editor,self.editor_state)){
            (Some((_,a)),Some((_,b)))=>a==b,
            _=>self.composer.editor.text().is_empty(),
        };
        // No acceptance of hidden candidates, including ghost-word acceptance.
        if self.blocks_hidden_candidate(owner,k){
            self.dirty=true;return Ok(false);
        }
        // Keep the exact input when a submission is refused. Do not create an implicit queue.
        let draft_before=if k.code==KeyCode::Enter&&k.modifiers.is_empty(){Some((self.composer.editor.text().to_owned(),self.composer.editor.cursor()))}else{None};
        match self.composer.key(k,&self.commands,&self.hints,top){
            Outcome::Submit(text)=>return self.submit(text,draft_before,t,input),
            Outcome::Cancel=>{
                if self.activity.is_some(){self.cancel_active(input)?;}
                else if self.running_monitor&&(!self.sdk||self.pending.is_empty()){self.confirmation_card=None;let id=request(input,&mut self.request_id,"monitor none")?;self.pending.insert(id);if self.sdk{self.activity=Some(Activity::new(id,"monitor none".into(),false));}}
                else{self.record(t, msg!(NoMonitor),Color::Cyan)?;}
            },
            Outcome::Exit=>{
                if !self.ready{return Ok(true);}
                if self.sdk&&(!self.pending.is_empty()||self.activity.is_some()){
                    self.record(t,msg!(RunningNow),Color::Cyan)?;
                }else{
                    self.confirmation_card=None;let id=request(input,&mut self.request_id,"exit")?;self.pending.insert(id);self.exiting=Some((id,Instant::now()));
                    if self.sdk{self.activity=Some(Activity::new(id,"exit".into(),false));}
                }
            },
            Outcome::Changed|Outcome::Ignored=>{},
        }
        if !self.composer.editor.text().is_empty(){self.welcome_visible=false;}
        self.dirty=true;
        Ok(false)
    }
}
