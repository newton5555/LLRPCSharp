# Tracked inventory, localization and wire observation

Windows Terminal, 2026-12-12 to 2026-12-13, feature/v3-tui. Client area 1113 × 627 unless otherwise stated. This supplements the [earlier rendering and hardware baseline](acceptance.md). The earlier physical inventory run predates wire capture.

## Inventory and copying

Build fed79f9, win-x64 llrp.exe SHA-256 E31E22012F2D9421FB6A182718C8F394AF00896801238370E5E4A5A438E3A6EE. Loopback virtual reader 1.0.1, 1,024 synthetic numeric EPCs, 100 ms interval setting, 64 tags per round. [Overview](goal-zh-overview.png), [initial synchronization](goal-zh-tags-live.png), [complete live cut](goal-zh-full.png). Second run reached 51,168 reads. After stop, [Chinese](goal-zh-1024.png) and [English](goal-en-stopped.png) both show 1,024 rows with 32 still reported in the sample indicator. Historical command blocks keep their original display language. [Chinese filtered](goal-zh-filter.png), [744 × 502](goal-filter-small.png) and [English filtered](goal-en-filter.png) show the same query. Filter used 22 zeroes, selecting the 99 lowest IDs.

| Clicked format | Full distinct EPCs | Full text characters | Filtered distinct EPCs | Filtered text characters |
| --- | ---: | ---: | ---: | ---: |
| TSV | 1024 | 35863 | 99 | 3498 |
| CSV | 1024 | 35864 | 99 | 3499 |
| HTML | 1024 | 76910 | 99 | 7545 |
| Markdown | 1024 | 46141 | 99 | 4526 |

Each button was clicked in Windows Terminal. TSV and HTML pasted in Excel as 1025 × 4 or 100 × 4, with the first 24-digit EPC including leading zeroes intact. All formats pasted exactly into a multiline Windows Forms text box with MaxLength 1048576. Its default input limit truncated the full set. Clipboard contents restored after testing. CSV consumers can still infer numeric types. Host tracks at most 10,000 EPCs. Reads outside this limit cannot be recovered. The /tags draft picker remains a bounded sample.

## Diagnostics

The loopback overload test left capture enabled outside the viewer. [Reopening](goal-zh-wire.png) showed 1,336 evicted frames, 0 capture drops and 0 dropped inventory reports. [RX type 61 filter](goal-filter-wire.png) and [offset hex](goal-hex.png) show retained frames. This is a best-effort queue. It does not provide lossless packet recording.

Physical Impinj R420, 192.168.40.87, negotiated 1.0.1. Candidate SHA-256 FD6F13B5DB2E9B3904994DE9DCE1EF2687BADB45263CC61FEAB9927254FEE934, after adding local decode and before translating additional status codes. [Chinese launch](final-zh-home.png), [resource list](final-r420-list.png), [ID 5 request and response](final-r420-id.png), [decoded fields](final-r420-fields.png), [refresh](final-r420-idle.png), [disconnect](final-r420-off.png). The observer recorded a 10-byte GET_ROSPECS and 283-byte GET_ROSPECS_RESPONSE around 20:31:23 UTC on 2026-12-12. Decoder showed M_Success, ROSpec 14150 Disabled. No report stream was requested. Capture stopped and retained events cleared before disconnect.

## Limitations

Chinese command palette and [grouped listing](goal-zh-palette.png) were compared against the local Grok commands capture of the same dimensions. Command syntax remains visible alongside descriptions. Result grids and the technical viewer are specific to LLRP. Original Host/SDK text, some less common prompts, raw diagnostic details, protocol field paths, enum codes without display labels and authorization phrases can remain English. No physical capture-on/off inventory benchmark or Zebra qualification is claimed. The physical run did not replace 14150, change configuration or write tags. No portable PCAPNG export or reader-side timestamps.

## Application baseline fa5195b

