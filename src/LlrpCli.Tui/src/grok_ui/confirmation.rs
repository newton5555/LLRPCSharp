//! Inline confirmation selection. The event loop alone may dispatch an approved request.
use std::time::{Duration,Instant};
use ratatui::{buffer::Buffer,layout::Rect,style::Modifier};
use crossterm::event::{Event,KeyCode,KeyModifiers,KeyEventKind,MouseButton,MouseEventKind};
#[derive(Debug,PartialEq,Eq)]
pub enum Decision{Stay,Cancel,Approve}
use super::{Theme,truncate_str};
use unicode_width::UnicodeWidthChar;

pub struct ConfirmationCard{
    command:String,token:String,phrase:Option<String>,started:Instant,
    approve_selected:bool,summary:String,details:String,expanded:bool,scroll:usize,
    review:Option<crate::result_layout::OutputBlock>,
    removes_before_start:bool,
    full_review:bool,reviewed_through:usize,painted_area:Option<Rect>,
}
impl ConfirmationCard{
    pub fn new(command:&str,token:&str,phrase:Option<&str>,started:Instant)->Option<Self>{
        // Host tokens are 32 random bytes in hexadecimal. Do not synthesize confirmation
        // for malformed, oversized or already-confirmed commands.
        if token.len()!=64||!token.bytes().all(|b|b.is_ascii_hexdigit())||
           command.is_empty()||command.chars().any(char::is_control)||
           command.split_whitespace().any(|t|t.eq_ignore_ascii_case("--confirm")||t.eq_ignore_ascii_case("--authorize")||t.eq_ignore_ascii_case("--yes"))||
           phrase.is_some_and(|p|p.is_empty()||p.len()>512||p.chars().any(char::is_control))||command.encode_utf16().count()+80+phrase.map_or(0,|p|p.encode_utf16().count()+16)>16384{
            return None;
        }
        let card=Self{review:None,removes_before_start:false,command:command.into(),token:token.into(),phrase:phrase.map(str::to_owned),started,approve_selected:false,summary:String::new(),details:String::new(),expanded:false,scroll:0,full_review:false,reviewed_through:0,painted_area:None};
        (!card.expired()).then_some(card)
    }
    pub fn ordinary(&self)->bool{self.phrase.is_none()}
    pub fn command(&self)->&str{&self.command}
    pub fn with_summary(mut self,summary:String)->Self{self.summary=summary.chars().map(|c|if c.is_control(){' '}else{c}).collect();self}
    /// Fullscreen obscures the native preview; require the complete local
    /// Host preview to have been presented before enabling approval.
    pub fn with_full_review(mut self,enabled:bool)->Self{
        self.full_review=enabled&&self.ordinary();
        if self.full_review{self.expanded=true;}
        self
    }
    pub fn invalidate_review(&mut self){
        if self.full_review{
            self.painted_area=None;
            self.reviewed_through=0;
            self.scroll=0;
            self.approve_selected=false;
        }
    }
    fn can_approve(&self,area:Rect)->bool{
        !self.full_review||(self.expanded&&!self.details.trim().is_empty()
            &&self.painted_area==Some(area)
            &&self.reviewed_through>=self.body(Self::content(area).width as usize).len())
    }
    pub fn set_details(&mut self,details:&str){
        self.invalidate_review();
        // The original Host preview stays in native history. This is a
        // read-only copy for local browsing, never a new device request.
        self.details=details.replace(&self.token,"[handled by console]").chars()
            .map(|c|if c=='\n'{c}else if c.is_control(){' '}else{c}).collect();
    }
    pub fn set_resources(&mut self,data:&crate::protocol::ResultData){
        self.removes_before_start=data.removes_before_start();
        use crate::protocol::ResultData::*;
        if self.ordinary() && matches!(data,ScopedClear{..}|EmbeddedAccess{..}|TagMutation{..}|GpioMutation{..}|ResourceDeletion{..}|ConfigurationMutation{..}){
            let mut block=data.output_block();
            block.sanitize(Some(&self.token));
            self.review=Some(block);
        }
        self.invalidate_review();
    }
    pub fn fit(&self,screen:Rect,sizing:&mut super::modal_window::ModalSizing){
        sizing.footer_lines=0;
        sizing.v_margin=1;
        if let Some(area)=super::modal_window::content_rect(screen,sizing){
            let lines=self.body(Self::content(area).width as usize).len().min(u16::MAX as usize) as u16;
            sizing.v_margin=(screen.height.saturating_sub(lines.saturating_add(6))/2).max(1);
        }
    }
    pub fn desired_height(&self)->u16{
        if self.ordinary(){if self.expanded{13}else{8}}else{7}
    }
    pub fn usable(&self,area:Rect)->bool{area.width>=34&&area.height>=5}
    fn content(area:Rect)->Rect{
        Rect::new(area.x.saturating_add(2),area.y,area.width.saturating_sub(3),area.height)
    }
    fn body_height(&self,area:Rect)->usize{
        area.height.saturating_sub(if self.ordinary(){3}else{2}) as usize
    }
    fn body(&self,width:usize)->Vec<String>{
        if self.expanded && self.ordinary() && width>=31 {
            if let Some(block)=&self.review{
                let mut lines=wrap_rows(&msg!(Command,self.command),width);
                for row in block.detail_rows(width){
                    if handled_confirmation(&row.text){continue;}
                    lines.extend(wrap_rows(&row.text,width));
                }
                return lines;
            }
        }
        let mut text=msg!(Command,self.command);
        if let Some(phrase)=&self.phrase{
            text.push_str(&msg!(Phrase,phrase));
        }else{
            text.push('\n');
            // The centered review covers the log row. Keep the committed headline in the dialog.
            if !self.expanded{
                if let Some(headline)=self.details.lines().find(|line|!line.trim().is_empty()){
                    text.push_str(headline);
                    text.push('\n');
                }
            }
            text.push_str(if self.summary.is_empty(){msg!(ReviewHint)}else{&self.summary});
            if self.expanded&&!self.details.is_empty(){for line in self.details.lines().filter(|l|!handled_confirmation(l)){
                text.push('\n');text.push_str(line);
            }}
        }
        wrap_rows(&text,width)
    }
    fn max_scroll(&self,area:Rect)->usize{
        self.body(Self::content(area).width as usize).len().saturating_sub(self.body_height(area))
    }
    fn options(area:Rect)->(Rect,Rect){
        let c=Self::content(area);
        let y=c.bottom().saturating_sub(2);
        (Rect::new(c.x,y,18,1),Rect::new(c.x+19,y,12,1))
    }
    pub fn handle(&mut self,ev:&Event,area:Rect)->Decision{
        if self.expired(){return Decision::Cancel;}
        if !self.ordinary(){return Decision::Stay;}
        match ev{
            Event::Key(k) if k.kind==KeyEventKind::Press=>{
                if (k.code==KeyCode::Esc&&k.modifiers.is_empty())||(k.code==KeyCode::Char('c')&&k.modifiers==KeyModifiers::CONTROL){return Decision::Cancel;}
                if !self.usable(area){return Decision::Stay;}
                match k.code{
                    KeyCode::F(2) if k.modifiers.is_empty()=>{
                        self.expanded=!self.expanded;self.scroll=0;self.approve_selected=false;
                        self.invalidate_review();
                    },
                    KeyCode::PageDown if k.modifiers.is_empty()=>{
                        self.scroll=(self.scroll+self.body_height(area).max(1)).min(self.max_scroll(area));self.approve_selected=false;
                    },
                    KeyCode::PageUp if k.modifiers.is_empty()=>{
                        self.scroll=self.scroll.saturating_sub(self.body_height(area).max(1));self.approve_selected=false;
                    },
                    KeyCode::Left|KeyCode::Up if k.modifiers.is_empty()=>self.approve_selected=self.can_approve(area),
                    KeyCode::Right|KeyCode::Down if k.modifiers.is_empty()=>self.approve_selected=false,
                    KeyCode::Tab|KeyCode::BackTab if k.modifiers.is_empty()||k.modifiers==KeyModifiers::SHIFT=>self.approve_selected=!self.approve_selected&&self.can_approve(area),
                    KeyCode::Enter if k.modifiers.is_empty()=>return if self.approve_selected{
                        if self.can_approve(area){Decision::Approve}else{Decision::Stay}
                    }else{Decision::Cancel},
                    _=>{}
                }
            },
            Event::Mouse(m) if self.usable(area)&&m.kind==MouseEventKind::Down(MouseButton::Left)=>{
                let (yes,no)=Self::options(area);
                let pos=(m.column,m.row).into();
                if yes.contains(pos){self.approve_selected=self.can_approve(area);}
                else if no.contains(pos){self.approve_selected=false;}
            },
            Event::Mouse(m) if self.usable(area)&&area.contains((m.column,m.row).into())=>{
                if m.kind==MouseEventKind::ScrollDown{self.scroll=(self.scroll+1).min(self.max_scroll(area));self.approve_selected=false;}
                else if m.kind==MouseEventKind::ScrollUp{self.scroll=self.scroll.saturating_sub(1);self.approve_selected=false;}
            },
            _=>{}
        }
        Decision::Stay
    }
    pub fn expired(&self)->bool{self.started.elapsed()>=Duration::from_secs(120)}
    pub fn prepare(&self)->Option<(String,usize)>{
        if self.expired(){return None;}
        // Strong authorization must be typed by the operator; never auto-fill the phrase.
        let prefix=if self.phrase.is_some(){format!("{} --authorize \"",self.command)}else{self.command.clone()};
        let text=if self.phrase.is_some(){format!("{prefix}\" --confirm {}",self.token)}else{format!("{prefix} --confirm {}",self.token)};
        let cursor=if self.phrase.is_some(){prefix.len()}else{text.len()};
        Some((text,cursor))
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme){
        if self.full_review&&self.painted_area!=Some(area){self.invalidate_review();}
        if area.width<20||area.height<2{return;}
        let strong=!self.ordinary();
        let title=if strong{msg!(StrongRequired)}else{msg!(ReviewRequired)};
        let base=theme.primary().bg(theme.bg_light);
        let muted=theme.muted().bg(theme.bg_light);
        let accent=base.fg(theme.warning).add_modifier(Modifier::BOLD);
        buf.set_style(area,base);
        let glyph=if super::terminal_caps::TerminalCaps::detect().ascii{"|"}else{"\u{2502}"};
        for y in area.y..area.bottom(){buf.set_string(area.x,y,glyph,accent);}
        let c=Self::content(area);
        buf.set_string(c.x,c.y,truncate_str(title,c.width as usize),accent);
        if !strong&&!self.usable(area){
            buf.set_string(c.x,c.y+1,truncate_str(msg!(ResizeReview),c.width as usize),muted);
            return;
        }
        let rows=self.body(c.width as usize);
        let count=self.body_height(area);
        let start=self.scroll.min(rows.len().saturating_sub(count));
        for (i,row) in rows.iter().skip(start).take(count).enumerate(){
            buf.set_string(c.x,c.y+1+i as u16,row,base);
        }
        let more=rows.len()>count;
        if self.full_review{
            self.painted_area=Some(area);
            // Count only contiguous rows actually rendered, never a skipped
            // page. A geometry change restarts the review from the top.
            if self.expanded&&start<=self.reviewed_through{
                self.reviewed_through=self.reviewed_through.max((start+count).min(rows.len()));
            }
        }
        if strong{
            let hint=if more{msg!(ManualPhrase)}else{msg!(ManualReview)};
            buf.set_string(c.x,c.bottom()-1,truncate_str(hint,c.width as usize),muted);
            return;
        }
        let (yes,no)=Self::options(area);
        let allowed=self.can_approve(area);
        let takeover=self.removes_before_start;
        let yes_text=if !allowed{msg!(ReviewFirst)}else if takeover{if self.approve_selected{msg!(RemoveStart)}else{msg!(RemoveStartOther)}}else if self.approve_selected{msg!(Continue)}else{msg!(ContinueOther)};
        let no_text=if !self.approve_selected{msg!(Cancel)}else{msg!(CancelOther)};
        let selected=base.bg(theme.bg_visual).add_modifier(Modifier::BOLD);
        buf.set_string(yes.x,yes.y,yes_text,if self.approve_selected{selected}else{muted});
        buf.set_string(no.x,no.y,no_text,if self.approve_selected{muted}else{selected});
        buf.set_style(if self.approve_selected{yes}else{no},theme.selection_overlay());
        let hint=if !allowed{
                if self.details.trim().is_empty(){msg!(NoPreview).into()}
                else if !self.expanded{msg!(FullPreview).into()}
                else{msg!(PageReview,self.reviewed_through,rows.len())}
            }else if more{msg!(PreviewNav,start+1,rows.len(),if self.expanded{msg!(Summary)}else{msg!(Details)})}
            else{msg!(PreviewKeys,if self.expanded{msg!(Summary)}else{msg!(Details)})};
        buf.set_string(c.x,c.bottom()-1,truncate_str(&hint,c.width as usize),muted);
    }
}
// Native history retains the Host form even when the projected review is localized.
fn handled_confirmation(line:&str)->bool{
    let text=line.trim();
    text.ends_with("--confirm [handled by console]") &&
        (text=="Confirmation: --confirm [handled by console]" || text==msg!(ConfirmToken,"[handled by console]"))
}

