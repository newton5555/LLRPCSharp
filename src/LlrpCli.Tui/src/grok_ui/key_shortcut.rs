// Extracted from Grok input/key.rs (Apache-2.0).
use std::fmt;
use crossterm::event::{KeyCode,KeyEvent,KeyEventKind,KeyModifiers};
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub struct KeyShortcut {
    pub code: KeyCode,
    pub modifiers: KeyModifiers,
}

impl KeyShortcut {
    pub fn new(code: KeyCode, modifiers: KeyModifiers) -> Self {
        Self { code, modifiers }.normalize_case()
    }

    /// Simple key (no modifiers). Normalizes case.
    pub fn key(code: KeyCode) -> Self {
        Self::new(code, KeyModifiers::NONE)
    }

    /// Key with Ctrl modifier. Normalizes case.
    pub fn ctrl(code: KeyCode) -> Self {
        Self::new(code, KeyModifiers::CONTROL)
    }

    /// Normalize so Shift+lowercase and plain uppercase are the same shortcut.
    fn normalize_case(mut self) -> Self {
        let c = match self.code {
            KeyCode::Char(c) => c,
            _ => return self,
        };
        if c.is_ascii_uppercase() {
            self.modifiers.insert(KeyModifiers::SHIFT);
        } else if self.modifiers.contains(KeyModifiers::SHIFT) {
            self.code = KeyCode::Char(c.to_ascii_uppercase());
        }
        self
    }

    /// Normalizes the event's case before comparing, so both `Char('G') + NONE` and `Char('g') + SHIFT` match `key!('G')`.
    pub fn matches(&self, event: &KeyEvent) -> bool {
        if event.kind == KeyEventKind::Release {
            return false;
        }
        let normalized = Self::new(event.code, event.modifiers);
        self.code == normalized.code && self.modifiers == normalized.modifiers
    }

    /// Build a KeyEvent (Press) for tests.
    pub fn to_key_event(self) -> KeyEvent {
        KeyEvent::new(self.code, self.modifiers)
    }

    /// Display string for UI (shortcuts bar, etc.).
    pub fn display(&self) -> String {
        self.to_string()
    }

    /// Modifier prefix only (e.g. `"Ctrl+"`, `"Ctrl+Shift+"`), no key name.
    pub fn modifiers_prefix(&self) -> String {
        let mut s = String::new();
        let _ = self.write_modifiers_prefix(&mut s);
        s
    }

    /// Key name only (e.g. `"c"`, `"Enter"`, `"/"`), no modifier prefix.
    pub fn code_display(&self) -> String {
        let mut s = String::new();
        let _ = self.write_code_display(&mut s);
        s
    }

    fn write_modifiers_prefix(&self, f: &mut impl fmt::Write) -> fmt::Result {
        if self.modifiers.contains(KeyModifiers::SUPER) {
            f.write_str(if cfg!(target_os = "macos") {
                "Cmd+"
            } else {
                "Super+"
            })?;
        }
        if self.modifiers.contains(KeyModifiers::CONTROL) {
            f.write_str("Ctrl+")?;
        }
        if self.modifiers.contains(KeyModifiers::ALT) {
            f.write_str(if cfg!(target_os = "macos") {
                "Opt+"
            } else {
                "Alt+"
            })?;
        }
        if self.modifiers.contains(KeyModifiers::SHIFT) {
            f.write_str("Shift+")?;
        }
        Ok(())
    }

    fn write_code_display(&self, f: &mut impl fmt::Write) -> fmt::Result {
        match self.code {
            KeyCode::Char(' ') => f.write_str("Space"),
            KeyCode::Char(c) => write!(f, "{}", c.to_ascii_lowercase()),
            KeyCode::Enter => f.write_str("Enter"),
            KeyCode::Esc => f.write_str("Esc"),
            KeyCode::Tab => f.write_str("Tab"),
            KeyCode::BackTab => f.write_str("Shift+Tab"),
            KeyCode::Backspace => f.write_str("Bsp"),
            KeyCode::Delete => f.write_str("Del"),
            KeyCode::Up => f.write_str("↑"),
            KeyCode::Down => f.write_str("↓"),
            KeyCode::Left => f.write_str("←"),
            KeyCode::Right => f.write_str("→"),
            KeyCode::Home => f.write_str("Home"),
            KeyCode::End => f.write_str("End"),
            KeyCode::PageUp => f.write_str("PgUp"),
            KeyCode::PageDown => f.write_str("PgDn"),
            KeyCode::F(n) => write!(f, "F{n}"),
            other => write!(f, "{other:?}"),
        }
    }