Self-contained win-x64 executable SHA-256 EC9B596F139783621664DE0A6B2C5155AFE5EBC76DA685CD457A62182F145FA6. [Launch](candidate-zh-launch.png), [Chinese commands](candidate-zh-commands.png) and [English commands](candidate-en-commands.png) were captured in one terminal with a temporary preference directory. The same build connected to the R420 again at 20:36 UTC on 2026-12-12 (04:36 local, Dec 13). [ROSpec listing](candidate-r420-list.png), [idle and synchronized](candidate-r420-status.png), [ID 5 pair](candidate-r420-pair.png), [decoded parameter tree](candidate-r420-tree.png), [disconnect](candidate-r420-off.png). This check also used read-only queries. The reader reported an existing disabled ROSpec. No inventory takeover.

The packaged Host was also run against a temporary virtual 1.0.1 reader with the same 1,024 numeric EPC fixture. After three seconds of warmup each phase polled the private view at approximately 200 ms intervals for 15 seconds. These are illustrative snapshots during other local test activity, with variable virtual traffic. The latency is the local poll round trip, not reader latency. Working set was sampled once after each phase. Frame loss counters are cumulative.

| Capture | Poll p95 ms | Returned frames | Evictions | Capture drops | Inventory report drops | Working set MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Off | 0.93 | 0 | 0 | 0 | 0 | 58.7 |
| On | 0.94 | 1118 | 636 | 0 | 0 | 59.6 |
| Off, draining | 0.71 | 6 | 636 | 0 | 0 | 60.0 |

Stop confirmed 1,024 tracked EPCs, 22,951 reads. A slow consumer can lose wire frames even when inventory reports continue. Working-set samples do not establish a memory ceiling. Turning capture off retains pending frames. Clear explicitly to discard them.

## Regression evidence

- Rust default and no-default-features each passed 426 tests. The default run keeps catalog replay ignored until supplied with real Host responses.
- Test-TuiCatalog.py covered the 81 SDK operation paths with a disposable virtual device. It replayed 83 responses in English and again in Chinese. The isolated replay checks widths 32, 64, 120 and 180, structured details, table indices and token redaction. It does not assert visual equivalence of every command.
- Test-TuiTagView.py covers private IPC, retained snapshots, disconnection, generation boundaries, decoding, malformed-data fallback and capture toggling. Virtual protocol versions 1.0.1, 1.1 and 2.0 passed. The Rust 10,000-row fixture tests full TSV export and a filtered set of 100.
- All 15 non-package Test-InlineTui scripts passed in the final run. English fixtures force en-US so a user's saved zh-CN preference cannot invalidate the test. The language script isolates its config directory and checks both languages. The independent packaged test exercises SDK and SIM startup without dotnet in PATH, shutdown and terminal closure.
- Solution build with --no-restore passed with zero warnings and errors after the virtual test process released its DLLs. During concurrent load two DeveloperDemoTests connections failed (1.0.1 and 1.1). The whole non-hardware solution suite reran with --no-build --filter "FullyQualifiedName!~LlrpSdk.Hardware" -m:2 and passed 1,005 tests across 16 assemblies, including all 148 Interop tests. This rerun does not establish the cause of those disconnects.
- A first correlation assertion looked for any pair of matching IDs after inventory started. During load this failed when the bounded queue no longer had the request. The revised check uses GET_READER_CAPABILITIES and its response before streaming, matching type, session, stream generation, ID and sequence order. Three consecutive runs passed across all three versions.

## Published language and review update

The overwritten win-x64 package is 91,254,791 bytes. The executable SHA-256 is 805779576DBB70E570FEE6B8F0BC9C8E25A8EB79E102EA578B88E5F45B05B4D5. Relative to fa5195b the Rust UI now has additional localized focus, cancellation, copy, viewer and takeover labels. Original Host review text remains visible in addition to the Chinese explanation. The input controller still checks canonical operation and action identifiers.

