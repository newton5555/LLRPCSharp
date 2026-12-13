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
        let heading=if inventory_running{msg!(SampleEpc)}else{msg!(LastEpc)};
        let heading=if tags_area.width>=72{format!("{heading} {shown}/{}",tags.len())}else{heading.to_owned()};
        let epc_width=if narrow{tags_area.width.saturating_sub(11)}else{tags_area.width.saturating_sub(26)};
        let table_rows=tags.iter().take(crate::MAX_TAG_ROWS.min(table_height.saturating_sub(1) as usize)).map(|tag|{
            let epc=super::truncate_str(&tag.epc,epc_width as usize);
            if narrow{Row::new(vec![epc,tag.reads.to_string()])}else{
                Row::new(vec![epc,tag.antenna.map_or("-".into(),|v|v.to_string()),tag.reads.to_string(),tag.rssi.map_or("-".into(),|v|v.to_string())])
            }
        });
        let (headers,widths)=if narrow{(vec![heading.as_str(),msg!(Reads)],vec![Constraint::Min(12),Constraint::Length(10)])}else{
            (vec![heading.as_str(),msg!(Ant),msg!(Reads),"RSSI"],vec![Constraint::Min(12),Constraint::Length(5),Constraint::Length(10),Constraint::Length(8)])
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
        if self.points.is_empty(){return msg!(AwaitTrend).into();}
        let prefix=if self.last.is_some_and(|t|t.running){msg!(Trend)}else{msg!(LastTrend)};
        let max=self.points.iter().map(|(_,r)|*r).max().unwrap_or(0);
        let span=self.points.back().unwrap().0.saturating_duration_since(self.points.front().unwrap().0).as_secs();
        let steady=self.points.iter().all(|(_,r)|*r==max);
        let label=if steady{msg!(TrendSteady,self.points.len(),prefix=prefix,span=span,max=max)}
            else{msg!(TrendMax,self.points.len(),prefix=prefix,span=span,max=max)};
        let count=width.saturating_sub(unicode_width::UnicodeWidthStr::width(label.as_str())).min(self.points.len());
        if steady{return super::truncate_str(&(label+&if ascii{"-"}else{"\u{2500}"}.repeat(count)),width);}
        let glyphs=if ascii{['.','1','2','3','4','5','6','7']}else{['\u{2581}','\u{2582}','\u{2583}','\u{2584}','\u{2585}','\u{2586}','\u{2587}','\u{2588}']};
        let graph=self.points.iter().skip(self.points.len()-count).map(|(_,rate)|{
            let i=if max==0{0}else{((*rate as u128*7)/(max as u128)) as usize};
            glyphs[i.min(7)]
        }).collect::<String>();
        super::truncate_str(&(label+&graph),width)
    }
}
/// No transport handle. Actions use the published inventory cut or legacy sample.
#[derive(Clone,Copy,Default,PartialEq,Eq)]
enum Sort {#[default] Reads,Rssi,Epc,Ant}
impl Sort{
    fn next(self)->Self{match self{Self::Reads=>Self::Rssi,Self::Rssi=>Self::Epc,Self::Epc|Self::Ant=>Self::Reads}}
    fn label(self)->&'static str{match self{Self::Reads=>msg!(Reads),Self::Rssi=>"RSSI",Self::Epc=>"EPC",Self::Ant=>msg!(Ant)}}
}
#[derive(Debug,PartialEq,Eq)]
pub(crate) enum MonitorAction{Capture(bool),Stay,Close,Copy(String),Export(super::table_copy::Format,String),Draft(String)}
#[derive(Clone,Copy,Default,Debug,PartialEq,Eq)]
enum DashboardTab{#[default] Overview,Tags}
impl DashboardTab{
    fn next(self,_back:bool)->Self{match self{Self::Overview=>Self::Tags,Self::Tags=>Self::Overview}}
    fn label(self)->&'static str{
        use crate::locale::{tr,Key};
        tr(match self{Self::Overview=>Key::OverviewTab,Self::Tags=>Key::TagsTab})
    }
}
mod tag_order;
use tag_order::{TagOrder,tag_values};

#[derive(Default)]
pub(crate) struct LiveMonitor{
    tab:DashboardTab,
    diagnostics:bool,
    diagnostic_direct:bool,
    event_filter:String,
    linked:Option<String>,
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
    reverse:bool,
    overview_offset:usize,
    overview_max:usize,
    detail:bool,
    detail_top:usize,
    detail_max:usize,
    detail_page:usize,
    last_click:Option<(String,std::time::Instant)>,
    headers:Vec<(Rect,Sort)>,
    records:Vec<(Rect,String)>,
    exports:Vec<(Rect,super::table_copy::Format)>,
    tag_revision:Option<(u64,u64)>,
    order:Option<std::rc::Rc<TagOrder>>,
    notice:Option<&'static str>,
}
/// Read-only session state supplied by ReaderConsole, not device queries.
pub(crate) struct DashboardContext<'a>{
    pub sdk:bool,pub ready:bool,pub endpoint:&'a str,pub status:Option<TelemetryStatus>,
    pub inventory_running:bool,pub pending:usize,pub frames:bool,pub diagnostic:bool,
    pub tag_revision:Option<(u64,u64)>,pub tags:&'a [TagRow],pub trend:&'a RateTrend,pub ascii:bool,
    pub capture:&'a crate::capture::Capture,
    pub diagnostic_log:&'a super::output_log::OutputLog,
}
impl LiveMonitor{
    pub fn filtered_tags(query:&str)->Option<Self>{
        if !crate::inventory_view::valid_epc_filter(query){return None;}
        let mut view=Self::new_dashboard(true);
        view.filter=query.to_ascii_uppercase();
        Some(view)
    }
    pub fn new_dashboard(tags_first:bool)->Self{
        Self{tab:if tags_first{DashboardTab::Tags}else{DashboardTab::Overview},..Self::default()}
    }
    pub fn new_diagnostics()->Self{Self{diagnostics:true,diagnostic_direct:true,..Self::default()}}
    pub fn receive_decoded(&mut self,view:crate::capture::Decoded){self.diagnostic_view.receive(view);}
    pub fn decode_request(&mut self)->Option<String>{self.diagnostic_view.request()}
    pub fn is_diagnostics(&self)->bool{self.diagnostics}
    pub fn scroll(&mut self,delta:isize,tags:&[TagRow]){
        if self.diagnostics{self.diagnostic_view.scroll(delta);}
        else if self.tab==DashboardTab::Overview{self.overview_offset=self.overview_offset.saturating_add_signed(delta).min(self.overview_max);}
        else if self.detail{
            self.notice=None;
            self.detail_top=self.detail_top.saturating_add_signed(delta).min(self.detail_max);
        }
        else if self.editing.is_none(){
            use crossterm::event::*;
            let code=if delta<0{KeyCode::Up}else{KeyCode::Down};
            self.key(KeyEvent::new(code,KeyModifiers::NONE),tags,true);
        }
    }
    pub fn footer(&self)->&'static str{
        if self.tab==DashboardTab::Tags{""}else if self.overview_max>0{msg!(OverviewKeys)}else{msg!(OverviewShort)}
    }
    pub fn tags_open(&self)->bool{self.tab==DashboardTab::Tags}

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
                        self.linked=None;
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
                        if self.linked.take().is_some(){self.diagnostic_view=Default::default();return MonitorAction::Stay;}
                        if self.diagnostic_direct{return MonitorAction::Close;}
                        self.diagnostics=false;self.invalidate();
                    },
                    KeyCode::Char(c @ ('c'|'x')) if usable&&key.kind==KeyEventKind::Press&&!self.diagnostic_view.in_detail()=>{
                        if c=='x'{self.diagnostic_view=Default::default();self.linked=None;}
                        return MonitorAction::Capture(c=='x');
                    },
                    KeyCode::Char('/') if usable&&!self.diagnostic_view.in_detail()=>self.event_edit=Some(self.event_filter.clone()),
                    KeyCode::Char('l') if usable&&key.kind==KeyEventKind::Press=>{
                        if self.linked.take().is_some(){
                            self.diagnostic_view=Default::default();
                        }else if let Some(link)=self.diagnostic_view.link(){
                            self.linked=Some(link);
                            self.diagnostic_view=Default::default();
                        }else{self.event_notice=Some(msg!(NoEventLink));}
                    },
                    KeyCode::Char('t') if usable&&key.kind==KeyEventKind::Press=>self.diagnostic_view.toggle_fields(),
                    KeyCode::Enter if usable&&!self.diagnostic_view.in_detail()=>self.diagnostic_view.open_detail(),
                    KeyCode::Char('y') if usable=>{
                        self.event_notice=Some(match self.diagnostic_view.copy_text(){
                            Some(text) if super::block_viewer::copy_system(text)=>msg!(LineCopied),
                            Some(_)=>msg!(Clipboard),
                            None=>msg!(EmptyEvent),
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
        if usable && self.tab==DashboardTab::Overview && key.modifiers.is_empty(){
            match key.code{KeyCode::Up=>self.scroll(-1,tags),KeyCode::Down=>self.scroll(1,tags),
                KeyCode::Home|KeyCode::PageUp=>self.overview_offset=0,KeyCode::End|KeyCode::PageDown=>self.overview_offset=self.overview_max,_=>{}}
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
    pub fn click(&mut self,area:Rect,x:u16,y:u16,tags:&[TagRow])->MonitorAction{
        if !self.diagnostics && self.tags_open() && self.editing.is_none() && !self.detail{
            let point=(x,y).into();
            if let Some((_,sort))=self.headers.iter().find(|(r,_)|r.contains(point)){
                self.reverse=self.sort==*sort && !self.reverse;
                self.sort=*sort;self.offset=0;self.notice=None;self.invalidate();
                return MonitorAction::Stay;
            }
            if let Some((_,epc))=self.records.iter().find(|(r,_)|r.contains(point)){
                self.detail_top=0;
                self.detail=self.last_click.as_ref().is_some_and(|(prev,time)|prev==epc && time.elapsed().as_millis()<450);
                self.last_click=Some((epc.clone(),std::time::Instant::now()));
                self.selected=Some(epc.clone());self.notice=None;self.invalidate();
                return MonitorAction::Stay;
            }
            if let Some((_,format))=self.exports.iter().find(|(r,_)|r.contains(point)){
                let headers=["EPC",msg!(Ant),msg!(Reads),"RSSI"].map(String::from).to_vec();
                let Some(order)=&self.order else{return MonitorAction::Stay;};
                let rows=order.indices.iter().map(|&i|tag_values(&tags[i])).collect();
                let table=crate::result_layout::Section::Table{columns:&[],headers,rows};
                if let Some((text,_))=format.export(&table){return MonitorAction::Export(*format,text);}
            }
        }
        self.click_tab(area,x,y);MonitorAction::Stay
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
            Paragraph::new(msg!(ResizeDashboard)).style(theme.muted()).render(area,buf);return;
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
            self.tag_revision=ctx.tag_revision;
            self.draw(buf,body,theme,ctx.sdk,ctx.endpoint,ctx.status,ctx.tags,ctx.trend,ctx.ascii);
        }else{
            let no_data=msg!(NotReported).to_owned();
            let mut fields:Vec<(&str,String)>=vec![];
            fields.push((msg!(Mode),if ctx.sdk{"SDK"}else{msg!(SimMode)}.into()));
            fields.push((msg!(Reader),if ctx.sdk&&ctx.endpoint.is_empty(){msg!(Offline).into()}else if ctx.sdk{ctx.endpoint.into()}else{msg!(SimNote).into()}));
            fields.push((msg!(Inventory),if ctx.inventory_running{msg!(Running)}else{msg!(Idle)}.into()));
            fields.push((msg!(Epcs),ctx.status.map_or_else(||no_data.clone(),|t|t.unique.to_string())));
            fields.push((msg!(ReadsTotal),ctx.status.map_or_else(||no_data.clone(),|t|t.reads.to_string())));
            fields.push((msg!(Rate),ctx.status.map_or_else(||no_data.clone(),|t|t.rate.to_string())));
            fields.push((msg!(Retained),ctx.status.map_or_else(||no_data.clone(),|t|t.sample.to_string())));
            if let Some(t)=ctx.status{
                fields.push((msg!(Missed),t.untracked.to_string()));
                fields.push((msg!(Dropped),t.dropped.to_string()));
            }
            fields.push((msg!(Observe),if ctx.capture.active||ctx.frames{msg!(On)}else{msg!(Off)}.into()));
            // Keep a compact lossless table on short/narrow terminals.
            if body.width>=48&&body.height>=15{
                let status=if ctx.inventory_running{msg!(InvRun)}else{msg!(InvIdle)};
                put(buf,body.y+1,status,if ctx.inventory_running{theme.primary().fg(theme.accent_success).add_modifier(Modifier::BOLD)}else{theme.primary().add_modifier(Modifier::BOLD)});
                let metrics=[(msg!(Epcs),fields[3].1.as_str()),(msg!(ReadsTotal),fields[4].1.as_str()),(msg!(Rate),fields[5].1.as_str())];
                let w=body.width/3;
                for (i,(label,value)) in metrics.iter().enumerate(){
                    let x=body.x+i as u16*w;
                    buf.set_stringn(x,body.y+3,*label,w.saturating_sub(1) as usize,theme.muted());
                    buf.set_stringn(x,body.y+4,*value,w.saturating_sub(1) as usize,theme.primary().add_modifier(Modifier::BOLD));
                }
                put(buf,body.y+6,&ctx.trend.summary(body.width as usize,ctx.ascii),theme.primary().fg(theme.running));
                put(buf,body.y+7,msg!(Session),theme.primary().add_modifier(Modifier::BOLD));
                fields.drain(2..6);
            }
            let wide=body.width>=48 && body.height>=15;
            let y=body.y+if wide{8}else{0};
            let available=(body.bottom()-y) as usize;
            let mut values=fields.into_iter().map(|(k,v)|vec![k.to_owned(),v]).collect::<Vec<_>>();
            let paired=wide && body.width>=80;
            let right=if paired{values.split_off(3)}else{vec![]};
            let col=if paired{(body.width-2)/2}else{body.width};
            let mut tables=Vec::new();
            for (i,data) in [values,right].iter().enumerate().filter(|(_,v)|!v.is_empty()){
                let title=if i==0{msg!(Property)}else{msg!(Telemetry)};
                tables.push(super::cell_table::grid(&[title.into(),msg!(Value).into()],data,col as usize,ctx.ascii,false));
            }
            self.overview_max=tables.iter().map(Vec::len).max().unwrap_or(0).saturating_sub(available);
            self.overview_offset=self.overview_offset.min(self.overview_max);
            for (j,lines) in tables.iter().enumerate(){
                let x=body.x+(col+2)*j as u16;
                for (i,line) in lines.iter().skip(self.overview_offset.min(lines.len().saturating_sub(available))).take(available).enumerate(){
                    line.paint_grid(buf,Rect::new(x,y+i as u16,col,1),if line.heading{theme.primary().add_modifier(Modifier::BOLD)}else{theme.primary()},theme.muted());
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
        put(buf,area.y,if ctx.capture.available{if ctx.capture.active{msg!(StopCapture)}else{msg!(StartCapture)}}else{msg!(Diagnostics)},theme.primary().add_modifier(Modifier::BOLD));
        put(buf,area.y+1,&sep.repeat(area.width as usize),theme.muted());
        let fields=[
            ("Host",if ctx.ready{msg!(Ready)}else{msg!(Starting)}.to_owned()),
            (msg!(Observe),if ctx.capture.available{if ctx.capture.active{msg!(CaptureOn)}else{msg!(Off)}}else if ctx.sdk{msg!(Unavailable)}else if ctx.frames{msg!(SimOn)}else{msg!(SimOff)}.to_owned()),
            if ctx.capture.available{(msg!(Capture),ctx.capture.summary.clone())}else{(msg!(ActiveDiagnostic),if ctx.diagnostic{msg!(Yes)}else{msg!(No)}.to_owned())},
            (msg!(Pending),ctx.pending.to_string()),
            (msg!(Untracked),ctx.status.map_or_else(||msg!(NotReported).into(),|v|v.untracked.to_string())),
            (msg!(Dropped),ctx.status.map_or_else(||msg!(NotReported).into(),|v|v.dropped.to_string())),
        ];
        let label_width=area.width.saturating_sub(8).min(22);
        for (i,(label,value)) in fields.iter().enumerate(){
            let y=area.y+2+i as u16;
            buf.set_stringn(area.x,y,*label,label_width as usize,theme.muted());
            let style=if i>=4&&value!="0"&&value!=msg!(NotReported){theme.primary().fg(theme.warning)}else{theme.primary()};
            buf.set_stringn(area.x+label_width,y,value,area.width.saturating_sub(label_width) as usize,style);
        }
        let filter=self.linked.as_deref().unwrap_or(&self.event_filter);
        let events=ctx.diagnostic_log.matching(filter);
        let spacing=u16::from(area.height>=16);
        let heading=msg!(Events,events.len(),if filter.is_empty(){msg!(All)}else{filter});
        put(buf,area.y+8+spacing,&heading,theme.primary().add_modifier(Modifier::BOLD));
        let log=Rect::new(area.x,area.y+9+spacing,area.width,area.height.saturating_sub(10+spacing));
        self.diagnostic_view.invalidate();
        if events.len()==0&&!self.diagnostic_view.in_detail(){
            put(buf,log.y,if filter.is_empty()&&ctx.capture.available&&!ctx.capture.active{msg!(StartHint)}else if filter.is_empty(){msg!(NoDiagnostic)}else{msg!(NoMatching)},theme.muted());
        }else{
            self.diagnostic_view.draw(&events,buf,log,theme,ctx.ascii);
        }
        let hint=if let Some(q)=&self.event_edit{msg!(FilterQuery,q=q)}
            else if let Some(msg)=self.event_notice{msg.to_owned()}
            else if self.diagnostic_view.can_decode()&&ctx.capture.available{msg!(WireDetail).into()}
            else if self.diagnostic_view.in_detail(){msg!(DetailKeys).into()}
            else if self.linked.is_some(){msg!(LinkedEvents).into()}
            else if ctx.capture.available{msg!(WireKeys).into()}
            else{msg!(EventKeys).into()};
        put(buf,area.bottom()-1,&hint,theme.muted());
    }
    fn ordered(&mut self,tags:&[TagRow])->std::rc::Rc<TagOrder>{
        let key=(self.tag_revision,self.sort,self.reverse,self.filter.clone());
        if self.tag_revision.is_none()||self.order.as_ref().is_none_or(|o|o.key!=key){
            self.order=Some(TagOrder::build(tags,key).into());
        }
        self.order.as_ref().unwrap().clone()
    }
    pub fn invalidate(&mut self){self.headers.clear();self.records.clear();self.exports.clear();self.painted=None;self.full_epc_visible=false;}
    pub fn reset_epoch(&mut self){self.order=None;self.reset_selection();self.notice=Some(msg!(ResetSelect));}
    pub fn observe(&mut self,tags:&[TagRow]){
        if self.selected.as_ref().is_some_and(|epc|!tags.iter().any(|t|&t.epc==epc)){
            self.reset_selection();self.notice=Some(msg!(Gone));
        }
    }
    pub fn notice(&mut self,text:&'static str){self.notice=Some(text);}
    fn reset_selection(&mut self){self.last_click=None;self.detail=false;self.selected=None;self.invalidate();self.offset=0;}
    pub fn key(&mut self,key:crossterm::event::KeyEvent,tags:&[TagRow],usable:bool)->MonitorAction{
        use crossterm::event::{KeyCode::*,KeyModifiers,KeyEventKind};
        use super::action_registry::{REGISTRY,ActionId as A,When};
        let action=REGISTRY.lookup(&key,When::Monitor);
        if key.kind==KeyEventKind::Release{return MonitorAction::Stay;}
        if action==Some(A::MonitorClose)&&matches!(key.code,F(2)|F(5)){return MonitorAction::Close;}
        if action==Some(A::MonitorClose)&&key.code==Esc{
            if self.detail{self.detail=false;self.last_click=None;self.notice=None;return MonitorAction::Stay;}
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
        if self.detail && action!=Some(A::MonitorCopy){
            if key.modifiers.is_empty(){
                let page=self.detail_page.saturating_sub(1).max(1);
                self.detail_top=match key.code{
                    Up=>self.detail_top.saturating_sub(1),
                    Down=>self.detail_top.saturating_add(1),
                    PageUp=>self.detail_top.saturating_sub(page),
                    PageDown=>self.detail_top.saturating_add(page),
                    Home=>0,
                    End=>self.detail_max,
                    _=>self.detail_top,
                }.min(self.detail_max);
            }
            return MonitorAction::Stay;
        }
        if key.code==Enter && key.modifiers.is_empty() && self.painted.is_some(){
            self.detail=true;self.detail_top=0;return MonitorAction::Stay;
        }
        match action{
            Some(A::MonitorFilter)=>{self.editing=Some(self.filter.clone());self.reset_selection();return MonitorAction::Stay;},
            Some(A::MonitorSort)=>{self.sort=self.sort.next();self.reverse=false;self.invalidate();return MonitorAction::Stay;},
            Some(A::MonitorCopy|A::MonitorRead|A::MonitorTid|A::MonitorWrite) if key.kind==KeyEventKind::Press=>{
                let Some(epc)=self.selected.as_ref().filter(|s|self.painted.as_ref()==Some(*s)&&tags.iter().any(|t|&t.epc==*s))else{
                    self.notice=Some(msg!(SelectFirst));return MonitorAction::Stay;
                };
                if action==Some(A::MonitorCopy){return MonitorAction::Copy(epc.clone());}
                if !self.full_epc_visible{self.notice=Some(msg!(Widen));return MonitorAction::Stay;}
                if epc.is_empty()||epc.len()>1024||epc.len()%2!=0||!epc.bytes().all(|b|b.is_ascii_hexdigit()){
                    self.notice=Some(msg!(InvalidEpc));return MonitorAction::Stay;
                }
                let action=match action{Some(A::MonitorRead)=>"read",Some(A::MonitorTid)=>"read-tid",_=>"write"};
                return MonitorAction::Draft(format!("tag {action} epc:{epc} "));
            },
            Some(A::Up|A::Down|A::PageUp|A::PageDown|A::Top|A::Bottom)=>{
                let order=self.ordered(tags);let rows=&order.indices;
                if rows.is_empty(){self.reset_selection();return MonitorAction::Stay;}
                let old=self.selected.as_ref().and_then(|epc|rows.iter().position(|&j|&tags[j].epc==epc));
                let index=match key.code{
                    Home=>0,End=>rows.len()-1,
                    Up=>old.map_or(rows.len()-1,|i|i.saturating_sub(1)),
                    Down=>old.map_or(0,|i|i.saturating_add(1)),
                    PageUp=>old.map_or(0,|i|i.saturating_sub(self.visible.max(1))),
                    _=>old.map_or(0,|i|i.saturating_add(self.visible.max(1))),
                }.min(rows.len()-1);
                self.selected=Some(tags[rows[index]].epc.clone());self.painted=None;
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
            Paragraph::new(msg!(ResizeDashboard)).style(theme.muted()).render(area,buf);
            return;
        }
        let width=area.width as usize;
        let put=|buf:&mut Buffer,y:u16,text:&str,style:Style|{
            buf.set_string(area.x,y,super::truncate_str(text,width),style);
        };
        use unicode_width::UnicodeWidthStr;
        self.observe(tags);
        let order=self.ordered(tags);let rows=&order.indices;
        let selected=self.selected.as_ref().and_then(|epc|rows.iter().position(|&j|&tags[j].epc==epc));
        let values=tag_values;
        let bold=theme.primary().add_modifier(Modifier::BOLD);
        if let Some(i)=selected.filter(|_|self.detail){
            let t=&tags[rows[i]];
            self.painted=Some(t.epc.clone());

            let props=["EPC",msg!(Antenna),msg!(Reads),"RSSI (dBm)"].into_iter().zip(values(t)).map(|(k,v)|vec![k.into(),v]).collect::<Vec<_>>();
            let lines=super::cell_table::grid(&[msg!(Property).into(),msg!(Value).into()],&props,width,ascii,false);
            let room=area.height as usize-2;
            self.detail_max=lines.len().saturating_sub(room);
            self.detail_page=room;
            self.detail_top=self.detail_top.min(self.detail_max);
            let title=if self.detail_max>0{
                format!("{}  {}/{}",msg!(TagDetails),self.detail_top+1,self.detail_max+1)
            }else{msg!(TagDetails).into()};
            put(buf,area.y,&title,bold);
            for (j,line) in lines.iter().skip(self.detail_top).take(room).enumerate(){
                line.paint_grid(buf,Rect::new(area.x,area.y+1+j as u16,area.width,1),theme.primary(),theme.muted());
            }
            put(buf,area.bottom()-1,self.notice.unwrap_or(if lines.len()>room{msg!(ScrollEpc)}else{msg!(BackEpc)}),theme.muted());
            return;
        }
        let live=status.is_some_and(|t|t.running);
        let sample=if live{msg!(LiveSample)}else{msg!(LastSample)};
        let title=match status{
            Some(t) if self.tag_revision.is_some()=>{
                let title=if live{msg!(LiveInventory)}else{msg!(LastInventory)};
                let warning=if t.unique>=10_000{msg!(TrackLimit)}else{""};
                if tags.len()<t.unique as usize{msg!(TagUpdating,t.unique,tags.len(),title=title,warning=warning)}
                else{msg!(TagTracked,tags.len(),title=title,warning=warning)}
            }
            Some(t)=>msg!(TagSample,tags.len(),t.unique,sample=sample),
            None=>msg!(AwaitData).into(),
        };
        put(buf,area.y,&title,bold);
        let summary=if status.is_some_and(TelemetryStatus::warning){
            status_text(if sdk{msg!(SdkIdle)}else{msg!(SimIdle)},sdk,status,endpoint,false,false,width)
        }else if let Some(s)=status{msg!(ReadRate,s.rate,s.reads)}
        else{msg!(StartInv).into()};
        let style=if status.is_some_and(TelemetryStatus::warning){theme.primary().fg(theme.warning)}else if live{theme.primary().fg(theme.accent_success)}else{theme.muted()};
        put(buf,area.y+1,&summary,style);
        put(buf,area.y+2,&trend.summary(width,ascii),theme.primary().fg(theme.running));
        let framed=area.height>=12;
        let export=framed && !rows.is_empty() && self.editing.is_none();
        let header_rule=u16::from(framed);
        self.visible=area.height.saturating_sub(6+3*header_rule+u16::from(export)) as usize;
        if let Some(i)=selected{
            if i<self.offset{self.offset=i;}
            else if i>=self.offset+self.visible{self.offset=i+1-self.visible;}
        }
        self.offset=self.offset.min(rows.len().saturating_sub(self.visible));
        let end=self.offset.saturating_add(self.visible).min(rows.len());
        let filter=if self.filter.is_empty(){msg!(All)}else{&self.filter};
        let query=if self.editing.is_some(){msg!(Filter,self.filter)}
            else{msg!(TagQuery,rows.len(),tags.len(),self.sort.label(),filter=filter)};
        put(buf,area.y+3,&query,theme.muted());
        let narrow=width<58;
        let widths=if narrow{vec![width-15,12]}else{
            // Preserve the common 96-bit EPC when the terminal is narrow.
            let reads=order.reads_width;
            let reads=reads.max(if width>=70{13}else{8});
            vec![width-20-reads,7,reads,8]
        };
        let columns=if narrow{vec![Sort::Epc,Sort::Reads]}else{vec![Sort::Epc,Sort::Ant,Sort::Reads,Sort::Rssi]};
        let epc_width=widths[0]-2;
        let mut header=Vec::new();
        let head_y=area.y+4+header_rule;
        let mut x=area.x+1;
        for (&col,&w) in columns.iter().zip(&widths){
            let asc=matches!(col,Sort::Epc|Sort::Ant)^self.reverse;
            let arrow=match (ascii,asc){(true,true)=>" ^",(true,false)=>" v",(false,true)=>" ↑",(false,false)=>" ↓"};
            header.push(format!("{}{}",col.label(),if self.sort==col{arrow}else{""}));
            self.headers.push((Rect::new(x,head_y,w as u16,1),col));
            x+=w as u16+1;
        }
        let rule=|parts|super::cell_table::grid_rule(&widths,0,ascii,parts);
        use crate::result_layout::Column;
        let types:Vec<_>=columns.iter().map(|col|match col{
            Sort::Epc=>Column::Epc,Sort::Reads=>Column::Reads,Sort::Ant|Sort::Rssi=>Column::Number
        }).collect();
        let paint=|buf:&mut Buffer,y,fields:&[String],style|{
            let row=Rect::new(area.x+1,y,area.width-2,1);
            buf.set_style(row,style);
            super::cell_table::Line::fixed(&widths,fields,&types).paint(buf,row,style);
            let mut x=area.x;
            for n in std::iter::once(0).chain(widths.iter().map(|w|w+1)){
                x+=n as u16;buf.set_string(x,y,if ascii{"|"}else{"│"},theme.muted());
            }
        };
        if framed{
            put(buf,head_y-1,&rule(["┌","┬","┐"]),theme.muted());
            put(buf,head_y+1,&rule(["├","┼","┤"]),theme.muted());
        }
        paint(buf,head_y,&header,bold);
        let first=head_y+1+header_rule;
        for (i,t) in rows.iter().enumerate().skip(self.offset).take(self.visible){
            let active=selected==Some(i);
            let t=&tags[*t];
            let mut fields=values(t);
            fields[0].insert_str(0,if active{"> "}else{"  "});
            if narrow{fields=vec![fields[0].clone(),fields[2].clone()];}
            let style=if active{bold.patch(theme.list_selection())}else{theme.primary()};
            let y=first+(i-self.offset) as u16;
            paint(buf,y,&fields,style);
            self.records.push((Rect::new(area.x,y,area.width,1),t.epc.clone()));
        }
        if rows.is_empty(){put(buf,first,if tags.is_empty()&&self.tag_revision.is_some(){msg!(EmptyTags)}else if tags.is_empty(){msg!(EmptySample)}else{msg!(EmptyFilter)},theme.muted());}
        let last=first+(end-self.offset).max(1) as u16;
        if framed{put(buf,last,&rule(["└","┴","┘"]),theme.muted());}
        if export{
            use super::table_copy::Format;
            let mut x=area.x;
            for format in [Format::Tsv,Format::Csv,Format::Html,Format::Markdown]{
                let label=if width>=50{msg!(Copy,format.name())}else{format!("[{}]",format.name())};
                let w=label.width() as u16;
                if x+w>area.right(){break;}
                buf.set_string(x,last+1,&label,theme.muted());
                self.exports.push((Rect::new(x,last+1,w,1),format));x+=w+1;
            }
        }
        if let Some(i)=selected.filter(|i|*i>=self.offset&&*i<end){
            self.painted=Some(tags[rows[i]].epc.clone());
            self.full_epc_visible=tags[rows[i]].epc.width()<=epc_width;
        }
        let hint=if self.editing.is_some(){msg!(Apply)}
            else if self.painted.is_some()&&!self.full_epc_visible{msg!(Clipped)}
            else if self.painted.is_some(){msg!(SelectedKeys)}
            else if tags.is_empty(){msg!(TabOverview)}
            else{msg!(ChooseEpc)};
        put(buf,area.bottom()-1,self.notice.unwrap_or(hint),theme.muted());
    }
}

#[cfg(test)]
mod tests{
    use super::*;
    #[test]fn busy_sample_preserves_epc_across_reorders_and_resizes(){
        let mut tags=(0..32).map(|i|TagRow{epc:format!("{i:024X}"),antenna:Some(1),reads:i,rssi:Some(-42)}).collect::<Vec<_>>();
        let mut m=LiveMonitor::new_dashboard(true);
        m.selected=Some(tags[12].epc.clone());
        let theme=Theme::groknight();
        for i in 0..512{
            tags[i%32].reads+=128;
            let area=Rect::new(0,0,[32,58,72,120][i%4],12+(i%16) as u16);
            let t=TelemetryStatus{running:true,unique:10000,reads:100000,rate:4000,sample:32,untracked:0,dropped:0};
            m.draw(&mut Buffer::empty(area),area,&theme,true,"",Some(t),&tags,&RateTrend::default(),i%3==0);
            assert_eq!(m.painted.as_ref(),Some(&tags[12].epc));
            assert_eq!(m.order.as_ref().unwrap().indices.len(),32);
        }
    }
    #[test]fn mouse_targets_painted_identity_and_exports_filtered_sample(){
        let tags=(0..4).map(|i|TagRow{epc:format!("AABB{i:02X}"),antenna:Some(2),reads:i,rssi:Some(-45)}).collect::<Vec<_>>();
        let mut m=LiveMonitor::new_dashboard(true);
        let area=Rect::new(3,4,78,18);
        let paint=|m:&mut LiveMonitor|m.draw(&mut Buffer::empty(area),area,&Theme::groknight(),true,"",None,&tags,&RateTrend::default(),false);
        paint(&mut m);
        let header=m.headers[2].0;
        m.click(area,header.x,header.y,&tags);
        paint(&mut m);
        assert_eq!(m.records[0].1,"AABB00");
        let row=m.records[1].0;
        m.click(area,row.x,row.y,&tags);
        paint(&mut m);
        assert_eq!(m.painted.as_deref(),Some("AABB01"));
        m.filter="AABB01".into();paint(&mut m);
        assert_eq!(m.exports.len(),4);
        for (r,_) in m.exports.clone(){
            let MonitorAction::Export(_,data)=m.click(area,r.x,r.y,&tags) else{panic!()};
            assert!(data.contains("AABB01")&&!data.contains("AABB00"));
        }
        m.reset_epoch();assert!(m.records.is_empty()&&m.exports.is_empty());
    }
    #[test]fn complete_cut_export_uses_all_rows_and_retains_epc_on_resize(){
        let tags=(0..10_000).map(|i|TagRow{epc:format!("AB{i:04}"),antenna:Some(1),reads:i,rssi:None}).collect::<Vec<_>>();
        let mut m=LiveMonitor::new_dashboard(true);
        m.tag_revision=Some((1,10_000));
        let paint=|m:&mut LiveMonitor,area|m.draw(&mut Buffer::empty(area),area,&Theme::groknight(),true,"",None,&tags,&RateTrend::default(),false);
        let area=Rect::new(0,0,88,24);
        paint(&mut m,area);
        let r=m.exports[0].0;
        let MonitorAction::Export(_,data)=m.click(area,r.x,r.y,&tags) else{panic!()};
        assert_eq!(data.lines().count(),10_001);
        assert!(data.lines().nth(1).unwrap().starts_with("AB9999"));
        m.selected=Some("AB9869".into());m.filter="AB98".into();
        paint(&mut m,Rect::new(0,0,46,16));
        assert_eq!(m.painted.as_deref(),Some("AB9869"));
        let r=m.exports[0].0;
        let MonitorAction::Export(_,data)=m.click(area,r.x,r.y,&tags) else{panic!()};
        assert_eq!(data.lines().count(),101);
        assert!(!data.contains("AB9999"));
    }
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
    #[test]fn linked_events_restore_query_after_retention_or_escape(){
        use crossterm::event::{KeyCode::*,KeyEvent,KeyModifiers};
        let mut m=LiveMonitor::new_diagnostics();
        let key=|code|KeyEvent::new(code,KeyModifiers::NONE);
        m.event_filter="rx type=36".into();
        let a=Rect::new(0,0,70,6);
        let meta=crate::capture::Wire{session:4,stream:2,id:Some(42),kind:Some(36),tx:false,complete:true};
        m.diagnostic_view.draw(&[(7,"entry",Some(meta))],&mut Buffer::empty(a),a,&Theme::groknight(),true);
        m.dashboard_key(key(Char('l')),&[],true);
        assert_eq!(m.linked.as_deref(),Some("link=4.2:42"));
        assert_eq!(m.dashboard_key(key(Esc),&[],true),MonitorAction::Stay);
        assert_eq!(m.linked,None);
        assert_eq!(m.event_filter,"rx type=36");
        assert_eq!(m.dashboard_key(key(Esc),&[],true),MonitorAction::Close);
    }
    #[test]fn tag_detail_scrolls_without_retargeting_or_creating_commands(){
        use crossterm::event::{KeyCode::*,KeyEvent,KeyModifiers};
        let key=|code|KeyEvent::new(code,KeyModifiers::NONE);
        let mut m=LiveMonitor::new_dashboard(true);
        let epc="AB".repeat(512);
        let tags=vec![TagRow{epc:epc.clone(),antenna:Some(1),reads:5,rssi:Some(-40)}];
        let paint=|m:&mut LiveMonitor,w,h|{
            let a=Rect::new(0,0,w,h);
            let mut buf=Buffer::empty(a);
            m.draw(&mut buf,a,&Theme::groknight(),true,"reader",None,&tags,&RateTrend::default(),true);
            (0..h).flat_map(|y|(0..w).map(move|x|(x,y))).map(|xy|buf.cell(xy).unwrap().symbol()).collect::<String>()
        };
        paint(&mut m,36,10);
        m.dashboard_key(key(Down),&tags,true);
        paint(&mut m,36,10);
        m.dashboard_key(key(Enter),&tags,true);
        assert!(!paint(&mut m,36,10).contains("RSSI"));
        assert!(m.detail_max>8);
        m.dashboard_key(key(PageDown),&tags,true);
        assert_eq!(m.detail_top,7);
        m.scroll(-3,&tags);
        assert_eq!(m.detail_top,4);
        m.dashboard_key(key(End),&tags,true);
        assert!(paint(&mut m,36,10).contains("RSSI"));
        assert_eq!(m.dashboard_key(key(Char('y')),&tags,true),MonitorAction::Copy(epc));
        assert_eq!(m.dashboard_key(key(Char('w')),&tags,true),MonitorAction::Stay);
        paint(&mut m,120,40);
        assert_eq!(m.detail_top,0);
        m.dashboard_key(key(Esc),&tags,true);
        assert!(!m.detail);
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
