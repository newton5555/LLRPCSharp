// Extracted from Grok views/picker.rs (Apache-2.0). Input state, frame, and selection offset. Clipboard bridge removed; bracketed paste retained.
use std::collections::HashSet;
use crossterm::event::KeyEvent;
use ratatui::{buffer::Buffer, layout::Rect, style::Style};
use super::line_editor::{LineEditOutcome,LineEditor};
#[derive(Debug, Clone, Default)]
pub enum PickerMode {
    /// Centered content filling the given area (no border, no dim).
    FullScreen,
    /// Floating popup with dimmed background and rounded border.
    #[default]
    Floating,
    /// Centered popup with configurable dimensions.
    Popup(PopupConfig),
}

impl PickerMode {
    pub fn toggle(self) -> Self {
        match self {
            Self::FullScreen => Self::Popup(PopupConfig::default()),
            Self::Floating => Self::FullScreen,
            Self::Popup(_) => Self::FullScreen,
        }
    }
}

#[derive(Debug, Clone)]
pub struct PopupConfig {
    /// Width as a fraction of the available area (0.0 to 1.0).
    pub width_pct: f32,
    /// Height as a fraction of the available area (0.0 to 1.0).
    pub height_pct: f32,
    /// Minimum popup dimensions.
    pub min_width: u16,
    pub min_height: u16,
}

impl Default for PopupConfig {
    fn default() -> Self {
        Self {
            width_pct: 0.65,
            height_pct: 0.60,
            min_width: 40,
            min_height: 12,
        }
    }
}

#[derive(Debug, Clone)]
pub struct PickerState {
    /// Currently selected index in the filtered entries list.
    pub selected: usize,
    /// Canonical single-line search editor.
    query: LineEditor,
    /// Whether the search input is focused (only relevant when `show_search_hint` is true).
    pub search_active: bool,
    /// Indices of expanded entries in original data (empty means all collapsed). The caller manages this set.
    pub expanded: HashSet<usize>,
    /// Display mode (Floating, FullScreen, or Popup).
    /// Only used by `render_picker()` (welcome screen); modal popups ignore this.
    pub mode: PickerMode,
    /// Whether the mouse is hovering over the close button.
    /// Only used by `render_picker()` (welcome screen); modal popups use `ModalWindowState::close_hovered`.
    pub close_hovered: bool,
    /// Mouse-hover highlight (independent of selected). `None` when not hovering.
    pub hovered: Option<usize>,
    /// Mouse-scroll viewport offset (visual row). `None` means auto-center on `selected`.
    /// Keyboard nav resets it to `None`.
    pub scroll_offset: Option<usize>,
    /// Hit areas from the last render (for mouse hit-testing).
    pub hit_areas: Option<PickerHitAreas>,
    /// Entry index and absolute row band of the underlined link line from the last render (the Managed connectors URL).
    /// Read for click-to-open hit-testing.
    pub link_band: Option<(usize, std::ops::Range<u16>)>,
    /// Hit areas for tab labels (one per tab, `None` if tab didn't fit).
    pub tab_hit_areas: Option<Vec<Option<Rect>>>,
    /// Hit area for the filter indicator in the search bar.
    pub filter_area: Option<Rect>,
    /// Whether the mouse is hovering over the filter indicator.
    pub filter_hovered: bool,
    /// Whether the tab bar region has keyboard focus. When true, Left/Right cycle tabs.
    pub tabs_focused: bool,
    /// Suppress the list selection highlight while keyboard focus is on the search bar (via edge navigation).
    /// Cleared once the selection is meaningful again (typing, navigating back into the list, mouse click/hover).
    /// Session-picker rows gate their `selected` flag on `!selection_hidden`.
    pub selection_hidden: bool,
}

impl Default for PickerState {
    fn default() -> Self {
        Self {
            selected: 0,
            query: LineEditor::default(),
            search_active: false,
            expanded: HashSet::new(),
            mode: PickerMode::Floating,
            close_hovered: false,
            hovered: None,
            scroll_offset: None,
            hit_areas: None,
            link_band: None,
            tab_hit_areas: None,
            filter_area: None,
            filter_hovered: false,
            tabs_focused: false,
            selection_hidden: false,
        }
    }
}