- On a [disposable virtual reader](zh-virtual-session.png) a disabled ROSpec 14150 was added. The [conflict preview](zh-virtual-review.png) had Cancel selected. [Resize to 744 × 502](zh-virtual-review-small.png) and Esc left the [original disabled resource](zh-virtual-cancel.png) in place.
- On the physical R420 the [localized list](zh-published-reader.png) showed one disabled resource. The [wire pair](zh-published-pair.png) and [original parameter values](zh-published-fields.png) show the matching ID 5 and a successful GET_ROSPECS_RESPONSE at 20:45:20 UTC. Capture was stopped, cleared and the reader disconnected. No takeover was attempted on the physical reader.
- Repeated the bilingual 83-response replay and packaged Host lifecycle check. No SDK public API changes.

## Structured results follow-up

The self-contained win-x64 folder now totals 91,254,279 bytes. llrp.exe SHA-256 is 8142A1BA6781F5C43E93DD7FA66B4081BE333168821D4AAD0E5D83642BBA837C.

- Windows Terminal [1113 × 627](zh-frame-local.png) and [744 × 502](zh-frame-compact.png) show the same local GET_ROSPECS decode (ID 42). Six columns and all four copy actions fit. At the smaller size the command row scrolls above the result.
- [Plan validation](zh-plan-local.png) used the loopback 1.0.1 reader. The first run exposed Idle and none. The published correction displays 空闲 and 无 and keeps the distinction between local validation and device acceptance.
- The 15 debug PTY scripts passed on 67e0822. After the state label fix both Rust suites passed 426 tests each, the isolated 83-result replay passed in both languages at 32, 64, 120 and 180 columns, and the packaged Host lifecycle test passed. Replay checks localized details and redaction. It does not certify every sentence.
- No new physical inventory or SDK changes. The R420 screenshots above belong to the earlier package. Host free text, original warnings and unsupported result codes can still appear in English.

## Session result localization

The overwritten win-x64 folder totals 91,265,543 bytes. llrp.exe SHA-256 is A7CB249ECB7255E13C881F95AF29068F3CBC8D577500D259B828DF12C20B60C9.

- Windows Terminal 1113 × 627 showed [no previous reader and disconnected validation](zh-session-failure.png). The original errors remain visible below the localized recovery instructions.
- [Empty deployment](zh-session-empty.png) used a disposable loopback device only. The new protocolVersion field supplies the negotiated version without echoing the full English connection line. The original message is retained in the native result.
- [Physical R420](zh-session-r420.png) connected at LLRP 1.0.1 and returned the single disabled ROSpec 14150. Disconnected after the read. No physical clear, takeover or inventory.
- Solution build passed with zero warnings and errors. The 16 non-hardware test assemblies passed 1,005 tests. Both Rust configurations passed 426 tests each. The separate catalog replay exercised 85 responses at four widths per language, including a repeated connect and a clear with no deployment. The self-contained package PTY lifecycle check passed.
- All 15 non-package scripts passed on this revision. The ConPTY language script now checks the Chinese reconnect and offline validation guidance and the preserved English error. Remaining localization gaps include the reader report summary, usage errors and free-form workflow descriptions.

## Usage, reports and physical observer backpressure

The current win-x64 folder totals 91,268,615 bytes. llrp.exe SHA-256 is 19A6723AE50D7C761E86AD276E5BC48A050CD6DF791F02741F4F43C12EE87A94.

- Windows Terminal 1113 × 627 shows [invalid protocol arguments](zh-invalid-usage.png) with catalog syntax and the original reason. [Reader reports](zh-reader-reports.png) and [resource review](zh-review-state.png) ran on a disposable 1.0.1 loopback reader. The empty report count is independent of Dashboard telemetry.
- Both Rust suites passed 427 tests each. The dedicated 85-response bilingual replay now asserts report and review text. All 15 interactive scripts passed, including the invalid encode command on ConPTY. Package startup and shutdown passed. The Host source was unchanged since the 1,005-test solution run.
- On the R420, python -E tools/Test-TuiReadOnlyCapture.py 192.168.40.87 ran against the packaged Host. With no polls during 70 GET_ROSPECS queries in 70.03 seconds, the next drain retained 128 frames, matched 64 pairs and reported 12 evictions and zero other drops. Last response ID 74 was 283 bytes. The decoded view returned fields. One further query after capture stopped yielded no frames. Clear reset counters and the Host disconnected and exited. This exercises a stalled consumer without starting inventory. It does not measure streaming tag-report throughput.

