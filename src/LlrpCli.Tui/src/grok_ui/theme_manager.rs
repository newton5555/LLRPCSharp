//! Original Grok palettes, theme names and quantization. Local environment adapter;
//! no OSC queries or global background changes. Windows appearance is read only.
use ratatui::style::Color;
use super::Theme;
#[derive(Debug,Clone,Copy,PartialEq,Eq,PartialOrd,Ord)]
pub enum ColorLevel{None,Basic,Ansi256,TrueColor}
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum ThemeKind {
    GrokNight = 0,
    GrokDay = 1,
    TokyoNight = 2,
    RosePineMoon = 3,
    OscuraMidnight = 5,
    /// Every bg is `Reset` so the terminal canvas shows through; legible on both polarities without appearance detection.
    /// Hidden and unparseable while `cache::terminal_theme_enabled()` is off.
    Terminal = 6,
    /// Follow system appearance. Disk stores `"auto"`; `cache::CURRENT` holds only the resolved concrete kind. Excluded from [`ALL`].
    Auto = 4,
}

impl ThemeKind{
    pub const ALL: &[ThemeKind] = &[
        ThemeKind::GrokNight,
        ThemeKind::GrokDay,
        ThemeKind::TokyoNight,
        ThemeKind::RosePineMoon,
        ThemeKind::OscuraMidnight,
        ThemeKind::Terminal,
    ];

