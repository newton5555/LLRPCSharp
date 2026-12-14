# Rust UI acceptance run, 2026-12-12

Branch feature/v3-tui, implementation 7fcb402e475d1811a0e267f9961f508d0262936d. Self-contained win-x64 llrp.exe SHA-256 9AC8B53CFDC06DDB15DE5865946534E31A7C51EF21B03DE942AA136549219156. Host and SDK sources unchanged.

## Reader and load

Windows Terminal client area 1113 × 627 pixels unless specified. These captures contain real device identifiers. The physical and Excel checks used the preceding candidate (266AF6462E059F4EC0F25BD8842F206C8155562C113C2D55717353F91FD35211). The subsequent release shortened tag operation summaries by omitting absent fields and distinguishing expected operations in dry runs. The release was exercised against a loopback virtual device.

- Impinj R420, 192.168.40.87, LLRP 1.0.1. [Preflight](qa-before.png) showed one disabled ROSpec and zero AccessSpecs. With operator authorization the [review](qa-review.png) was accepted for 14150 only. This replaced the prior resource. No restore of its previous configuration. No tag writes or device configuration writes during the physical test.
- About 120 seconds of inventory. [Overview](qa-75s.png), [Tags](qa-tags.png), [long EPC](qa-detail.png), [744 × 502](qa-small.png), [filter](qa-filter.png), [final live sample](qa-end.png). Observed 7 tracked EPCs and 731 reads. [Stop](qa-stop.png), [refresh](qa-refreshed.png), [disconnect](qa-disconnect.png). The refreshed operation was Idle, the observation Synchronized and ROSpec 14150 Disabled. The stopped view did not report a final dropped-report count.
- The final build used a 1,024-tag synthetic loopback source, antenna 1, 24-digit EPCs, 100 ms interval setting, 64 tags per round. [Overview](qa-light-over.png), [full retained sample](qa-light-full.png), [stop](qa-stress-stop.png). It tracked 1,024 EPCs and 51,511 reads while the Dashboard retained 32 rows. This measures the observed UI counters only. No latency or throughput guarantee follows from these samples. A separate Rust test permutes 32 rows across 512 redraws at four widths with a selected EPC.
- [Connection refused](qa-fault.png) used a stopped loopback server. The failed operation returned to the prompt.

## Presentation and interaction

| View | Observation | Difference or limit |
|---|---|---|
| [Dark commands](qa-night-commands.png) and [light commands](qa-commands.png) | Compared to the local Grok Build 1.0.106 Commands capture at the same 1113 × 627. Both dialogs span approximately x=174–922 and y=134–535. Both have a grouped search list and three footer hints. | LLRP shows a catalog count and reader groups. Grok shows session groups and a different header. Local reference remains under artifacts/llrp-tui/audit-reference. |
| [Dark](qa-night.png), [light](qa-day.png), [ASCII](qa-ascii.png) | Brand, composer and status remain visible. | LLRP retains its own welcome, square composer and reader guidance. |
| [Help](qa-help.png), [completion](qa-complete.png) | Keyboard actions stay contextual. | Commands and field paths remain English. |
| [Tag dry run](qa-dry.png), [tag review](qa-write-preview.png), [GPIO](qa-gpo.png), [configuration](qa-config.png) | Loopback only. Cancelled mutation previews. Wide detail shows field, before and after. Narrow diff retains stacked values. | Full configuration JSON follows the change grid for review. Strong authorization retains manual entry and the original preview. |
| [Hex](qa-hex.png), [ASCII details](qa-ascii-hex.png), [tree path](qa-tree-path.png) | The tree title identifies the selected path. On a valid payload row c copies the contiguous hex group without offsets. | Bounded retention applies. If a path exceeds the header, p copies it. |
| [Clipboard sample](qa-clipboard.png) | Mouse clicks on all four buttons on the virtual Tags page. WinForms TextBox.Paste matched the clipboard text in all four cases. Excel Worksheet.Paste into A1 for TSV and HTML yielded 2 rows × 4 columns including headings and preserved 001234567890123456789012 exactly. Restored the prior bitmap after the check. | Windows TSV and HTML include a CF_HTML representation with Excel text formatting. CSV and Markdown are plain text. No claim about automatic CSV import or other spreadsheet applications. |

Columns with stable numeric, read-count, resource-ID and EPC roles no longer depend on translated headings for alignment and default sorting. Other untyped values remain text. Export includes the full filtered retained sample, not the complete inventory. Rectangular spreadsheet selection and a remote full-list query are outside this build. Long identifiers may clip in live rows. Use details or copy before acting. Native inline fallback remains text-oriented. Real Diagnostics capture, localization, Zebra acceptance and a release tag are separate work.

## Regression commands

PowerShell from the repository root, with the MSVC Rust toolchain and TERM=xterm-256color for PTY tests. System clipboard disabled for automated PTY runs. The interactive clipboard check above ran separately.