/// Wrap at display-cell boundaries without silently discarding long tokens.
/// The immutable original preview is retained in scrollback as well.
fn wrap_rows(text:&str,width:usize)->Vec<String>{
    if width==0{return vec![];}
    let mut rows=Vec::new();
    for line in text.lines(){
        let mut row=String::new();
        let mut used=0;
        for word in line.split_inclusive(char::is_whitespace){
            let len=unicode_width::UnicodeWidthStr::width(word.trim_end());
            if used>0 && used+len>width && len>0{
                rows.push(std::mem::take(&mut row));used=0;
            }
            for ch in word.chars(){
            if used==width && ch.is_whitespace(){continue;}
            let n=ch.width().unwrap_or(0);
            if used+n>width&&!row.is_empty(){rows.push(std::mem::take(&mut row));used=0;}
            if n<=width{row.push(ch);used+=n;}
        }
        }
        rows.push(row);
    }
    rows
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn review_preserves_scope_and_wraps_words(){
        assert_eq!(wrap_rows("One two three",8),vec!["One two ","three"]);
        let mut c=ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now()).unwrap().with_full_review(true);
        let data=serde_json::from_value(serde_json::json!({
            "kind":"scoped_clear","preview":{"action":"inventory.start takeover","confirmation":"A".repeat(64),
            "message":"Keep unrelated resources","resources":[{"type":"ROSpec","id":14150,"state":"Disabled","managedOrReserved":true}],
            "related":[{"type":"AccessSpec","id":7,"state":"Disabled","managedOrReserved":false}]}
        })).unwrap();
        c.set_resources(&data);
        assert!(c.removes_before_start);
        let text=c.body(75).join("\n");
        assert!(text.contains("Keep unrelated resources")&&text.contains("14150")&&text.contains("Related, not owned"));
        assert!(!c.approve_selected);
    }
    #[test]fn details_scroll_never_approves_and_redacts_token(){
        use crossterm::event::KeyEvent;
        let key=|code|Event::Key(KeyEvent::new(code,KeyModifiers::NONE));
        let token="A".repeat(64);
        let mut card=ConfirmationCard::new("inventory start",&token,None,Instant::now()).unwrap();
        card.set_details(&format!("First risk\nSecond risk\nThird risk\nConfirmation: {token}"));
        let area=Rect::new(5,7,50,5);
        card.handle(&key(KeyCode::Left),area);
        card.handle(&key(KeyCode::F(2)),area);
        assert!(!card.approve_selected);
        assert!(card.expanded);
        assert!(!card.body(47).join("\n").contains(&token));
        card.handle(&key(KeyCode::PageDown),area);
        assert!(card.scroll>0);
        assert_eq!(card.handle(&key(KeyCode::Enter),area),Decision::Cancel);
    }
    #[test]fn long_command_wraps_and_mouse_only_selects(){
        use crossterm::event::{MouseEvent,KeyEvent};
        let command="inventory set --session 2 --mode 1000 --antenna 1";
        let mut card=ConfirmationCard::new(command,&"A".repeat(64),None,Instant::now()).unwrap();
        assert!(card.body(20).len()>2);
        let area=Rect::new(3,7,40,8);
        let (yes,no)=ConfirmationCard::options(area);
        let click=|r:Rect|Event::Mouse(MouseEvent{kind:MouseEventKind::Down(MouseButton::Left),column:r.x,row:r.y,modifiers:KeyModifiers::NONE});
        assert_eq!(card.handle(&click(yes),area),Decision::Stay);
        assert!(card.approve_selected);
        assert_eq!(card.handle(&click(no),area),Decision::Stay);
        assert_eq!(card.handle(&Event::Key(KeyEvent::new(KeyCode::Enter,KeyModifiers::NONE)),area),Decision::Cancel);
    }
    #[test]fn ordinary_selection_defaults_to_cancel_and_cannot_approve_when_hidden(){
        use crossterm::event::KeyEvent;
        let key=|code|Event::Key(KeyEvent::new(code,KeyModifiers::NONE));
        let mut card=ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now()).unwrap();
        let area=Rect::new(0,0,80,5);
        assert_eq!(card.handle(&key(KeyCode::Enter),area),Decision::Cancel);
        assert_eq!(card.handle(&key(KeyCode::Left),area),Decision::Stay);
        assert_eq!(card.handle(&key(KeyCode::Enter),Rect::new(0,0,80,4)),Decision::Stay);
        assert_eq!(card.handle(&key(KeyCode::Enter),area),Decision::Approve);
        assert_eq!(card.handle(&key(KeyCode::Esc),Rect::default()),Decision::Cancel);
    }
    #[test]fn fullscreen_review_requires_contiguous_painted_preview_and_resets_on_resize(){
        use crossterm::event::KeyEvent;
        let key=|code|Event::Key(KeyEvent::new(code,KeyModifiers::NONE));
        let mut card=ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now()).unwrap().with_full_review(true);
        card.set_details(&(1..=12).map(|n|format!("Risk line {n}")).collect::<Vec<_>>().join("\n"));
        let area=Rect::new(0,0,50,8);
        let theme=Theme::groknight();
        card.draw(&mut Buffer::empty(area),area,&theme);
        assert!(!card.can_approve(area));
        card.handle(&key(KeyCode::Left),area);
        assert!(!card.approve_selected);
        for _ in 0..16{
            if card.can_approve(area){break;}
            card.handle(&key(KeyCode::PageDown),area);
            card.draw(&mut Buffer::empty(area),area,&theme);
        }
        assert!(card.can_approve(area));
        card.handle(&key(KeyCode::Left),area);
        assert_eq!(card.handle(&key(KeyCode::Enter),area),Decision::Approve);
        card.invalidate_review();
        let narrow=Rect::new(0,0,36,8);
        card.draw(&mut Buffer::empty(narrow),narrow,&theme);
        assert!(!card.can_approve(narrow));
        assert!(!card.approve_selected);
    }
    #[test]fn review_only_prepares_exact_command(){
        let token="A".repeat(64);
        let card=ConfirmationCard::new("gpo set 1 on",&token,None,Instant::now()).unwrap();
        let (text,cursor)=card.prepare().unwrap();
        assert_eq!(text,format!("gpo set 1 on --confirm {token}"));assert_eq!(cursor,text.len());
    }
    #[test]fn embedded_preview_distinguishes_wildcard_scope_and_retains_strong_authorization(){
        let token="B".repeat(64);
        for phrase in [None,Some("AUTHORIZE TEST")]{
            let data:crate::protocol::ResultData=serde_json::from_value(serde_json::json!({
                "kind":"embedded_access","preview":{"action":"accessspec.add","confirmation":token,
                "risk":if phrase.is_some(){"Strong"}else{"Review"},"authorization":phrase,
                "message":"Check every target","resources":[{"id":17,"target":0,"risk":"Review",
                "operations":["C1G2Write","C1G2Write"]}]}
            })).unwrap();
            let mut c=ConfirmationCard::new("accessspec draft add",&token,phrase,Instant::now()).unwrap().with_full_review(true);
            c.set_resources(&data);
            assert!(!c.approve_selected&&!c.removes_before_start);
            if let Some(phrase)=phrase{
                assert!(c.review.is_none());
                let raw=data.output_block().render(100);
                assert!(raw.contains(&format!("--authorize \"{phrase}\" --confirm {token}")));
            }else{
                let body=c.body(110).join("\n");
                assert!(body.contains(msg!(AllRospecs))&&body.contains("Check every target"));
                assert_eq!(body.matches("C1G2Write").count(),2);
                assert!(!body.contains(&token));
            }
        }
    }
    #[test]fn strong_requires_manual_phrase(){
        let token="A".repeat(64);
        let card=ConfirmationCard::new("resources delete-all",&token,Some("DELETE ALL RESOURCES"),Instant::now()).unwrap();
        let (text,cursor)=card.prepare().unwrap();
        assert!(!text.contains("DELETE ALL RESOURCES"));assert_eq!(&text[cursor..cursor+1],"\"");
        assert!(text.ends_with(&token));
    }
    #[test]fn stale_or_invalid_preview_is_not_admitted(){
        let token="A".repeat(64);
        assert!(ConfirmationCard::new("gpo set 1 on",&token,None,Instant::now()-Duration::from_secs(121)).is_none());
        assert!(ConfirmationCard::new("gpo set 1 on","bad",None,Instant::now()).is_none());
        assert!(ConfirmationCard::new("gpo set 1 on --confirm old",&token,None,Instant::now()).is_none());
    }
}