    pub fn display_name(self) -> &'static str {
        match self {
            Self::GrokNight => "groknight",
            Self::TokyoNight => "tokyonight",
            Self::GrokDay => "grokday",
            Self::RosePineMoon => "rosepine-moon",
            Self::OscuraMidnight => "oscura-midnight",
            Self::Terminal => "terminal",
            Self::Auto => "auto",
        }
    }
    pub fn requires_truecolor(self) -> bool {
        match self {
            Self::GrokNight => false,
            Self::TokyoNight => true,
            Self::GrokDay => false,
            Self::RosePineMoon => true,
            Self::OscuraMidnight => true,
            // Reset plus named ANSI-16 entries only — nothing to quantize.
            Self::Terminal => false,
            // Auto is resolved to a concrete theme before rendering.
            Self::Auto => false,
        }
    }
    #[allow(dead_code)]
    pub fn is_terminal_native(self) -> bool {
        self == Self::Terminal
    }
    pub fn aliases(self) -> &'static [&'static str] {
        match self {
            Self::GrokNight => &["grok-night", "dark"],
            Self::TokyoNight => &["tokyo-night", "tokyo"],
            Self::GrokDay => &["grok-day", "light", "day"],
            Self::RosePineMoon => &["rosepine", "rose-pine", "rose-pine-moon"],
            Self::OscuraMidnight => &["oscura"],
            Self::Terminal => &["terminal-default", "transparent", "native"],
            Self::Auto => &["system"],
        }
    }
    pub fn from_name(name: &str) -> Option<Self> {
        let lower = name.to_lowercase();
        let kind = Self::ALL
            .iter()
            .chain(std::iter::once(&Self::Auto))
            .copied()
            .find(|kind| {
                kind.display_name() == lower || kind.aliases().contains(&lower.as_str())
            })?;
        Some(kind)
    }
    #[allow(dead_code)]
    pub fn is_auto(self) -> bool {
        self == Self::Auto
    }
 pub fn resolve(self,level:ColorLevel)->Theme{
     // Auto intentionally uses the terminal-native palette until system appearance probing is ported.
     let base=match self{
         Self::GrokNight=>Theme::groknight(),Self::GrokDay=>Theme::grokday(),
         Self::TokyoNight=>Theme::tokyonight(),Self::RosePineMoon=>Theme::rosepine_moon(),
         Self::OscuraMidnight=>Theme::oscura_midnight(),Self::Terminal|Self::Auto=>Theme::terminal(),
     };
     base.quantized(level)
 }
}
impl Theme{
    pub fn quantized(self, level: ColorLevel) -> Self {
        let q = |c: ratatui::style::Color| quantize_color(c, level);
        Self {
            bg_base: q(self.bg_base),
            bg_light: q(self.bg_light),
            bg_dark: q(self.bg_dark),
            bg_highlight: q(self.bg_highlight),
            bg_hover: q(self.bg_hover),
            bg_terminal: q(self.bg_terminal),

            accent_user: q(self.accent_user),
            accent_assistant: q(self.accent_assistant),
            accent_thinking: q(self.accent_thinking),
            accent_tool: q(self.accent_tool),
            accent_system: q(self.accent_system),
            accent_error: q(self.accent_error),
            accent_success: q(self.accent_success),
            accent_running: q(self.accent_running),
            accent_skill: q(self.accent_skill),

            text_primary: q(self.text_primary),
            text_secondary: q(self.text_secondary),

            gray_dim: q(self.gray_dim),
            gray: q(self.gray),
            gray_bright: q(self.gray_bright),

            command: q(self.command),
            path: q(self.path),
            running: q(self.running),
            warning: q(self.warning),

            fuzzy_accent: q(self.fuzzy_accent),

            accent_plan: q(self.accent_plan),

            accent_verify: q(self.accent_verify),

            accent_remember: q(self.accent_remember),

            selection_border: q(self.selection_border),
            hover_border: q(self.hover_border),
            prompt_border: q(self.prompt_border),
            prompt_border_active: q(self.prompt_border_active),

            accent_model: q(self.accent_model),

            scrollbar_bg: q(self.scrollbar_bg),
            scrollbar_fg: q(self.scrollbar_fg),

            diff_delete_bg: q(self.diff_delete_bg),
            diff_delete_fg: q(self.diff_delete_fg),
            diff_insert_bg: q(self.diff_insert_bg),
            diff_insert_fg: q(self.diff_insert_fg),
            diff_equal_fg: q(self.diff_equal_fg),
            diff_gutter_fg: q(self.diff_gutter_fg),

            bg_visual: q(self.bg_visual),

            paste_bg: q(self.paste_bg),
            paste_fg: q(self.paste_fg),
            paste_dim: q(self.paste_dim),

            md_heading_h1: q(self.md_heading_h1),
            md_heading_h1_mod: self.md_heading_h1_mod,
            md_heading_h2: q(self.md_heading_h2),
            md_heading_h2_mod: self.md_heading_h2_mod,
            md_heading_h3: q(self.md_heading_h3),
            md_heading_h3_mod: self.md_heading_h3_mod,
            md_heading_h4: q(self.md_heading_h4),
            md_heading_h4_mod: self.md_heading_h4_mod,
            md_heading_h5: q(self.md_heading_h5),
            md_heading_h5_mod: self.md_heading_h5_mod,
            md_heading_h6: q(self.md_heading_h6),
            md_heading_h6_mod: self.md_heading_h6_mod,
            md_code: q(self.md_code),
            md_task_checked: q(self.md_task_checked),
            md_task_unchecked: q(self.md_task_unchecked),
            md_muted: q(self.md_muted),
            md_code_bg: q(self.md_code_bg),
            md_text: q(self.md_text),
            link_fg: q(self.link_fg),
        }
    }
}
const CUBE_VALUES: [u8; 6] = [0, 95, 135, 175, 215, 255];

