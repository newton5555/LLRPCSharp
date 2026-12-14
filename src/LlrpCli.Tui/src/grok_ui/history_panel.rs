//! History overlay extracted in layout and state semantics from Grok agent_view/render.rs.
use ratatui::{buffer::Buffer,layout::Rect,style::{Modifier,Style},text::{Line,Span}};
use super::{Theme,SafeBuf,prompt_arrow,truncate_str,render_scrollbar_styled};
use super::history_search::HistorySearchState;
pub const MAX_ROWS:usize=8;
pub fn desired(state:&HistorySearchState)->u16{
    if state.is_active(){(state.result_count().min(MAX_ROWS).max(1)+2) as u16}else{0}
}
pub fn items_area(area:Rect)->Rect{
    Rect::new(area.x.saturating_add(1),area.y.saturating_add(1),area.width.saturating_sub(2),area.height.saturating_sub(2))
}
pub fn offset(state:&HistorySearchState,rows:usize)->usize{
    state.selected.saturating_sub(rows.saturating_sub(1))
}
pub fn render(buf:&mut Buffer,area:Rect,state:&HistorySearchState,theme:&Theme){
    if !state.is_active() || area.height<3 || area.width<6{return;}
    buf.set_style(area,theme.primary().bg(theme.bg_light));
    let border=Line::styled("\u{2500}".repeat(area.width as usize),Style::default().fg(theme.panel_border_fg()).bg(theme.bg_base));
    buf.set_line_safe(area.x,area.y,&border,area.width);
    buf.set_line_safe(area.x,area.bottom()-1,&border,area.width);
    buf.set_string(area.x+1,area.y," history ",theme.muted_over_chrome().bg(theme.bg_base));
    let count=state.result_count().to_string();
    if area.width>count.len() as u16+12{buf.set_string(area.right()-1-count.len() as u16,area.y,count,theme.muted_over_chrome().bg(theme.bg_base));}
    let items=items_area(area);
    if state.result_count()==0{
        buf.set_string(items.x,items.y,truncate_str("  no matching history",items.width as usize),theme.muted().bg(theme.bg_light));
        return;
    }
    let start=offset(state,items.height as usize);
    let scrollbar=state.result_count()>items.height as usize;
    let width=items.width.saturating_sub(if scrollbar{2}else{0});
    for row in 0..items.height{
        let idx=start+row as usize;
        let Some(result)=state.result_at(idx) else{break;};
        let selected=idx==state.selected;
        let hovered=state.hovered()==Some(idx)&&!selected;
        let bg=if selected{theme.bg_visual}else if hovered{theme.bg_hover}else{theme.bg_light};
        let style=theme.primary().bg(bg).add_modifier(if selected{Modifier::BOLD}else{Modifier::empty()});
        let row_area=Rect::new(items.x,items.y+row,width,1);
        buf.set_style(row_area,Style::default().bg(bg));
        let mut spans=vec![Span::styled(if selected{prompt_arrow()}else{"  "},style)];
        for (i,ch) in truncate_str(&result.text.replace(['\r','\n']," "),width.saturating_sub(2) as usize).chars().enumerate(){
            let hit=result.indices.contains(&(i as u32));
            spans.push(Span::styled(ch.to_string(),if hit{style.fg(theme.accent_user).add_modifier(Modifier::UNDERLINED)}else{style}));
        }
        buf.set_line_safe(items.x,items.y+row,&Line::from(spans),width);
        if selected{buf.set_style(row_area,theme.selection_overlay());}
        else if hovered{buf.set_style(row_area,theme.hover_overlay());}
    }
    if scrollbar{
        render_scrollbar_styled(buf,Some(Rect::new(items.right()-1,items.y,1,items.height)),state.result_count() as u16,items.height,start as u16,Style::default().bg(theme.bg_dark),Style::default().fg(theme.gray_dim).bg(theme.bg_dark));
    }
}
