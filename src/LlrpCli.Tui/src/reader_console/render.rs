//! Frame planning, layout and paint. No command transport.
use super::*;

impl ReaderConsole {
    pub(super) fn dialog_spec(&self)->(&'static str,String,grok_ui::modal_window::ModalSizing,bool){
        let hovered=self.dialog_close_hovered;
        if self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()){
            (msg!(PromptReview),String::new(),grok_ui::modal_window::ModalSizing::wide(),hovered)
        }else if let Some(p)=self.modal.palette(){
            (p.modal_title(),p.modal_footer().to_owned(),grok_ui::modal_window::ModalSizing::commands(),hovered)
        }else if self.modal.question().is_some(){
            (msg!(Param),String::new(),grok_ui::modal_window::ModalSizing::shortcuts(),hovered)
        }else if let Some(help)=self.modal.help(){
            (msg!(Shortcuts),help.footer().into(),grok_ui::modal_window::ModalSizing::shortcuts(),hovered)
        }else{
            let owner=if self.modal.output().is_some_and(|p|p.viewing_block()){KeyOwner::BlockViewer}
                else if self.modal.output().is_some_and(|p|p.search_composing()){KeyOwner::OutputSearch}else{KeyOwner::Output};
            let hint=self.footer(owner,false);
            if owner==KeyOwner::BlockViewer{
                (msg!(ResultViewer),hint,grok_ui::modal_window::ModalSizing::result(),hovered)
            }else{
                (msg!(Snapshot),hint,grok_ui::modal_window::ModalSizing::wide(),hovered)
            }
        }
    }
    pub(super) fn frame_plan(&self,terminal_rows:u16) -> FramePlan {
        let matches=if self.composer.suggestions.dropdown.open {self.composer.suggestions.dropdown.items.len()} else {0};
        let history_height=history_panel::desired(&self.composer.history);
        let show_welcome=self.confirmation_card.is_none() && self.welcome_visible && self.composer.editor.text().is_empty() && self.activity.is_none() && !self.modal.active() && !self.composer.history.is_active() && !self.composer.suggestions.dropdown.open;
        let show_confirmation=self.confirmation_card.is_some()&&!self.modal.active()&&!self.composer.history.is_active()&&!self.composer.suggestions.dropdown.open&&self.activity.is_none();
        let output_height=if let Some(q)=self.modal.question(){q.desired_height()}else if self.modal.palette().is_some(){14}else if self.modal.output().is_some_and(|p|p.viewing_block()){16}else if self.modal.output().is_some(){10}else if self.modal.help().is_some(){14}else if show_confirmation{self.confirmation_card.as_ref().map_or(5,|c|c.desired_height())}else if show_welcome{10}else{0};
        let demand=grok_ui::console_layout::ConsoleDemand{panel:output_height,history:history_height,active:self.activity.is_some(),matches,tags:if self.show_tags{self.inventory.sample.len()}else{0},spacious:terminal_rows>16};
        FramePlan{demand,show_welcome,show_confirmation}
    }
    pub(super) fn editor_extra(&self,width:u16)->u16 {
        self.composer.editor.desired_height(width.saturating_sub(5).max(1)).saturating_sub(1)
    }
    pub(super) fn render_fullscreen(&mut self,buf:&mut ratatui::buffer::Buffer,area:Rect)->Option<(u16,u16)> {
        self.hit=FrameHitAreas::default();
        buf.set_style(area,self.theme.primary().bg(self.theme.bg_base));
        if let Some(diagnostics)=self.live_monitor.as_ref().map(LiveMonitor::is_diagnostics){
            let mut area=grok_ui::console_layout::content_area(area);
            if !diagnostics{
                let screen=*buf.area();
                self.render_agent(buf,screen);
                self.hit=FrameHitAreas::default();
                let sizing=grok_ui::modal_window::ModalSizing{
                    width_pct:0.78,max_width:120,min_width:area.width.saturating_sub(4).min(64),
                    v_margin:(area.height/12).min(area.height.saturating_sub(15)/2),
                    h_pad:if area.width<50{1}else{2},v_pad:0,footer_lines:u16::from(!self.live_monitor.as_ref().unwrap().tags_open()),
                };
                let Some(frame)=grok_ui::modal_window::render(buf,area,&self.theme,msg!(Dash),
                    self.live_monitor.as_ref().unwrap().footer(),sizing,false) else{
                    Paragraph::new(msg!(ResizeClose)).render(area,buf);return None;
                };
                self.hit.dialog_close=Some(frame.close);
                area=frame.content;
            }
            let monitor=self.live_monitor.as_mut().unwrap();
            monitor.draw_dashboard(buf,area,&self.theme,grok_ui::telemetry::DashboardContext{
                sdk:self.sdk,ready:self.ready,endpoint:&self.endpoint,status:self.inventory.status,
                inventory_running:self.inventory.running,pending:self.pending.len(),frames:self.running_monitor,
                diagnostic:self.diagnostic.is_some(),tags:self.inventory.dashboard_rows(),tag_revision:self.inventory.tracked.revision(),trend:&self.inventory.trend,ascii:self.caps.ascii,
                capture:&self.capture,diagnostic_log:&self.diagnostic_log,
            });
            self.hit.output=area;
            return None;
        }
        if area.width<20||area.height<6{
            Paragraph::new(msg!(InlineKeys)).render(area,buf);
            return None;
        }
        let area=grok_ui::console_layout::content_area(area);
        let status=Rect::new(area.x,area.y,area.width,1);
        let viewer=Rect::new(area.x,area.y+1,area.width,area.height-2);
        let footer=Rect::new(area.x,area.bottom()-1,area.width,1);
        draw_telemetry(buf,status,Rect::default(),&self.theme,&self.stats,self.sdk,self.inventory.status,&self.endpoint,self.running_monitor,self.diagnostic.is_some(),self.inventory.running,&self.inventory.sample,self.show_tags);
        self.hit.aux=viewer;
        self.hit.output=viewer;
        let cursor=self.modal.output_mut().and_then(|p|p.draw(buf,viewer,&self.theme));
        let hints=format!("F3 inline | {}",self.footer(KeyOwner::BlockViewer,false));
        Paragraph::new(grok_ui::truncate_str(&hints,footer.width as usize)).style(self.theme.muted()).render(footer,buf);
        cursor
    }
    pub(super) fn paint_transcript(&mut self,buf:&mut ratatui::buffer::Buffer,area:Rect,theme:&Theme){
        self.transcript.draw(&self.output_log,buf,area,theme);
    }
    /// Grok `AgentView::draw` subset: status, scrollback, turn status, prompt, shortcuts, then a centered popup.
    /// Dialogs do not take a layout row. The prompt rect stays where `agent_frame` put it.
    pub(super) fn render_agent(&mut self,buf:&mut ratatui::buffer::Buffer,screen:Rect)->Option<(u16,u16)>{
        self.hit=FrameHitAreas::default();
        let theme=self.theme;
        buf.set_style(screen,theme.primary().bg(theme.bg_base));
        if screen.height<8||screen.width<12{
            Paragraph::new(msg!(Resize)).render(screen,buf);
            return None;
        }
        let area=grok_ui::console_layout::content_area(screen);
        let prompt_h=3+self.editor_extra(area.width.saturating_sub(u16::from(area.width>=40)*2)).min(4);
        let plan=self.frame_plan(screen.height);
        let tip=self.prompt_tip().filter(|_|area.height>=20 && area.width>=44).map(str::to_owned);
        let frame=grok_ui::console_layout::agent_frame(area,prompt_h,self.activity.is_some()||tip.is_some());
        if frame.prompt.height<3||frame.prompt.width<6{
            Paragraph::new(msg!(Resize)).render(screen,buf);return None;
        }
        let ordinary=self.confirmation_card.as_ref().is_some_and(|c|c.ordinary());
        let dialog=self.modal.active()||(plan.show_confirmation&&ordinary);
        let mut log_area=frame.scrollback;
        if plan.show_welcome&&log_area.height>=4{
            let reserve=if self.output_log.len()>0{2.min(log_area.height.saturating_sub(4))}else{0};
            let available=Rect::new(log_area.x,log_area.y,log_area.width,log_area.height.saturating_sub(reserve));
            let welcome_h=welcome::draw(buf,available,&theme,true);
            log_area.y=log_area.y.saturating_add(welcome_h);
            log_area.height=log_area.height.saturating_sub(welcome_h);
        }
        let strong=plan.show_confirmation&&self.confirmation_card.as_ref().is_some_and(|c|!c.ordinary());
        let strong_h=if strong{
            self.confirmation_card.as_ref().map(|c|c.desired_height()).unwrap_or(0).min(log_area.height)
        }else{0};
        let tag_h=if self.show_tags&&!self.inventory.sample.is_empty()&&!self.modal.active()&&!plan.show_confirmation&&!plan.show_welcome&&log_area.width>=24&&log_area.height>=2{
            (1+self.inventory.sample.len().min(5) as u16).min(log_area.height.saturating_sub(1))
        }else{0};
        let strong_area=if strong_h==0{Rect::default()}else{Rect::new(log_area.x,log_area.bottom()-strong_h,log_area.width,strong_h)};
        log_area.height=log_area.height.saturating_sub(strong_h);
        let tags_area=if tag_h==0{Rect::default()}else{Rect::new(log_area.x,log_area.bottom()-tag_h,log_area.width,tag_h)};
        log_area.height=log_area.height.saturating_sub(tag_h);
        let mut status=frame.status_bar;
        if self.can_enter_monitor()&&status.width>=42{
            let label=msg!(DashButton);
            let w=unicode_width::UnicodeWidthStr::width(label) as u16;
            let target=Rect::new(status.right()-w,status.y,w,1);
            status.width-=w+2;
            buf.set_string(target.x,target.y,label,theme.primary());
            self.hit.dashboard=Some(target);
        }
        draw_telemetry(buf,status,tags_area,&theme,&self.stats,self.sdk,self.inventory.status,&self.endpoint,self.running_monitor,self.diagnostic.is_some(),self.inventory.running,&self.inventory.sample,self.show_tags);
        self.paint_transcript(buf,log_area,&theme);
        self.hit.output=log_area;
        if strong_h>0{if let Some(card)=&mut self.confirmation_card{card.draw(buf,strong_area,&theme);}}
        if let Some(message)=tip{
            let a=frame.turn_status;
            if a.width>10 && a.height>0{
                buf.set_string(a.x+2,a.y,msg!(Tip),theme.primary().add_modifier(ratatui::style::Modifier::BOLD));
                buf.set_string(a.x+7,a.y,grok_ui::truncate_str(&message,a.width.saturating_sub(9) as usize),theme.muted());
            }
        }
        if let Some(a)=self.activity.as_ref(){self.hit.stop=activity::draw(buf,frame.turn_status,a,&theme,self.caps.mouse);}
        let ta=prompt::text_area(frame.prompt);
        self.hit.editor=ta;
        let info=if !self.sdk{msg!(SimOnly).to_owned()}else if self.endpoint.is_empty(){msg!(NoReader).to_owned()}else{format!("SDK | {}",self.endpoint)};
        // The shortcut line is painted before the popup. Predict the content rect
        // so a fitted dialog is not announced as "resize" on the same frame.
        let mut dialog_spec=dialog.then(||self.dialog_spec());
        if let (Some(card),Some((_,_,sizing,_)))=(self.confirmation_card.as_ref().filter(|c|c.ordinary()),dialog_spec.as_mut()){
            card.fit(screen,sizing);
        }else if let (Some(question),Some((_,_,sizing,_)))=(self.modal.question(),dialog_spec.as_mut()){
            question.fit(screen,sizing);
        }
        if let Some((_,_,sizing,_))=dialog_spec.as_ref(){
            self.hit.aux=grok_ui::modal_window::content_rect(screen,sizing).unwrap_or_default();
        }
        let owner=self.key_owner();
        let e=&self.composer.editor;
        let cursor={
            prompt::draw_fullscreen_chrome(buf,frame.prompt,&info,&theme,owner.composer(),self.caps.ascii);
            if self.composer.history.is_active()&&!self.composer.history.is_browse(){
                buf.set_string(frame.prompt.x+2,frame.prompt.y+1,"? ",theme.primary().bg(theme.bg_base));
            }
            e.render_ref(ta,buf,&mut self.editor_state);
            let cursor=e.cursor_pos_with_state(ta,self.editor_state);
            if owner.composer()&&!self.selection_hidden(owner)&&!self.composer.history.is_active()&&e.cursor()==e.text().len(){
                if let (Some(pos),Some(suffix))=(cursor,self.composer.visible_ghost()){
                    prompt::draw_ghost(buf,ta,pos,&suffix,&theme);
                }
            }
            cursor
        };
        let above=|height:u16|->Rect{
            let h=height.min(frame.prompt.y.saturating_sub(frame.scrollback.y));
            if h==0{Rect::default()}else{Rect::new(frame.prompt.x,frame.prompt.y-h,frame.prompt.width,h)}
        };
        if self.composer.history.is_active(){
            let overlay=above(history_panel::desired(&self.composer.history));
            if overlay.height>=3{
                ratatui::widgets::Clear.render(overlay,buf);
                history_panel::render(buf,overlay,&self.composer.history,&theme);
                self.hit.history=history_panel::items_area(overlay);
            }
        }else if self.composer.suggestions.dropdown.open{
            let overlay=above(completion::fullscreen_height(&self.composer.suggestions.dropdown));
            if overlay.height>0{
                ratatui::widgets::Clear.render(overlay,buf);
                self.hit.menu=completion::render_fullscreen(buf,overlay,&self.composer.suggestions.dropdown,&theme);
            }
        }
        let mut footer=self.footer(owner,plan.show_confirmation);
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion){
            if let Some(notice)=self.fullscreen_notice{footer=notice.into();}
            else if self.can_enter_monitor(){footer=format!("F2 {} | {footer}",msg!(DashboardKey));}
        }
        // The normal idle dock has a small set of discoverable entry points.
        // Active/confirmation/dirty context notices retain their full text.
        if owner==KeyOwner::Prompt&&self.activity.is_none()&&self.cancel_hint.is_none()
            && !self.draft_context_changed&&!plan.show_confirmation&&self.fullscreen_notice.is_none(){
            footer=if self.composer.editor.text().is_empty(){
                self.transcript.position_hint().unwrap_or_else(||{
                    let base=msg!(PromptKeys);
                    if self.output_log.has_results(){msg!(PromptResult,crate::locale::tr(crate::locale::Key::LatestResult))}else{base.into()}
                })
            }else{msg!(PromptEdit).into()};
            if self.can_enter_monitor(){footer=format!("F2 {} | {footer}",msg!(DashboardKey));}
        }
        // The modal owns its own shortcut line. Do not repeat it beneath
        // the composer, except for the hidden-modal resize notice.
        let visible_dialog=self.hit.aux.width>0&&self.hit.aux.height>0;
        if !dialog||!visible_dialog||owner==KeyOwner::HiddenModal
            || (ordinary&&self.confirmation_card.as_ref().is_some_and(|c|!c.usable(self.hit.aux))){
            Paragraph::new(grok_ui::truncate_str(&footer,frame.shortcuts.width as usize)).style(theme.muted()).render(frame.shortcuts,buf);
        }
        let mut output_cursor=None;
        if let Some((title,hint,sizing,close_hovered))=dialog_spec{
            if let Some(frame)=grok_ui::modal_window::render(buf,screen,&theme,title,&hint,sizing,close_hovered){
                self.hit.aux=frame.content;
                self.hit.dialog_close=Some(frame.close);
                self.hit.dialog_outer=Some(frame.outer);
                if ordinary{if let Some(card)=&mut self.confirmation_card{card.draw(buf,frame.content,&theme);}}
                if self.modal.usable(frame.content){
                    output_cursor=if let Some(p)=self.modal.palette_mut(){p.draw_in_modal(buf,frame.content,frame.close,&theme)}
                    else if let Some(q)=self.modal.question_mut(){q.draw(buf,frame.content,&theme)}
                    else if let Some(help)=self.modal.help_mut(){help.draw(buf,frame.content,&theme,false)}
                    else{
                        let cursor=self.modal.output_mut().and_then(|p|p.draw(buf,frame.content,&theme));
                        if self.modal.output().is_some(){self.hit.output=frame.content;}
                        cursor
                    };
                }
            }
        }
        if owner.composer(){cursor}else if matches!(owner,KeyOwner::Picker|KeyOwner::Question|KeyOwner::Help|KeyOwner::Output|KeyOwner::OutputSearch|KeyOwner::BlockViewer){output_cursor}else{None}
    }
    pub(super) fn draw(&mut self,t:&mut Term)->Result<()> {
        if let Some(mut screen)=self.fullscreen.take(){
            let result=screen.terminal.draw(|f|{
                let area=f.area();
                if let Some((x,y))=self.render_fullscreen(f.buffer_mut(),area){f.set_cursor_position((x,y));}
            }).map(|_|());
            self.fullscreen=Some(screen);
            result?;
            self.dirty=false;
            return Ok(());
        }
        if self.owned_screen{
            t.draw(|f|{
                let area=f.area();
                if let Some((x,y))=self.render_fullscreen(f.buffer_mut(),area){f.set_cursor_position((x,y));}
            })?;
            self.dirty=false;
            return Ok(());
        }
        if self.session_fullscreen{
            t.draw(|f|{
                let area=f.area();
                if let Some((x,y))=self.render_agent(f.buffer_mut(),area){f.set_cursor_position((x,y));}
            })?;
            self.dirty=false;
            return Ok(());
        }
        // Capture only while an overlay is open (or explicitly enabled); preserve native terminal selection/scrollback otherwise.
        let capture=self.caps.mouse&&(self.welcome_visible || env::var_os("LLRP_TUI_MOUSE").is_some() || self.composer.history.is_active() || self.composer.suggestions.dropdown.open || self.modal.active() || self.confirmation_card.as_ref().is_some_and(|c|c.ordinary()) || self.activity.as_ref().is_some_and(|a|a.can_cancel()));
        if capture!=self.mouse_captured {
            if capture {
                match execute!(io::stdout(),EnableMouseCapture){
                    Ok(())=>self.mouse_captured=true,
                    Err(_)=>{
                        // Capture may be partly enabled. Only continue after reset.
                        execute!(io::stdout(),DisableMouseCapture)?;
                        self.caps.mouse=false;
                        self.mouse_captured=false;
                    }
                }
            }else{execute!(io::stdout(),DisableMouseCapture)?;self.mouse_captured=false;}
        }
        #[cfg(feature = "grok-inline")]
        t.autoresize()?;
        let size=t.size()?;
        let plan=self.frame_plan(size.height);
        #[cfg(feature = "grok-inline")]
        {
            let available = size.height.saturating_sub(1).max(1);
            let content=grok_ui::console_layout::content_area(Rect::new(0,0,size.width,available));
            let edit_extra=self.editor_extra(content.width);
            let layout=plan.demand.layout(content,edit_extra);
            let desired=layout.height().max(1).min(available);
            if desired != t.viewport_area().height { t.set_viewport_height(desired)?; }
        }
        t.draw(|f| {
            let area=f.area();
            if let Some((x,y))=self.render_frame(f.buffer_mut(),area,plan){
                f.set_cursor_position((x,y));
            }
        })?;
        self.dirty = false;
        Ok(())
    }
    // Pure terminal-buffer rendering: no terminal/Host I/O. The cursor and
    // hit areas correspond to the exact painted frame.
    pub(super) fn render_frame(&mut self,buf:&mut ratatui::buffer::Buffer,area:Rect,plan:FramePlan)->Option<(u16,u16)> {
        self.hit=FrameHitAreas::default();
        buf.set_style(area,self.theme.primary().bg(self.theme.bg_base));
        if area.height < 5 || area.width < 12 {
            Paragraph::new(msg!(Resize)).render(area,buf);
            return None;
        }
        let area=grok_ui::console_layout::content_area(area);
        let edit_extra=self.editor_extra(area.width);
        let layout=plan.demand.layout(area,edit_extra);
        let regions=layout.regions(area);
        self.hit.output=if self.modal.output().is_some(){regions.panel}else{Rect::default()};
        self.hit.aux=regions.panel;
        draw_telemetry(buf,regions.status,regions.tags,&self.theme,&self.stats,self.sdk,self.inventory.status,&self.endpoint,self.running_monitor,self.diagnostic.is_some(),self.inventory.running,&self.inventory.sample,self.show_tags);
        // Grok prompt chrome and real Grok textarea, with native cursor.
        let ta = prompt::text_area(regions.editor);
        self.hit.editor=ta;
        self.hit.menu=completion::item_area(regions.menu,&self.composer.suggestions.dropdown);
        self.hit.history=history_panel::items_area(regions.history);
        let info = if self.sdk { "LLRP SDK" } else { "simulation" };
        let title = if self.endpoint.is_empty() { "LLRPCSharp" } else { self.endpoint.as_str() };
        let owner=self.key_owner();
        let e=&self.composer.editor;
        let dropdown=&self.composer.suggestions.dropdown;
        let cursor = {
            if plan.show_welcome{welcome::draw(buf,regions.panel,&self.theme,false);}
            if plan.show_confirmation{if let Some(card)=&mut self.confirmation_card{card.draw(buf,regions.panel,&self.theme);}}
            let output_cursor=if !self.modal.usable(regions.panel){None}else if let Some(q)=self.modal.question_mut(){q.draw(buf,regions.panel,&self.theme)}else if let Some(p)=self.modal.palette_mut(){p.draw(buf,regions.panel,&self.theme)}else if let Some(help)=self.modal.help_mut(){help.draw(buf,regions.panel,&self.theme,true)}else{self.modal.output_mut().and_then(|p|p.draw(buf,regions.panel,&self.theme))};
            history_panel::render(buf,regions.history,&self.composer.history,&self.theme);
            if let Some(a)=self.activity.as_ref(){self.hit.stop=activity::draw(buf,regions.activity,a,&self.theme,self.caps.mouse);}
            prompt::draw_chrome(buf, regions.editor, title, info, &self.theme, owner.composer());
            if self.composer.history.is_active() && !self.composer.history.is_browse(){
                buf.set_string(regions.editor.x+2,regions.editor.y+1,"? ",self.theme.primary().bg(self.theme.bg_base));
            }
            e.render_ref(ta, buf, &mut self.editor_state);
            let cursor = e.cursor_pos_with_state(ta, self.editor_state);
            if owner.composer()&&!self.selection_hidden(owner)&&!self.composer.history.is_active()&&e.cursor()==e.text().len(){
                if let (Some(pos), Some(suffix)) = (cursor, self.composer.visible_ghost()) {
                    prompt::draw_ghost(buf, ta, pos, &suffix, &self.theme);
                }
            }
            completion::render_dropdown(buf, regions.menu, dropdown, &self.theme);
            if owner.composer(){cursor}else if matches!(owner,KeyOwner::Picker|KeyOwner::Question|KeyOwner::Help|KeyOwner::Output|KeyOwner::OutputSearch|KeyOwner::BlockViewer){output_cursor}else{None}
        };
        let mut footer=self.footer(owner,plan.show_confirmation);
        if matches!(owner,KeyOwner::Prompt|KeyOwner::Completion){
            if let Some(notice)=self.fullscreen_notice{footer=notice.into();}
            else if self.can_enter_monitor(){footer=format!("F2 {} | {footer}",msg!(DashboardKey));}
        }
        Paragraph::new(grok_ui::truncate_str(&footer,regions.footer.width as usize)).style(self.theme.muted()).render(regions.footer,buf);
        cursor
    }
}
