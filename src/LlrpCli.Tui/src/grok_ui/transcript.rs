//! App-owned fullscreen scrollback presentation. The bounded OutputLog remains
//! the canonical searchable/copyable corpus; wrapping never alters its text.
use ratatui::{buffer::Buffer,layout::Rect,style::{Color,Modifier,Style}};
use unicode_segmentation::UnicodeSegmentation;
use unicode_width::UnicodeWidthStr;
use crate::result_layout::Role;
use super::table_copy::Format;
const FORMATS:[Format;4]=[Format::Tsv,Format::Csv,Format::Html,Format::Markdown];
use super::{Theme,output_log::{OutputLog,EntryId}};

#[derive(Default)]
struct VisualRow{
    table:Option<super::cell_table::Line>,
    stamp:Option<String>,
    actions:Option<usize>,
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
    buttons:Vec<(Rect,EntryId,usize,Format)>,
    width:u16,
    roomy:bool,
    rows:Vec<VisualRow>,
    // Logical row ID and byte offset survive new results and width changes.
    // None follows the tail; eviction falls back to the oldest retained row.
    anchor:Option<(EntryId,usize)>,
    start:usize,
    height:usize,
}
impl Transcript{
    fn refresh(&mut self,log:&OutputLog,width:u16){
        let roomy=self.height>=18;
        if self.generation==Some(log.content_generation())&&self.width==width&&self.roomy==roomy{return;}
        self.roomy=roomy;
        self.rows.clear();
        self.width=width;
        self.generation=Some(log.content_generation());
        let mut semantic_block=None;
        let ascii=super::terminal_caps::TerminalCaps::detect().ascii;
        let mut entries=log.presentation_blocks().peekable();
        while let Some((id,block,text,role,color,command,clipped,recorded,semantic))=entries.next(){
            if semantic_block==Some(block){continue;}
            let available=usize::from(width.saturating_sub(4)).max(1);
            if let Some(snapshot)=semantic.filter(|s|!s.sections.is_empty()){
                use crate::result_layout::Section;
                let mut ordinal=0usize;
                let mut metadata=None;
                let diff=crate::result_layout::diff_headers();
                for (section_id,section) in snapshot.sections.iter().take(snapshot.preview_end.unwrap_or(usize::MAX)).enumerate(){
                    if ordinal>0 && matches!(section,Section::Styled{role:Role::Heading,..}){
                        self.rows.push(VisualRow{id,byte:ordinal<<20,..Default::default()});
                        ordinal+=1;
                    }
                    let table=match section{
                        Section::Table{headers,rows,columns}=>Some((headers,rows,*columns)),
                        Section::Diff{rows}=>Some((&diff,rows,&[][..])),
                        _=>None,
                    };
                    if let Some((headers,rows,columns))=table{
                        // Explicit summaries already contain a bounded set of properties.
                        let preview=if snapshot.preview_end.is_some(){rows.len()}else{rows.len().min(12)};
                        let mut sub=0;
                        let mut last=None;
                        for line in super::cell_table::typed_grid(headers,&rows[..preview],available,ascii,self.roomy,columns){
                            if last!=Some(line.record){sub=0;last=Some(line.record);}
                            self.rows.push(VisualRow{id,byte:((ordinal+line.record)<<20)+sub,
                                role:if line.heading{Role::Heading}else{Role::Plain},table:Some(line),..Default::default()});
                            sub+=1;
                        }
                        ordinal+=preview+2;
                        if available>=30{
                            self.rows.push(VisualRow{id,byte:ordinal<<20,actions:Some(section_id),..Default::default()});
                            ordinal+=1;
                        }
                        if preview<rows.len(){
                            self.append_row(id,ordinal<<20,&format!("{preview} / {}",rows.len()),Role::Metadata,color,false,width);
                            ordinal+=1;
                        }
                    }else{
                        for row in crate::result_layout::OutputBlock::prose(section){
                            if row.role==Role::Metadata{metadata=Some(row.text);continue;}
                            self.append_row(id,ordinal<<20,&row.text,row.role,color,false,width);
                            ordinal+=1;
                        }
                    }
                }
                if let Some(text)=metadata{
                    self.append_row(id,(ordinal+1)<<20,&text,Role::Metadata,color,false,width);
                }
                semantic_block=Some(block);
                continue;
            }
            if command&&id==block{
                if !self.rows.is_empty(){self.rows.push(VisualRow{id,..Default::default()});}
                self.rows.push(VisualRow{id,command:true,..Default::default()});
            }
            let first=self.rows.len();
            let stamp=recorded.filter(|_|width>=36).map(|t|format!("{:02}:{:02} UTC",t/3600%24,t/60%60));
            self.append_row(id,usize::from(command),text,role,color,command,if stamp.is_some(){width-11}else{width});
            self.rows[first].stamp=stamp;
            if clipped{
                self.rows.push(VisualRow{id,byte:text.len()+1,text:"[retained line truncated]".into(),role:Role::Warning,color:Color::Yellow,..Default::default()});
            }
            if command&&entries.peek().is_none_or(|e|e.1!=block){
                self.rows.push(VisualRow{id,byte:text.len()+2,command:true,..Default::default()});
                self.rows.push(VisualRow{id,byte:text.len()+3,..Default::default()});
            }
        }
    }
    fn append_row(&mut self,id:EntryId,offset:usize,text:&str,role:Role,color:Color,command:bool,width:u16){
            let available=usize::from(width.saturating_sub(4)).max(1);
            let mut row=String::new();
            let mut used=0;
            let mut byte=offset;
            for (i,g) in text.grapheme_indices(true){
                let w=g.width();
                if used+w>available&&!row.is_empty(){
                    self.rows.push(VisualRow{actions:None,table:None,stamp:None,id,byte,text:std::mem::take(&mut row),role,color,command});
                    used=0;byte=offset.saturating_add(i);
                }
                row.push_str(g);used+=w;
            }
            self.rows.push(VisualRow{actions:None,table:None,stamp:None,id,byte,text:row,role,color,command});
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
    #[allow(dead_code)]
    pub fn first_visible(&self)->Option<EntryId>{self.rows.get(self.start).map(|row|row.id)}
    pub fn following(&self)->bool{self.anchor.is_none()}
    pub fn follow(&mut self){self.anchor=None;self.start=self.last_start();}
    pub fn position_hint(&self)->Option<String>{
        (!self.following()).then(||format!("History {}-{}/{} | PgUp/PgDn | End latest",
            self.start+1,self.start.saturating_add(self.height).min(self.rows.len()),self.rows.len()))
    }
    pub fn copy_at(&self,log:&OutputLog,pos:(u16,u16))->Option<String>{
        if self.generation!=Some(log.content_generation()){return None;}
        let (_,id,index,fmt)=self.buttons.iter().find(|(area,..)|area.contains(pos.into()))?;
        let snapshot=log.semantic_at(log.index_of(*id)?)?;
        let (text,count)=fmt.export(snapshot.sections.get(*index)?)?;
        Some(if fmt.copy(&text){
            format!("Copied {count} rows as {}",fmt.name())
        }else{"System clipboard unavailable".into()})
    }
    pub fn draw(&mut self,log:&OutputLog,buf:&mut Buffer,area:Rect,theme:&Theme){
        self.buttons.clear();
        if area.width<3||area.height==0{return;}
        self.height=area.height as usize;
        self.refresh(log,area.width);
        self.start=self.locate();
        for (i,row) in self.rows.iter().skip(self.start).take(self.height).enumerate(){
            let y=area.y+i as u16;
            let style=row_style(theme,row.role,row.color,row.command);
            buf.set_style(Rect::new(area.x,y,area.width,1),style);
            // set_stringn is cell-width bounded; original text remains in log.
            let x=area.x+2;
            if let Some(stamp)=&row.stamp{
                buf.set_string(area.right()-11,y,stamp,theme.muted().bg(theme.bg_light));
            }
            if let Some(index)=row.actions{
                let wide=area.width>=66;
                let label=if wide{msg!(TableName)}else{msg!(CopyLabel)};
                let mut left=x;
                buf.set_string(left,y,label,theme.muted());
                left+=unicode_width::UnicodeWidthStr::width(label) as u16;
                for format in FORMATS{
                    let name=if !wide && format==Format::Markdown{"MD"}else{format.name()};
                    let button=if wide{msg!(Copy,name)}else{format!("[{name}]")};
                    let w=unicode_width::UnicodeWidthStr::width(button.as_str()) as u16;
                    if left+w>area.right(){break;}
                    buf.set_string(left,y,&button,theme.muted().add_modifier(Modifier::BOLD));
                    self.buttons.push((Rect::new(left,y,w,1),row.id,index,format));
                    left+=w+if wide{2}else{1};
                }
                continue;
            }
            if let Some(line)=&row.table{
                line.paint_grid(buf,Rect::new(x,y,area.width.saturating_sub(4),1),style,theme.muted());
                continue;
            }
            buf.set_stringn(x,y,&row.text,area.right().saturating_sub(x) as usize,style);
        }
    }
}
fn row_style(theme:&Theme,role:Role,color:Color,command:bool)->Style{
    let base=theme.primary().bg(if command{theme.bg_light}else{theme.bg_base});
    let style=match role{
        Role::Metadata=>theme.muted().bg(theme.bg_base),
        Role::Heading=>base.fg(theme.accent_verify).add_modifier(Modifier::BOLD),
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
    fn compact_preview_retains_full_details_and_does_not_drop_later_warnings(){
        let mut b=OutputBlock::default();
        b.text("Summary");
        b.preview_end=Some(1);
        b.table(&["Index"],(0..50).map(|i|vec![i.to_string()]).collect());
        let mut log=OutputLog::default();
        log.push_block("original",Some(b));
        let mut t=Transcript::default();
        t.refresh(&log,90);
        assert_eq!(t.rows.len(),1);assert_eq!(t.rows[0].text,"Summary");
        assert!(t.rows.iter().all(|r|r.table.is_none()));
        assert!(log.semantic_at(0).unwrap().detail_rows(90).iter().any(|r|r.text.trim()=="49"));
        let mut b=OutputBlock::default();
        b.diff(vec![vec!["path".into(),"old".into(),"new".into()]]);
        for i in 0..24{b.text(i.to_string());}
        b.styled(Role::Warning,"Review required");
        log.push_block("next",Some(b));
        t.refresh(&log,90);
        assert!(t.rows.iter().any(|r|r.table.is_some()));
        assert_eq!(t.rows.last().unwrap().text,"Review required");
    }
    #[test]
    fn toolbar_uses_painted_rects_and_ignores_stale_clicks(){
        let mut t=Transcript::default();
        let mut log=OutputLog::default();
        let mut b=OutputBlock::default();b.properties(vec![vec!["Port".into(),"1".into()]]);
        log.push_block("raw",Some(b));
        for width in [34,80]{
            let a=Rect::new(2,1,width,14);
            t.draw(&log,&mut Buffer::empty(a),a,&Theme::groknight());
            assert_eq!(t.buttons.len(),4);
            let hit=t.buttons[2].0;
            assert!(t.copy_at(&log,(hit.x,hit.y)).is_some());
            assert!(t.copy_at(&log,(hit.right(),hit.y)).is_none());
        }
        let hit=t.buttons[0].0;
        log.push("notice");
        assert!(t.copy_at(&log,(hit.x,hit.y)).is_none());
    }
    #[test]
    fn shaded_command_has_padding_and_top_alignment(){
        let mut log=OutputLog::default();
        log.push_presented("> status",None,None,Color::White,true);
        log.push("Result");
        let mut t=Transcript::default();
        let area=Rect::new(1,1,60,14);
        let theme=Theme::groknight();
        let mut buf=Buffer::empty(area);
        t.draw(&log,&mut buf,area,&theme);
        for y in 1..4{assert_eq!(buf[(60,y)].bg,theme.bg_light);}
        assert_eq!(buf[(3,2)].symbol(),">");
        assert_eq!(buf[(3,4)].symbol()," ");
        assert_eq!(buf[(3,5)].symbol(),"R");
        assert!(t.rows[1].stamp.as_ref().unwrap().ends_with(" UTC"));
        assert_eq!(log.len(),2);
    }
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
        assert_eq!(buf.cell((2,area.y)).unwrap().fg,theme.warning);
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
        assert!(t.rows.iter().any(|r|r.table.as_ref().is_some_and(|l|l.cells[0].1.starts_with("EPC:"))));
        t.refresh(&log,80);
        assert!(t.rows.iter().any(|r|r.table.as_ref().is_some_and(|l|l.cells.len()==5&&l.cells[1].1=="001234567890"&&l.cells[3].1=="3")));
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
