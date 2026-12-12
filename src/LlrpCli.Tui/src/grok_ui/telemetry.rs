//! Compact/expanded passive monitor. No transport or device requests.
use crate::{TagRow,grok_ui::{Theme,console_layout::{TelemetryStatus,status_text}}};
use ratatui::{buffer::Buffer,layout::{Rect,Constraint},style::{Style,Modifier},widgets::{Paragraph,Row,Table,Widget}};
// The frame's assigned areas are the source of truth for telemetry rendering.
pub(crate) fn draw_telemetry(buf:&mut Buffer,status_area:Rect,tags_area:Rect,theme:&Theme,stats:&str,sdk:bool,telemetry_status:Option<TelemetryStatus>,endpoint:&str,running_monitor:bool,diagnostic:bool,inventory_running:bool,tags:&[TagRow],expanded:bool){
    let table_height=tags_area.height;
    let mut status=status_text(stats,sdk,telemetry_status,endpoint,running_monitor,diagnostic,status_area.width as usize);
    use unicode_width::UnicodeWidthStr;
    if telemetry_status.is_some()&&expanded{
        let hint="F2 compact";
        if status.width()+3+hint.width()<=status_area.width as usize{status.push_str(" | ");status.push_str(hint);}
    }
    let status_style=if telemetry_status.is_some_and(TelemetryStatus::warning){Style::default().fg(theme.warning)}else if inventory_running{Style::default().fg(theme.accent_success)}else{theme.primary()};
    Paragraph::new(status).style(status_style).render(status_area,buf);
    if table_height>0 {
        let narrow=tags_area.width<54;
        let shown=tags.len().min(crate::MAX_TAG_ROWS).min(table_height.saturating_sub(1) as usize);
        let heading=if inventory_running{"EPC (sample)"}else{"EPC (last sample)"};
        let heading=if tags_area.width>=72{format!("{heading} {shown}/{}",tags.len())}else{heading.to_owned()};
        let epc_width=if narrow{tags_area.width.saturating_sub(11)}else{tags_area.width.saturating_sub(26)};
        let table_rows=tags.iter().take(crate::MAX_TAG_ROWS.min(table_height.saturating_sub(1) as usize)).map(|tag|{
            let epc=super::truncate_str(&tag.epc,epc_width as usize);
            if narrow{Row::new(vec![epc,tag.reads.to_string()])}else{
                Row::new(vec![epc,tag.antenna.map_or("-".into(),|v|v.to_string()),tag.reads.to_string(),tag.rssi.map_or("-".into(),|v|v.to_string())])
            }
        });
        let (headers,widths)=if narrow{(vec![heading.as_str(),"Reads"],vec![Constraint::Min(12),Constraint::Length(10)])}else{
            (vec![heading.as_str(),"Ant","Reads","RSSI"],vec![Constraint::Min(12),Constraint::Length(5),Constraint::Length(10),Constraint::Length(8)])
        };
        let table=Table::new(table_rows,widths).header(Row::new(headers).style(Style::default().fg(theme.text_secondary).add_modifier(Modifier::BOLD))).column_spacing(1);
        table.render(tags_area,buf);
    }
}


