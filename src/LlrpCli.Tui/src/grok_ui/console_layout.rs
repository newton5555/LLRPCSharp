//! One height budget for the inline viewport and its actual contents.
use super::{completion,truncate_str};
use unicode_width::UnicodeWidthStr;
use ratatui::layout::{Constraint, Layout, Rect};

#[derive(Clone,Copy,Debug,Default,PartialEq,Eq)]
pub struct ConsoleLayout{
    pub panel:u16,pub status:u16,pub tags:u16,pub history:u16,
    pub activity:u16,pub gap:u16,pub editor:u16,pub menu:u16,pub footer:u16,
}
impl ConsoleLayout{
    pub fn calculate(height:u16,width:u16,editor_extra:u16,panel:u16,history:u16,active:bool,matches:usize,tags:usize)->Self{
        if height<5||width<12{return Self::default();}
        let mut remaining=height-5;
        let mut take=|desired:u16|{let actual=desired.min(remaining);remaining-=actual;actual};
        let activity=take(u16::from(active));
        let editor=3+take(editor_extra.min(4));
        let panel=take(panel);
        let history=take(history);
        let menu=take(matches.min(completion::MAX_VISIBLE_ROWS as usize) as u16);
        // Telemetry is optional, not a competing modal or autocomplete overlay.
        let tags=if panel==0&&history==0&&menu==0&&width>=24&&tags>0&&remaining>=2{
            (1+tags.min(5) as u16).min(remaining)
        }else{0};
        Self{panel,status:1,tags,history,activity,gap:0,editor,menu,footer:1}
    }
    pub fn height(self)->u16{self.panel+self.status+self.tags+self.history+self.activity+self.gap+self.editor+self.menu+self.footer}
}
/// Named geometry shared by drawing and hit-testing. Footer receives spare rows
/// in stock Ratatui mode, just as in the original inline frame.
#[derive(Clone,Copy,Debug,Default,PartialEq,Eq)]
pub struct ConsoleRegions {
    pub panel: Rect,
    pub status: Rect,
    pub tags: Rect,
    pub history: Rect,
    pub activity: Rect,
    pub gap: Rect,
    pub editor: Rect,
    pub menu: Rect,
    pub footer: Rect,
}
impl ConsoleLayout {
    pub fn regions(self, area: Rect) -> ConsoleRegions {
        if area.height < 5 || area.width < 12 { return ConsoleRegions::default(); }
        let rows=Layout::vertical([
            Constraint::Length(self.panel),Constraint::Length(self.status),
            Constraint::Length(self.tags),Constraint::Length(self.history),
            Constraint::Length(self.activity),Constraint::Length(self.gap),Constraint::Length(self.editor),
            Constraint::Length(self.menu),Constraint::Min(self.footer),
        ]).split(area);
        ConsoleRegions { panel:rows[0],status:rows[1],tags:rows[2],history:rows[3],
            activity:rows[4],gap:rows[5],editor:rows[6],menu:rows[7],footer:rows[8] }
    }
}

/// One set of component demands drives viewport sizing and frame rendering.
#[derive(Clone,Copy,Debug)]
pub struct ConsoleDemand {
    pub panel: u16,
    pub history: u16,
    pub active: bool,
    pub matches: usize,
    pub tags: usize,
    pub spacious: bool,
}
impl ConsoleDemand {
    pub fn layout(self, area: Rect, editor_extra: u16) -> ConsoleLayout {
        let mut layout=ConsoleLayout::calculate(area.height,area.width,editor_extra,self.panel,
            self.history,self.active,self.matches,self.tags);
        // A dropdown separator is optional, never displaces a candidate.
        if layout.menu>0&&layout.menu as usize==self.matches.min(completion::MAX_VISIBLE_ROWS as usize)
            &&layout.height()<area.height {layout.menu+=1;}
        // Grok uses a one-row prompt gap outside short/compact terminals.
        // Optional breathing room never takes space from a review or picker.
        if self.spacious && area.width>=38 && layout.editor>0 && !self.active
            && self.panel==0 && self.history==0 && self.matches==0
            && layout.height()<area.height {
            layout.gap=1;
        }
        layout
    }
}

/// Rows at or below this height drop the optional gap, matching `agent::SHORT_TERMINAL_ROWS`.
pub const SHORT_TERMINAL_ROWS: u16 = 16;
/// Scrollback floor from `AgentViewLayout`. The only `Min` constraint.
pub const SCROLLBACK_MIN_ROWS: u16 = 5;

