//! App-owned fullscreen scrollback presentation. The bounded OutputLog remains
//! the canonical searchable/copyable corpus; wrapping never alters its text.
use ratatui::{buffer::Buffer,layout::Rect,style::{Color,Modifier,Style}};
use unicode_segmentation::UnicodeSegmentation;
use unicode_width::UnicodeWidthStr;
use crate::result_layout::Role;
use super::{Theme,output_log::{OutputLog,EntryId}};

struct VisualRow{
    id:EntryId,
    byte:usize,
    text:String,
    role:Role,
    color:Color,
    command:bool,
}
#[derive(Default)]
pub struct Transcript{
    generation:Option<u64>,
    width:u16,
    rows:Vec<VisualRow>,
    // Logical row ID and byte offset survive new results and width changes.
    // None follows the tail; eviction falls back to the oldest retained row.
    anchor:Option<(EntryId,usize)>,
    start:usize,
    height:usize,
}
impl Transcript{
    fn refresh(&mut self,log:&OutputLog,width:u16){
        if self.generation==Some(log.content_generation())&&self.width==width{return;}
        self.rows.clear();
        self.width=width;
        self.generation=Some(log.content_generation());
        for (id,text,role,color,command,clipped) in log.presented_entries(){
            let available=usize::from(width.saturating_sub(2)).max(1);
            let mut row=String::new();
            let mut used=0;
            let mut byte=0;
            for (i,g) in text.grapheme_indices(true){
                let w=g.width();
                if used+w>available&&!row.is_empty(){
                    self.rows.push(VisualRow{id,byte,text:std::mem::take(&mut row),role,color,command});
                    used=0;byte=i;
                }
                row.push_str(g);used+=w;
            }
            self.rows.push(VisualRow{id,byte,text:row,role,color,command});
            if clipped{
                self.rows.push(VisualRow{id,byte:text.len(),text:"[retained line truncated]".into(),role:Role::Warning,color:Color::Yellow,command:false});
            }
        }
    }
    fn last_start(&self)->usize{self.rows.len().saturating_sub(self.height)}
    fn locate(&self)->usize{
        let Some((id,byte))=self.anchor else{return self.last_start();};
        let next=self.rows.partition_point(|r|(r.id,r.byte)<=(id,byte));
        next.saturating_sub(1).min(self.last_start())
    }
    pub fn scroll(&mut self,delta:isize){
        let start=self.start.saturating_add_signed(delta).min(self.last_start());
        self.anchor=if start==self.last_start(){None}else{self.rows.get(start).map(|r|(r.id,r.byte))};
        self.start=start;
    }
    pub fn draw(&mut self,log:&OutputLog,buf:&mut Buffer,area:Rect,theme:&Theme){
        if area.width<3||area.height==0{return;}
        self.refresh(log,area.width);
        self.height=area.height as usize;
        self.start=self.locate();
        for (i,row) in self.rows.iter().skip(self.start).take(self.height).enumerate(){
            let y=area.y+i as u16;
            let style=row_style(theme,row.role,row.color,row.command);
            buf.set_style(Rect::new(area.x,y,area.width,1),style);
            // set_stringn is cell-width bounded; original text remains in log.
            let x=area.x+if row.command{1}else{2};
            buf.set_stringn(x,y,&row.text,area.right().saturating_sub(x) as usize,style);
        }
    }
}
fn row_style(theme:&Theme,role:Role,color:Color,command:bool)->Style{
    let base=theme.primary().bg(if command{theme.bg_light}else{theme.bg_base});
    let style=match role{
        Role::Heading=>base.add_modifier(Modifier::BOLD),
        Role::Error|Role::Before=>base.fg(theme.accent_error),
        Role::Warning=>base.fg(theme.warning),
        Role::After=>base.fg(theme.accent_success),
        Role::Payload=>base.fg(theme.accent_tool),
        Role::Plain=>match color{
            Color::Red=>base.fg(theme.accent_error),
            Color::Yellow=>base.fg(theme.warning),
            _=>base,
        }
    };
    if matches!(role,Role::Error|Role::Warning)||matches!(color,Color::Red|Color::Yellow){
        style.add_modifier(Modifier::BOLD)
    }else{style}
}

#[cfg(test)]
mod tests{
    use super::*;
    use crate::result_layout::OutputBlock;
    #[test]
    fn wraps_without_losing_unicode_and_retains_roles(){
        let mut log=OutputLog::default();
        let mut block=OutputBlock::default();
        block.styled(Role::Warning,"risk ABCDEFGHIJKLMNOPQRSTUVWXYZ \u{4e2d}\u{6587}");
        let rows=block.inline_rows(80);
        let text=block.render(80);
        log.push_presented(&text,Some(block),Some(&rows),Color::Cyan,false);
        let mut t=Transcript::default();
        let area=Rect::new(0,0,14,10);
        let theme=Theme::groknight();
        let mut buf=Buffer::empty(area);
        t.draw(&log,&mut buf,area,&theme);
        assert!(t.rows.len()>1);
        assert_eq!(t.rows.iter().map(|r|r.text.as_str()).collect::<Vec<_>>().concat(),text);
        assert!(t.rows.iter().all(|r|r.role==Role::Warning));
        assert_eq!(buf.cell((2,0)).unwrap().fg,theme.warning);
    }
    #[test]
    fn scrolling_anchor_survives_appends_and_resize(){
        let mut log=OutputLog::default();
        for i in 0..30{log.push(&format!("row {i} with extra text"));}
        let mut t=Transcript::default();
        let a=Rect::new(0,0,40,8);
        let theme=Theme::groknight();
        t.draw(&log,&mut Buffer::empty(a),a,&theme);
        t.scroll(-6);
        let anchor=t.anchor.unwrap();
        log.push("new result");
        let b=Rect::new(0,0,18,8);
        t.draw(&log,&mut Buffer::empty(b),b,&theme);
        assert_eq!(t.rows[t.start].id,anchor.0);
        t.scroll(1000);
        assert!(t.anchor.is_none());
    }
}
