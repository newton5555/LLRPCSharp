//! Cell geometry shared by retained result blocks and live property panels.
use ratatui::{buffer::Buffer,layout::Rect,style::Style};
use unicode_segmentation::UnicodeSegmentation;
use unicode_width::UnicodeWidthStr;

#[derive(Default,Debug)]
pub struct Line {
    pub record: usize,
    pub cells: Vec<(usize,String)>,
    pub heading: bool,
}
impl Line {
    /// Interactive lists keep one painted line per selectable record.
    /// The caller owns full values and checks the displayed identifier width.
    pub fn fixed(widths:&[usize],values:&[String])->Self{
        let mut x=0;
        let mut line=Self::default();
        for (i,(&width,value)) in widths.iter().zip(values).enumerate(){
            let text=super::truncate_str(value,width);
            let inset=if i==0{0}else{width.saturating_sub(text.width())};
            line.cells.push((x+inset,text));
            x+=width+1;
        }
        line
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
pub fn layout(headers:&[String],rows:&[Vec<String>],width:usize,ascii:bool)->Vec<Line>{
    let mut out=Vec::new();
    let n=headers.len();
    let mut sizes:Vec<_>=headers.iter().map(|s|s.width().max(1)).collect();
    let mut numeric:Vec<_>=headers.iter().map(|h|matches!(h.to_ascii_lowercase().as_str(),"reads"|"ant"|"rssi"|"count"|"total"|"length"|"size"|"index"|"antenna"|"port"|"words"|"rate"|"seen"|"mode id"|"frequency (mhz)"|"power (dbm)"|"offset (db)")).collect();
    for row in rows{
        for (i,s) in row.iter().take(n).enumerate(){
            sizes[i]=sizes[i].max(s.width());
            numeric[i]&=s.parse::<f64>().is_ok() && !(s.len()>1&&s.starts_with('0')&&!s.starts_with("0."));
        }
    }
    let budget=width.saturating_sub(n.saturating_sub(1)*2);
    let minimum:Vec<_>=sizes.iter().zip(headers).map(|(&w,h)|w.min(h.width().max(8))).collect();
    if n==0 || minimum.iter().sum::<usize>()>budget || rows.iter().any(|r|r.len()!=n){
        for (i,row) in rows.iter().enumerate(){
            for (j,value) in row.iter().enumerate(){
                let label=headers.get(j).map(String::as_str).unwrap_or("Value");
                for part in wrap(&format!("{}: {}",clean(label),clean(value)),width){
                    out.push(Line{record:i+2,cells:vec![(0,part)],heading:false});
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
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn wraps_and_aligns(){
        let lines=layout(&["EPC".into(),"Reads".into()],&[vec!["中文012345678901".into(),"3".into()]],15,true);
        assert_eq!(lines[2].cells[1].0,14);
        assert_eq!(lines[2..].iter().map(|r|r.cells[0].1.as_str()).collect::<String>(),"中文012345678901");
        assert!(lines[1].cells[0].1.contains('-'));
    }
}