## Workflow results and capacity boundary

[Empty tag review](zh-tag-review-empty.png), [GPO review](zh-gpo-review.png) and [unchanged GPO after cancellation](zh-gpo-unchanged.png) are from 31d636b on loopback. The operation result tests distinguish readback mismatch, unavailable readback, unconfirmed writes and tag inspection without independent verification. These negative cases are unit fixtures, not hardware faults.

- python -E tools/Test-TuiTagView.py --capacity uses a local virtual reader with 10,032 synthetic tags. The first 64-per-round attempt timed out after 90 seconds. The simulator rotates a subset of candidates per round. With 512 per round at 100 ms, the packaged Host reached 10,000 tracked EPCs on 1.0.1, 1.1 and 2.0. All three observed 32 untracked reads and zero dropped reports at the first qualifying snapshot. The retained sample remained bounded at 32. Merging the last delta after stop produced the same 10,000 rows as a fresh snapshot. Requests at the final revision returned no changes. Disconnect cleared the view.
- On Windows Terminal the previous Rust build (7053D3EFC0AD) failed twice near this boundary. The second attempt captured the panic in console_layout.rs:178. A lookup for the English warning prefix failed when the warning was Chinese. Monitor groups now use a position determined before formatting. The isolated bilingual replay checks all widths 12–180 with only untracked reads, only dropped reports and both conditions.
- Replacement self-contained folder 91,289,607 bytes, llrp.exe SHA-256 DE7A840A9FAD5DB7A6FAAE3D16F14993FFF5F6C74701EEC6F5F5E6604E7F644C. Both Rust configurations passed 429 tests each, with 85 responses replayed separately. The package lifecycle test passed. The Host was unchanged by the status line fix.
- All 15 debug interactive scripts passed. Windows Terminal showed [10,000 live rows](zh-capacity-live.png), [10,000 stopped rows](zh-capacity-stop.png) and the same 179,075 total reads [after switching to English](en-capacity-stop.png). The 32 untracked reads and 32 sampled EPCs represent independent metrics. A [744 × 502 filtered view](zh-capacity-filter.png) returned 99 of 10,000 rows for 22 zeroes. Live device for these screenshots was a 1.0.1 virtual reader on 127.0.0.1, not the R420.
- Clicked each stopped Tags copy button. Clipboard text had 10,000 occurrences of 10,000 distinct 24-digit EPCs for each format. TSV 347,510 characters, CSV 347,511, HTML 747,597 and Markdown 447,548. Restored the previous clipboard. This count checks the text export, not import by every spreadsheet application.

## Long EPC and exact copy

The self-contained folder totals 91,271,175 bytes. llrp.exe SHA-256 is 4109534642DACABFA09D8FD401BDD5EC665D488263F98DE6386CA7DAD771EF2A.

- A disposable virtual 1.0.1 reader on 127.0.0.1:42852 supplied one 124-character EPC. [Full detail](zh-epc-tall.png) wraps all digits. [First position](zh-epc-compact.png) and [after PageDown](zh-epc-end.png) show the 489 × 382 viewport. A buffer test exercises wheel, page and end positions, prevention of write drafts from detail, resizing and copying a 1,024-character fixture.
- On the previous build clip.exe left an invisible U+FEFF in the text, so checking only the count of numeric IDs missed the extra character. The Windows clipboard now receives null-terminated CF_UNICODETEXT directly. With the last detail lines visible, y produced 124 characters beginning with U+0033. Ordinal comparison against the fixture passed.
- Clicked [all four table buttons](zh-epc-buttons.png) after stopping. Compared the complete clipboard strings against independently constructed strings for EPC, antenna 1, 1,125 reads and RSSI −43. All matched exactly including Chinese headers, delimiters and CRLFs. TSV and CSV each contained 153 characters, HTML 280 and Markdown 200. Restored the previous clipboard. The earlier 10,000-row run checked EPC counts only.
- [Filtered command palette](zh-picker-new.png) shows the translated prefix, query and count. The bilingual replay checked a mixed 盘点RF query and cursor placement in both languages. Both Rust configurations passed 431 tests and the separate 85-response catalog replay passed.
- Two stock history search tests originally saw zero results after fixed polling loops. They now wait for the requested result count with a five-second deadline. All 15 interactive scripts passed after this change. Following the clipboard change the Block, LiveMonitor, Language and Palette scripts and the package lifecycle test passed again.

