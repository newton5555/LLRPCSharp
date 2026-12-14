//! One local parameter question, adapted from Grok's question focus model.
//! No ACP response channel, execution authority, defaults or chained prompts.
use crate::protocol::ParameterMetadata;
use super::{Theme,truncate_str,line_editor::LineEditor};
use crossterm::event::{Event,KeyCode,KeyModifiers,KeyEventKind};
use ratatui::{buffer::Buffer,layout::Rect,style::Modifier};
use unicode_width::UnicodeWidthStr;
#[derive(Debug,PartialEq,Eq)]
pub enum Answer{Stay,Close,Insert(String)}
pub struct Question{
    draft:String,
    label:String,
    kind:String,
    choices:Vec<String>,
    selected:Option<usize>,
    input:LineEditor,
    error:bool,
    painted:Option<Rect>,
}
impl Question{
    pub fn new(draft:&str,p:ParameterMetadata,path:&str)->Option<Self>{
        if !p.takes_value||p.name.starts_with("--confirm")||p.name.starts_with("--authorize"){return None;}
        let numeric=matches!(p.kind.as_str(),"uint8"|"uint16"|"uint32"|"uint64");
        let hint=crate::locale::parameters::hint(path,&p);
        let choices=p.choices;
        if choices.is_empty()&&!numeric{return None;}
        if choices.len()>128||choices.iter().any(|v|!safe_token(v)){return None;}
        let label=if crate::locale::chinese(){format!("{} · {hint}",p.name)}else{format!("{} ({})",p.name,p.unit.as_deref().unwrap_or(&p.kind))};
        Some(Self{draft:draft.into(),label,kind:p.kind,choices,selected:None,input:LineEditor::default(),error:false,painted:None})
    }
    pub fn usable(area:Rect)->bool{area.width>=32&&area.height>=6}
    pub fn desired_height(&self)->u16{if self.choices.is_empty(){6}else{(self.choices.len().min(6) as u16+4).max(6)}}
    pub fn fit(&self,screen:Rect,sizing:&mut super::modal_window::ModalSizing){
        // The question draws one context-sensitive key line inside its own viewport.
        sizing.footer_lines=0;
        let height=self.desired_height()+2+sizing.v_pad;
        sizing.v_margin=screen.height.saturating_sub(height)/2;
    }
    fn rows(&self,area:Rect)->usize{area.height.saturating_sub(4) as usize}
    fn start(&self,area:Rect)->usize{
        super::picker_core::compute_scroll_offset(self.selected.unwrap_or(0),self.choices.len(),self.rows(area),0)
    }
    fn value_valid(&self,v:&str)->bool{
        safe_token(v)&&if !self.choices.is_empty(){self.choices.iter().any(|c|c==v)}
        else{match self.kind.as_str(){"uint8"=>v.parse::<u8>().is_ok(),"uint16"=>v.parse::<u16>().is_ok(),"uint32"=>v.parse::<u32>().is_ok(),"uint64"=>v.parse::<u64>().is_ok(),_=>false}}
    }
    pub fn handle(&mut self,ev:&Event,area:Rect)->Answer{
        if matches!(ev,Event::Key(k) if k.code==KeyCode::Esc&&k.modifiers.is_empty()){return Answer::Close;}
        if !Self::usable(area)||self.painted!=Some(area){return Answer::Stay;}
        match ev{
            Event::Key(k) if k.kind!=KeyEventKind::Release=>{
                if k.code==KeyCode::Enter&&k.modifiers.is_empty()&&k.kind==KeyEventKind::Press{
                    let value=if self.choices.is_empty(){Some(self.input.text())}
                        else{self.selected.filter(|i|*i>=self.start(area)&&*i<self.start(area)+self.rows(area)).and_then(|i|self.choices.get(i)).map(String::as_str)};
                    if let Some(v)=value{
                        if self.value_valid(v)&&v.width()<=area.width.saturating_sub(5) as usize&&self.draft.chars().count()+v.chars().count()<=16384{
                            return Answer::Insert(format!("{}{v}",self.draft));
                        }
                    }
                    self.error=true;
                }else if !self.choices.is_empty(){
                    match k.code{
                        KeyCode::Down if k.modifiers==KeyModifiers::NONE=>self.selected=Some(self.selected.map_or(0,|i|(i+1).min(self.choices.len()-1))),
                        KeyCode::Up if k.modifiers==KeyModifiers::NONE=>self.selected=Some(self.selected.map_or(self.choices.len()-1,|i|i.saturating_sub(1))),
                        _=>{}
                    }
                    self.error=false;
                }else{
                    let room=self.input.text().len()<20;
                    self.input.handle_key_with_insert_policy(k,|ch|room&&ch.is_ascii_digit());
                    self.error=false;
                }
            },
            Event::Paste(text) if self.choices.is_empty()=>{
                if text.len()<=20&&text.chars().all(|c|c.is_ascii_digit()){
                    self.input.insert_paste_with_byte_limit(text,20);
                    self.error=false;
                }
            },
            _=>{}
        }
        Answer::Stay
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme)->Option<(u16,u16)>{
        self.painted=None;
        if !Self::usable(area){return None;}
        let bg=theme.primary().bg(theme.bg_light);
        let muted=theme.muted().bg(theme.bg_light);
        buf.set_style(area,bg);
        let glyph=if super::terminal_caps::TerminalCaps::detect().ascii{"|"}else{"\u{2502}"};
        for y in area.y..area.bottom(){buf.set_string(area.x,y,glyph,theme.primary().fg(theme.accent_user));}
        let x=area.x+2;let w=area.width.saturating_sub(3) as usize;
        buf.set_string(x,area.y,truncate_str(msg!(ParamQuestion),w),bg.add_modifier(Modifier::BOLD));
        buf.set_string(x,area.y+1,truncate_str(&self.label,w),bg);
        buf.set_string(x,area.bottom()-2,truncate_str(if self.error{msg!(ValidChoice)}else{msg!(OnlyDraft)},w),muted);
        buf.set_string(x,area.bottom()-1,truncate_str(if self.choices.is_empty(){msg!(TypeValue)}else{msg!(ChooseValue)},w),muted);
        let cursor=if self.choices.is_empty(){
            let view=self.input.viewport(w.saturating_sub(2));
            buf.set_string(x,area.y+2,"> ",bg);
            buf.set_string(x+2,area.y+2,self.input.text().get(view.visible_byte_range).unwrap_or(""),bg);
            Some((x+2+view.cursor_display_column.min(w.saturating_sub(3)) as u16,area.y+2))
        }else{
            for (row,(idx,value)) in self.choices.iter().enumerate().skip(self.start(area)).take(self.rows(area)).enumerate(){
                let y=area.y+2+row as u16;
                let selected=self.selected==Some(idx);
                let style=if selected{bg.bg(theme.bg_visual).add_modifier(Modifier::BOLD)}else{bg};
                let label=format!("{}{}",if selected{"> "}else{"  "},value);
                buf.set_string(x,y,truncate_str(&label,w),style);
                if selected{buf.set_style(Rect::new(x,y,w as u16,1),theme.selection_overlay());}
            }
            None
        };
        self.painted=Some(area);cursor
    }
}
fn safe_token(v:&str)->bool{
    !v.is_empty()&&v.len()<=1024&&!v.starts_with("--")&&!v.chars().any(|c|c.is_control()||c.is_whitespace()||c=='"'||c==char::from(39))
}
#[cfg(test)]
mod tests{
    use super::*;
    use crossterm::event::KeyEvent;
    fn parameter(kind:&str,choices:Vec<String>)->ParameterMetadata{
        ParameterMetadata{name:"--session".into(),kind:kind.into(),position:None,takes_value:true,choices,completion_source:None,repeatable:false,unit:None,when_first:None}
    }
    fn key(code:KeyCode)->Event{Event::Key(KeyEvent::new(code,KeyModifiers::NONE))}
    fn draw(q:&mut Question,a:Rect){q.draw(&mut Buffer::empty(a),a,&Theme::groknight());}
    #[test]fn dialog_height_tracks_actual_choices_and_has_one_key_line(){
        use crate::grok_ui::modal_window::{ModalSizing,content_rect};
        for count in [0,2,6,12]{
            let p=parameter("uint8",(0..count).map(|n|n.to_string()).collect());
            let q=Question::new("inventory set --session ",p,"inventory set").unwrap();
            for height in 14..60{
                let screen=Rect::new(0,0,100,height);
                let mut sizing=ModalSizing::shortcuts();
                q.fit(screen,&mut sizing);
                let content=content_rect(screen,&sizing).unwrap();
                assert_eq!(sizing.footer_lines,0);
                assert!((q.desired_height()..=q.desired_height()+1).contains(&content.height));
            }
        }
    }
    #[test]fn no_default_and_explicit_answer_only(){
        let a=Rect::new(0,0,80,8);
        let mut q=Question::new("inventory set --session ",parameter("choice",vec!["0".into(),"1".into()]),"inventory set").unwrap();
        draw(&mut q,a);
        assert_eq!(q.handle(&key(KeyCode::Enter),a),Answer::Stay);
        q.handle(&key(KeyCode::Down),a);draw(&mut q,a);
        assert_eq!(q.handle(&key(KeyCode::Enter),a),Answer::Insert("inventory set --session 0".into()));
        assert_eq!(q.handle(&key(KeyCode::Enter),Rect::new(0,0,10,3)),Answer::Stay);
        assert_eq!(q.handle(&key(KeyCode::Esc),Rect::default()),Answer::Close);
    }
    #[test]fn numeric_input_validates_range_and_rejects_paste_of_command(){
        let a=Rect::new(0,0,80,6);
        let mut q=Question::new("inventory set --session ",parameter("uint8",vec![]),"inventory set").unwrap();
        draw(&mut q,a);
        q.handle(&Event::Paste("1 --confirm x".into()),a);
        assert_eq!(q.handle(&key(KeyCode::Enter),a),Answer::Stay);
        q.handle(&Event::Paste("256".into()),a);
        assert_eq!(q.handle(&key(KeyCode::Enter),a),Answer::Stay);
        q.handle(&key(KeyCode::Backspace),a);
        assert_eq!(q.handle(&key(KeyCode::Enter),a),Answer::Insert("inventory set --session 25".into()));
    }
}