impl PickerState {
    /// All picker search fields measure the same prefix, query viewport and counter.
    pub fn draw_search(&self,buf:&mut Buffer,area:Rect,theme:&super::Theme,counter:Option<&str>)->(Rect,(u16,u16)){
        use unicode_width::UnicodeWidthStr;
        let label=msg!(SearchBox);
        let prefix=label.width() as u16;
        let counter=counter.filter(|c|area.width as usize>=prefix as usize+c.width()+5);
        let reserve=counter.map_or(0,|c|c.width() as u16+2);
        let search=Rect::new(area.x,area.y,area.width.saturating_sub(reserve),1);
        let width=search.width.saturating_sub(prefix+1) as usize;
        let view=self.query_viewport(width);
        let text=self.query().get(view.visible_byte_range).unwrap_or("");
        buf.set_stringn(area.x,area.y,label,search.width as usize,theme.muted());
        buf.set_stringn(area.x+prefix,area.y,text,width,theme.primary());
        if let Some(count)=counter{buf.set_string(search.right()+1,area.y,count,theme.muted());}
        let cursor=area.x+prefix+view.cursor_display_column.min(width.saturating_sub(1)) as u16;
        (search,(cursor,area.y))
    }

    pub fn with_mode(mode: PickerMode) -> Self {
        Self {
            mode,
            ..Self::default()
        }
    }

    /// Open directly in input mode (`search_active = true`), so typing filters immediately.
    /// Type-to-find pickers (command palette, the `/model` and `/theme` arg picker) use this.
    /// Under `vim_normal_first`, Esc still drops to nav and `i` re-enters input.
    pub fn input_active() -> Self {
        Self {
            search_active: true,
            ..Self::default()
        }
    }

    /// Reset transient state (query, selection, search, expanded) while preserving the display mode and clearing hit areas.
    pub fn reset(&mut self) {
        self.selected = 0;
        self.query.reset();
        self.search_active = false;
        self.expanded.clear();
        self.close_hovered = false;
        self.hit_areas = None;
        self.link_band = None;
        self.tab_hit_areas = None;
        self.filter_area = None;
        self.filter_hovered = false;
        self.tabs_focused = false;
        self.selection_hidden = false;
    }

    /// Clear the search query and the selection/scroll state that tracks it.
    /// This returns the picker to an empty-query view without touching focus flags (`tabs_focused`) or hit areas.
    /// Used by the vim Esc-to-nav-mode path.
    pub fn clear_query(&mut self) {
        self.query.reset();
        self.scroll_offset = None;
        self.selected = 0;
        self.selection_hidden = false;
        self.expanded.clear();
    }

    pub fn query(&self) -> &str {
        self.query.text()
    }

    pub fn query_viewport(&self,width:usize) -> xai_ratatui_textarea::SingleLineViewport { self.query.viewport(width) }
    pub fn query_cursor(&self) -> usize {
        self.query.cursor_byte()
    }

    /// Replace the query, remove line breaks, and place the cursor at text end.
    pub fn set_query(&mut self, query: impl Into<String>) {
        self.query.set_text(query);
    }

    fn edit_query(&mut self, key: &KeyEvent) -> LineEditOutcome {
        self.query.handle_key(key)
    }

    pub(crate) fn paste_query(&mut self, text: &str) -> LineEditOutcome {
        self.query.insert_paste(text)
    }

    /// When a search query is active on an expandable picker, force-expand all entries so matches inside collapsed groups/trees are visible.
    /// The user can still manually collapse individual items (those toggles are respected).
    pub fn expand_all_for_search(&mut self, entry_count: usize) {
        if entry_count > 0 {
            for i in 0..entry_count {
                self.expanded.insert(i);
            }
        }
    }
}

/// Unified hit areas for all pickers.
#[derive(Debug, Clone)]
pub struct PickerHitAreas {
    /// Close button rect.
    pub close_button: Rect,
    /// Search bar rect.
    pub search_bar: Rect,
    /// Per-item click rects (only selectable rows, not headers).
    pub item_rects: Vec<Rect>,
    /// Maps visual index to entry index: `item_rects[i]` corresponds to `entries[entry_indices[i]]`.
    pub entry_indices: Vec<usize>,
    /// One rect per tab label; `None` if the tab didn't fit.
    pub tab_rects: Vec<Option<Rect>>,
    /// Hit rect for the filter indicator. `None` if no filter.
    pub filter_rect: Option<Rect>,
}