## Typed diagnostic filtering and link navigation

The win-x64 package totals 91,286,023 bytes. llrp.exe SHA-256 is B3D0415FA30D5D00955BC180FCE67FDDF95074829F2C9C1FA9320647168B070E.

- R420, 192.168.40.87:5084, LLRP 1.0.1. The packaged Chinese console captured [the two GET_ROSPECS observations](zh-diag-query.png) from one read-only rospec list at 03:08:02 UTC. Capture was then stopped.
- [rx type=36](zh-diag-rx.png) narrowed the list to the 283-byte response. Pressing l displayed [link=1.1:5](zh-diag-link.png), including the 10-byte TX request. Enter then t showed [M_Success and ROSpec 14150 Disabled](zh-diag-decoded.png). Esc twice restored the filtered response. The restored screenshot and the pre-link screenshot had identical SHA-256 hashes (5BE0F7BACA4AC72B50C70ABC27A85B41FBF3A8B76665C4A7EE7F32CD048AAC91), so only one copy is retained. Cleared the log and disconnected. No reader mutation or inventory start.
- Automated tests cover cross-session and stream ID reuse, ID 42 vs 420, zero-ID frames, ordinary notices that resemble wire data, incomplete frame decode suppression, and restoration of an existing filter. These are correlation candidates. A reused ID within the same stream can match multiple requests.
- All 15 interactive scripts passed. Both Rust configurations passed 434 tests, plus the isolated 85-response bilingual catalog replay and self-contained package lifecycle test. The Host and SDK were unchanged.

## Chinese parameter guidance in Windows Terminal

- Self-contained win-x64, 91,281,415 bytes, llrp.exe SHA-256 E2F93E821336C62B55024B8C148FF9CF61614E7232DAC98EF045E7D1A121C78F. Package lifecycle passed.
- Connected to a loopback 1.0.1 reader. Checked [14 report options](zh-param-options.png), [numeric draft](zh-param-question.png) and [literal session choices](zh-param-choice.png). The earlier malformed connect line visible behind the dialog came from IME composition. Neither inventory draft was submitted.
- Both Rust configurations passed 435 tests each. Isolated catalog replay checked 81 operations, 254 parameter declarations and 85 responses. All 15 interaction scripts passed before the final size adjustment. Question, Modal, Language and Palette passed again after it.

## Bilingual launcher

- Self-contained win-x64, 91,291,143 bytes, llrp.exe SHA-256 A5C9B9F5E0F4D05C03FE7A043E1B9B67A25A3BC4A3CC3F75AD8C6802CA304326. Both Rust configurations passed 435 tests each.
- Test-InlineTuiPackagePty.py passed with an isolated relocated package. Checked Chinese help before and after --lang, unknown option, mode conflict, missing path and missing bundled Host. ConPTY verified English and Chinese SDK startup, disconnected status and shutdown without dotnet on PATH, plus simulated startup and forced terminal close. No reader operations.

## From sampled targets to all tracked EPCs