- tools/Test-InlineTui.ps1 built the Host and Rust frontend. Default and no-default-features each passed 421 tests. The fixture-dependent default test is run explicitly by the catalog script.
- tools/Publish-InlineTui.ps1 -Offline replaced artifacts/llrp-tui/win-x64. python tools/Test-InlineTuiPackagePty.py artifacts/llrp-tui/win-x64 passed including relocation and child exit.
- The remaining 12 PTY scripts, seven protocol checks and nine connection scenarios passed. Script names and exit codes follow.

~~~text
Test-InlineTuiSdkPty 0
Test-InlineTuiBlockPty 0
Test-InlineTuiCancellationPty 0
Test-InlineTuiConnection 0
Test-InlineTuiFullscreenPty 0
Test-InlineTuiLiveMonitorPty 0
Test-InlineTuiModalPty 0
Test-InlineTuiPalettePty 0
Test-InlineTuiProtocol 0
Test-InlineTuiPty 0
Test-InlineTuiQuestionPty 0
Test-InlineTuiSearchPty 0
Test-InlineTuiThemePty 0
Test-InlineTuiWelcomePty 0
~~~

## Catalog replay

Run python tools/Test-TuiCatalog.py with Cargo and MSVC on PATH after building the Debug CLI Host and virtual device. The audit executes 81 canonical paths on isolated loopback, using temporary settings and Plan files. Repeated stop and disable steps produce 83 successful result envelopes. Twelve paths returned confirmation previews and no confirmation was submitted by this runner. Rust replayed each envelope at 32, 64, 120 and 180 cells, checking projection consistency and token redaction. This covers Host dispatch and typed rendering, not 81 interactive screenshots or all option combinations. The first EPC-only fixture lacked TID data. The repeatable run uses the repository's data source with both identifiers.

| Catalog path | Result kind | Review token returned |
|---|---|---|
| help | text | no |
| reader connect | text | no |
| reader reconnect | text | no |
| reader status | status | no |
| reader capabilities | capabilities | no |
| inventory get | inventory_intent | no |
| inventory set | inventory_intent | no |
| inventory validate | inventory_intent | no |
| inventory save | inventory_intent | no |
| inventory reset | inventory_intent | no |
| inventory load | inventory_intent | no |
| configuration show | configuration_read | no |
| configuration get | configuration_field | no |
| configuration set | configuration_mutation | yes |
| configuration save | configuration_saved | no |
| configuration validate | settings_validation | no |
| configuration apply | configuration_mutation | no |
| gpi list | gpio_ports | no |
| gpo list | gpio_ports | no |
| gpo set | gpio_mutation | yes |
| protocol encode | protocol_frame | no |
| protocol inspect | protocol_frame | no |
| protocol decode | protocol_frame | no |
| protocol validate | protocol_frame | no |
| protocol tree | protocol_frame | no |
| protocol edit | protocol_frame | no |
| protocol request | protocol_online | no |
| protocol transact | protocol_online | no |
| protocol send | protocol_online | yes |
| inventory prepare | inventory_intent | no |
| inventory start | inventory_intent | no |
| inventory status | inventory_status | no |
| inventory reports | inventory_reports | no |
| tag targets | tag_targets | no |
| tag read | tag_read | no |
| tag read-tid | tag_read | no |
| tag write | tag_mutation | yes |
| tag write-epc | tag_mutation | yes |
| tag lock | tag_mutation | yes |
| tag kill | tag_mutation | yes |
| tag erase | tag_mutation | yes |
| tag sequence | tag_mutation | no |
| tag review | tag_mutation | no |
| inventory restart | inventory_intent | no |
| inventory stop | text | no |
| inventory clear | scoped_clear | yes |
| plan compile | plan | no |
| plan show | plan | no |
| plan validate | plan | no |
| plan tree | plan_tree | no |
| plan set | plan | no |
| plan edit | plan | no |
| plan export | plan | no |
| plan import | plan | no |
| plan start | plan | no |
| plan stop | plan | no |
| plan release | plan | no |
| plan clear | plan | no |
| rospec draft | expert_definition | no |
| accessspec draft | expert_definition | no |
| rospec add | expert_mutation | no |
| rospec list | expert_resources | no |
| rospec tree | expert_tree | no |
| rospec run | expert_session | no |
| rospec stop | expert_mutation | no |
| rospec disable | expert_mutation | no |
| rospec enable | expert_mutation | no |
| rospec start | expert_mutation | no |
| rospec attach | expert_session | no |
| rospec detach | expert_session | no |
| accessspec add | expert_mutation | no |
| accessspec list | expert_resources | no |
| accessspec tree | expert_tree | no |
| accessspec enable | expert_mutation | no |
| accessspec disable | expert_mutation | no |
| accessspec delete | resource_deletion | yes |
| rospec delete | resource_deletion | yes |
| resources review | expert_review | no |
| resources delete-all | bulk_deletion | yes |
| reader disconnect | text | no |
| exit | text | no |