/// The LLRP subset of `AgentViewLayout`: top status, flexible scrollback, optional turn status, pinned prompt, bottom shortcuts.
/// Dialogs are not rows. They are painted later by `modal_window::render`.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct AgentFrame {
    pub status_bar: Rect,
    pub scrollback: Rect,
    pub turn_status: Rect,
    pub prompt: Rect,
    pub shortcuts: Rect,
}
pub fn agent_frame(area: Rect, prompt_height: u16, turn_status: bool) -> AgentFrame {
    if area.width < 12 || area.height < 5 { return AgentFrame::default(); }
    // Adapt the upstream AgentViewLayout outer padding and shortcuts gap.
    // The caller already owns the first horizontal gutter.
    let spacious=area.height>SHORT_TERMINAL_ROWS;
    let hpad=u16::from(area.width>=40);
    let vpad=u16::from(spacious);
    let area=Rect::new(area.x+hpad,area.y+vpad,area.width.saturating_sub(2*hpad),area.height.saturating_sub(2*vpad));
    let prompt_gap = u16::from(!turn_status && spacious);
    let status_gap = u16::from(spacious);
    let mut constraints = vec![
        Constraint::Length(1),
        Constraint::Length(status_gap),
        Constraint::Min(SCROLLBACK_MIN_ROWS),
    ];
    if turn_status {
        constraints.push(Constraint::Length(1));
        constraints.push(Constraint::Length(1));
    }
    if prompt_gap > 0 { constraints.push(Constraint::Length(prompt_gap)); }
    constraints.push(Constraint::Length(prompt_height.max(3)));
    if spacious{constraints.push(Constraint::Length(1));}
    constraints.push(Constraint::Length(1));
    let chunks = Layout::vertical(constraints).split(area);
    let mut chunks = chunks.iter().copied();
    let status_bar = chunks.next().unwrap_or_default();
    chunks.next();
    let scrollback = chunks.next().unwrap_or_default();
    let turn_status = if turn_status {
        chunks.next();
        chunks.next().unwrap_or_default()
    } else {
        Rect::default()
    };
    if prompt_gap > 0 { chunks.next(); }
    let prompt = chunks.next().unwrap_or_default();
    if spacious{chunks.next();}
    let shortcuts = chunks.next().unwrap_or_default();
    AgentFrame { status_bar, scrollback, turn_status, prompt, shortcuts }
}

/// Grok-style horizontal padding. Compact/narrow terminals reclaim both cells.
pub fn content_area(area:Rect)->Rect {
    if area.width>=40 { Rect::new(area.x+1,area.y,area.width-2,area.height) } else { area }
}