- Self-contained win-x64, 91,305,479 bytes, llrp.exe SHA-256 28D11EFE621979FC55299D92890303B90FC74C769EB486D388C5E01B871BB35C. Windows Terminal 1113 × 627, virtual LLRP 1.0.1, 1,024 EPCs, 30,819 reads at stop. [History position](zh-history-range.png) localized.
- After stop, [sample picker](zh-picker.png) showed 32 rows. Query 01024 had [zero sampled matches](zh-picker-empty.png). F5 kept the leading zero and found [one of 1,024 tracked EPCs](zh-picker-full.png), antenna 1, six reads, RSSI -46. No tag access was issued.
- Both Rust configurations passed 436 tests. SDK ConPTY verified empty sample actions, clearing the query, lowercase cafe to CAFE transfer and draft-only selection. Relocated package lifecycle passed. The shortcut requires alternate-screen support and a Host with tracked views. The sample alone is not exhaustive.

## Result detail sorting

- Self-contained win-x64, 91,321,863 bytes, llrp.exe SHA-256 2831078C3D18F18C0B8CF33FA2BEC708A885E5EAAF4DF16FE05BDF2FE56EB16A. Both Rust configurations passed 438 tests, including signed decimals, missing cells, u64 precision, stable ties, section anchoring and restoration. Block viewer ConPTY and relocated package lifecycle passed.
- Windows Terminal 1113 × 627, virtual LLRP 1.0.1, reader capabilities, F4, End. The [reported hop order](zh-freq-order.png) starts at 923.375 MHz. Pressed s then Up and Down. The [sorted projection](zh-freq-sorted.png) stayed on the last table with the sorting indicator visible, from 920.625 to 924.375 MHz. Pressed r for raw output, r again for structured details and End. Restored and initial PNG hashes matched (B5F131DDD3C9A142EDDCD159A0BE474259775CC41B6A0380B096066F51AB75ED). No reader changes.

## Diagnostic decode outcomes and stop backlog

- Self-contained win-x64, 91,318,279 bytes, llrp.exe SHA-256 06D076881C385644597078BF1D0246AE471C3B570D0CCAF2E944D50FF2C61B85. Both Rust configurations passed 439 tests including narrow wrapped fallback messages. Relocated package lifecycle passed.
- Built the solution and the separate debug Host. The first integration run found a stale Host without status. After rebuilding the Host, loopback 1.0.1, 1.1 and 2.0 verified successful decode, invalid header and missing message body. Projection failure and zero-field success were exercised with synthetic Rust replies only.
- The first capacity check assumed no backlog after stop. The revised assertion drains exactly pending in increasing sequence order before checking inactivity. Each debug version retained eight frames after twelve ROSpec queries. The packaged capacity rerun tracked 10,000 EPCs on all three versions, 32 untracked reads and zero dropped inventory reports per version, with post-stop snapshot and clear checks. Capacity testing preceded the additional debug backlog fixture and test request-ID refactor.
- The first .NET nonhardware run passed 1,004 tests and failed DeveloperDemoTests Version20 on disconnect after connection. The isolated 12 demo cases and serial rerun of all 1,005 passed. Cause undetermined. No SDK changes, real inventory takeover or Zebra qualification in this run.

## GPIO completion and scoped resource review

- Self-contained win-x64, 91,325,959 bytes, llrp.exe SHA-256 F2207C37EB7E964ED08DE1444E02175D343E3BA1274DB7FAB47E8CCADE84626C. Both Rust configurations passed 439 tests, plus the bilingual 85-response replay, SDK ConPTY and relocated package lifecycle.
- Windows Terminal 1113 × 627, loopback virtual reader only. [Output port 1 suggested](zh-gpio-ports.png) from gpo list. Discarded the draft. Replay checked that input ports never populate the output source and disconnect clears the candidate.
- Created a disabled virtual ROSpec 14150. [Takeover review](zh-scope-preview.png) shows its state and action, original warning and Cancel selected. After Esc, [rospec list](zh-scope-cancel.png) showed the resource still disabled. A synthetic mixed-scope replay also checks remove versus related-only labels in both languages and ordinary token redaction at four widths. No physical resource changes.

## Embedded operation previews