/// 0–15 xterm ANSI, 16–231 color cube, 232–255 grayscale. A customized terminal palette will differ.
pub fn indexed_to_rgb(index: u8) -> (u8, u8, u8) {
    match index {
        // Standard colors (0-7): common xterm defaults
        0 => (0, 0, 0),
        1 => (128, 0, 0),
        2 => (0, 128, 0),
        3 => (128, 128, 0),
        4 => (0, 0, 128),
        5 => (128, 0, 128),
        6 => (0, 128, 128),
        7 => (192, 192, 192),
        // Bright colors (8–15)
        8 => (128, 128, 128),
        9 => (255, 0, 0),
        10 => (0, 255, 0),
        11 => (255, 255, 0),
        12 => (0, 0, 255),
        13 => (255, 0, 255),
        14 => (0, 255, 255),
        15 => (255, 255, 255),
        // 6×6×6 color cube (16–231)
        16..=231 => {
            let n = index - 16;
            // n is 0..=215, so each cube axis is 0..=5.
            let Some(&r) = CUBE_VALUES.get((n / 36) as usize) else {
                return (0, 0, 0);
            };
            let Some(&g) = CUBE_VALUES.get(((n % 36) / 6) as usize) else {
                return (0, 0, 0);
            };
            let Some(&b) = CUBE_VALUES.get((n % 6) as usize) else {
                return (0, 0, 0);
            };
            (r, g, b)
        }
        // Grayscale ramp (232–255): value = 8 + (index − 232) × 10
        232..=255 => {
            let v = 8 + (index - 232) * 10;
            (v, v, v)
        }
    }
}

/// Nearest of the color cube and the grayscale ramp by squared Euclidean distance.
pub fn nearest_indexed(r: u8, g: u8, b: u8) -> u8 {
    // --- nearest in the 6×6×6 color cube (16–231) ---
    let ri = nearest_cube_channel(r);
    let gi = nearest_cube_channel(g);
    let bi = nearest_cube_channel(b);
    let cube_idx = 16 + 36 * ri as u16 + 6 * gi as u16 + bi as u16;
    let Some(&cube_r) = CUBE_VALUES.get(ri as usize) else {
        return 16;
    };
    let Some(&cube_g) = CUBE_VALUES.get(gi as usize) else {
        return 16;
    };
    let Some(&cube_b) = CUBE_VALUES.get(bi as usize) else {
        return 16;
    };
    let cube_dist = sq_dist(r, g, b, cube_r, cube_g, cube_b);

    // --- nearest in the grayscale ramp (232–255) ---
    // Ramp values: 8, 18, 28, …, 238  (24 entries)
    let lum = (r as u16 + g as u16 + b as u16) / 3;
    let gray_step = if lum <= 3 {
        0u8
    } else if lum >= 243 {
        23
    } else {
        ((lum as i16 - 8 + 5) / 10).clamp(0, 23) as u8
    };
    let gv = (8 + gray_step as u16 * 10) as u8;
    let gray_dist = sq_dist(r, g, b, gv, gv, gv);

    if gray_dist < cube_dist {
        232 + gray_step
    } else {
        cube_idx as u8
    }
}

/// Find the nearest index (0–5) into [`CUBE_VALUES`] for a single channel.
fn nearest_cube_channel(v: u8) -> u8 {
    let mut best = 0u8;
    let mut best_d = v.abs_diff(CUBE_VALUES[0]) as u16;
    for (i, &cube) in CUBE_VALUES.iter().enumerate().skip(1) {
        let d = v.abs_diff(cube) as u16;
        if d < best_d {
            best = i as u8;
            best_d = d;
        }
    }
    best
}

/// Squared Euclidean distance between two RGB colors.
fn sq_dist(r1: u8, g1: u8, b1: u8, r2: u8, g2: u8, b2: u8) -> u32 {
    let dr = r1 as i32 - r2 as i32;
    let dg = g1 as i32 - g2 as i32;
    let db = b1 as i32 - b2 as i32;
    (dr * dr + dg * dg + db * db) as u32
}