#[derive(Clone,Copy,Debug)]
pub struct TelemetryStatus{
    pub running:bool,pub unique:u64,pub reads:u64,pub rate:i64,pub sample:usize,pub untracked:u64,pub dropped:u64,
}
impl TelemetryStatus{
    pub fn warning(self)->bool{self.untracked>0||self.dropped>0}
}
/// Preserve the first (most important) groups instead of slicing an arbitrary long status string.
pub fn status_text(base:&str,sdk:bool,telemetry:Option<TelemetryStatus>,endpoint:&str,frames:bool,diagnostic:bool,width:usize)->String{
    let mut groups=Vec::<String>::new();
    if let Some(t)=telemetry{
        groups.push(format!("{} | {}",if sdk{"SDK"}else{"SIM"},if t.running{"running"}else{"stopped"}));
        if t.warning(){
            let long=format!("untracked {} / dropped {}",t.untracked,t.dropped);
            let short=format!("loss U{} D{}",t.untracked,t.dropped);
            let current=groups[0].width()+3;
            groups.push(if current+long.width()<=width{long}else if current+short.width()<=width{short}else{"DATA LOSS".into()});
        }
        groups.push(format!("EPCs tracked {}",t.unique));
        groups.push(format!("reads {}",t.reads));
        groups.push(format!("{}/s",t.rate));
        if t.sample>0{groups.push(format!("sample {}",t.sample));}
    }else{groups.push(base.to_owned());}
    if frames{groups.insert(1,"frames ON".into());}
    if diagnostic{groups.insert(1,"diagnostic".into());}
    if !endpoint.is_empty(){groups.push(endpoint.to_owned());}
    // For the very narrow case retain a warning even if state cannot fit beside it.
    if telemetry.is_some_and(TelemetryStatus::warning)&&width<"SDK | running | DATA LOSS".width(){
        return truncate_str("DATA LOSS",width);
    }
    // Keep warning ahead of optional monitor labels on narrow displays.
    if telemetry.is_some_and(TelemetryStatus::warning){
        let index=groups.iter().position(|s|s.starts_with("untracked")||s.starts_with("loss U")||s=="DATA LOSS").unwrap();
        let warning=groups.remove(index);groups.insert(1,warning);
    }
    let mut out=String::new();
    for group in groups{
        if out.is_empty(){out=truncate_str(&group,width);continue;}
        if out.width()+3+group.width()<=width{out.push_str(" | ");out.push_str(&group);}
    }
    out
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn layout_preserves_prompt_and_budget_at_all_sizes(){
        for height in 0..55{for width in [10,12,20,40,120]{
            let l=ConsoleLayout::calculate(height,width,4,16,8,true,10,32);
            assert!(l.height()<=height);
            if height>=5&&width>=12{assert!(l.editor>=3);assert_eq!(l.footer,1);assert_eq!(l.status,1);}
            if height>=6&&width>=12{assert_eq!(l.activity,1);}
            assert_eq!(l.tags,0);
        }}
        let l=ConsoleLayout::calculate(30,120,0,0,0,false,0,32);
        assert_eq!(l.tags,6);
    }
    #[test]fn named_regions_match_budget_and_actual_area(){
        for height in 0..40 { for width in [10,12,24,54,120] {
            let area=Rect::new(3,7,width,height);
            let demand=ConsoleDemand{panel:8,history:3,active:true,matches:6,tags:32,spacious:true};
            let l=demand.layout(area,2);
            let r=l.regions(area);
            if height<5||width<12{assert_eq!(r,ConsoleRegions::default());continue;}
            let rows=[r.panel,r.status,r.tags,r.history,r.activity,r.gap,r.editor,r.menu,r.footer];
            let mut y=area.y;
            for row in rows {
                assert_eq!(row.y,y);assert_eq!(row.x,area.x);assert_eq!(row.width,width);
                y+=row.height;
            }
            assert_eq!(y,area.bottom());
            assert_eq!(r.editor.height,l.editor);
            assert_eq!(r.menu.height,l.menu);
            assert_eq!(r.panel.height,l.panel);
            assert_eq!(r.history.height,l.history);
            assert!(r.footer.height>=l.footer);
        }}
    }
    #[test]fn roomy_padding_and_gap_preserve_compact_and_review_space(){
        let a=Rect::new(5,7,100,24);
        assert_eq!(content_area(a),Rect::new(6,7,98,24));
        assert_eq!(content_area(Rect::new(0,0,39,8)),Rect::new(0,0,39,8));
        let demand=ConsoleDemand{panel:0,history:0,active:false,matches:0,tags:0,spacious:true};
        let l=demand.layout(content_area(a),0);
        assert_eq!(l.gap,1);
        let exact=Rect::new(6,7,98,l.height());
        let r=demand.layout(exact,0).regions(exact);
        assert_eq!(r.gap.height,1);
        assert_eq!(r.editor.y,r.gap.bottom());
        assert_eq!(r.editor.x,6);
        assert_eq!(ConsoleDemand{spacious:false,..demand}.layout(content_area(a),0).gap,0);
        assert_eq!(ConsoleDemand{panel:5,..demand}.layout(content_area(a),0).gap,0);
        assert_eq!(ConsoleDemand{matches:4,..demand}.layout(content_area(a),0).gap,0);
        assert_eq!(ConsoleDemand{active:true,..demand}.layout(content_area(a),0).gap,0);
        assert_eq!(demand.layout(Rect::new(0,0,100,5),0).gap,0);
    }
    #[test]fn status_prioritizes_loss_and_respects_width(){
        let t=TelemetryStatus{running:true,unique:32,reads:12345,rate:12,sample:32,untracked:42,dropped:2};
        let wide=status_text("",true,Some(t),"127.0.0.1:5084",true,false,120);
        assert!(wide.contains("untracked 42 / dropped 2"));assert!(wide.contains("EPCs tracked 32"));
        for width in 12..100{
            let text=status_text("",true,Some(t),"host",true,true,width);
            assert!(text.width()<=width);
            assert!(text.contains("DATA LOSS")||text.contains("loss U42 D2")||text.contains("untracked 42 / dropped 2"));
        }
    }
    #[test]fn agent_frame_pins_the_prompt_above_the_shortcuts(){
        let idle=agent_frame(Rect::new(0,0,80,40),3,false);
        let busy=agent_frame(Rect::new(0,0,80,40),3,true);
        assert_eq!(idle.status_bar,Rect::new(1,1,78,1));
        assert!(idle.scrollback.height>=SCROLLBACK_MIN_ROWS);
        assert_eq!(idle.prompt.height,3);
        assert_eq!(idle.shortcuts,Rect::new(1,38,78,1));
        assert_eq!(idle.prompt.bottom()+1,idle.shortcuts.y);
        assert_eq!(idle.prompt.y,idle.scrollback.bottom()+1);
        assert_eq!(busy.prompt.height,3);
        assert_eq!(busy.shortcuts.y,38);
        assert_eq!(busy.turn_status.height,1);
        assert!(busy.turn_status.y<busy.prompt.y);
        assert_eq!(agent_frame(Rect::new(0,0,20,10),3,false).prompt_gap_absent(),true);
    }
}
impl AgentFrame {
    #[cfg(test)]
    fn prompt_gap_absent(self)->bool { self.prompt.y==self.scrollback.bottom() }
}