- Self-contained win-x64, 91,330,055 bytes, llrp.exe SHA-256 42338E571723D35F0745022C7E738734BF358D104FCBF889CE7C2CCD5480B16F. Both Rust configurations passed 440 tests, including repeated operations, ROSpec 0 and verbatim strong authorization. Catalog replay checked 88 Host responses at four widths in English and Chinese. Connection integration passed before the final label adjustment. Relocated package lifecycle passed after it.
- Windows Terminal, disposable loopback reader 1.0.1. AccessSpec draft 711 targeted disabled ROSpec 710. Verified [ordinary review](zh-embedded-review.png) and [744 × 502](zh-embedded-small.png) with C1G2Write visible in one cell and Cancel selected. [After Esc](zh-embedded-cancel.png) the list reported zero AccessSpecs with observation state unknown. No authorization, activation or tag write was submitted in the screenshot run.

## Packaged ConPTY observation

Tested the self-contained win-x64 llrp.exe SHA-256 42338E571723D35F0745022C7E738734BF358D104FCBF889CE7C2CCD5480B16F. The SDK and language scripts now accept --package and start llrp.exe without a Host override. Commands used from the repository root were

```powershell
$env:TERM='xterm-256color'
$env:LLRP_TUI_NO_SYSTEM_CLIPBOARD='1'
python -X utf8 tools/Test-InlineTuiLanguagePty.py --package artifacts/llrp-tui/win-x64
python -X utf8 tools/Test-InlineTuiSdkPty.py --package artifacts/llrp-tui/win-x64
```

- Both scripts exited successfully. The SDK test uses only a disposable loopback reader. During active inventory the UI started capture, left and reopened Diagnostics, stopped capture and filtered RX type 61. It displayed offset 0000 and decoded TagReportData, cleared to zero retained events, then opened Dashboard and selected the known EPC. Inventory subsequently restarted and stopped. No external reader was used for this load test.
- Test-TuiReadOnlyPty.py takes an explicit IPv4 address and optional --port. It uses an isolated preference directory. The loopback run observed request ID 4 and an 18-byte response. The Impinj R420 at 192.168.40.87 returned a 283-byte response to GET_ROSPECS ID 5. Verified the paired request and response, M_Success, Esc filter restoration, retained data and zero dropped, evicted and queued counters after switching from Chinese to English. Cleared the log, disconnected and exited. No RF inventory, configuration, tag operations or resource changes were requested on the physical device.
- Debug rerun on the same source passed both Rust configurations (440 each) and all 15 interaction scripts, including the extended live Diagnostics UI path. The isolated catalog replay is reported separately above.

## Bilingual simulation and SDK help

- Self-contained win-x64, 91,344,903 bytes, llrp.exe SHA-256 906A40E199081E9AA62488FFEB01A9978A9CFF063895083122E58DE99C2C175F. Both Rust configurations passed 440 tests. The isolated replay checked 81 SDK commands and aliases against structured usage, 254 parameter descriptions and 88 Host replies at four widths per language.
- Windows Terminal 1113 × 627. The [English simulation guide](en-sim-help.png) and [Chinese simulation guide](zh-sim-help.png) list the nine simulated commands. The same session displayed [English](en-sim-frame.png) and [Chinese](zh-sim-frame.png) simulated data at offsets 0000 through 0048. The AA55 pattern is a demonstration payload, not a captured KEEPALIVE frame. SDK [help](zh-sdk-help.png) and [F4 parameter details](zh-sdk-parameters.png) were checked offline.
- ConPTY verified Chinese search, simulated monitoring, start, stop, diagnostic cancellation, unknown command recovery, switching back to English, and relocated package lifecycle. Three tests initially expected native text in the structured viewport. Updated them to check the start and end of the hex projection and verified END FRAME DETAIL in the original viewer. Search, simulation, block viewer and palette reruns passed. Host protocol checks covered busy and cancellation IDs. Raw diagnostic event text remains available in the original language.
- The final packaged SDK ConPTY run on a disposable loopback reader also passed, including live Diagnostics, inventory stop and disconnect. No physical reader was used for these changes.