/// Configuration for picker behavior (non-state, provided per-call).
pub struct PickerConfig<'a> {
    /// Title shown in fullscreen mode's title row (e.g. "Resume session").
    pub title: Option<&'a str>,
    /// When true, show "/ to search" hint; user must activate search explicitly.
    /// When false, search is always active (cursor always visible).
    pub show_search_hint: bool,
    /// Whether the picker supports e:expand and y:copy.
    pub expandable: bool,
    /// Whether Esc clears the query before closing.
    pub esc_clears_query: bool,
    /// Keybinding hints rendered at the bottom: inside the frame in fullscreen, at the bottom of the full area in floating mode.
    /// Pending double-press confirmation (replaces all shortcuts with "press again").
    /// External area for shortcuts in floating mode.
    /// When provided, shortcuts render here instead of at the bottom of `area`.
    /// This lets the caller align shortcuts with the surrounding layout (e.g. `layout.shortcuts`).
    /// Per-entry selectability: `non_selectable[i]` is true if entry `i` should be skipped during Up/Down navigation (e.g. section headers).
    /// It can be shorter than the entry count (missing entries are selectable).
    pub non_selectable: &'a [bool],
    /// Non-selectable rows that still accept clicks (e.g. MCP section labels).
    /// Same length rules as [`Self::non_selectable`].
    pub non_selectable_clickable: &'a [bool],
    /// Tab labels for a tab bar at the top. None means no tabs.
    pub tabs: Option<&'a [&'a str]>,
    /// Active tab index (only used if tabs is Some).
    pub active_tab: usize,
    /// Filter indicator in the search bar. None means no filter.
    pub filter_label: Option<&'a str>,
    /// Key hint for the filter (e.g., "f").
    pub filter_key_hint: Option<&'a str>,
    /// Whether the filter is active (not in its default state).
    pub filter_active: bool,
    /// Pinned single-line note rendered between the search/filter chrome and the first entry (e.g. the hidden-external sessions hint).
    /// Render-only: never part of the entry list, hit areas, or scrolling.
    pub header_note: Option<&'a str>,
    /// Custom action keys that produce `PickerOutcome::Action`.
    /// Each entry is `(key_char, description)` shown in shortcuts.
    pub action_keys: &'a [(char, &'a str)],
    /// If true, suppress the search bar entirely (and any text input into `state.query()`).
    /// The first content row is replaced by `config.title` rendered as a plain title.
    /// Useful for read-only cheatsheet modals.
    pub disable_search: bool,
    /// If true, render the bottom shortcuts bar using ONLY `config.shortcuts` (no auto-added nav / e:expand / y:copy / action_keys entries).
    /// The underlying key dispatch is unaffected: the keys still work, they just aren't advertised in the bar.
    /// Useful for compact bars that show only the most important hints; the full list lives in the shortcuts cheatsheet modal.
    pub compact_bottom_bar: bool,
    /// If true (and `show_search_hint` is also true), only `/` or a click on the search bar activates
    /// search mode. Typing arbitrary printable characters is ignored instead of auto-starting a query.
    pub search_only_on_slash: bool,
    /// When true, the picker opens and stays in nav mode (vim) whenever search is not active: j/k
    /// navigate and printable chars don't type. `i`/`/` enter search, unless search is disabled or the
    /// char is bound as an action key on the picker (which takes precedence).
    pub vim_normal_first: bool,
}

/// What happened after processing an input event.
pub enum PickerOutcome {
    /// User selected entry at this index (in the filtered entries list).
    Selected(usize),
    /// User pressed Esc or clicked close; the caller decides how to handle it.
    Closed,
    /// User wants to expand/toggle entry at this index (if config.expandable).
    Expand(usize),
    /// User wants to collapse entry at this index (Shift-E).
    Collapse(usize),
    /// User wants to copy entry at this index (if config.expandable).
    Copy(usize),
    /// User pressed Enter with a non-empty query but no matching entries.
    /// Caller can use the query string from `state.query()` to attempt a direct lookup.
    SubmitQuery,
    /// Visual state or query cursor changed; query text is unchanged.
    Changed,
    /// Query text changed; hosts should refresh filtering/search once.
    QueryChanged,
    /// Nothing changed.
    Unchanged,
    /// User switched to tab at given index.
    TabChanged(usize),
    /// User clicked or pressed the filter key; the caller should cycle the filter.
    FilterCycled,
    /// Custom action key pressed.
    Action(char),
    /// Click on a non-selectable but clickable row (e.g. section label).
    NonSelectableClick(usize),
}

/// First selectable index at or after `selected`. If every row is non-selectable, both scans stop
/// at the last index, so that last index is returned.
pub fn first_selectable_index(
    selected: usize,
    entry_count: usize,
    non_selectable: &[bool],
) -> usize {
    if entry_count == 0 {
        return 0;
    }
    let is_non_sel = |i: usize| non_selectable.get(i).copied().unwrap_or(false);
    let mut s = selected.min(entry_count - 1);
    while is_non_sel(s) && s < entry_count - 1 {
        s += 1;
    }
    if is_non_sel(s) {
        s = 0;
        while is_non_sel(s) && s < entry_count - 1 {
            s += 1;
        }
    }
    s
}

/// Clamp selection to a selectable row after a host changes the picker entries.
pub fn clamp_picker_selection(
    state: &mut PickerState,
    entry_count: usize,
    non_selectable: &[bool],
) {
    state.selected = first_selectable_index(state.selected, entry_count, non_selectable);
}

