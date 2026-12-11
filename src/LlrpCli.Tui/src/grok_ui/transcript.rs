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
        let mut semantic_block=None;
        let mut previous_block=None;
        for (id,block,text,role,color,command,clipped,semantic) in log.presentation_blocks(){
            if semantic_block==Some(block){continue;}
            // Separation is presentation-only: no extra searchable/copyable
            // log entries. It belongs to the new command's stable ID.
            if command&&previous_block.is_some_and(|b|b!=block){
                self.rows.push(VisualRow{id,byte:0,text:String::new(),role:Role::Plain,color:Color::Reset,command:false});
            }
            previous_block=Some(block);
            if let Some(snapshot)=semantic{
                let available=usize::from(width.saturating_sub(2)).max(1);
                let rows=snapshot.console_rows(available);
                if !rows.is_empty(){
                    for (index,row) in rows.iter().enumerate(){
                        // Anchor semantic rows by block ID and presentation
                        // ordinal; text fallback uses the original line IDs.
                        self.append_row(id,index.saturating_mul(1<<20),&row.text,row.role,color,false,width);
                    }
                    semantic_block=Some(block);
                    continue;
                }
            }
            self.append_row(id,0,text,role,color,command,width);
            if clipped{
                self.rows.push(VisualRow{id,byte:text.len(),text:"[retained line truncated]".into(),role:Role::Warning,color:Color::Yellow,command:false});
            }
        }
    }
    fn append_row(&mut self,id:EntryId,offset:usize,text:&str,role:Role,color:Color,command:bool,width:u16){
            let available=usize::from(width.saturating_sub(2)).max(1);
            let mut row=String::new();
            let mut used=0;
            let mut byte=offset;
            for (i,g) in text.grapheme_indices(true){
                let w=g.width();
                if used+w>available&&!row.is_empty(){
                    self.rows.push(VisualRow{id,byte,text:std::mem::take(&mut row),role,color,command});
                    used=0;byte=offset.saturating_add(i);
                }
                row.push_str(g);used+=w;
            }
            self.rows.push(VisualRow{id,byte,text:row,role,color,command});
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
    pub fn page(&mut self,back:bool){
        let rows=self.height.saturating_sub(1).max(1) as isize;
        self.scroll(if back{-rows}else{rows});
    }
    pub fn following(&self)->bool{self.anchor.is_none()}
    pub fn follow(&mut self){self.anchor=None;self.start=self.last_start();}
    pub fn position_hint(&self)->Option<String>{
        (!self.following()).then(||format!("History {}-{}/{} | PgUp/PgDn | End latest",
            self.start+1,self.start.saturating_add(self.height).min(self.rows.len()),self.rows.len()))
    }
    pub fn draw(&mut self,log:&OutputLog,buf:&mut Buffer,area:Rect,theme:&Theme){
        if area.width<3||area.height==0{return;}
        self.refresh(log,area.width);
        self.height=area.height as usize;
        self.start=self.locate();
        // Short command/result histories sit near the composer like Grok.
        // A user-scrolled viewport remains top-anchored.
        let top=if self.anchor.is_none(){self.height.saturating_sub(self.rows.len())}else{0};
        for (i,row) in self.rows.iter().skip(self.start).take(self.height).enumerate(){
            let y=area.y+(top+i) as u16;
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
        assert_eq!(buf.cell((2,area.bottom()-t.rows.len() as u16)).unwrap().fg,theme.warning);
    }
    #[test]
    fn typed_table_reflows_from_snapshot_not_captured_text(){
        let mut log=OutputLog::default();
        let mut block=OutputBlock::default();
        block.table(&["EPC","Reads"],vec![vec!["001234567890".into(),"3".into()]]);
        let original=block.render(80);
        log.push_block(&original,Some(block));
        let mut t=Transcript::default();
        t.refresh(&log,14);
        assert!(t.rows.iter().any(|r|r.text.starts_with("EPC:")));
        t.refresh(&log,80);
        assert!(t.rows.iter().any(|r|r.text.contains("001234567890 |")));
        assert_eq!(log.iter_entries().map(|(_,s)|s).collect::<Vec<_>>().join("\n"),original);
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
        assert!(t.position_hint().is_some());
        t.page(true);
        assert!(!t.following());
        t.follow();
        assert!(t.following());
        assert!(t.position_hint().is_none());
    }
}
