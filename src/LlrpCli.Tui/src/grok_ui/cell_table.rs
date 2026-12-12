//! Cell geometry shared by retained result blocks and live property panels.
use ratatui::{buffer::Buffer,layout::Rect,style::Style};
use unicode_segmentation::UnicodeSegmentation;
use unicode_width::UnicodeWidthStr;

#[derive(Default,Debug)]
pub struct Line {
    pub record: usize,
    pub cells: Vec<(usize,String)>,
    pub heading: bool,
    pub rule: bool,
}
impl Line {
    pub fn plain(&self)->String{
        let mut text=String::new();
        for (offset,value) in &self.cells{
            text.push_str(&" ".repeat(offset.saturating_sub(text.width())));
            text.push_str(value);
        }
        text
    }
    /// Interactive lists keep one painted line per selectable record.
    /// The caller owns full values and checks the displayed identifier width.
    pub fn fixed(widths:&[usize],values:&[String],columns:&[crate::result_layout::Column])->Self{
        let mut x=0;
        let mut line=Self::default();
        for (i,(&width,value)) in widths.iter().zip(values).enumerate(){
            let text=super::truncate_str(value,width);
            let inset=if columns.get(i).is_some_and(|c|c.numeric()){width.saturating_sub(text.width())}else{0};
            line.cells.push((x+inset,text));
            x+=width+1;
        }
        line
    }
    pub fn paint_grid(&self,buf:&mut Buffer,row:Rect,style:Style,edge:Style){
        let framed=self.cells.first().is_some_and(|(_,s)|matches!(s.as_str(),"│"|"|"));
        for (x,value) in &self.cells{
            let ink=if self.rule || (framed && matches!(value.as_str(),"│"|"|")){edge}else{style};
            if *x<row.width as usize{
                buf.set_stringn(row.x+*x as u16,row.y,value,row.width as usize-x,ink);
            }
        }
    }
    pub fn paint(&self,buf:&mut Buffer,row:Rect,style:Style){
        for (offset,text) in &self.cells {
            if *offset<row.width as usize {
                buf.set_stringn(row.x+*offset as u16,row.y,text,row.width as usize-offset,style);
            }
        }
    }
}
fn wrap(s:&str,width:usize)->Vec<String>{
    let mut out=vec![String::new()];
    let mut used=0;
    for g in s.graphemes(true){
        let n=g.width();
        if used>0 && used+n>width {out.push(String::new());used=0;}
        out.last_mut().unwrap().push_str(g);
        used+=n;
    }
    out
}
fn clean(s:&str)->String{s.chars().map(|c|if c.is_control(){' '}else{c}).collect()}
fn layout(headers:&[String],rows:&[Vec<String>],width:usize,ascii:bool,columns:&[crate::result_layout::Column])->Vec<Line>{
    let mut out=Vec::new();
    let n=headers.len();
    let mut sizes:Vec<_>=headers.iter().map(|s|s.width().max(1)).collect();
    let mut numeric:Vec<_>=(0..n).map(|i|columns.get(i).is_some_and(|c|c.numeric())).collect();
    for row in rows{
        for (i,s) in row.iter().take(n).enumerate(){
            sizes[i]=sizes[i].max(s.width());
            numeric[i]&=matches!(s.as_str(),""|"-") || s.parse::<f64>().is_ok() && !(s.len()>1&&s.starts_with('0')&&!s.starts_with("0."));
        }
    }
    let budget=width.saturating_sub(n.saturating_sub(1)*2);
    let minimum:Vec<_>=sizes.iter().zip(headers).map(|(&w,h)|w.min(h.width().max(8))).collect();
    if n==0 || minimum.iter().sum::<usize>()>budget || rows.iter().any(|r|r.len()!=n){
        for (i,row) in rows.iter().enumerate(){
            for (j,value) in row.iter().enumerate(){
                let label=headers.get(j).map(String::as_str).unwrap_or("Value");
                for part in wrap(&format!("{}: {}",clean(label),clean(value)),width){
                    out.push(Line{record:i+2,cells:vec![(0,part)],heading:false,rule:false});
                }
            }
        }
        return out;
    }
    let mut remaining=budget-minimum.iter().sum::<usize>();
    let mut widths=minimum;
    while remaining>0{
        let before=remaining;
        for (w,target) in widths.iter_mut().zip(&sizes){
            if *w<*target && remaining>0{*w+=1;remaining-=1;}
        }
        if remaining==before{break;}
    }
    for (i,row) in std::iter::once(headers).chain(rows.iter().map(Vec::as_slice)).enumerate(){
        let start=out.len();
        let mut x=0;
        for (j,value) in row.iter().enumerate(){
            for (k,part) in wrap(&clean(value),widths[j]).into_iter().enumerate(){
                if out.len()==start+k{out.push(Line{record:if i==0{0}else{i+1},heading:i==0,..Default::default()});}
                let pad=if numeric[j]{widths[j].saturating_sub(part.width())}else{0};
                out[start+k].cells.push((x+pad,part));
            }
            x+=widths[j]+2;
        }
        if i==0{
            let mut rule=Line{record:1,..Default::default()};
            let mut x=0;
            for &w in &widths{rule.cells.push((x,if ascii{"-"}else{"─"}.repeat(w)));x+=w+2;}
            out.push(rule);
        }
    }
    out
}
/// Width-constrained grid. Dense tables omit body rules to keep the summary visible.
pub fn grid(headers:&[String],rows:&[Vec<String>],width:usize,ascii:bool,roomy:bool)->Vec<Line>{
    typed_grid(headers,rows,width,ascii,roomy,&[])
}
pub fn grid_rule(widths:&[usize],padding:usize,ascii:bool,parts:[&str;3])->String{
    let [left,joint,right]=if ascii{["+","+","+"]}else{parts};
    let dash=if ascii{"-"}else{"─"};
    let fill=widths.iter().map(|w|dash.repeat(w+padding)).collect::<Vec<_>>().join(joint);
    format!("{left}{fill}{right}")
}
pub fn typed_grid(headers:&[String],rows:&[Vec<String>],width:usize,ascii:bool,roomy:bool,columns:&[crate::result_layout::Column])->Vec<Line>{
    let n=headers.len();
    let mut lines=layout(headers,rows,width.saturating_sub(n+3),ascii,columns);
    let Some(rule)=lines.iter().find(|l|l.record==1) else{return layout(headers,rows,width,ascii,columns)};
    let starts=rule.cells.iter().map(|(x,_)|*x).collect::<Vec<_>>();
    let widths=rule.cells.iter().map(|(_,s)|s.width()).collect::<Vec<_>>();
    let bar=if ascii{"|"}else{"│"};
    let border=|record:usize,parts:[&str;3]|{
        Line{record,cells:vec![(0,grid_rule(&widths,2,ascii,parts))],heading:false,rule:true}
    };
    let mut out=vec![border(0,["┌","┬","┐"])];
    let mut previous=0;
    for mut line in lines.drain(..){
        if line.record==1{continue;}
        if line.record!=previous && (previous==0 || (roomy && rows.len()<=5)){
            out.push(border(line.record,["├","┼","┤"]));
        }
        previous=line.record;
        for (x,_) in &mut line.cells{
            *x+=1+starts.partition_point(|start|start<=x);
        }
        let mut x=0;
        line.cells.push((x,bar.into()));
        for w in &widths{x+=w+3;line.cells.push((x,bar.into()));}
        line.cells.sort_by_key(|(x,_)|*x);
        out.push(line);
    }
    out.push(border(previous,["└","┴","┘"]));
    out
}

pub fn result(headers:&[String],rows:&[Vec<String>],width:usize,ascii:bool,columns:&[crate::result_layout::Column])->Vec<Line>{
    if headers.len()==1{return layout(headers,rows,width,ascii,columns);}
    typed_grid(headers,rows,width,ascii,true,columns)
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn grid_respects_display_width_and_wraps_continuations(){
        let h=["Field".into(),"Old".into(),"New".into()];
        for w in 12..55{
            let lines=result(&h,&[vec!["a".into(),"001".into(),"测试 long value".into()]],w,false,&[]);
            for line in lines{
                let mut end=0;
                for (x,v) in line.cells{assert!(x>=end);end=x+v.width();assert!(end<=w);}
            }
        }
    }
    #[test]fn wraps_and_aligns(){
        let lines=layout(&["EPC".into(),"Reads".into()],&[vec!["中文012345678901".into(),"3".into()]],15,true,&[crate::result_layout::Column::Epc,crate::result_layout::Column::Reads]);
        assert_eq!(lines[2].cells[1].0,14);
        assert_eq!(lines[2..].iter().map(|r|r.cells[0].1.as_str()).collect::<String>(),"中文012345678901");
        assert!(lines[1].cells[0].1.contains('-'));
    }
}
