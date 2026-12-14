use super::*;
#[test]
fn live_monitor_entry_respects_review_and_command_state(){
    let mut c=ReaderConsole::new(false);
    c.caps.alternate=true;c.ready=true;
    assert!(c.can_enter_monitor()); // Overview is available before the first inventory sample.
    c.inventory.status=Some(TelemetryStatus{running:true,unique:0,reads:0,rate:0,sample:0,untracked:0,dropped:0});
    c.composer.put("status");
    assert!(c.can_enter_monitor());
    c.pending.insert(1);assert!(!c.can_enter_monitor());c.pending.clear();
    c.running_monitor=true;assert!(c.can_enter_monitor());c.running_monitor=false; // passive frame observation is independent
    c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
    assert!(!c.can_enter_monitor());c.confirmation_card=None;
    c.modal=Modal::Help(Default::default());assert!(!c.can_enter_monitor());c.modal.close();
    c.live_monitor=Some(LiveMonitor::default());
    let a=Rect::new(0,0,100,20);
    c.render_fullscreen(&mut ratatui::buffer::Buffer::empty(a),a);
    assert_eq!(c.hit.editor,Rect::default());
    assert_eq!(c.composer.editor.text(),"status");
}
#[test]
fn cancellation_is_single_request_and_never_targets_inventory(){
    let mut c=ReaderConsole::new(true);
    c.inventory.running=true;
    let mut sent=Vec::new();
    c.cancel_active(&mut sent).unwrap();assert!(sent.is_empty());
    c.activity=Some(Activity::new(42,"connect 127.0.0.1".into(),false));
    c.cancel_active(&mut sent).unwrap();assert!(sent.is_empty());
    c.activity.as_mut().unwrap().host_started(true);
    c.cancel_active(&mut sent).unwrap();
    c.cancel_active(&mut sent).unwrap();
    assert_eq!(sent.iter().filter(|&&b|b==b'\n').count(),1);
    assert_eq!(serde_json::from_slice::<serde_json::Value>(&sent).unwrap(),json!({"cancel":42}));
    assert!(c.inventory.running);
}
#[test]
fn fullscreen_uses_entire_viewer_and_no_prompt_hit_area(){
    let mut c=ReaderConsole::new(false);
    c.ready=true;
    c.composer.put("unfinished");
    c.output_log.push("alpha result");
    let mut pane=OutputPane::open(&c.output_log);
    pane.key(crossterm::event::KeyEvent::new(crossterm::event::KeyCode::Enter,crossterm::event::KeyModifiers::NONE),8);
    c.modal=Modal::Output(pane);
    let area=Rect::new(0,0,100,30);
    let mut buf=ratatui::buffer::Buffer::empty(area);
    c.render_fullscreen(&mut buf,area);
    assert_eq!(c.hit.output,Rect::new(1,1,98,28));
    assert_eq!(c.hit.editor,Rect::default());
    assert_eq!(c.key_owner(),KeyOwner::BlockViewer);
    assert_eq!(c.composer.editor.text(),"unfinished");
    c.running_monitor=true;
    assert!(!c.can_enter_fullscreen());
    c.running_monitor=false;
    c.pending.insert(1);
    assert!(!c.can_enter_fullscreen());
    let area=Rect::new(0,0,10,3);
    let mut buf=ratatui::buffer::Buffer::empty(area);
    assert!(c.render_fullscreen(&mut buf,area).is_none());
    assert_eq!(c.hit.output,Rect::default());
}
#[test]
fn hidden_completion_blocks_all_accept_keys(){
    use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
    let mut c=ReaderConsole::new(false);
    c.composer.suggestions.dropdown.open=true;
    for (key,mods) in [(KeyCode::Enter,KeyModifiers::NONE),(KeyCode::Tab,KeyModifiers::NONE),(KeyCode::Right,KeyModifiers::NONE),(KeyCode::Right,KeyModifiers::CONTROL)]{
        assert!(c.blocks_hidden_candidate(KeyOwner::Completion,KeyEvent::new(key,mods)));
    }
    assert!(!c.blocks_hidden_candidate(KeyOwner::Completion,KeyEvent::new(KeyCode::Esc,KeyModifiers::NONE)));
    c.hit.menu=Rect::new(0,0,20,1);
    assert!(!c.blocks_hidden_candidate(KeyOwner::Completion,KeyEvent::new(KeyCode::Right,KeyModifiers::CONTROL)));
}
#[test]
fn footer_follows_owner_and_prioritizes_review() {
    let mut c=ReaderConsole::new(true);
    c.hit.aux=Rect::new(0,0,80,16);
    c.cancel_hint=Some(Instant::now());
    c.modal=Modal::Help(Default::default());
    assert_eq!(c.footer(c.key_owner(),false),"Up/Down nav | Enter details | Esc close");
    c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
    assert!(c.footer(c.key_owner(),true).contains("Esc cancel"));
    c.confirmation_card=None;
    c.modal.close();
    c.cancel_hint=None;
    c.output_log.push("result");
    let mut p=OutputPane::open(&c.output_log);
    p.start_search("");
    c.modal=Modal::Output(p);
    assert!(c.footer(c.key_owner(),false).contains("Esc dismiss"));
}
#[test]
fn nested_output_escape_returns_one_layer_and_keeps_draft() {
    use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
    let k=|code|KeyEvent::new(code,KeyModifiers::NONE);
    let mut c=ReaderConsole::new(false);
    c.composer.put("unfinished");
    c.hit.aux=Rect::new(0,0,100,16);
    c.output_log.push("alpha result");
    c.modal.open(Modal::Output(OutputPane::open(&c.output_log)),&mut c.composer);
    let p=c.modal.output_mut().unwrap();
    assert_eq!(p.key(k(KeyCode::Enter),8),Route::Consumed);
    assert_eq!(p.key(k(KeyCode::Char('/')),8),Route::Consumed);
    assert!(p.search_composing());
    assert_eq!(p.key(k(KeyCode::Esc),8),Route::Consumed);
    assert!(p.viewing_block());
    assert!(!p.search_composing());
    assert_eq!(p.key(k(KeyCode::Esc),8),Route::Consumed);
    assert!(!p.viewing_block());
    assert_eq!(p.key(k(KeyCode::Esc),8),Route::Prompt);
    c.modal.close();
    assert_eq!(c.key_owner(),KeyOwner::Prompt);
    assert_eq!(c.composer.editor.text(),"unfinished");
}
#[test]
fn key_owner_ranks_review_over_all_and_hidden_modal_over_composer() {
    let mut c=ReaderConsole::new(true);
    c.composer.suggestions.dropdown.open=true;
    assert_eq!(c.key_owner(),KeyOwner::Completion);
    assert!(c.selection_hidden(c.key_owner()));
    c.modal=Modal::Help(Default::default());
    assert_eq!(c.key_owner(),KeyOwner::HiddenModal);
    assert_eq!(c.esc_step(c.key_owner()),EscStep::CloseHiddenModal);
    c.hit.aux=Rect::new(0,0,80,8);
    assert_eq!(c.key_owner(),KeyOwner::Help);
    c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
    assert_eq!(c.key_owner(),KeyOwner::Review);
    c.exiting=Some((1,Instant::now()));
    assert_eq!(c.key_owner(),KeyOwner::Closing);
}
#[test]
fn escape_unwinds_history_before_strong_preview_and_preserves_draft() {
    use crossterm::event::{KeyCode,KeyEvent,KeyModifiers};
    let mut c=ReaderConsole::new(true);
    c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory clear",&"A".repeat(64),Some("DELETE"),Instant::now());
    c.composer.remember("status".into());
    c.composer.put("draft");
    c.composer.key(KeyEvent::new(KeyCode::Char('r'),KeyModifiers::CONTROL),&[],&BTreeMap::new(),true);
    assert_eq!(c.key_owner(),KeyOwner::History);
    assert_eq!(c.composer.editor.text(),"");
    assert_eq!(c.esc_step(c.key_owner()),EscStep::Delegate);
    c.composer.key(KeyEvent::new(KeyCode::Esc,KeyModifiers::NONE),&[],&BTreeMap::new(),true);
    assert_eq!(c.composer.editor.text(),"draft");
    assert!(c.confirmation_card.is_some());
    c.composer.put("");
    assert_eq!(c.esc_step(c.key_owner()),EscStep::DismissPreview);
}
#[test]
fn output_search_and_block_own_keys_before_prompt() {
    let mut c=ReaderConsole::new(false);
    c.hit.aux=Rect::new(0,0,80,16);
    c.output_log.push("result");
    let mut p=OutputPane::open(&c.output_log);
    p.start_search("");
    c.modal=Modal::Output(p);
    assert_eq!(c.key_owner(),KeyOwner::OutputSearch);
    assert!(!c.key_owner().composer());
    assert_eq!(c.esc_step(c.key_owner()),EscStep::Delegate);
    c.modal=Modal::Output(OutputPane::open(&c.output_log));
    assert_eq!(c.key_owner(),KeyOwner::Output);
    c.modal.output_mut().unwrap().key(crossterm::event::KeyEvent::new(crossterm::event::KeyCode::Enter,crossterm::event::KeyModifiers::NONE),8);
    assert_eq!(c.key_owner(),KeyOwner::BlockViewer);
}
#[test]
fn roomy_console_has_grok_gutter_and_prompt_gap() {
    let mut console=ReaderConsole::new(false);
    console.welcome_visible=false;
    let area=Rect::new(0,0,100,24);
    let mut buf=ratatui::buffer::Buffer::empty(area);
    let plan=console.frame_plan(30);
    assert!(console.render_frame(&mut buf,area,plan).is_some());
    assert_eq!(console.hit.editor.x,5);
    assert_eq!(buf.cell((0,2)).unwrap().symbol()," ");
    assert_eq!(buf.cell((1,2)).unwrap().symbol(),if console.caps.ascii{"+"}else{"\u{256d}"});
    assert_eq!(buf.cell((1,1)).unwrap().symbol()," ");
    let narrow=Rect::new(0,0,39,12);
    let mut buf=ratatui::buffer::Buffer::empty(narrow);
    let plan=console.frame_plan(12);
    assert!(console.render_frame(&mut buf,narrow,plan).is_some());
    assert_eq!(console.hit.editor.x,4);
    assert_eq!(buf.cell((0,1)).unwrap().symbol(),if console.caps.ascii{"+"}else{"\u{256d}"});
}
#[test]
fn frame_render_uses_actual_geometry_and_clears_hidden_targets() {
    let mut console=ReaderConsole::new(false);
    let area=Rect::new(3,7,100,24);
    let mut buf=ratatui::buffer::Buffer::empty(area);
    let plan=console.frame_plan(area.height);
    assert!(console.render_frame(&mut buf,area,plan).is_some());
    assert!(console.hit.editor.height>0);
    let text=(area.y..area.bottom()).flat_map(|y|(area.x..area.right()).map(move |x|(x,y))).map(|pos|buf.cell(pos).unwrap().symbol()).collect::<String>();
    assert!(text.contains("LLRPCSharp V3"));
    let narrow=Rect::new(0,0,10,3);
    let mut buf=ratatui::buffer::Buffer::empty(narrow);
    let plan=console.frame_plan(narrow.height);
    assert!(console.render_frame(&mut buf,narrow,plan).is_none());
    assert_eq!(console.hit.editor,Rect::default());
    assert_eq!(console.hit.aux,Rect::default());
}
#[test]
fn fullscreen_close_target_consumes_click_and_preserves_draft(){
    use crossterm::event::{MouseEvent,KeyModifiers};
    let mut c=ReaderConsole::new(true);
    c.session_fullscreen=true;
    c.welcome_visible=false;
    c.composer.put("unfinished draft");
    c.modal=Modal::Help(Default::default());
    let area=Rect::new(0,0,100,32);
    c.render_agent(&mut ratatui::buffer::Buffer::empty(area),area);
    let close=c.hit.dialog_close.unwrap();
    let click=Event::Mouse(MouseEvent{kind:MouseEventKind::Down(MouseButton::Left),column:close.x,row:close.y,modifiers:KeyModifiers::NONE});
    assert_eq!(c.close_dialog_click(&click),Some(false));
    assert!(!c.modal.active());
    assert_eq!(c.composer.editor.text(),"unfinished draft");
    c.confirmation_card=grok_ui::confirmation::ConfirmationCard::new("inventory start",&"A".repeat(64),None,Instant::now());
    c.render_agent(&mut ratatui::buffer::Buffer::empty(area),area);
    let close=c.hit.dialog_close.unwrap();
    let click=Event::Mouse(MouseEvent{kind:MouseEventKind::Down(MouseButton::Left),column:close.x,row:close.y,modifiers:KeyModifiers::NONE});
    assert_eq!(c.close_dialog_click(&click),Some(true));
    assert!(c.confirmation_card.is_none());
    assert_eq!(c.composer.editor.text(),"unfinished draft");
}
#[test]
fn dashboard_overlays_draft_without_exposing_background_targets(){
    let mut c=ReaderConsole::new(false);
    c.session_fullscreen=true;c.ready=true;c.welcome_visible=false;
    c.composer.put("unfinished draft");
    let screen=Rect::new(0,0,112,34);
    let mut buf=ratatui::buffer::Buffer::empty(screen);
    c.caps.alternate=true;
    c.render_agent(&mut buf,screen);
    assert_eq!(c.hit.dashboard.unwrap().width,11);
    c.live_monitor=Some(LiveMonitor::new_dashboard(false));
    c.owned_screen=true;
    c.render_fullscreen(&mut buf,screen);
    assert!(c.hit.dashboard.is_none()&&c.hit.dialog_close.is_some());
    assert!(c.hit.output.width<screen.width&&c.hit.output.x>10);
    assert_eq!(c.hit.editor,Rect::default());
    assert_eq!(c.composer.editor.text(),"unfinished draft");
    assert!(c.pending.is_empty());
}
#[test]
fn state_guidance_shares_the_activity_slot_without_moving_the_prompt(){
    let mut c=ReaderConsole::new(true);
    c.session_fullscreen=true;c.ready=true;
    let a=Rect::new(0,0,100,32);
    let render=|c:&mut ReaderConsole|{
        let mut buf=ratatui::buffer::Buffer::empty(a);
        c.render_agent(&mut buf,a);
        let text=buf.content().iter().map(|v|v.symbol()).collect::<String>();
        (c.hit.editor,text.contains("Tip: "))
    };
    let (editor,visible)=render(&mut c);
    assert!(visible);
    c.composer.put("status");
    assert_eq!(render(&mut c),(editor,false));
    c.composer.put("");
    assert!(c.prompt_tip().unwrap().contains("connect <host>"));
    c.endpoint="reader:5084".into();c.reader_changed(true);
    assert!(c.prompt_tip().unwrap().contains("inventory get"));
    c.guidance=None;
    assert_eq!(render(&mut c),(editor,false));
    c.inventory.running=true;
    assert!(c.prompt_tip().unwrap().contains("inventory stop"));
    c.pending.insert(7);
    assert_eq!(c.prompt_tip(),None);
    c.pending.clear();c.inventory.running=false;
    c.endpoint.clear();c.reader_changed(false);
    assert_eq!(render(&mut c),(editor,true));
}
#[test]
fn fullscreen_prompt_stays_when_a_dialog_opens(){
    let mut c=ReaderConsole::new(false);
    c.session_fullscreen=true;
    c.welcome_visible=false;
    c.ready=true;
    let area=Rect::new(0,0,100,32);
    let mut buf=ratatui::buffer::Buffer::empty(area);
    assert!(c.render_agent(&mut buf,area).is_some());
    let prompt=c.hit.editor;
    assert!(prompt.height>0);
    assert!(prompt.y+prompt.height+1>=area.height.saturating_sub(4));
    c.output_log.push("command result");
    c.render_agent(&mut buf,area);
    let mut text=String::new();
    for y in area.y..area.bottom(){for x in area.x..area.right(){text.push_str(buf.cell((x,y)).unwrap().symbol());}}
    assert!(text.contains("command result"));
    c.modal=Modal::Help(Default::default());
    c.render_agent(&mut buf,area);
    assert_eq!(c.hit.editor,prompt);
    assert!(c.hit.aux.width>=24&&c.hit.aux.height>=2);
    assert!(c.hit.aux.y>0&&c.hit.aux.bottom()<area.bottom());
    text.clear();
    for y in area.y..area.bottom(){for x in area.x..area.right(){text.push_str(buf.cell((x,y)).unwrap().symbol());}}
    assert!(text.contains("Keyboard shortcuts"));
    assert_eq!(c.key_owner(),KeyOwner::Help);
    assert!(text.contains("Esc close"));
    assert!(!text.contains("Resize terminal or press Esc"));
    let tiny=Rect::new(0,0,20,8);
    let mut buf=ratatui::buffer::Buffer::empty(tiny);
    c.render_agent(&mut buf,tiny);
    assert_eq!(c.hit.aux,Rect::default());
    assert_eq!(c.key_owner(),KeyOwner::HiddenModal);
}
