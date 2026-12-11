//! Centered popup frame from xai-grok-pager `views/picker.rs` (`PopupConfig`, `render_popup_frame`)
//! and `xai-grok-pager-render` `render/color.rs` (`dim_area`).
use ratatui::{buffer::Buffer, layout::Rect, style::{Color, Modifier, Style}, widgets::{Block, BorderType, Borders, Clear, Widget}};
use super::{Theme, blend_color, terminal_caps::TerminalCaps};

/// Configuration for a centered popup frame.
#[derive(Debug, Clone, Copy)]
pub struct PopupConfig {
    pub width_pct: f32,
    pub height_pct: f32,
    pub min_width: u16,
    pub min_height: u16,
}
impl Default for PopupConfig {
    fn default() -> Self {
        Self { width_pct: 0.65, height_pct: 0.60, min_width: 40, min_height: 12 }
    }
}

/// Outer popup rect. `None` when the terminal cannot hold the minimum frame.
pub fn popup_rect(area: Rect, config: &PopupConfig) -> Option<Rect> {
    if area.height < config.min_height || area.width < config.min_width { return None; }
    let popup_w = ((area.width as f32 * config.width_pct) as u16).max(config.min_width).min(area.width);
    let popup_h = ((area.height as f32 * config.height_pct) as u16).max(config.min_height).min(area.height.saturating_sub(2));
    if popup_h.saturating_sub(2) < 3 || popup_w.saturating_sub(2) < 10 { return None; }
    let popup_x = area.x + (area.width.saturating_sub(popup_w)) / 2;
    let popup_y = area.y + (area.height.saturating_sub(popup_h)) / 2;
    let popup = Rect::new(popup_x, popup_y, popup_w, popup_h);
    let inner_h = popup_h.saturating_sub(2);
    let inner_w = popup_w.saturating_sub(2);
    if inner_h < 3 || inner_w < 10 { return None; }
    Some(popup)
}

/// Reset modifiers so bold does not stay at full weight. Non-RGB backgrounds fall back to DIM.
pub fn dim_area(buf: &mut Buffer, area: Rect, blend_bg: Color, blend_factor: f32) {
    let blendable = matches!(blend_bg, Color::Rgb(_, _, _));
    for y in area.y..area.y.saturating_add(area.height) {
        for x in area.x..area.x.saturating_add(area.width) {
            let Some(cell) = buf.cell_mut((x, y)) else { continue };
            if !blendable {
                cell.set_style(cell.style().add_modifier(Modifier::DIM));
                continue;
            }
            let style = cell.style();
            let mut next = style;
            if let Some(fg) = style.fg.and_then(|c| blend_color(c, blend_bg, blend_factor)) { next = next.fg(fg); }
            if let Some(bg) = style.bg.and_then(|c| blend_color(c, blend_bg, blend_factor)) { next = next.bg(bg); }
            cell.set_style(next.remove_modifier(Modifier::BOLD | Modifier::ITALIC | Modifier::DIM));
        }
    }
}

/// Dim `area`, then draw the rounded frame. Returns the inner rect, or `None` without painting when it does not fit.
pub fn render_popup_frame(buf: &mut Buffer, area: Rect, theme: &Theme, config: &PopupConfig) -> Option<Rect> {
    let popup_area = popup_rect(area, config)?;
    let base_style = Style::default().fg(theme.text_primary).bg(theme.bg_base);
    let border = Block::default()
        .borders(Borders::ALL)
        .border_type(if TerminalCaps::detect().ascii { BorderType::Plain } else { BorderType::Rounded })
        .border_style(Style::default().fg(theme.gray_dim))
        .style(base_style);
    let inner = border.inner(popup_area);
    if inner.height < 3 || inner.width < 10 { return None; }
    dim_area(buf, area, theme.bg_base, 0.5);
    Clear.render(popup_area, buf);
    buf.set_style(popup_area, base_style);
    border.render(popup_area, buf);
    Some(inner)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn popup_is_centered_and_refuses_a_terminal_below_the_minimum() {
        let area = Rect::new(0, 0, 120, 32);
        let popup = popup_rect(area, &PopupConfig::default()).unwrap();
        assert_eq!(popup.width, 78);
        assert_eq!(popup.height, 19);
        assert_eq!(popup.x, (120 - 78) / 2);
        assert_eq!(popup.y, (32 - 19) / 2);
        assert!(popup_rect(Rect::new(0, 0, 20, 8), &PopupConfig::default()).is_none());
    }
    #[test]
    fn frame_dims_the_background_and_leaves_the_characters() {
        let area = Rect::new(0, 0, 80, 24);
        let mut buf = Buffer::empty(area);
        buf.set_string(0, 0, "history", Style::default().fg(Color::Rgb(200, 200, 200)).bg(Color::Rgb(30, 30, 40)));
        let theme = Theme::groknight();
        let inner = render_popup_frame(&mut buf, area, &theme, &PopupConfig::default()).unwrap();
        assert!(inner.width >= 10 && inner.height >= 3);
        assert_eq!(buf.cell((0, 0)).unwrap().symbol(), "h");
        assert_ne!(buf.cell((0, 0)).unwrap().fg, Color::Rgb(200, 200, 200));
    }
}
