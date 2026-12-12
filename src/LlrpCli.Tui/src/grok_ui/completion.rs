// Copyright 2023-2026 xAI; Apache-2.0. Adapted from Grok completion_dropdown.rs.
//! Dropdown renderer for shell command completion suggestions.
//!
//! Mirrors the `slash_dropdown.rs` layout: aligned label column, description, selection highlight, and mouse hover.
//! A scrollbar appears when items exceed `MAX_VISIBLE_ROWS`.

use ratatui::buffer::Buffer;
use ratatui::layout::Rect;
use ratatui::style::{Modifier, Style};
use ratatui::text::{Line, Span};
use unicode_width::UnicodeWidthStr;

use super::SafeBuf;
use super::truncate_str;
use super::render_scrollbar_styled;
use super::Theme;
use super::{CompletionDropdownState, CompletionItemParsed};

pub const MAX_VISIBLE_ROWS: u16 = 6;

/// Hard cap on label column width.
const LABEL_CAP: usize = 40;

const LABEL_DESC_GAP: usize = 2;

/// Prefix width (`"❯ "` or `"  "`).
const PREFIX_W: usize = 2;

/// Height needed for the dropdown (separator + items), or 0 when hidden.
#[allow(dead_code)]
pub fn dropdown_height(state: &CompletionDropdownState) -> u16 {
    if !state.open || state.items.is_empty() {
        return 0;
    }
    let item_rows = (state.items.len() as u16).min(MAX_VISIBLE_ROWS);
    1 + item_rows // separator + items
}

/// Fullscreen completion includes a separate count/bottom divider, as in
/// the captured Grok slash menu. It never changes the inline geometry.
pub fn fullscreen_height(state:&CompletionDropdownState)->u16{
    let height=dropdown_height(state);
    if height==0{0}else{height+1}
}
pub fn render_fullscreen(buf:&mut Buffer,area:Rect,state:&CompletionDropdownState,theme:&Theme)->Rect{
    if area.height==0||area.width<4{return Rect::default();}
    let footer=u16::from(area.height>=3);
    let inner=Rect::new(area.x,area.y,area.width,area.height-footer);
    render_dropdown(buf,inner,state,theme);
    if footer>0{
        let y=area.bottom()-1;
        let glyph=if super::terminal_caps::TerminalCaps::detect().ascii{"-"}else{"\u{2500}"};
        buf.set_string(area.x,y,glyph.repeat(area.width as usize),theme.muted());
        let count=format!(" {}/{} ",state.selected.min(state.items.len().saturating_sub(1))+1,state.items.len());
        if count.width()+2<=area.width as usize{
            buf.set_string(area.right()-count.width() as u16-1,y,count,theme.muted());
        }
    }
    item_area(inner,state)
}
/// Actual item rows (a separator is optional on short terminals).
pub fn item_area(area:Rect,state:&CompletionDropdownState)->Rect {
    let count=state.items.len().min(MAX_VISIBLE_ROWS as usize) as u16;
    if !state.open||count==0{return Rect::default();}
    let skip=u16::from(area.height>count);
    Rect::new(area.x,area.y+skip,area.width,area.height.saturating_sub(skip).min(count))
}
pub fn scroll_offset(state:&CompletionDropdownState,visible:usize)->usize {
    state.selected.min(state.items.len().saturating_sub(1))
        .saturating_sub(visible/2).min(state.items.len().saturating_sub(visible))
}
fn row_width(area:Rect,state:&CompletionDropdownState)->usize {
    (area.width as usize).saturating_sub(if state.items.len()>area.height as usize{2}else{0})
}
/// Use exactly the painted row geometry. Separator, scrollbar and gutter
/// are not clickable candidates.
pub fn hit_index(area:Rect,state:&CompletionDropdownState,x:u16,y:u16)->Option<usize>{
    if !state.open||area.height==0||!area.contains((x,y).into())||
        (x-area.x) as usize>=row_width(area,state){return None;}
    let index=scroll_offset(state,area.height as usize)+(y-area.y) as usize;
    (index<state.items.len()).then_some(index)
}
fn compute_label_column_w(items:&[CompletionItemParsed],content_w:usize)->usize{
    let longest=items.iter().map(|r|r.display.width()).max().unwrap_or(0);
    // Narrow windows prioritize the command, not its secondary description.
    let budget=if content_w<30{content_w}else{(content_w*3/5).max(18).min(LABEL_CAP)};
    longest.min(budget)
}