/// Handle one picker event; hosts re-filter only after [`PickerOutcome::QueryChanged`].
pub fn handle_picker_input(
    ev: &crossterm::event::Event,
    state: &mut PickerState,
    entry_count: usize,
    config: &PickerConfig<'_>,
) -> PickerOutcome {
    use crossterm::event::{Event, KeyCode, KeyEventKind, MouseEventKind};
    let is_non_sel = |i: usize| config.non_selectable.get(i).copied().unwrap_or(false);
    let is_clickable_non_sel = |i: usize| {
        config
            .non_selectable_clickable
            .get(i)
            .copied()
            .unwrap_or(false)
    };
    // Clamp selected to valid range: entries may have changed since last input (e.g., query filter reduced the list)
    clamp_picker_selection(state, entry_count, config.non_selectable);

    // Precompute first/last selectable for boundary-aware Up/Down navigation (search focus at edges, skipping any non-selectable headers)
    let first_selectable = if entry_count == 0 {
        0
    } else {
        let mut s = 0usize;
        while is_non_sel(s) && s + 1 < entry_count {
            s += 1;
        }
        if is_non_sel(s) { 0 } else { s }
    };
    let last_selectable = if entry_count == 0 {
        0
    } else {
        let mut s = entry_count - 1;
        while is_non_sel(s) && s > 0 {
            s -= 1;
        }
        if is_non_sel(s) { entry_count - 1 } else { s }
    };

    if let Event::Mouse(mouse) = ev
        && let Some(ref hit) = state.hit_areas
    {
        let pos = ratatui::layout::Position::new(mouse.column, mouse.row);
        match mouse.kind {
            MouseEventKind::Down(crossterm::event::MouseButton::Left) => {
                if hit.close_button.contains(pos) {
                    return PickerOutcome::Closed;
                }
                if hit.search_bar.contains(pos) {
                    state.search_active = true;
                    state.tabs_focused = false;
                    state.selection_hidden = true;
                    return PickerOutcome::Changed;
                }
                // Tab click.
                for (i, tab_rect) in hit.tab_rects.iter().enumerate() {
                    if let Some(rect) = tab_rect
                        && rect.contains(pos)
                        && i != config.active_tab
                    {
                        return PickerOutcome::TabChanged(i);
                    }
                }
                // Filter click.
                if let Some(filter_rect) = hit.filter_rect
                    && filter_rect.contains(pos)
                {
                    return PickerOutcome::FilterCycled;
                }
                for (i, rect) in hit.item_rects.iter().enumerate() {
                    if rect.contains(pos)
                        && let Some(&entry_idx) = hit.entry_indices.get(i)
                    {
                        state.tabs_focused = false;
                        if is_non_sel(entry_idx) && is_clickable_non_sel(entry_idx) {
                            return PickerOutcome::NonSelectableClick(entry_idx);
                        }
                        state.selected = entry_idx;
                        state.selection_hidden = false;
                        return PickerOutcome::Selected(entry_idx);
                    }
                }
                return PickerOutcome::Changed; // consume click
            }
            MouseEventKind::Moved => {
                let mut changed = false;
                let on_close = hit.close_button.contains(pos);
                if on_close != state.close_hovered {
                    state.close_hovered = on_close;
                    changed = true;
                }
                // Filter hover.
                if let Some(filter_area) = state.filter_area {
                    let on_filter = filter_area.contains(pos);
                    if on_filter != state.filter_hovered {
                        state.filter_hovered = on_filter;
                        changed = true;
                    }
                }
                // Row hover.
                let mut on_item = None;
                for (vis_idx, rect) in hit.item_rects.iter().enumerate() {
                    if rect.contains(pos) {
                        let entry_idx = hit.entry_indices.get(vis_idx).copied().unwrap_or(vis_idx);
                        on_item = Some(entry_idx);
                        break;
                    }
                }
                if on_item != state.hovered {
                    state.hovered = on_item;
                    if let Some(idx) = on_item
                        && !is_non_sel(idx)
                    {
                        state.selected = idx;
                        state.tabs_focused = false;
                        state.selection_hidden = false;
                    }
                    changed = true;
                }
                return if changed {
                    PickerOutcome::Changed
                } else {
                    PickerOutcome::Unchanged
                };
            }
            MouseEventKind::ScrollDown => {
                let current = state.scroll_offset.unwrap_or(0);
                state.scroll_offset = Some(current + 3);
                state.hovered = None;
                return PickerOutcome::Changed;
            }
            MouseEventKind::ScrollUp => {
                let current = state.scroll_offset.unwrap_or(0);
                state.scroll_offset = Some(current.saturating_sub(3));
                state.hovered = None;
                return PickerOutcome::Changed;
            }
            _ => return PickerOutcome::Changed,
        }
    }

    fn finish_query_edit(
        state: &mut PickerState,
        outcome: LineEditOutcome,
    ) -> Option<PickerOutcome> {
        match outcome {
            LineEditOutcome::Unhandled => None,
            LineEditOutcome::HandledNoChange | LineEditOutcome::CursorChanged => {
                Some(PickerOutcome::Changed)
            }
            LineEditOutcome::TextChanged => {
                state.selected = 0;
                state.selection_hidden = false;
                state.scroll_offset = None;
                state.tabs_focused = false;
                state.expanded.clear();
                Some(PickerOutcome::QueryChanged)
            }
        }
    }

    fn is_plain_query_character(key: &KeyEvent) -> bool {
        matches!(key.code, KeyCode::Char(_))
            && (key.modifiers.is_empty() || key.modifiers == crossterm::event::KeyModifiers::SHIFT)
    }

    fn is_legacy_alt_word_key(key: &KeyEvent) -> bool {
        matches!(key.code, KeyCode::Char('b' | 'f'))
            && key.modifiers == crossterm::event::KeyModifiers::ALT
    }

    fn handle_paste(
        state: &mut PickerState,
        text: impl AsRef<str>,
        config: &PickerConfig<'_>,
    ) -> PickerOutcome {
        // vim_normal_first: printables don't type until search is entered, so a paste while in nav mode is ignored
        if config.vim_normal_first && !state.search_active {
            return PickerOutcome::Unchanged;
        }
        let outcome = state.paste_query(text.as_ref());
        if outcome == LineEditOutcome::TextChanged && config.show_search_hint {
            state.search_active = true;
        }
        finish_query_edit(state, outcome).unwrap_or(PickerOutcome::Unchanged)
    }

    if let Event::Key(key) = ev {
        if key.kind == KeyEventKind::Release {
            return PickerOutcome::Unchanged;
        }

        // Search mode (currently active)
        // Also reachable for vim_normal_first pickers without a search hint, so typing/Esc/Backspace work once search is entered via `i`/`/`
        if (config.show_search_hint || config.vim_normal_first) && state.search_active {
            if key.code == KeyCode::Esc {
                let query_changed = config.vim_normal_first && !state.query().is_empty();
                state.search_active = false;
                state.selection_hidden = false;
                // vim_normal_first: Esc leaves search for nav mode and clears the query in one step (mirrors scrollback vim-mode)
                if config.vim_normal_first {
                    state.clear_query();
                }
                return if query_changed {
                    PickerOutcome::QueryChanged
                } else {
                    PickerOutcome::Changed
                };
            }
            if let Some(tabs) = config.tabs {
                let tab_count = tabs.len();
                if tab_count > 1 {
                    let shift = key
                        .modifiers
                        .contains(crossterm::event::KeyModifiers::SHIFT);
                    if key.code == KeyCode::Tab && !shift {
                        return PickerOutcome::TabChanged((config.active_tab + 1) % tab_count);
                    }
                    if key.code == KeyCode::BackTab || (key.code == KeyCode::Tab && shift) {
                        return PickerOutcome::TabChanged(
                            (config.active_tab + tab_count - 1) % tab_count,
                        );
                    }
                }
            }
            // Up/Down/Enter exit search mode, then (for arrows) navigate to the adjacent "edge" item to support cycling between search and list
            if key.code == KeyCode::Up || key.code == KeyCode::Down || key.code == KeyCode::Enter {
                state.search_active = false;
                state.selection_hidden = false;
                if entry_count > 0 {
                    state.selected = state.selected.min(entry_count - 1);
                }
                if key.code == KeyCode::Up || key.code == KeyCode::Down {
                    if key.code == KeyCode::Down {
                        if entry_count > 0 {
                            state.selected = first_selectable;
                        }
                    } else {
                        // Up from search: if tabs configured, move focus to the tab bar region so Left/Right can cycle tabs
                        if config.tabs.is_some() {
                            state.tabs_focused = true;
                        } else if entry_count > 0 {
                            state.selected = last_selectable;
                        }
                    }
                    state.hovered = None;
                    state.scroll_offset = None;
                    return PickerOutcome::Changed;
                }
            }
            if config.expandable && state.query().is_empty() {
                if key.code == KeyCode::Right {
                    return PickerOutcome::Expand(state.selected);
                }
                if key.code == KeyCode::Left {
                    return PickerOutcome::Collapse(state.selected);
                }
            }
            if key.code != KeyCode::Enter {
                let outcome = state.edit_query(key);
                if let Some(outcome) = finish_query_edit(state, outcome) {
                    return outcome;
                }
                return PickerOutcome::Unchanged;
            }
        }

        // j/k alias to Down/Up for nav when a search hint is shown (hint mode) or under vim_normal_first (always-active pickers included)
        let jk_navigates = config.show_search_hint || config.vim_normal_first;

        // When the tabs region is focused (reached by Up from search or the bottom of the list when tabs
        // are configured), boundary Down/Up and Enter move focus back into search/content here.
        if state.tabs_focused {
            let is_down_j = jk_navigates
                && !state.search_active
                && key.code == KeyCode::Char('j')
                && key.modifiers.is_empty();
            let is_down = key.code == KeyCode::Down || is_down_j;
            if is_down {
                state.tabs_focused = false;
                // Down from the tabs region goes to search, completing the arrow cycle (list bottom, tabs, search, list top)
                // Under vim_normal_first nav never opens search, so j/Down from the tabs region moves into the list instead
                if config.show_search_hint && !config.vim_normal_first {
                    state.search_active = true;
                    state.selection_hidden = true;
                } else if entry_count > 0 {
                    state.selected = first_selectable;
                    state.selection_hidden = false;
                }
                state.hovered = None;
                state.scroll_offset = None;
                return PickerOutcome::Changed;
            }

            let is_up_k = jk_navigates
                && !state.search_active
                && key.code == KeyCode::Char('k')
                && key.modifiers.is_empty();
            let is_up = key.code == KeyCode::Up || is_up_k;
            if is_up {
                state.tabs_focused = false;
                // Wrap "up" from tabs to the bottom of the list (if any).
                if entry_count > 0 {
                    state.selected = last_selectable;
                }
                state.selection_hidden = false;
                state.hovered = None;
                state.scroll_offset = None;
                return PickerOutcome::Changed;
            }

            if key.code == KeyCode::Enter {
                // "Activating" the tab bar does nothing special; drop the focus and return to content
                state.tabs_focused = false;
                return PickerOutcome::Changed;
            }
        }

        // Ctrl+F: toggle mode.
        if key.code == KeyCode::Char('f')
            && key
                .modifiers
                .contains(crossterm::event::KeyModifiers::CONTROL)
        {
            state.mode = state.mode.clone().toggle();
            return PickerOutcome::Changed;
        }

        // Esc.
        if key.code == KeyCode::Esc {
            if config.esc_clears_query && !state.query().is_empty() {
                state.clear_query();
                state.tabs_focused = false;
                return PickerOutcome::QueryChanged;
            }
            state.tabs_focused = false;
            return PickerOutcome::Closed;
        }

        // Enter.
        if key.code == KeyCode::Enter {
            if entry_count > 0 && !is_non_sel(state.selected) {
                return PickerOutcome::Selected(state.selected);
            }
            if entry_count == 0 && !state.query().is_empty() {
                return PickerOutcome::SubmitQuery;
            }
            return PickerOutcome::Changed;
        }

        // Navigation: Down (and j in hint or vim_normal_first mode)
        let is_down_j = jk_navigates
            && !state.search_active
            && key.code == KeyCode::Char('j')
            && key.modifiers.is_empty();
        let is_down = key.code == KeyCode::Down || is_down_j;
        if is_down {
            let at_bottom = entry_count == 0 || state.selected == last_selectable;

            // Under vim_normal_first, j/Down clamp at the list bottom (the field doc promises only `i`/`/` open search; never auto-jump to tabs)
            if at_bottom && !state.search_active && !config.vim_normal_first {
                // With a tab bar, Down from the last list item moves focus to the tabs region instead of the search bar
                // There Left/Right can cycle tabs
                if config.tabs.is_some() {
                    state.tabs_focused = true;
                    state.search_active = false;
                    state.hovered = None;
                    state.scroll_offset = None;
                    return PickerOutcome::Changed;
                }
                if config.show_search_hint {
                    state.search_active = true;
                    state.selection_hidden = true;
                    state.hovered = None;
                    state.scroll_offset = None;
                    return PickerOutcome::Changed;
                }
            }

            if entry_count == 0 {
                return PickerOutcome::Changed;
            }

            let mut new_sel = (state.selected + 1).min(entry_count - 1);
            while is_non_sel(new_sel) && new_sel < entry_count - 1 {
                new_sel += 1;
            }
            if is_non_sel(new_sel) {
                new_sel = state.selected;
            }
            state.selected = new_sel;
            state.selection_hidden = false;
            state.hovered = None;
            state.scroll_offset = None;
            return PickerOutcome::Changed;
        }

        // Navigation: Up (and k in hint or vim_normal_first mode)
        let is_up_k = jk_navigates
            && !state.search_active
            && key.code == KeyCode::Char('k')
            && key.modifiers.is_empty();
        let is_up = key.code == KeyCode::Up || is_up_k;
        if is_up {
            let at_top = entry_count == 0 || state.selected == first_selectable;

            // Under vim_normal_first, k/Up clamp at the list top (only `i`/`/` open search)
            if at_top && config.show_search_hint && !state.search_active && !config.vim_normal_first
            {
                state.search_active = true;
                state.selection_hidden = true;
                state.hovered = None;
                state.scroll_offset = None;
                return PickerOutcome::Changed;
            }

            if entry_count == 0 {
                return PickerOutcome::Changed;
            }

            let mut new_sel = state.selected.saturating_sub(1);
            while is_non_sel(new_sel) && new_sel > 0 {
                new_sel = new_sel.saturating_sub(1);
            }
            if is_non_sel(new_sel) {
                new_sel = state.selected;
            }
            state.selected = new_sel;
            state.selection_hidden = false;
            state.hovered = None;
            state.scroll_offset = None;
            return PickerOutcome::Changed;
        }

        // Only when not in search mode.
        if !state.search_active {
            for &(action_char, _) in config.action_keys {
                if key.code == KeyCode::Char(action_char) && key.modifiers.is_empty() {
                    return PickerOutcome::Action(action_char);
                }
            }
        }

        // Expandable actions (y: copy, e/→: expand, E/←: collapse, space: toggle).
        if config.expandable && entry_count > 0 && !state.search_active && !state.tabs_focused {
            if key.code == KeyCode::Char('y') && key.modifiers.is_empty() {
                return PickerOutcome::Copy(state.selected);
            }
            if key.code == KeyCode::Char('e') && key.modifiers.is_empty() {
                return PickerOutcome::Expand(state.selected);
            }
            if key.code == KeyCode::Char('E') {
                return PickerOutcome::Collapse(state.selected);
            }
            // Outside search, arrows always act on the selected row; the retained query only filters which rows are visible
            if key.code == KeyCode::Right {
                return PickerOutcome::Expand(state.selected);
            }
            if key.code == KeyCode::Left {
                return PickerOutcome::Collapse(state.selected);
            }
            if key.code == KeyCode::Char(' ') && key.modifiers.is_empty() {
                // Space triggers the 'toggle' action if one is configured, otherwise falls through
                if config.action_keys.iter().any(|&(_, desc)| desc == "toggle") {
                    return PickerOutcome::Action(' ');
                }
            }
        }

        // Tab switching. Tab/Shift-Tab (and BackTab) always cycle tabs when configured (and not in
        // search).
        if let Some(tabs) = config.tabs {
            let tab_count = tabs.len();
            if tab_count > 1 && !state.search_active {
                // Dedicated L/R handling only when the tabs list itself is selected.
                if state.tabs_focused {
                    if key.code == KeyCode::Left || key.code == KeyCode::Char('h') {
                        return PickerOutcome::TabChanged(
                            (config.active_tab + tab_count - 1) % tab_count,
                        );
                    }
                    if key.code == KeyCode::Right || key.code == KeyCode::Char('l') {
                        return PickerOutcome::TabChanged((config.active_tab + 1) % tab_count);
                    }
                }
                let forward = key.code == KeyCode::Tab
                    && !key
                        .modifiers
                        .contains(crossterm::event::KeyModifiers::SHIFT);
                let backward = (key.code == KeyCode::Tab
                    && key
                        .modifiers
                        .contains(crossterm::event::KeyModifiers::SHIFT))
                    || key.code == KeyCode::BackTab;
                if forward {
                    return PickerOutcome::TabChanged((config.active_tab + 1) % tab_count);
                }
                if backward {
                    return PickerOutcome::TabChanged(
                        (config.active_tab + tab_count - 1) % tab_count,
                    );
                }
            }
        }

        // 'f' key (not in search mode) toggles the filter.
        if config.filter_label.is_some()
            && !state.search_active
            && key.code == KeyCode::Char('f')
            && key.modifiers.is_empty()
        {
            return PickerOutcome::FilterCycled;
        }
        // vim_normal_first opens the picker in nav mode; `/` or `i` is the only way into search (printable chars don't type until then)
        // Mirrors scrollback vim-mode
        // This intentionally shadows the hint `/` handler below under vim and also covers always-active pickers (no search hint)
        if config.vim_normal_first
            && !state.search_active
            && !config.disable_search
            && key.modifiers.is_empty()
            && matches!(key.code, KeyCode::Char('i') | KeyCode::Char('/'))
        {
            state.search_active = true;
            state.tabs_focused = false;
            return PickerOutcome::Changed;
        }
        if !config.show_search_hint && !config.disable_search && !config.vim_normal_first {
            if key.code == KeyCode::Char('/')
                && key.modifiers.is_empty()
                && state.query().is_empty()
                && !state.search_active
            {
                state.search_active = true;
                state.tabs_focused = false;
                return PickerOutcome::Changed;
            }
            let outcome = state.edit_query(key);
            if let Some(outcome) = finish_query_edit(state, outcome) {
                return outcome;
            }
        }
        // Hint-based search, not active.
        if config.show_search_hint && !state.search_active {
            if key.code == KeyCode::Char('/') && key.modifiers.is_empty() {
                state.search_active = true;
                state.tabs_focused = false;
                return PickerOutcome::Changed;
            }
            if !config.search_only_on_slash
                && !config.vim_normal_first
                && is_legacy_alt_word_key(key)
            {
                return PickerOutcome::Changed;
            }
            if !config.search_only_on_slash
                && !config.vim_normal_first
                && is_plain_query_character(key)
            {
                let outcome = state.edit_query(key);
                if outcome == LineEditOutcome::TextChanged {
                    state.search_active = true;
                    state.tabs_focused = false;
                }
                if let Some(outcome) = finish_query_edit(state, outcome) {
                    return outcome;
                }
            }
        }

        return PickerOutcome::Unchanged; // unhandled key, no state change
    }

    if let Event::Paste(text) = ev {
        return handle_paste(state, text, config);
    }

    if matches!(ev, crossterm::event::Event::Resize(_, _)) {
        return PickerOutcome::Changed;
    }

    PickerOutcome::Unchanged
}