pub fn quantize_color(color: Color, level: ColorLevel) -> Color {
    match level {
        ColorLevel::TrueColor => color,
        ColorLevel::Ansi256 => match color {
            Color::Rgb(r, g, b) => Color::Indexed(nearest_indexed(r, g, b)),
            other => other,
        },
        ColorLevel::Basic => match color {
            Color::Rgb(r, g, b) => indexed_to_ansi16(nearest_indexed(r, g, b)),
            Color::Indexed(n) => indexed_to_ansi16(n),
            other => other,
        },
        ColorLevel::None => Color::Reset,
    }
}
fn indexed_to_ansi16(n: u8) -> Color {
    match n {
        // First 16 indices already *are* the ANSI 16 colors.
        0 => Color::Black,
        1 => Color::Red,
        2 => Color::Green,
        3 => Color::Yellow,
        4 => Color::Blue,
        5 => Color::Magenta,
        6 => Color::Cyan,
        7 => Color::White, // actually "silver" in most terminals
        8 => Color::DarkGray,
        9 => Color::LightRed,
        10 => Color::LightGreen,
        11 => Color::LightYellow,
        12 => Color::LightBlue,
        13 => Color::LightMagenta,
        14 => Color::LightCyan,
        15 => Color::White,
        // For 16–255, convert to RGB and find nearest ANSI 16 color.
        _ => {
            let (r, g, b) = indexed_to_rgb(n);
            rgb_to_ansi16(r, g, b)
        }
    }
}
fn rgb_to_ansi16(r: u8, g: u8, b: u8) -> Color {
    // Standard xterm ANSI 16 palette (same values used by indexed_to_rgb for 0–15).
    const PALETTE: [(u8, u8, u8, Color); 16] = [
        (0, 0, 0, Color::Black),
        (128, 0, 0, Color::Red),
        (0, 128, 0, Color::Green),
        (128, 128, 0, Color::Yellow),
        (0, 0, 128, Color::Blue),
        (128, 0, 128, Color::Magenta),
        (0, 128, 128, Color::Cyan),
        (192, 192, 192, Color::White),
        (128, 128, 128, Color::DarkGray),
        (255, 0, 0, Color::LightRed),
        (0, 255, 0, Color::LightGreen),
        (255, 255, 0, Color::LightYellow),
        (0, 0, 255, Color::LightBlue),
        (255, 0, 255, Color::LightMagenta),
        (0, 255, 255, Color::LightCyan),
        (255, 255, 255, Color::White), // index 15 = bright white
    ];

    let mut best = Color::White;
    let mut best_dist = u32::MAX;
    for &(pr, pg, pb, color) in &PALETTE {
        let dr = r as i32 - pr as i32;
        let dg = g as i32 - pg as i32;
        let db = b as i32 - pb as i32;
        let dist = (dr * dr + dg * dg + db * db) as u32;
        if dist < best_dist {
            best_dist = dist;
            best = color;
        }
    }
    best
}
#[derive(Debug,Clone,Copy)]
pub struct ThemeManager{pub kind:ThemeKind,pub level:ColorLevel}
impl ThemeManager{
    pub fn from_env()->Self{
        let env=|k:&str|std::env::var(k).ok();
        let level=detect(|k|env(k),cfg!(windows));
        let kind=if std::env::var_os("LLRP_TUI_TERMINAL_THEME").is_some(){ThemeKind::Terminal}
        else{env("LLRP_TUI_THEME").as_deref().and_then(ThemeKind::from_name).or_else(load_preference).unwrap_or(ThemeKind::GrokNight)};
        let kind=if kind.requires_truecolor()&&level<ColorLevel::TrueColor{ThemeKind::Terminal}else{kind};
        Self{kind,level}
    }
    pub fn theme(self)->Theme{self.preview(self.kind,None)}
    pub fn preview(self,kind:ThemeKind,appearance:Option<bool>)->Theme{
        let concrete=if kind==ThemeKind::Auto{match appearance{Some(true)=>ThemeKind::GrokDay,Some(false)=>ThemeKind::GrokNight,None=>ThemeKind::Terminal}}else{kind};
        concrete.resolve(self.level)
    }
    pub fn change(&mut self,name:&str)->Result<(),String>{
        let kind=ThemeKind::from_name(name).ok_or_else(||format!("Unknown theme: {name}"))?;
        if kind.requires_truecolor()&&self.level<ColorLevel::TrueColor{return Err(format!("{} requires truecolor",kind.display_name()));}
        self.kind=kind;Ok(())
    }
    #[allow(dead_code)]
    pub fn available(self)->String{
        ThemeKind::ALL.iter().filter(|k|!k.requires_truecolor()||self.level==ColorLevel::TrueColor).map(|k|k.display_name()).chain(std::iter::once("auto")).collect::<Vec<_>>().join(", ")
    }
}
// Config path isolated from SDK settings. Explicit test override never writes the real user profile.
fn preference_path()->Option<std::path::PathBuf>{
    if let Some(p)=std::env::var_os("LLRP_TUI_THEME_FILE"){return (!p.is_empty()).then(||p.into());}
    #[cfg(windows)]
    let base=std::env::var_os("LOCALAPPDATA").map(std::path::PathBuf::from);
    #[cfg(not(windows))]
    let base=std::env::var_os("XDG_CONFIG_HOME").map(std::path::PathBuf::from).or_else(||std::env::var_os("HOME").map(|p|std::path::PathBuf::from(p).join(".config")));
    base.map(|p|p.join("LLRPCSharp").join("tui-theme.txt"))
}
fn read_preference(path:&std::path::Path)->Option<ThemeKind>{
    use std::io::Read;
    let mut text=String::new();
    std::fs::File::open(path).ok()?.take(128).read_to_string(&mut text).ok()?;
    ThemeKind::from_name(text.trim())
}
fn load_preference()->Option<ThemeKind>{read_preference(&preference_path()?)}
fn write_preference(path:&std::path::Path,kind:ThemeKind)->std::io::Result<()>{
    use std::io::Write;
    let parent=path.parent().filter(|p|!p.as_os_str().is_empty()).unwrap_or(std::path::Path::new("."));
    std::fs::create_dir_all(parent)?;
    let nonce=std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap_or_default().as_nanos();
    let tmp=parent.join(format!(".llrp-theme-{}-{nonce}.tmp",std::process::id()));
    let mut f=std::fs::OpenOptions::new().write(true).create_new(true).open(&tmp)?;
    let result=(||{writeln!(f,"{}",kind.display_name())?;f.sync_all()?;drop(f);std::fs::rename(&tmp,path)})();
    if result.is_err(){let _=std::fs::remove_file(&tmp);}
    result
}
pub fn persist(kind:ThemeKind)->Result<(),String>{
    if let Some(p)=preference_path(){write_preference(&p,kind).map_err(|e|format!("Theme applied; save failed: {e}"))?;}
    Ok(())
}
fn env_appearance()->Option<bool>{
    for key in ["LLRP_TUI_APPEARANCE","GROK_APPEARANCE","LC_GROK_APPEARANCE"]{
        match std::env::var(key).ok().as_deref().map(str::trim).map(str::to_ascii_lowercase).as_deref(){
            Some("light"|"day")=>return Some(true),Some("dark"|"night")=>return Some(false),_=>{}
        }
    }
    let bg=std::env::var("COLORFGBG").ok()?.split(';').next_back()?.trim().parse::<u8>().ok()?;
    match bg{0..=6|8=>Some(false),7|9..=15=>Some(true),_=>None}
}
#[cfg(windows)]
fn desktop_appearance()->Option<bool>{
    use std::os::windows::process::CommandExt;
    let path=std::path::PathBuf::from(std::env::var_os("SystemRoot")?).join("System32").join("reg.exe");
    let out=std::process::Command::new(path).args(["query",r"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","/v","AppsUseLightTheme"]).creation_flags(0x08000000).output().ok()?;
    if !out.status.success(){return None;}
    let text=String::from_utf8_lossy(&out.stdout);
    match text.lines().find(|l|l.contains("AppsUseLightTheme"))?.split_whitespace().last()?{"0x0"=>Some(false),"0x1"=>Some(true),_=>None}
}
#[cfg(not(windows))]
fn desktop_appearance()->Option<bool>{None}
// Registry reads happen off the terminal event thread. No OSC query races with crossterm input.
pub fn appearance_updates()->std::sync::mpsc::Receiver<Option<bool>>{
    let(tx,rx)=std::sync::mpsc::sync_channel(1);
    std::thread::spawn(move||loop{
        let appearance=if std::env::var_os("LLRP_TUI_APPEARANCE").is_some(){env_appearance()}else{desktop_appearance().or_else(env_appearance)};
        if tx.send(appearance).is_err(){break;}
        std::thread::sleep(std::time::Duration::from_secs(3));
    });
    rx
}
fn detect(env:impl Fn(&str)->Option<String>,windows:bool)->ColorLevel{
    if env("NO_COLOR").is_some(){return ColorLevel::None;}
    if let Some(v)=env("LLRP_TUI_COLOR"){
        match v.to_ascii_lowercase().as_str(){
            "none"=>return ColorLevel::None,"basic"|"16"=>return ColorLevel::Basic,
            "256"=>return ColorLevel::Ansi256,"truecolor"|"24bit"=>return ColorLevel::TrueColor,_=>{}
        }
    }
    let term=env("TERM").unwrap_or_default().to_ascii_lowercase();
    let ct=env("COLORTERM").unwrap_or_default().to_ascii_lowercase();
    if term=="dumb"{return ColorLevel::None;}
    if windows||env("WT_SESSION").is_some()||matches!(ct.as_str(),"truecolor"|"24bit")||term.contains("direct"){return ColorLevel::TrueColor;}
    if term.contains("256color"){return ColorLevel::Ansi256;}
    ColorLevel::Basic
}
pub fn history_color(theme:&Theme,role:Color)->Color{
    // Native scrollback has the terminal canvas background, not the active panel palette.
    if role==Color::Red && theme.accent_error!=Color::Reset{Color::Red}else{Color::Reset}
}
#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn all_six_palettes_and_aliases(){
        assert_eq!(ThemeKind::ALL.len(),6);
        for k in ThemeKind::ALL{assert_eq!(ThemeKind::from_name(k.display_name()),Some(*k));let _=k.resolve(ColorLevel::TrueColor);}
        assert_eq!(ThemeKind::from_name("LIGHT"),Some(ThemeKind::GrokDay));
        assert_ne!(ThemeKind::GrokDay.resolve(ColorLevel::TrueColor).bg_base,ThemeKind::GrokNight.resolve(ColorLevel::TrueColor).bg_base);
    }
    #[test]fn preference_round_trip_and_atomic_replace(){
        let dir=std::env::temp_dir().join(format!("llrp-theme-test-{}-{}",std::process::id(),std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_nanos()));
        let path=dir.join("theme.txt");
        write_preference(&path,ThemeKind::GrokDay).unwrap();assert_eq!(read_preference(&path),Some(ThemeKind::GrokDay));
        write_preference(&path,ThemeKind::Auto).unwrap();assert_eq!(read_preference(&path),Some(ThemeKind::Auto));
        std::fs::write(&path,"bogus").unwrap();assert_eq!(read_preference(&path),None);
        std::fs::remove_dir_all(dir).unwrap();
    }
    #[test]fn auto_resolves_both_polarities(){
        let m=ThemeManager{kind:ThemeKind::Auto,level:ColorLevel::TrueColor};
        assert_eq!(m.preview(m.kind,Some(true)),Theme::grokday());
        assert_eq!(m.preview(m.kind,Some(false)),Theme::groknight());
        assert_eq!(m.preview(m.kind,None),Theme::terminal());
    }
    #[test]fn color_limits_and_auto_fallback(){
        let no=|k:&str|(k=="NO_COLOR").then(String::new);
        assert_eq!(detect(no,true),ColorLevel::None);
        let ansi=|k:&str|(k=="TERM").then(||"xterm-256color".into());
        assert_eq!(detect(ansi,false),ColorLevel::Ansi256);
        let mut m=ThemeManager{kind:ThemeKind::GrokNight,level:ColorLevel::Basic};
        assert!(m.change("tokyonight").is_err());assert!(m.change("light").is_ok());
        assert!(!matches!(m.theme().bg_base,Color::Rgb(..)|Color::Indexed(_)));
        assert_eq!(ThemeKind::Auto.resolve(ColorLevel::TrueColor),Theme::terminal());
        assert_eq!(ThemeKind::GrokNight.resolve(ColorLevel::None).text_primary,Color::Reset);
    }
}