/// Render completion dropdown items into `area`; the caller draws the borders.
pub fn render_dropdown(
    buf: &mut Buffer,
    area: Rect,
    state: &CompletionDropdownState,
    theme: &Theme,
) {
    if area.height==0||area.width<4||!state.open||state.items.is_empty(){return;}
    let rows=item_area(area,state);
    if rows.y>area.y{
        let separator=if super::terminal_caps::TerminalCaps::detect().ascii{"-"}else{"\u{2500}"};
        buf.set_string(area.x,area.y,separator.repeat(area.width as usize),theme.muted());
    }
    let area=rows;

    let items = &state.items;
    let selected = state.selected.min(items.len().saturating_sub(1));
    let hovered = state.hovered;

    let visible_rows = area.height as usize;
    let needs_scrollbar = items.len() > visible_rows;
    let row_w=row_width(area,state);

    let label_col_w = compute_label_column_w(items, row_w.saturating_sub(PREFIX_W));

    let scroll=scroll_offset(state,visible_rows);

    for vis_row in 0..visible_rows {
        let item_idx = scroll + vis_row;
        if item_idx >= items.len() {
            break;
        }
        let Some(item) = items.get(item_idx) else {
            break;
        };
        let y = area.y + vis_row as u16;
        let is_selected = item_idx == selected;
        let is_hovered = hovered == Some(item_idx) && !is_selected;

        let row_bg = if is_selected { theme.bg_visual } else if is_hovered { theme.bg_hover } else { theme.bg_base };

        let line = build_item_line(item, is_selected, label_col_w, row_w, row_bg, theme);

        // Skip rows that fall outside the buffer (resize race).
        if y < buf.area.y || y >= buf.area.bottom() || area.x >= buf.area.right() {
            continue;
        }
        let clamped_w = row_w.min(buf.area.right().saturating_sub(area.x) as usize) as u16;
        let row_rect = Rect {
            x: area.x,
            y,
            width: clamped_w,
            height: 1,
        };
        buf.set_style(row_rect, Style::default().bg(row_bg));
        buf.set_line_safe(area.x, y, &line, row_w as u16);
        // Terminal theme (Reset bands): reverse video; no-op on RGB themes.
        {
            if is_selected {
                buf.set_style(row_rect, theme.list_selection());
            } else if is_hovered {
                buf.set_style(row_rect, theme.hover_overlay());
            }
        }
    }

    if needs_scrollbar {
        let sb_x = area.x + area.width.saturating_sub(1);
        let sb_y = area.y.max(buf.area.y);
        let sb_bottom = (area.y.saturating_add(area.height)).min(buf.area.bottom());
        if sb_x < buf.area.right() && sb_bottom > sb_y {
            let sb_area = Rect {
                x: sb_x,
                y: sb_y,
                width: 1,
                height: sb_bottom - sb_y,
            };
            let track = Style::default().bg(theme.bg_dark);
            let thumb = Style::default().fg(theme.gray_dim).bg(theme.bg_dark);
            render_scrollbar_styled(
                buf,
                Some(sb_area),
                items.len() as u16,
                sb_area.height,
                scroll as u16,
                track,
                thumb,
            );
        }
    }
}

fn build_item_line(
    item: &CompletionItemParsed,
    is_selected: bool,
    label_col_w: usize,
    total_w: usize,
    row_bg: ratatui::style::Color,
    theme: &Theme,
) -> Line<'static> {
    let bold = if is_selected {
        Modifier::BOLD
    } else {
        Modifier::empty()
    };
    let primary_fg = theme.text_primary;
    let normal = Style::default()
        .fg(primary_fg)
        .bg(row_bg)
        .add_modifier(bold);
    // muted(): DIM on the terminal theme, where `gray` is Reset and the
    // description would render as heavy as the label.
    let desc_style = if is_selected{normal}else{theme.muted().bg(row_bg)};
    let bg_style = Style::default().bg(row_bg);

    let prefix = if is_selected {
        super::prompt_arrow()
    } else {
        "  "
    };
    let prefix_span = Span::styled(
        prefix.to_string(),
        if is_selected { normal } else { bg_style },
    );

    let label = truncate_str(&item.display, label_col_w);
    let label_w = label.width();
    let padding = label_col_w.saturating_sub(label_w);

    let label_span = Span::styled(label, normal);

    let desc_indent = PREFIX_W + label_col_w + LABEL_DESC_GAP;
    let desc_w = total_w.saturating_sub(desc_indent);
    let desc = truncate_str(&item.description, desc_w);

    let mut spans = vec![prefix_span, label_span];
    if padding > 0 {
        spans.push(Span::styled(" ".repeat(padding), bg_style));
    }
    if !desc.is_empty() {
        spans.push(Span::styled(" ".repeat(LABEL_DESC_GAP), bg_style));
        spans.push(Span::styled(desc, desc_style));
    }

    Line::from(spans).style(bg_style)
}



#[cfg(test)]
mod tests{
    use super::*;
    fn state()->CompletionDropdownState{
        let mut s=CompletionDropdownState::default();
        s.open=true;
        s.items=(0..10).map(|i|CompletionItemParsed{display:format!("very long inventory operation {i} with detail"),description:"secondary description".into(),..Default::default()}).collect();
        s.selected=8;s
    }
    #[test]fn long_labels_keep_column_and_narrow_prioritizes_label(){
        let s=state();
        assert_eq!(compute_label_column_w(&s.items,20),20);
        assert_eq!(compute_label_column_w(&s.items,100),40);
        let line=build_item_line(&s.items[0],true,20,22,Theme::groknight().bg_light,&Theme::groknight());
        assert!(line.width()<=22);
        assert!(!line.spans.iter().any(|s|s.content.contains("secondary")));
    }
    #[test]fn fullscreen_count_row_is_not_a_candidate(){
        let s=state();
        let a=Rect::new(0,0,60,fullscreen_height(&s));
        let mut b=Buffer::empty(a);
        let items=render_fullscreen(&mut b,a,&s,&Theme::groknight());
        assert!(items.bottom()<a.bottom());
        assert_eq!(hit_index(items,&s,a.x,a.bottom()-1),None);
    }
    #[test]fn shared_item_geometry_excludes_separator_and_scrollbar(){
        let s=state();
        let a=Rect::new(3,7,50,7);
        let rows=item_area(a,&s);
        assert_eq!(rows,Rect::new(3,8,50,6));
        assert_eq!(hit_index(rows,&s,3,7),None);
        assert_eq!(hit_index(rows,&s,52,8),None);
        assert_eq!(hit_index(rows,&s,3,8),Some(4));
        assert_eq!(hit_index(rows,&s,3,13),Some(9));
        let tight=item_area(Rect::new(3,7,20,1),&s);
        assert_eq!(hit_index(tight,&s,3,7),Some(8));
    }
}