pub struct BorderedFrame {
    /// Title row area (between top border and separator). Caller fills this.
    pub title_row: Rect,
    /// Content area (between separator and bottom border). Caller fills this.
    pub content: Rect,
}

/// Render a bordered panel with a title row separated from content. The caller is responsible for
/// rendering title and content into the returned rects. This function only draws the frame chrome.
/// Returns `None` if the area is too small (fewer than 5 rows or 10 cols).
pub fn render_bordered_frame(
    buf: &mut Buffer,
    area: Rect,
    border_color: ratatui::style::Color,
    bg: ratatui::style::Color,
) -> Option<BorderedFrame> {
    use ratatui::widgets::{Block, Borders, Clear, Widget};

    if area.height < 5 || area.width < 10 {
        return None;
    }

    let base_style = Style::default().fg(border_color).bg(bg);
    let border_style = Style::default().fg(border_color).bg(bg);

    // Clear area.
    Clear.render(area, buf);
    buf.set_style(area, Style::default().bg(bg));

    // Header block: top border and title row (no bottom border)
    let header_area = Rect {
        x: area.x,
        y: area.y,
        width: area.width,
        height: 2,
    };
    let header_block = Block::default()
        .borders(Borders::TOP | Borders::LEFT | Borders::RIGHT)
        .border_style(base_style);
    header_block.render(header_area, buf);

    let title_row = Rect {
        x: area.x + 1,
        y: area.y + 1,
        width: area.width.saturating_sub(2),
        height: 1,
    };

    // Content frame: all borders below the header.
    let content_area = Rect {
        x: area.x,
        y: area.y + 2,
        width: area.width,
        height: area.height.saturating_sub(2),
    };
    let content_block = Block::default()
        .borders(Borders::ALL)
        .border_style(border_style);
    let content = content_block.inner(content_area);
    content_block.render(content_area, buf);

    // Connect header to content frame with T-junctions.
    if let Some(cell) = buf.cell_mut((area.x, content_area.y)) {
        cell.set_char('\u{251c}');
        cell.set_style(border_style);
    }
    if let Some(cell) = buf.cell_mut((area.x + area.width.saturating_sub(1), content_area.y)) {
        cell.set_char('\u{2524}');
        cell.set_style(border_style);
    }

    if content.width == 0 || content.height == 0 {
        return None;
    }

    if super::terminal_caps::TerminalCaps::detect().ascii{
        for y in area.y..area.bottom(){for x in area.x..area.right(){
            if let Some(c)=buf.cell_mut((x,y)){
                let replacement=match c.symbol(){
                    "\u{2500}"=>Some('-'),"\u{2502}"=>Some('|'),
                    "\u{250c}"|"\u{2510}"|"\u{2514}"|"\u{2518}"|"\u{251c}"|"\u{2524}"=>Some('+'),_=>None
                };
                if let Some(ch)=replacement{c.set_char(ch);}
            }
        }}
    }
    Some(BorderedFrame { title_row, content })
}

/// Compute minimal scroll offset to keep `selected` visible in a window of `visible` items out of `total`.
pub fn compute_scroll_offset(
    selected: usize,
    total: usize,
    visible: usize,
    num_headers: usize,
) -> usize {
    let total_with_spacers = total.saturating_add(num_headers.saturating_sub(1));
    if total_with_spacers <= visible {
        0
    } else {
        // Center the selection, accounting for spacer rows before headers
        let centered = selected.saturating_sub(visible / 2);
        let max_scroll = total
            .saturating_add(num_headers.saturating_sub(1))
            .saturating_sub(visible);
        centered.min(max_scroll)
    }
}