/// Bounded observations of Host-reported rate, not an independently
/// calculated read rate. Never interpolate across missing samples.
#[derive(Default)]
pub(crate) struct RateTrend{
    points:std::collections::VecDeque<(std::time::Instant,i64)>,
    last:Option<TelemetryStatus>,
}
impl RateTrend{
    const MAX:usize=60;
    pub fn reset(&mut self){self.points.clear();self.last=None;}
    pub fn observe(&mut self,t:TelemetryStatus,now:std::time::Instant){
        if self.last.is_none_or(|p|t.running&&!p.running||t.reads<p.reads){self.points.clear();}
        self.last=Some(t);
        if !t.running||t.rate<0{return;}
        if self.points.back().is_some_and(|(at,_)|now.saturating_duration_since(*at)<std::time::Duration::from_secs(1)){return;}
        self.points.push_back((now,t.rate));
        while self.points.len()>Self::MAX{self.points.pop_front();}
    }
    fn summary(&self,width:usize,ascii:bool)->String{
        if self.points.is_empty(){return "Rate trend: awaiting samples".into();}
        let prefix=if self.last.is_some_and(|t|t.running){"Rate trend"}else{"Last rate trend"};
        let max=self.points.iter().map(|(_,r)|*r).max().unwrap_or(0);
        let span=self.points.back().unwrap().0.saturating_duration_since(self.points.front().unwrap().0).as_secs();
        let steady=self.points.iter().all(|(_,r)|*r==max);
        let label=if steady{format!("{prefix} ({} samples / {span}s, steady {max}/s): ",self.points.len())}
            else{format!("{prefix} ({} samples / {span}s, max {max}/s): ",self.points.len())};
        let count=width.saturating_sub(label.len()).min(self.points.len());
        if steady{return super::truncate_str(&(label+&if ascii{"-"}else{"\u{2500}"}.repeat(count)),width);}
        let glyphs=if ascii{['.','1','2','3','4','5','6','7']}else{['\u{2581}','\u{2582}','\u{2583}','\u{2584}','\u{2585}','\u{2586}','\u{2587}','\u{2588}']};
        let graph=self.points.iter().skip(self.points.len()-count).map(|(_,rate)|{
            let i=if max==0{0}else{((*rate as u128*7)/(max as u128)) as usize};
            glyphs[i.min(7)]
        }).collect::<String>();
        super::truncate_str(&(label+&graph),width)
    }
}
/// No transport handle. All actions operate on the retained sample only.
#[derive(Clone,Copy,Default,PartialEq,Eq)]
enum Sort {#[default] Reads,Rssi,Epc}
impl Sort{
    fn next(self)->Self{match self{Self::Reads=>Self::Rssi,Self::Rssi=>Self::Epc,Self::Epc=>Self::Reads}}
    fn label(self)->&'static str{match self{Self::Reads=>"Reads",Self::Rssi=>"RSSI",Self::Epc=>"EPC"}}
}
#[derive(Debug,PartialEq,Eq)]
pub(crate) enum MonitorAction{Stay,Close,Copy(String),Draft(String)}
#[derive(Clone,Copy,Default,Debug,PartialEq,Eq)]
enum DashboardTab{#[default] Overview,Tags}
impl DashboardTab{
    fn next(self,_back:bool)->Self{match self{Self::Overview=>Self::Tags,Self::Tags=>Self::Overview}}
    fn label(self)->&'static str{
        use crate::locale::{tr,Key};
        tr(match self{Self::Overview=>Key::OverviewTab,Self::Tags=>Key::TagsTab})
    }
}
#[derive(Default)]
pub(crate) struct LiveMonitor{
    tab:DashboardTab,
    diagnostics:bool,
    diagnostic_direct:bool,
    event_filter:String,
    event_edit:Option<String>,
    event_notice:Option<&'static str>,
    diagnostic_view:super::diagnostic_browser::Browser,
    offset:usize,
    visible:usize,
    selected:Option<String>,
    painted:Option<String>,
    full_epc_visible:bool,
    filter:String,
    editing:Option<String>,
    sort:Sort,
    notice:Option<&'static str>,
}
/// Read-only session state supplied by ReaderConsole, not device queries.
pub(crate) struct DashboardContext<'a>{
    pub sdk:bool,pub ready:bool,pub endpoint:&'a str,pub status:Option<TelemetryStatus>,
    pub inventory_running:bool,pub pending:usize,pub frames:bool,pub diagnostic:bool,
    pub tags:&'a [TagRow],pub trend:&'a RateTrend,pub ascii:bool,
    pub diagnostic_log:&'a super::output_log::OutputLog,
}
impl LiveMonitor{
    pub fn new_dashboard(tags_first:bool)->Self{
        Self{tab:if tags_first{DashboardTab::Tags}else{DashboardTab::Overview},..Self::default()}
    }
    pub fn new_diagnostics()->Self{Self{diagnostics:true,diagnostic_direct:true,..Self::default()}}
    pub fn is_diagnostics(&self)->bool{self.diagnostics}
    pub fn diagnostic_scroll(&mut self,delta:isize){if self.diagnostics{self.diagnostic_view.scroll(delta);}}
    pub fn dashboard_key(&mut self,key:crossterm::event::KeyEvent,tags:&[TagRow],usable:bool)->MonitorAction{
        use crossterm::event::{KeyCode,KeyModifiers,KeyEventKind};
        if key.kind==KeyEventKind::Release{return MonitorAction::Stay;}
        if key.modifiers.is_empty()&&matches!(key.code,KeyCode::F(2)|KeyCode::F(5)){return MonitorAction::Close;}
        if self.diagnostics{
            if !usable{self.diagnostic_view.invalidate();}
            self.event_notice=None;
            if let Some(query)=&mut self.event_edit{
                match key.code{
                    KeyCode::Esc=>self.event_edit=None,
                    KeyCode::Enter=>{
                        self.event_filter=self.event_edit.take().unwrap();
                        self.diagnostic_view=Default::default();
                        self.event_notice=None;
                    },
                    KeyCode::Backspace=>{query.pop();},
                    KeyCode::Char(c) if !c.is_control()&&query.len()+c.len_utf8()<=96=>query.push(c),
                    _=>{}
                }
                return MonitorAction::Stay;
            }
            if key.modifiers.is_empty(){
                match key.code{
                    KeyCode::Esc=>{
                        if self.diagnostic_view.in_detail(){self.diagnostic_view.close_detail();return MonitorAction::Stay;}
                        if self.diagnostic_direct{return MonitorAction::Close;}
                        self.diagnostics=false;self.invalidate();
                    },
                    KeyCode::Char('/') if usable&&!self.diagnostic_view.in_detail()=>self.event_edit=Some(self.event_filter.clone()),
                    KeyCode::Enter if usable=>self.diagnostic_view.open_detail(),
                    KeyCode::Char('y') if usable=>{
                        self.event_notice=Some(match self.diagnostic_view.copy_text(){
                            Some(text) if super::block_viewer::copy_system(text)=>"Selected line copied",
                            Some(_)=>"Clipboard unavailable",
                            None=>"No visible event",
                        });
                    },
                    KeyCode::PageUp if usable=>self.diagnostic_view.page(true),
                    KeyCode::PageDown if usable=>self.diagnostic_view.page(false),
                    KeyCode::Up if usable=>self.diagnostic_view.scroll(-1),
                    KeyCode::Down if usable=>self.diagnostic_view.scroll(1),
                    KeyCode::End if usable=>{if self.diagnostic_view.in_detail(){self.diagnostic_view.scroll(isize::MAX);}else{self.diagnostic_view.follow();}},
                    _=>{},
                }
            }
            return MonitorAction::Stay;
        }
        if self.tab==DashboardTab::Tags&&self.editing.is_some(){return self.key(key,tags,usable);}
        if usable&&key.code==KeyCode::Char('d')&&key.modifiers.is_empty(){
            self.diagnostics=true;self.diagnostic_direct=false;self.invalidate();return MonitorAction::Stay;
        }
        if usable&&matches!(key.code,KeyCode::Tab|KeyCode::BackTab)
            && (key.modifiers.is_empty()||key.modifiers==KeyModifiers::SHIFT){
            self.tab=self.tab.next(key.code==KeyCode::BackTab||key.modifiers==KeyModifiers::SHIFT);
            self.invalidate();return MonitorAction::Stay;
        }
        if self.tab==DashboardTab::Tags{return self.key(key,tags,usable);}
        if key.code==KeyCode::Esc&&key.modifiers.is_empty(){MonitorAction::Close}else{MonitorAction::Stay}
    }
    pub fn dashboard_paste(&mut self,text:&str,usable:bool){
        if usable&&self.diagnostics{
            if let Some(q)=self.event_edit.as_mut(){let room=96usize.saturating_sub(q.len());for c in text.chars().filter(|c|!c.is_control()){if c.len_utf8()>96usize.saturating_sub(q.len())||room==0{break;}q.push(c);}}
        }else if !self.diagnostics&&self.tab==DashboardTab::Tags{self.paste(text,usable);}
    }
    pub fn click_tab(&mut self,area:Rect,x:u16,y:u16){
        if self.diagnostics{
            if self.event_edit.is_none()&&area.contains((x,y).into()){self.diagnostic_view.click(y);}
            return;
        }
        if self.editing.is_some()||y!=area.y||!area.contains((x,y).into()){return;}
        use unicode_width::UnicodeWidthStr;
        let offset=usize::from(x-area.x);
        let mut start=0;
        for tab in [DashboardTab::Overview,DashboardTab::Tags]{
            let end=start+tab.label().width();
            if offset>=start&&offset<end{self.tab=tab;self.invalidate();return;}
            start=end;
        }
    }
    pub fn draw_dashboard(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme,ctx:DashboardContext<'_>){
        self.invalidate();
        if area.width<24||area.height<12{
            self.diagnostic_view.invalidate();
            Paragraph::new("Resize terminal | F2/Esc close").style(theme.muted()).render(area,buf);return;
        }
        let put=|buf:&mut Buffer,y:u16,s:&str,style:Style|{
            if y<area.bottom(){buf.set_stringn(area.x,y,s,area.width as usize,style);}
        };
        if self.diagnostics{
            self.draw_diagnostics(buf,area,theme,&ctx);
            return;
        }

        let mut x=area.x;
        use unicode_width::UnicodeWidthStr;
        for tab in [DashboardTab::Overview,DashboardTab::Tags]{
            let label=tab.label();
            let style=if self.tab==tab{theme.primary().patch(theme.list_selection()).add_modifier(Modifier::BOLD)}else{theme.muted()};
            buf.set_stringn(x,area.y,label,area.right().saturating_sub(x) as usize,style);
            x=x.saturating_add(label.width() as u16).min(area.right());
            if x>=area.right(){break;}
        }
        let sep=if ctx.ascii{"-"}else{"\u{2500}"};
        put(buf,area.y+1,&sep.repeat(area.width as usize),theme.muted());
        let body=Rect::new(area.x,area.y+2,area.width,area.height-2);
        if self.tab==DashboardTab::Tags{
            self.draw(buf,body,theme,ctx.sdk,ctx.endpoint,ctx.status,ctx.tags,ctx.trend,ctx.ascii);
        }else{
            let no_data="Not reported".to_owned();
            let mut fields:Vec<(&str,String)>=vec![];
            fields.push(("Mode",if ctx.sdk{"SDK"}else{"Simulation"}.into()));
            fields.push(("Reader",if ctx.sdk&&ctx.endpoint.is_empty(){"Disconnected".into()}else if ctx.sdk{ctx.endpoint.into()}else{"Simulation (no device access)".into()}));
            fields.push(("Inventory",if ctx.inventory_running{"Running"}else{"Idle"}.into()));
            fields.push(("Tracked EPCs",ctx.status.map_or_else(||no_data.clone(),|t|t.unique.to_string())));
            fields.push(("Total reads",ctx.status.map_or_else(||no_data.clone(),|t|t.reads.to_string())));
            fields.push(("Reads/s",ctx.status.map_or_else(||no_data.clone(),|t|t.rate.to_string())));
            fields.push(("Retained sample",ctx.status.map_or_else(||no_data.clone(),|t|t.sample.to_string())));
            // Keep a compact lossless table on short/narrow terminals.
            if body.width>=48&&body.height>=15{
                let status=if ctx.inventory_running{"Inventory running"}else{"Inventory idle"};
                put(buf,body.y+1,status,if ctx.inventory_running{theme.primary().fg(theme.accent_success).add_modifier(Modifier::BOLD)}else{theme.primary().add_modifier(Modifier::BOLD)});
                let metrics=[("Tracked EPCs",fields[3].1.as_str()),("Total reads",fields[4].1.as_str()),("Reads/s",fields[5].1.as_str())];
                let w=body.width/3;
                for (i,(label,value)) in metrics.iter().enumerate(){
                    let x=body.x+i as u16*w;
                    buf.set_stringn(x,body.y+3,*label,w.saturating_sub(1) as usize,theme.muted());
                    buf.set_stringn(x,body.y+4,*value,w.saturating_sub(1) as usize,theme.primary().add_modifier(Modifier::BOLD));
                }
                put(buf,body.y+6,&sep.repeat(body.width as usize),theme.muted());
                put(buf,body.y+7,"Session",theme.primary().add_modifier(Modifier::BOLD));
                let values=vec![
                    vec![fields[0].0.into(),fields[0].1.clone()],
                    vec![fields[1].0.into(),fields[1].1.clone()],
                    vec!["Frame observation".into(),if ctx.frames{"On"}else{"Off"}.into()],
                    vec![fields[6].0.into(),fields[6].1.clone()],
                ];
                let lines=super::cell_table::layout(&["Property".into(),"Value".into()],&values,body.width as usize,ctx.ascii);
                for (i,line) in lines.iter().take(body.height.saturating_sub(8) as usize).enumerate(){
                    line.paint(buf,Rect::new(body.x,body.y+8+i as u16,body.width,1),if line.heading{theme.primary().add_modifier(Modifier::BOLD)}else{theme.primary()});
                }
            }else{
                let values:Vec<_>=fields.into_iter().map(|(k,v)|vec![k.to_owned(),v]).collect();
                let lines=super::cell_table::layout(&["Session".into(),"Current value".into()],&values,body.width as usize,ctx.ascii);
                for (i,line) in lines.iter().take(body.height as usize).enumerate(){
                    let style=if line.heading{theme.primary().add_modifier(Modifier::BOLD)}else{theme.primary()};
                    line.paint(buf,Rect::new(body.x,body.y+i as u16,body.width,1),style);
                }
            }
        }
    }
    /// Separate full-screen view, sharing only observation state. Keep the
    /// event history separate from command results and bounded by OutputLog.
    fn draw_diagnostics(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme,ctx:&DashboardContext<'_>){
        let put=|buf:&mut Buffer,y:u16,s:&str,style:Style|{
            buf.set_stringn(area.x,y,s,area.width as usize,style);
        };
        let sep=if ctx.ascii{"-"}else{"\u{2500}"};
        put(buf,area.y,"Diagnostics",theme.primary().add_modifier(Modifier::BOLD));
        put(buf,area.y+1,&sep.repeat(area.width as usize),theme.muted());
        let fields=[
            ("Host",if ctx.ready{"Ready"}else{"Starting"}.to_owned()),
            ("Frame observation",if ctx.frames{"On"}else{"Off"}.to_owned()),
            ("Diagnostic active",if ctx.diagnostic{"Yes"}else{"No"}.to_owned()),
            ("Pending commands",ctx.pending.to_string()),
            ("Untracked EPCs",ctx.status.map_or_else(||"Not reported".into(),|v|v.untracked.to_string())),
            ("Dropped reports",ctx.status.map_or_else(||"Not reported".into(),|v|v.dropped.to_string())),
        ];
        let label_width=area.width.saturating_sub(8).min(22);
        for (i,(label,value)) in fields.iter().enumerate(){
            let y=area.y+2+i as u16;
            buf.set_stringn(area.x,y,*label,label_width as usize,theme.muted());
            let style=if i>=4&&value!="0"&&value!="Not reported"{theme.primary().fg(theme.warning)}else{theme.primary()};
            buf.set_stringn(area.x+label_width,y,value,area.width.saturating_sub(label_width) as usize,style);
        }
        let filtered;
        let events=if self.event_filter.is_empty(){ctx.diagnostic_log}else{
            filtered=ctx.diagnostic_log.matching(&self.event_filter);&filtered
        };
        let spacing=u16::from(area.height>=16);
        let heading=format!("Event stream | {} retained lines | UTC | filter: {}",events.len(),if self.event_filter.is_empty(){"all"}else{&self.event_filter});
        put(buf,area.y+8+spacing,&heading,theme.primary().add_modifier(Modifier::BOLD));
        let log=Rect::new(area.x,area.y+9+spacing,area.width,area.height.saturating_sub(10+spacing));
        self.diagnostic_view.invalidate();
        if events.len()==0&&!self.diagnostic_view.in_detail(){
            put(buf,log.y,if self.event_filter.is_empty(){"No diagnostic events received"}else{"No matching events"},theme.muted());
        }else{
            self.diagnostic_view.draw(events,buf,log,theme,ctx.ascii);
        }
        let hint=if let Some(q)=&self.event_edit{format!("Filter: {q}_ | Enter apply | Esc cancel")}
            else if let Some(msg)=self.event_notice{msg.to_owned()}
            else if self.diagnostic_view.in_detail(){"PgUp/PgDn scroll | y copy line | Esc back".into()}
            else{"Up/Down select | PgUp/PgDn | End latest | Enter detail | / filter | y copy | Esc back".into()};
        put(buf,area.bottom()-1,&hint,theme.muted());
    }
    fn rows<'a>(&self,tags:&'a [TagRow])->Vec<&'a TagRow>{
        let query=self.filter.to_ascii_uppercase();
        let mut rows=tags.iter().filter(|t|t.epc.to_ascii_uppercase().contains(&query)).collect::<Vec<_>>();
        rows.sort_by(|a,b|{
            let order=match self.sort{
                Sort::Reads=>b.reads.cmp(&a.reads),
                Sort::Rssi=>b.rssi.cmp(&a.rssi),
                Sort::Epc=>std::cmp::Ordering::Equal,
            };
            order.then_with(||a.epc.cmp(&b.epc))
        });
        rows
    }
    pub fn invalidate(&mut self){self.painted=None;self.full_epc_visible=false;}
    pub fn reset_epoch(&mut self){self.reset_selection();self.notice=Some("Inventory state changed; select EPC again");}
    pub fn observe(&mut self,tags:&[TagRow]){
        if self.selected.as_ref().is_some_and(|epc|!tags.iter().any(|t|&t.epc==epc)){
            self.selected=None;self.painted=None;self.notice=Some("Selected EPC left sample; select again");
        }
    }
    pub fn notice(&mut self,text:&'static str){self.notice=Some(text);}
    fn reset_selection(&mut self){self.selected=None;self.invalidate();self.offset=0;}
    pub fn key(&mut self,key:crossterm::event::KeyEvent,tags:&[TagRow],usable:bool)->MonitorAction{
        use crossterm::event::{KeyCode::*,KeyModifiers,KeyEventKind};
        use super::action_registry::{REGISTRY,ActionId as A,When};
        let action=REGISTRY.lookup(&key,When::Monitor);
        if key.kind==KeyEventKind::Release{return MonitorAction::Stay;}
        if action==Some(A::MonitorClose)&&matches!(key.code,F(2)|F(5)){return MonitorAction::Close;}
        if action==Some(A::MonitorClose)&&key.code==Esc{
            if let Some(old)=self.editing.take(){self.filter=old;self.reset_selection();return MonitorAction::Stay;}
            return MonitorAction::Close;
        }
        if !usable{return MonitorAction::Stay;}
        self.notice=None;
        if self.editing.is_some(){
            if key.modifiers==KeyModifiers::CONTROL{
                match key.code{
                    Char('h')=>{self.filter.pop();self.reset_selection();},
                    Char('u')=>{self.filter.clear();self.reset_selection();},
                    _=>{},
                }
                return MonitorAction::Stay;
            }
            if !key.modifiers.is_empty()&&key.modifiers!=KeyModifiers::SHIFT{return MonitorAction::Stay;}
            match key.code{
                Enter=>{self.editing=None;},
                Backspace|Char('\x7f')=>{self.filter.pop();self.reset_selection();},
                Char(c) if c.is_ascii_hexdigit()&&self.filter.len()<128=>{self.filter.push(c.to_ascii_uppercase());self.reset_selection();},
                _=>{},
            }
            return MonitorAction::Stay;
        }
        match action{
            Some(A::MonitorFilter)=>{self.editing=Some(self.filter.clone());self.reset_selection();return MonitorAction::Stay;},
            Some(A::MonitorSort)=>{self.sort=self.sort.next();self.painted=None;return MonitorAction::Stay;},
            Some(A::MonitorCopy|A::MonitorRead|A::MonitorTid|A::MonitorWrite) if key.kind==KeyEventKind::Press=>{
                let Some(epc)=self.selected.as_ref().filter(|s|self.painted.as_ref()==Some(*s)&&tags.iter().any(|t|&t.epc==*s))else{
                    self.notice=Some("Select a visible EPC first");return MonitorAction::Stay;
                };
                if action==Some(A::MonitorCopy){return MonitorAction::Copy(epc.clone());}
                if !self.full_epc_visible{self.notice=Some("EPC clipped; widen for draft");return MonitorAction::Stay;}
                if epc.is_empty()||epc.len()>1024||epc.len()%2!=0||!epc.bytes().all(|b|b.is_ascii_hexdigit()){
                    self.notice=Some("Sample EPC is not a valid hex selector");return MonitorAction::Stay;
                }
                let action=match action{Some(A::MonitorRead)=>"read",Some(A::MonitorTid)=>"read-tid",_=>"write"};
                return MonitorAction::Draft(format!("tag {action} epc:{epc} "));
            },
            Some(A::Up|A::Down|A::PageUp|A::PageDown|A::Top|A::Bottom)=>{
                let rows=self.rows(tags);
                if rows.is_empty(){self.reset_selection();return MonitorAction::Stay;}
                let old=self.selected.as_ref().and_then(|epc|rows.iter().position(|t|&t.epc==epc));
                let index=match key.code{
                    Home=>0,End=>rows.len()-1,
                    Up=>old.map_or(rows.len()-1,|i|i.saturating_sub(1)),
                    Down=>old.map_or(0,|i|i.saturating_add(1)),
                    PageUp=>old.map_or(0,|i|i.saturating_sub(self.visible.max(1))),
                    _=>old.map_or(0,|i|i.saturating_add(self.visible.max(1))),
                }.min(rows.len()-1);
                self.selected=Some(rows[index].epc.clone());self.painted=None;
            },
            _=>{},
        }
        MonitorAction::Stay
    }
    pub fn paste(&mut self,text:&str,usable:bool){
        if usable&&self.editing.is_some()&&text.chars().all(|c|c.is_ascii_hexdigit()){
            let room=128usize.saturating_sub(self.filter.len());
            self.filter.extend(text.chars().take(room).map(|c|c.to_ascii_uppercase()));self.reset_selection();
        }
    }
    pub fn draw(&mut self,buf:&mut Buffer,area:Rect,theme:&Theme,sdk:bool,endpoint:&str,status:Option<TelemetryStatus>,tags:&[TagRow],trend:&RateTrend,ascii:bool){
        self.visible=0;self.invalidate();
        if area.width<24||area.height<8{
            Paragraph::new("Resize terminal | F2/Esc close").style(theme.muted()).render(area,buf);
            return;
        }
        let width=area.width as usize;
        let put=|buf:&mut Buffer,y:u16,text:&str,style:Style|{
            buf.set_string(area.x,y,super::truncate_str(text,width),style);
        };
        put(buf,area.y,if status.is_some_and(|t|t.running){"Tags | live sample"}else{"Tags | last sample"},theme.primary().add_modifier(Modifier::BOLD));
        let summary=if status.is_some_and(TelemetryStatus::warning){
            status_text(if sdk{"SDK inventory idle"}else{"SIM inventory idle"},sdk,status,endpoint,false,false,width)
        }else if let Some(s)=status{format!("{} EPCs tracked | {} reads/s",s.unique,s.rate)}
        else{"Awaiting telemetry".into()};
        let style=if status.is_some_and(TelemetryStatus::warning){theme.primary().fg(theme.warning)}else if status.is_some_and(|t|t.running){theme.primary().fg(theme.accent_success)}else{theme.muted()};
        put(buf,area.y+1,&summary,style);
        put(buf,area.y+2,&trend.summary(width,ascii),theme.primary().fg(theme.running));

        self.observe(tags);
        let rows=self.rows(tags);
        let selected=self.selected.as_ref().and_then(|epc|rows.iter().position(|t|&t.epc==epc));
        // Reserve a proper header separator without reducing small viewport capacity.
        let header_rule=u16::from(area.height>=12);
        self.visible=area.height.saturating_sub(6+header_rule) as usize;
        if let Some(i)=selected{
            if i<self.offset{self.offset=i;}
            else if i>=self.offset+self.visible{self.offset=i+1-self.visible;}
        }
        self.offset=self.offset.min(rows.len().saturating_sub(self.visible));
        let end=self.offset.saturating_add(self.visible).min(rows.len());
        let filter=if self.filter.is_empty(){"all"}else{&self.filter};
        let query=if self.editing.is_some(){format!("Filter: {}_ | Enter apply | Esc restore",self.filter)}
            else{format!("{} of {} | retained sample only | sort {} | filter {filter}",rows.len(),tags.len(),self.sort.label())};
        put(buf,area.y+3,&query,theme.muted());
        let narrow=area.width<54;
        use unicode_width::UnicodeWidthStr;
        let extras=if narrow{11}else{28};
        let wanted=rows.iter().skip(self.offset).take(self.visible).map(|r|r.epc.width()).max().unwrap_or(0).saturating_add(2).max(12).min(u16::MAX as usize) as u16;
        let epc_column=wanted.min(area.width.saturating_sub(extras));
        let widths=if narrow{vec![epc_column as usize,10]}else{vec![epc_column as usize,5,12,8]};
        let header=if narrow{vec!["EPC".into(),"Reads".into()]}else{vec!["EPC".into(),"Ant".into(),"Reads".into(),"RSSI".into()]};
        let epc_width=epc_column.saturating_sub(2) as usize;
        let line_area=|y|Rect::new(area.x,y,area.width,1);
        super::cell_table::Line::fixed(&widths,&header).paint(buf,line_area(area.y+4),theme.primary().add_modifier(Modifier::BOLD));
        if header_rule>0{
            let rule=widths.iter().map(|w|if ascii{"-"}else{"\u{2500}"}.repeat(*w)).collect::<Vec<_>>().join(" ");
            put(buf,area.y+5,&rule,theme.muted());
        }
        for (i,t) in rows.iter().enumerate().skip(self.offset).take(self.visible){
            let active=selected==Some(i);
            let epc=format!("{}{}",if active{"> "}else{"  "},t.epc);
            let values=if narrow{vec![epc,t.reads.to_string()]}else{vec![epc,t.antenna.map_or("-".into(),|a|a.to_string()),t.reads.to_string(),t.rssi.map_or("-".into(),|r|r.to_string())]};
            let style=if active{theme.primary().patch(theme.list_selection()).add_modifier(Modifier::BOLD)}else{theme.primary()};
            let row=line_area(area.y+5+header_rule+(i-self.offset) as u16);
            buf.set_style(row,style);
            super::cell_table::Line::fixed(&widths,&values).paint(buf,row,style);
        }
        if let Some(i)=selected.filter(|i|*i>=self.offset&&*i<end){
            self.painted=Some(rows[i].epc.clone());
            self.full_epc_visible=rows[i].epc.width()<=epc_width;
        }
        if rows.is_empty(){put(buf,area.y+5+header_rule,if tags.is_empty(){"No sampled EPCs"}else{"No matching EPCs"},theme.muted());}
        let hint=if self.editing.is_some(){"Hex filter | Ctrl+U clear | Enter apply | Esc restore | F2 close"}
            else if sdk{"Up/Down select | / filter | s sort | y copy | r read | t TID | w write"}
            else{"Up/Down select | / filter | s sort | y copy"};
        let hint=if self.painted.is_some()&&!self.full_epc_visible&&self.editing.is_none(){"EPC clipped; widen for draft | y full copy | F2/Esc close"}else{hint};
        put(buf,area.bottom()-1,self.notice.unwrap_or(hint),theme.muted());
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn dashboard_tabs_isolate_tag_actions(){
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let key=|code|KeyEvent::new(code,KeyModifiers::NONE);
        let mut d=LiveMonitor::new_dashboard(false);
        assert_eq!(d.tab,DashboardTab::Overview);
        assert_eq!(d.dashboard_key(key(KeyCode::Char('w')),&[],true),MonitorAction::Stay);
        d.dashboard_key(key(KeyCode::Tab),&[],true);
        assert_eq!(d.tab,DashboardTab::Tags);
        d.dashboard_key(key(KeyCode::Char('d')),&[],true);
        assert!(d.diagnostics);
        assert_eq!(d.dashboard_key(key(KeyCode::Char('r')),&[],true),MonitorAction::Stay);
        assert_eq!(d.dashboard_key(key(KeyCode::Esc),&[],true),MonitorAction::Stay);
        assert!(!d.diagnostics);
        assert_eq!(d.tab,DashboardTab::Tags);
        let mut direct=LiveMonitor::new_diagnostics();
        assert_eq!(direct.dashboard_key(key(KeyCode::Esc),&[],true),MonitorAction::Close);
        assert_eq!(d.dashboard_key(key(KeyCode::F(2)),&[],true),MonitorAction::Close);
    }
    #[test]fn rate_trend_is_bounded_and_resets_between_runs(){
        use std::time::{Instant,Duration};
        let mut trend=RateTrend::default();
        let now=Instant::now();
        let mut t=TelemetryStatus{running:true,unique:1,reads:100,rate:12,sample:1,untracked:0,dropped:0};
        for i in 0..80{t.reads+=1;trend.observe(t,now+Duration::from_secs(i));}
        assert_eq!(trend.points.len(),60);
        trend.observe(t,now+Duration::from_millis(79500));
        assert_eq!(trend.points.back().unwrap().0,now+Duration::from_secs(79));
        t.running=false;trend.observe(t,now+Duration::from_secs(80));
        assert!(trend.summary(120,true).starts_with("Last rate trend"));
        t.running=true;trend.observe(t,now+Duration::from_secs(81));
        assert_eq!(trend.points.len(),1);
        t.reads=0;trend.observe(t,now+Duration::from_secs(82));
        assert_eq!(trend.points.len(),1);
        trend.reset();assert!(trend.points.is_empty());
    }
    #[test]fn monitor_scrolls_bounded_sample_and_warns_on_loss(){
        let area=Rect::new(0,0,100,10);
        let mut buf=Buffer::empty(area);
        let mut monitor=LiveMonitor::default();
        let t=TelemetryStatus{running:true,unique:100,reads:1000,rate:42,sample:8,untracked:3,dropped:1};
        let tags=(0..8).map(|i|TagRow{epc:format!("AABB{i:02X}"),antenna:Some(1),reads:i,rssi:Some(-60)}).collect::<Vec<_>>();
        let trend=RateTrend::default();
        monitor.draw(&mut buf,area,&Theme::groknight(),true,"reader",Some(t),&tags,&trend,true);
        assert_eq!(monitor.visible,4);
        monitor.key(crossterm::event::KeyEvent::new(crossterm::event::KeyCode::End,crossterm::event::KeyModifiers::NONE),&tags,true);
        monitor.draw(&mut buf,area,&Theme::groknight(),true,"reader",Some(t),&tags,&trend,true);
        assert_eq!(monitor.offset,4);
        let line=|y:u16|(0..100).map(|x|buf.cell((x,y)).unwrap().symbol()).collect::<String>();
        assert!(line(1).contains("untracked 3 / dropped 1"));
        assert!(line(5).contains("AABB03"));assert!(line(8).contains("AABB00"));
        let small=Rect::new(0,0,16,4);
        monitor.draw(&mut Buffer::empty(small),small,&Theme::groknight(),true,"",Some(t),&tags,&trend,true);
        assert_eq!(monitor.visible,0);
    }
    #[test]fn selection_identity_survives_sort_and_never_retargets(){
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let key=|code|KeyEvent::new(code,KeyModifiers::NONE);
        let mut m=LiveMonitor::default();
        let mut tags=vec![TagRow{epc:"AABB".into(),antenna:None,reads:9,rssi:Some(-70)},TagRow{epc:"CCDD".into(),antenna:None,reads:2,rssi:Some(-40)}];
        let area=Rect::new(0,0,100,10);let trend=RateTrend::default();let theme=Theme::groknight();
        let paint=|m:&mut LiveMonitor,tags:&[TagRow]|m.draw(&mut Buffer::empty(area),area,&theme,true,"reader",None,tags,&trend,true);
        m.key(key(KeyCode::Down),&tags,true);paint(&mut m,&tags);
        assert_eq!(m.key(key(KeyCode::Char('y')),&tags,true),MonitorAction::Copy("AABB".into()));
        tags[1].reads=20;
        m.key(key(KeyCode::Char('s')),&tags,true);
        assert_eq!(m.key(key(KeyCode::Char('w')),&tags,true),MonitorAction::Stay);
        paint(&mut m,&tags);
        assert_eq!(m.key(key(KeyCode::Char('t')),&tags,true),MonitorAction::Draft("tag read-tid epc:AABB ".into()));
        tags.remove(0);m.observe(&tags);paint(&mut m,&tags);
        assert_eq!(m.key(key(KeyCode::Char('w')),&tags,true),MonitorAction::Stay);
        assert!(m.selected.is_none());
    }
    #[test]fn filter_is_bounded_and_esc_restores_without_accepting_hidden_target(){
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let key=|code|KeyEvent::new(code,KeyModifiers::NONE);
        let mut m=LiveMonitor::default();
        m.key(key(KeyCode::Char('/')),&[],true);
        m.paste("AABB",true);
        assert_eq!(m.filter,"AABB");
        m.key(KeyEvent::new(KeyCode::Char('h'),KeyModifiers::CONTROL),&[],true);
        assert_eq!(m.filter,"AAB");
        m.key(KeyEvent::new(KeyCode::Char('u'),KeyModifiers::CONTROL),&[],true);
        assert!(m.filter.is_empty());
        m.paste(&"F".repeat(200),true);assert_eq!(m.filter.len(),128);
        assert_eq!(m.key(key(KeyCode::Esc),&[],false),MonitorAction::Stay);
        assert!(m.filter.is_empty());
        assert_eq!(m.key(key(KeyCode::Char('r')),&[],false),MonitorAction::Stay);
        assert_eq!(m.key(key(KeyCode::F(5)),&[],false),MonitorAction::Close);
    }
    #[test]fn clipped_epc_allows_full_copy_but_never_draft_and_epoch_clears_selection(){
        use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
        let key=|code|KeyEvent::new(code,KeyModifiers::NONE);
        let mut m=LiveMonitor::default();
        let epc="300833B2DDD901400000CAFE";
        let tags=vec![TagRow{epc:epc.into(),antenna:Some(1),reads:5,rssi:Some(-40)}];
        let trend=RateTrend::default();let theme=Theme::groknight();
        let paint=|m:&mut LiveMonitor,w|{let a=Rect::new(0,0,w,10);m.draw(&mut Buffer::empty(a),a,&theme,true,"reader",None,&tags,&trend,true);};
        paint(&mut m,32);m.key(key(KeyCode::Down),&tags,true);paint(&mut m,32);
        assert_eq!(m.key(key(KeyCode::Char('w')),&tags,true),MonitorAction::Stay);
        assert_eq!(m.key(key(KeyCode::Char('y')),&tags,true),MonitorAction::Copy(epc.into()));
        paint(&mut m,100);
        assert_eq!(m.key(key(KeyCode::Char('r')),&tags,true),MonitorAction::Draft(format!("tag read epc:{epc} ")));
        m.reset_epoch();paint(&mut m,100);
        assert_eq!(m.key(key(KeyCode::Char('t')),&tags,true),MonitorAction::Stay);
        assert!(m.selected.is_none());
    }
    #[test]fn compact_and_expanded_share_sample_and_preserve_loss(){
        let area=Rect::new(0,0,100,8);
        let mut buf=Buffer::empty(area);
        let t=TelemetryStatus{running:true,unique:100,reads:1000,rate:42,sample:6,untracked:3,dropped:1};
        let tags=(0..6).map(|i|TagRow{epc:format!("AABB{i:02X}"),antenna:Some(1),reads:i,rssi:Some(-60)}).collect::<Vec<_>>();
        draw_telemetry(&mut buf,Rect::new(0,0,100,1),Rect::default(),&Theme::groknight(),"",true,Some(t),"",false,false,true,&tags,false);
        let line=|b:&Buffer,y:u16|(0..100).map(|x|b.cell((x,y)).unwrap().symbol()).collect::<String>();
        assert!(line(&buf,0).contains("untracked 3 / dropped 1"));
        assert!(!line(&buf,1).contains("EPC (sample)"));
        draw_telemetry(&mut buf,Rect::new(0,0,100,1),Rect::new(0,1,100,6),&Theme::groknight(),"",true,Some(t),"",false,false,true,&tags,true);
        assert!(line(&buf,1).contains("EPC (sample) 5/6"));
        assert!(line(&buf,2).contains("AABB00"));
        assert!(line(&buf,6).contains("AABB04"));
        assert!(!line(&buf,7).contains("AABB05"));
    }
}