    /// Cheatsheet form (`Ctrl+Q`), not the compact bar style. Shift is always shown.
    pub fn display_pretty(&self) -> String {
        let mut parts: Vec<String> = Vec::new();
        // SUPER first, spelled per-platform like Opt/Alt (Cmd on macOS).
        if self.modifiers.contains(KeyModifiers::SUPER) {
            parts.push(
                if cfg!(target_os = "macos") {
                    "Cmd"
                } else {
                    "Super"
                }
                .into(),
            );
        }
        if self.modifiers.contains(KeyModifiers::CONTROL) {
            parts.push("Ctrl".into());
        }
        if self.modifiers.contains(KeyModifiers::ALT) {
            parts.push(
                if cfg!(target_os = "macos") {
                    "Opt"
                } else {
                    "Alt"
                }
                .into(),
            );
        }
        let has_shift = self.modifiers.contains(KeyModifiers::SHIFT);
        if has_shift {
            parts.push("Shift".into());
        }
        // BackTab is Shift+Tab but doesn't carry SHIFT in modifiers, so inject "Shift" before the key name if not already present
        if self.code == KeyCode::BackTab && !has_shift {
            parts.push("Shift".into());
        }
        parts.push(match self.code {
            KeyCode::Char(' ') => "Space".into(),
            KeyCode::Char(c) => c.to_ascii_lowercase().to_string(),
            KeyCode::Enter => "Enter".into(),
            KeyCode::Esc => "Esc".into(),
            KeyCode::Tab | KeyCode::BackTab => "Tab".into(),
            KeyCode::Backspace => "Backspace".into(),
            KeyCode::Delete => "Delete".into(),
            KeyCode::Up => "\u{2191}".into(),
            KeyCode::Down => "\u{2193}".into(),
            KeyCode::Left => "\u{2190}".into(),
            KeyCode::Right => "\u{2192}".into(),
            KeyCode::Home => "Home".into(),
            KeyCode::End => "End".into(),
            KeyCode::PageUp => "Page Up".into(),
            KeyCode::PageDown => "Page Down".into(),
            KeyCode::F(n) => format!("F{n}"),
            _ => format!("{:?}", self.code),
        });
        parts.join("+")
    }

    /// Telemetry label: never localizes modifiers, uppercase letters so filters match exact strings.
    pub fn display_telemetry(&self) -> String {
        let mut parts: Vec<String> = Vec::new();
        if self.modifiers.contains(KeyModifiers::SUPER) {
            parts.push("Super".into());
        }
        if self.modifiers.contains(KeyModifiers::CONTROL) {
            parts.push("Ctrl".into());
        }
        if self.modifiers.contains(KeyModifiers::ALT) {
            parts.push("Alt".into());
        }
        let has_shift = self.modifiers.contains(KeyModifiers::SHIFT);
        if has_shift {
            parts.push("Shift".into());
        }
        if self.code == KeyCode::BackTab && !has_shift {
            parts.push("Shift".into());
        }
        parts.push(match self.code {
            KeyCode::Char(' ') => "Space".into(),
            KeyCode::Char(c) => c.to_ascii_uppercase().to_string(),
            KeyCode::Enter => "Enter".into(),
            KeyCode::Esc => "Esc".into(),
            KeyCode::Tab | KeyCode::BackTab => "Tab".into(),
            KeyCode::Backspace => "Backspace".into(),
            KeyCode::Delete => "Delete".into(),
            KeyCode::Up => "Up".into(),
            KeyCode::Down => "Down".into(),
            KeyCode::Left => "Left".into(),
            KeyCode::Right => "Right".into(),
            KeyCode::Home => "Home".into(),
            KeyCode::End => "End".into(),
            KeyCode::PageUp => "PageUp".into(),
            KeyCode::PageDown => "PageDown".into(),
            KeyCode::F(n) => format!("F{n}"),
            _ => format!("{:?}", self.code),
        });
        parts.join("+")
    }

    /// True iff this shortcut is a bare ASCII letter (no modifiers other than SHIFT).
    /// The vim-mode gate in `ActionRegistry::lookup_with_mode` uses this to suppress `When::ScrollbackFocused` bindings when vim mode is off.
    pub fn is_letter_or_shift_letter(&self) -> bool {
        let KeyCode::Char(c) = self.code else {
            return false;
        };
        if !c.is_ascii_alphabetic() {
            return false;
        }
        let mods = self.modifiers;
        mods.is_empty() || mods == KeyModifiers::SHIFT
    }
}

impl fmt::Display for KeyShortcut {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        self.write_modifiers_prefix(f)?;
        self.write_code_display(f)
    }
}

#[macro_export]
macro_rules! key {
    // Char literal: key!('c') or key!('c', CONTROL)
    ($char:literal $(, $($mod:ident)|+)? $(,)?) => {
        $crate::grok_ui::key_shortcut::KeyShortcut::new(
            ::crossterm::event::KeyCode::Char($char),
            ::crossterm::event::KeyModifiers::NONE
                $($(| ::crossterm::event::KeyModifiers::$mod)+)?,
        )
    };
    // Named key: key!(Enter) or key!(Enter, SHIFT)
    ($code:ident $(, $($mod:ident)|+)? $(,)?) => {
        $crate::grok_ui::key_shortcut::KeyShortcut::new(
            ::crossterm::event::KeyCode::$code,
            ::crossterm::event::KeyModifiers::NONE
                $($(| ::crossterm::event::KeyModifiers::$mod)+)?,
        )
    };
    // Function key: key!(F(5))
    ($code:ident ($($arg:tt)*) $(, $($mod:ident)|+)? $(,)?) => {
        $crate::grok_ui::key_shortcut::KeyShortcut::new(
            ::crossterm::event::KeyCode::$code($($arg)*),
            ::crossterm::event::KeyModifiers::NONE
                $($(| ::crossterm::event::KeyModifiers::$mod)+)?,
        )
    };
}

