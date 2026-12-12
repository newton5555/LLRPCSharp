//! LLRP inline adapter for Grok app/agent_view/panes.rs search and focus rules.
//! Preserve native terminal scrollback: this pane browses a bounded snapshot in the inline viewport.
use super::{Theme,truncate_str,output_log::OutputLog,scrollback_search::ScrollbackSearchState};
use crossterm::event::{KeyCode,KeyEvent,KeyModifiers,MouseEvent,MouseEventKind};
use super::block_viewer::BlockViewer;
use ratatui::{buffer::Buffer,layout::Rect,style::Modifier,text::{Line,Span}};
use unicode_width::UnicodeWidthStr;
pub struct OutputPane{
    log:OutputLog,
    selected:usize,
    direct:bool,
    search:Option<ScrollbackSearchState>,
    viewer:Option<BlockViewer>,
    parent_viewer:Option<BlockViewer>,
}
#[derive(Debug,PartialEq,Eq)]
pub enum Route{Consumed,Prompt,Forward}
impl OutputPane{
    pub fn open(log:&OutputLog)->Self{Self{log:log.clone(),direct:false,selected:log.len().saturating_sub(1),search:None,viewer:None,parent_viewer:None}}
    pub fn viewer_footer(&self,fullscreen:bool)->&'static str{
        self.viewer.as_ref().map_or(msg!(CloseOutput),|v|v.footer(fullscreen,self.direct))
    }
    pub fn viewing_block(&self)->bool{self.viewer.is_some()}
    pub fn has_historical_tree(&self)->bool{self.viewer.as_ref().is_some_and(|v|v.has_historical_tree())}
    pub fn viewing_tree(&self)->bool{self.viewer.as_ref().is_some_and(|v|v.is_tree())}
    pub fn open_tree(log:&OutputLog,snapshot:&crate::protocol::TreeSnapshot)->Self{
        let mut pane=Self::open(log);
        pane.viewer=Some(BlockViewer::from_tree(snapshot));
        pane
    }
    pub fn has_search(&self)->bool{self.search.is_some()}
    pub fn search_composing(&self)->bool{
        self.viewer.as_ref().map_or_else(||self.search.as_ref().is_some_and(|s|s.is_composing()),|v|v.composing())
    }
    pub fn latest(log:&OutputLog)->Option<Self>{
        let index=(0..log.len()).rev().find(|&i|log.semantic_at(i).is_some())?;
        let mut pane=Self::open(log);
        pane.direct=true;
        pane.selected=index;
        pane.open_block();
        pane.viewer.as_mut()?.show_details();
        Some(pane)
    }
    fn open_block(&mut self){
        if let Some((log,selected,clipped))=self.log.block_at(self.selected){
            self.viewer=Some(BlockViewer::new(log,selected,clipped));
        }
    }
    pub fn start_search(&mut self,query:&str){
        let mut s=ScrollbackSearchState::open();
        if !query.is_empty(){s.update_query(query,&self.log);}
        self.search=Some(s);
    }
    pub fn poll(&mut self)->bool{
        if let Some(v)=self.viewer.as_mut(){return v.poll();}
        let changed=self.search.as_mut().is_some_and(|s|s.poll());
        if changed{self.reveal();}
        changed
    }
    fn reveal(&mut self){
        if let Some(i)=self.search.as_ref().and_then(|s|s.current()).and_then(|m|self.log.index_of(m.entry_id)){self.selected=i;}
    }
    fn step(&mut self,delta:isize){
        self.selected=self.selected.saturating_add_signed(delta).min(self.log.len().saturating_sub(1));
    }
    pub fn paste(&mut self,text:&str)->bool {
        if let Some(v)=self.viewer.as_mut(){return v.paste(text);}
        if let Some(s)=self.search.as_mut().filter(|s|s.is_composing()){s.apply_query_paste(text,&self.log);true}else{false}
    }
    pub fn key(&mut self,k:KeyEvent,visible:usize)->Route{
        if let Some(v)=self.viewer.as_mut(){
            use super::action_registry::{REGISTRY,ActionId,When};
            if !v.composing()&&REGISTRY.lookup(&k,When::BlockViewer)==Some(ActionId::HistoricalTree)
                &&v.has_historical_tree(){
                if let Some(tree)=v.historical_tree(){
                    self.parent_viewer=self.viewer.replace(tree);
                }
                return Route::Consumed;
            }
            if !v.key(k){
                self.viewer=self.parent_viewer.take();
                if self.direct && self.viewer.is_none(){return Route::Prompt;}
            }
            return Route::Consumed;
        }
        let bare=k.modifiers.is_empty();
        if let Some(s)=self.search.as_mut(){
            if k.code==KeyCode::Esc&&bare{self.search=None;return Route::Consumed;}
            if bare&&matches!(k.code,KeyCode::Up|KeyCode::Down){
                if k.code==KeyCode::Down{s.next()}else{s.prev()};self.reveal();return Route::Consumed;
            }
            if s.is_composing(){
                if k.code==KeyCode::Enter&&bare{
                    if s.query().is_empty(){self.search=None;}else{s.accept();self.reveal();}
                }else{s.apply_query_key(&k,&self.log);}
                return Route::Consumed;
            }
            if let Some(a)=super::action_registry::REGISTRY.lookup(&k,super::action_registry::When::SearchResults){
                use super::action_registry::ActionId as A;
                if matches!(a,A::NextMatch|A::PrevMatch){if a==A::PrevMatch{s.prev()}else{s.next()};self.reveal();return Route::Consumed;}
            }
        }
        use super::action_registry::{REGISTRY,ActionId as A,When};
        let action=REGISTRY.lookup(&k,When::ScrollbackFocused);
        match action{
            Some(A::OpenBlock)=>{self.open_block();Route::Consumed},
            Some(A::Find)=>{self.start_search("");Route::Consumed},
            Some(A::FocusPrompt)=>Route::Prompt,
            Some(A::Up)=>{self.step(-1);Route::Consumed},
            Some(A::Down)=>{self.step(1);Route::Consumed},
            Some(A::PageUp)=>{self.step(-(visible.max(1) as isize));Route::Consumed},
            Some(A::PageDown)=>{self.step(visible.max(1) as isize);Route::Consumed},
            Some(A::HalfUp)=>{self.step(-((visible/2).max(1) as isize));Route::Consumed},
            Some(A::HalfDown)=>{self.step((visible/2).max(1) as isize);Route::Consumed},
            Some(A::Top)=>{self.selected=0;Route::Consumed},
            Some(A::Bottom)=>{self.selected=self.log.len().saturating_sub(1);Route::Consumed},
            _=>match k.code{
                KeyCode::Char(c) if (c.is_ascii_alphabetic()||c=='/')&&(bare||k.modifiers==KeyModifiers::SHIFT)=>Route::Forward,
                _=>Route::Consumed,
            },
        }
    }
    pub fn mouse(&mut self,m:MouseEvent,area:Rect){
        if let Some(v)=self.viewer.as_mut(){v.mouse(m);return;}
        match m.kind{MouseEventKind::ScrollUp=>self.step(-1),MouseEventKind::ScrollDown=>self.step(1),_=>{}}
        let _=area;
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme)->Option<(u16,u16)>{
        if let Some(v)=self.viewer.as_mut(){return v.draw(buf,area,theme);}
        if area.height<2||area.width<12{return None;}
        let width=area.width as usize;
        let n=self.log.len();
        let heading=format!(" scrollback (snapshot)  {} / {} ",if n==0{0}else{self.selected+1},n);
        buf.set_style(area,theme.primary().bg(theme.bg_light));
        buf.set_string(area.x,area.y,truncate_str(&heading,width),theme.muted().bg(theme.bg_base));
        let reserved=if self.search.is_some(){1}else{0};
        let rows=area.height.saturating_sub(1+reserved) as usize;
        let start=self.selected.saturating_sub(rows/2).min(n.saturating_sub(rows));
        let regex=self.search.as_ref().and_then(|s|s.highlight_regex());
        for i in 0..rows{
            let index=start+i;
            let Some(text)=self.log.row(index) else{break;};
            let selected=index==self.selected;
            let row=Rect::new(area.x,area.y+1+i as u16,area.width,1);
            let bg=if selected{theme.bg_visual}else{theme.bg_light};
            let style=theme.primary().bg(bg);
            buf.set_style(row,style);
            let text=truncate_str(text,width.saturating_sub(2));
            let mut spans=vec![Span::styled(if selected{super::prompt_arrow()}else{"  "},style)];
            let mut pos=0;
            if let Some(re)=regex.as_ref(){
                for m in re.find_iter(&text).filter(|m|!m.is_empty()){
                    spans.push(Span::styled(&text[pos..m.start()],style));
                    spans.push(Span::styled(m.as_str(),style.fg(theme.accent_user).add_modifier(Modifier::BOLD|Modifier::UNDERLINED)));
                    pos=m.end();
                }
            }
            spans.push(Span::styled(&text[pos..],style));
            buf.set_line(area.x,row.y,&Line::from(spans),area.width);
        }
        if let Some(s)=self.search.as_ref(){
            let count=if s.has_error(){msg!(BadRegex).into()}else{format!("{}/{}",s.current_index().map_or(0,|i|i+1),s.match_count())};
            let qwidth=width.saturating_sub(count.width()+4);
            let query=s.query_viewport(qwidth);
            let y=area.bottom()-1;
            // Viewport already truncates at grapheme boundaries.
            buf.set_string(area.x,y,format!("/ {}"," ".repeat(width.saturating_sub(2))),theme.muted().bg(theme.bg_base));
            buf.set_string(area.x+2,y,s.query().get(query.visible_byte_range.clone()).unwrap_or(""),theme.primary().bg(theme.bg_base));
            buf.set_string(area.right().saturating_sub(count.width() as u16),y,&count,theme.muted().bg(theme.bg_base));

            if s.is_composing(){return Some((area.x+2+(query.cursor_display_column.min(qwidth.saturating_sub(1)) as u16),y));}
        }
        None
    }
}
#[cfg(test)]
mod tests{
    use super::*;
    fn key(code:KeyCode)->KeyEvent{KeyEvent::new(code,KeyModifiers::NONE)}
    #[test]fn historical_tree_is_bound_to_selected_result_and_restores_parent(){
        use crate::{result_layout::OutputBlock,protocol::TreeSnapshot};
        let mut log=OutputLog::default();
        for value in ["old","new"]{
            let mut b=OutputBlock::default();b.text(format!("result {value}"));
            b.attach_tree(TreeSnapshot{title:format!("Plan {value}"),fields:vec![("root".into(),format!("root = {value}"))],truncated:false});
            log.push_block(&b.render(80),Some(b));
        }
        let mut p=OutputPane::open(&log);
        p.key(key(KeyCode::Up),8);
        p.key(key(KeyCode::Enter),8);
        assert!(p.has_historical_tree());
        p.key(key(KeyCode::Char('r')),8);
        p.key(key(KeyCode::Char('t')),8);
        assert!(p.viewing_tree());assert!(p.parent_viewer.is_some());
        let area=Rect::new(0,0,100,12);
        let mut buf=Buffer::empty(area);p.draw(&mut buf,area,&Theme::groknight());
        let text=(0..area.width).map(|x|buf.cell((x,0)).unwrap().symbol()).collect::<String>();
        assert!(text.contains("Plan old"),"{text}");
        p.key(key(KeyCode::Esc),8);
        assert!(!p.viewing_tree());assert!(p.viewing_block());assert!(p.parent_viewer.is_none());
        p.key(key(KeyCode::Esc),8);
        assert!(!p.viewing_block());assert_eq!(p.selected,0);
    }
    #[test]fn direct_detail_skips_later_notices_and_returns_to_prompt(){
        let mut log=OutputLog::default();
        assert!(OutputPane::latest(&log).is_none());
        let mut b=crate::result_layout::OutputBlock::default();
        b.text("Current");
        log.push_block("raw",Some(b));log.push("notice");
        let mut p=OutputPane::latest(&log).unwrap();
        assert_eq!(p.selected,0);
        assert_eq!(p.key(key(KeyCode::Esc),8),Route::Prompt);
    }
    #[test]fn enter_opens_whole_block_and_esc_restores_selection(){
        let mut log=OutputLog::default();log.push("one");log.push("frame\nbody\nend");
        let mut p=OutputPane::open(&log);p.key(key(KeyCode::Enter),8);
        assert!(p.viewing_block());
        p.key(key(KeyCode::Home),8);
        p.key(key(KeyCode::Right),8);
        p.key(key(KeyCode::Esc),8);assert!(!p.viewing_block());assert_eq!(p.selected,3);
    }
    #[test]fn focus_forwards_typing(){let log=OutputLog::default();let mut p=OutputPane::open(&log);assert_eq!(p.key(key(KeyCode::Char('s')),8),Route::Forward);assert_eq!(p.key(key(KeyCode::Tab),8),Route::Prompt);}
    #[test]fn original_async_search_selects_and_wraps(){
        let mut log=OutputLog::default();log.push("alpha\nbeta\nALPHA");
        let mut p=OutputPane::open(&log);p.start_search("alpha");
        let until=std::time::Instant::now()+std::time::Duration::from_secs(2);
        while !p.poll()&&std::time::Instant::now()<until{std::thread::sleep(std::time::Duration::from_millis(2));}
        assert_eq!(p.search.as_ref().unwrap().match_count(),2);
        assert_eq!(p.selected,0);
        p.key(key(KeyCode::Enter),8);p.key(key(KeyCode::Char('n')),8);assert_eq!(p.selected,2);
        p.key(key(KeyCode::Char('n')),8);assert_eq!(p.selected,0);
    }
}
