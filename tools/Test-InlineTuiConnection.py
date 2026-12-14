"""Real loopback connection option parity for the SDK-backed TUI host."""
import json
import queue
import socket
import subprocess
import threading
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HOST = ROOT / "src/LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll"
VIRTUAL = ROOT / "src/LlrpVirtualDevice.Cli/bin/Debug/net10.0/LlrpVirtualDevice.Cli.dll"

def exercise(version, plan_only=False, tag_only=False):
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        port = s.getsockname()[1]
    device = subprocess.Popen(["dotnet", str(VIRTUAL), "run", "--listen", "127.0.0.1",
                               "--port", str(port), "--llrp", version, "--count", "0",
                               *(["--tag", "300833B2DDD901400000CAFE", "--interval-ms", "100"] if tag_only else [])],
                              cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                              text=True, encoding="utf-8", errors="replace")
    p = None
    try:
        lines = queue.Queue()
        def read_device():
            for line in device.stdout:
                lines.put(line)
            lines.put(None)
        threading.Thread(target=read_device, daemon=True).start()
        while True:
            line = lines.get(timeout=20)
            assert line is not None, "Virtual reader exited"
            if "listening on" in line and str(port) in line:
                break
        p = subprocess.Popen(["dotnet", str(HOST), "--sdk"], cwd=ROOT,
                             stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                             text=True, encoding="utf-8")
        events = queue.Queue()
        def read_host():
            for line in p.stdout:
                events.put(json.loads(line))
            events.put(None)
        threading.Thread(target=read_host, daemon=True).start()
        hello = events.get(timeout=20)
        assert hello["type"] == "hello"
        ops = hello["operations"]
        assert len({op["id"] for op in ops}) == len(ops)
        assert len(ops) == 81
        paths = {op["path"]: op for op in ops}
        assert paths["reader connect"]["aliases"] == ["connect"]
        assert paths["reader connect"]["cancellable"]
        assert not paths["inventory start"]["cancellable"]
        assert paths["inventory start"]["requiresConnection"]
        advertised = {name for op in ops for name in [op["path"], *op["aliases"]]}
        assert advertised == set(hello["commands"]) == set(hello["hints"])
        def command(id, text, code):
            p.stdin.write(json.dumps({"id": id, "command": text}) + "\n")
            p.stdin.flush()
            while True:
                event = events.get(timeout=20)
                assert event is not None
                if event["type"] == "result":
                    assert event["id"] == id and event["code"] == code, event
                    return event
        if tag_only:
            assert not paths["protocol encode"]["requiresConnection"]
            inv = {p["name"]:p for p in paths["inventory set"]["parameters"]}
            assert inv["--session"]["choices"] == ["0","1","2","3"]
            assert inv["--mode"]["completionSource"] == "rf-mode"
            assert paths["rospec delete"]["parameters"][0]["completionSource"] == "rospec-id"
            assert paths["tag read"]["parameters"][0]["completionSource"] == "tag-selector"
            config = paths["configuration set"]["parameters"]
            assert any(p["name"] == "event" and p["whenFirst"] == ["event"] for p in config)
            assert any(p["name"] == "--power-index" and p["completionSource"] == "tx-power" for p in config)
            assert any(p["name"] == "--write" and p["repeatable"] for p in paths["tag sequence"]["parameters"])
            assert any(p["name"] == "action" and "copy" in p["choices"] for p in paths["rospec draft"]["parameters"])
            encoded = command(1, f"protocol encode start-rospec --llrp {version} --message-id 42 --rospec-id 700", "ok")["data"]["frame"]
            assert encoded["messageId"] == 42 and encoded["exactRoundtrip"]
            assert command(2, "inspect " + encoded["rawHex"], "ok")["data"]["frame"]["model"] is None
            tree = command(3, "protocol tree " + encoded["rawHex"] + " message.ROSpecID", "ok")["data"]["frame"]
            assert tree["fields"][0]["value"] == "700"
            changed = command(4, "protocol edit " + encoded["rawHex"] + " set message.ROSpecID 701", "ok")["data"]["frame"]
            assert changed["rawHex"] != encoded["rawHex"]
            assert command(5, "validate " + encoded["rawHex"], "ok")["data"]["frame"]["exactRoundtrip"]
            epc = "300833B2DDD901400000CAFE"
            command(6, f"connect 127.0.0.1 {port} --llrp {version} --vendor none", "ok")
            base = f"tag write {epc} --bank user --word 0 --data CAFE --timeout 5"
            preview = command(7, base, "ok")["data"]["mutation"]
            challenge = preview["confirmation"]
            assert preview["outcome"] == "preview" and len(challenge) == 64
            done = command(8, base + " --confirm " + challenge, "ok")["data"]["mutation"]
            assert done["outcome"] == "acknowledged" and done["results"][0]["success"]
            command(9, base + " --confirm " + challenge, "invalid_command")
            assert command(10, f"tag read {epc} --bank user --count 1 --timeout 5", "ok")["data"]["read"]["readDataHex"] == "CAFE"
            sequence = f"tag sequence {epc} --write user:0:BEEF --read user:0:1 --timeout 5"
            preview = command(11, sequence, "ok")["data"]["mutation"]
            result = command(12, sequence + " --confirm " + preview["confirmation"], "ok")["data"]["mutation"]
            assert result["outcome"] == "acknowledged" and result["results"][1]["readDataHex"] == "BEEF"
            assert command(13, "rospec list", "ok")["data"]["total"] == 0
            assert command(14, "accessspec list", "ok")["data"]["total"] == 0
            typed = command(15, "protocol request get-rospecs", "ok")["data"]["exchange"]
            assert typed["outcome"] == "response" and typed["response"]["messageType"] == 36 and not typed["responseExact"]
            encoded = command(16, f"protocol encode get-rospecs --llrp {version} --message-id 123456", "ok")["data"]["frame"]
            raw = command(17, "protocol transact " + encoded["rawHex"] + " --response-type 36", "ok")["data"]["exchange"]
            assert raw["responseExact"] and raw["response"]["messageId"] == 123456 and raw["request"]["rawHex"] == encoded["rawHex"]
            raw_send = "protocol send " + encoded["rawHex"]
            preview = command(18, raw_send, "ok")["data"]["exchange"]
            assert preview["outcome"] == "preview" and preview["confirmation"]
            command(19, "protocol inspect " + encoded["rawHex"], "ok")
            command(20, raw_send + " --confirm " + preview["confirmation"], "invalid_command")
            preview = command(21, raw_send, "ok")["data"]["exchange"]
            sent = command(22, raw_send + " --confirm " + preview["confirmation"], "ok")["data"]["exchange"]
            assert sent["outcome"] == "sent" and sent["reviewRequired"] and sent["response"] is None
            command(23, raw_send, "failed")
            assert command(24, "resources review", "ok")["data"]["reviewRequired"]
            assert not command(25, "resources review --yes", "ok")["data"]["reviewRequired"]
            config = command(26, "protocol request get-reader-config --requested-data KeepaliveSpec", "ok")["data"]["exchange"]
            assert config["status"]["code"] == 0 and config["response"]["model"] == "GET_READER_CONFIG_RESPONSE"
            access = command(27, "protocol request get-accessspecs", "ok")["data"]["exchange"]
            assert access["status"]["code"] == 0 and access["response"]["model"] == "GET_ACCESSSPECS_RESPONSE"
            wrong = command(28, f"protocol encode start-rospec --llrp {version} --message-id 123457 --rospec-id 987654", "ok")["data"]["frame"]
            raw = "protocol transact " + wrong["rawHex"] + " --response-type 32"
            preview = command(29, raw, "ok")["data"]["exchange"]
            rejected = command(30, raw + " --confirm " + preview["confirmation"], "failed")["data"]["exchange"]
            assert rejected["outcome"] == "error_response" and rejected["status"]["code"] != 0 and rejected["responseExact"]
            assert rejected["reviewRequired"]
            command(31, "inventory prepare", "failed")
            command(32, "resources review --yes", "ok")
            assert paths["resources delete-all"]["riskPolicy"] == "strong"
            assert paths["inventory start"]["riskPolicy"] == "dynamic"
            assert paths["plan start"]["riskPolicy"] == "dynamic"
            assert command(33, "resources delete-all", "ok")["data"]["deletion"]["outcome"] == "unchanged"
            command(34, "rospec add --id 810 --yes", "ok")
            command(35, "accessspec add --id 811 --rospec 810 --yes", "ok")
            command(36, "resources delete-all --yes", "invalid_command")
            bulk = command(37, "resources delete-all", "ok")["data"]["deletion"]
            assert bulk["outcome"] == "preview" and len(bulk["resources"]) == 2
            command(38, "resources delete-all --confirm " + bulk["confirmation"], "invalid_command")
            bulk = command(39, "resources delete-all", "ok")["data"]["deletion"]
            result = command(40, 'resources delete-all --authorize "' + bulk["authorization"] + '" --confirm ' + bulk["confirmation"], "ok")["data"]["deletion"]
            assert result["outcome"] == "acknowledged" and result["reviewRequired"]
            command(41, "inventory prepare", "failed")
            review = command(42, "resources review", "ok")["data"]
            assert review["roSpecs"]["total"] == 0 and review["accessSpecs"]["total"] == 0
            command(43, "resources review --yes", "ok")
            unknown_header = (int(encoded["rawHex"][:4], 16) & 0xFC00) | 1022
            unknown = f"{unknown_header:04X}0000000A0001E241"
            raw_unknown = "protocol send " + unknown
            opaque = command(44, raw_unknown, "ok")["data"]["exchange"]
            assert opaque["risk"] == "Strong" and opaque["authorization"]
            command(45, raw_unknown + " --confirm " + opaque["confirmation"], "invalid_command")
            command(46, "rospec add --id 820 --yes", "ok")
            command(47, "accessspec draft new --id 821 --rospec 820 --count 1", "ok")
            # Standard Gen2 Write parameter with a single word, only on disposable virtual resources.
            command(48, "accessspec draft edit replace accessspec.AccessCommand.AccessCommandOpSpecItems.0 hex:01560011000100000000C0000000011234", "ok")
            preview = command(49, "accessspec draft add", "ok")["data"]["preview"]
            assert preview["risk"] == "Review" and preview["resources"][0]["id"] == 821
            command(50, "accessspec draft add --confirm " + preview["confirmation"], "ok")
            preview = command(51, "accessspec enable 821", "ok")["data"]["preview"]
            assert preview["risk"] == "Review"
            command(52, "accessspec list", "ok")
            command(53, "accessspec enable 821 --confirm " + preview["confirmation"], "invalid_command")
            preview = command(54, "rospec enable 820", "ok")["data"]["preview"]
            assert preview["risk"] == "Review" and preview["resources"][0]["id"] == 821
            preview = command(55, "resources delete-all", "ok")["data"]["deletion"]
            command(56, 'resources delete-all --authorize "' + preview["authorization"] + '" --confirm ' + preview["confirmation"], "ok")
            command(57, "resources review --yes", "ok")
            # Ordinary inventory collision recovery: scoped, confirmed, never bulk.
            command(58, "rospec add --id 14150 --yes", "ok")
            command(59, "rospec add --id 900 --yes", "ok")
            command(60, "accessspec add --id 14151 --rospec 14150 --yes", "ok")
            command(61, "accessspec add --id 901 --rospec 900 --yes", "ok")
            preview = command(62, "inventory start", "ok")["data"]["preview"]
            assert preview["action"] == "inventory.start takeover"
            assert {r["id"] for r in preview["resources"]} == {14150,14151}
            assert {r["id"] for r in command(63,"rospec list","ok")["data"]["items"]} == {14150,900}
            command(64, "inventory start --confirm "+preview["confirmation"], "invalid_command")
            preview = command(65, "inventory start", "ok")["data"]["preview"]
            result=command(66, "inventory start --confirm "+preview["confirmation"], "ok")
            assert result["data"]["kind"]=="inventory_intent"
            assert {r["id"] for r in command(67,"rospec list","ok")["data"]["items"]} == {14150,900}
            assert {r["id"] for r in command(68,"accessspec list","ok")["data"]["items"]} == {901}
            command(69,"inventory stop","ok")
            command(70, "exit", "ok")
            p.stdin.close()
            assert p.wait(timeout=20) == 0
            print(f"PASS: {version} tag mutation confirmation and readback", flush=True)
            return
        if plan_only:
            command(119, f"connect 127.0.0.1 {port} --llrp {version} --vendor none", "ok")
            reader = command(120, "status", "ok")["data"]["reader"]
            assert command(121, "plan show", "ok")["data"]["plan"]["definition"] is None
            local = command(122, "plan compile", "ok")["data"]["plan"]
            assert local["definition"]["protocolVersion"] == reader["negotiatedVersion"]
            assert local["definition"]["roSpecHex"] and not local["confirmedDeployment"]
            command(123, "plan compile", "invalid_command")
            command(124, "inventory set --session 3", "ok")
            assert command(125, "plan show", "ok")["data"]["plan"]["definition"] == local["definition"]
            started = command(126, "plan start", "ok")["data"]["plan"]
            assert started["confirmedDeployment"] and started["lifetime"] == "RemoveOnStop"
            command(127, "inventory stop", "failed")
            command(128, "plan release", "failed")
            stopped = command(129, "plan stop", "ok")["data"]["plan"]
            assert stopped["definition"] == local["definition"] and not stopped["confirmedDeployment"]
            retained = command(130, "plan start --retain", "ok")["data"]["plan"]
            assert retained["lifetime"] == "RetainOnStop"
            command(131, "plan stop", "ok")
            command(132, "plan compile --replace", "failed")
            command(133, "plan start", "invalid_command")
            assert command(134, "plan start --retain", "ok")["data"]["plan"]["confirmedDeployment"]
            command(135, "plan stop", "ok")
            preview = command(136, "plan clear", "ok")["data"]["preview"]
            assert preview["action"] == "plan.clear" and preview["resources"]
            assert command(137, "plan clear --confirm " + preview["confirmation"], "ok")["data"]["plan"]["definition"] is None
            command(138, "plan compile", "ok")
            command(139, "reconnect", "failed")
            command(140, "disconnect", "ok")
            command(141, "reconnect", "ok")
            assert command(142, "plan show", "ok")["data"]["plan"]["definition"] is None
            command(143, "inventory set --attached-data on --attached-bank 2 --attached-word-count 4", "ok")
            original = command(144, "plan compile", "ok")["data"]["plan"]["definition"]
            assert original["accessSpecCount"] == 1
            with tempfile.TemporaryDirectory(prefix="llrp plan ") as directory:
                path = Path(directory) / "local plan.json"
                command(145, f'plan export "{path}"', "ok")
                saved = json.loads(path.read_text(encoding="utf-8"))
                assert saved["format"] == "llrpcsharp.inventory-plan"
                assert saved["schemaVersion"] == 1 and saved["protocolVersion"] == reader["negotiatedVersion"]
                assert saved["roSpecHex"] == original["roSpecHex"] and saved["accessSpecHex"] == original["accessSpecHex"]
                command(146, f'plan export "{path}"', "failed")
                command(147, f'plan import "{path}"', "invalid_command")
                command(148, f'plan export "{path}" --overwrite', "ok")
                command(149, "plan clear", "ok")
                imported = command(150, f'plan import "{path}"', "ok")["data"]["plan"]
                assert imported["definition"] == original and not imported["confirmedDeployment"]
                command(151, "plan validate", "ok")
                saved["roSpecHex"] += "00"
                path.write_text(json.dumps(saved), encoding="utf-8")
                command(152, f'plan import "{path}" --replace', "invalid_command")
                assert command(153, "plan show", "ok")["data"]["plan"]["definition"] == original
            tree = command(154, "plan tree", "ok")["data"]
            assert tree["kind"] == "plan_tree"
            priority = command(155, "plan tree rospec.Priority", "ok")["data"]["fields"][0]
            assert priority["editable"] and priority["type"] == "Byte"
            next_priority = "2" if priority["value"] == "1" else "1"
            changed = command(156, "plan set rospec.Priority " + next_priority, "ok")["data"]["plan"]["definition"]
            assert changed["roSpecHex"] != original["roSpecHex"]
            assert changed["accessSpecHex"] == original["accessSpecHex"]
            command(157, "plan set rospec.ROSpecID 0", "invalid_command")
            assert command(158, "plan show", "ok")["data"]["plan"]["definition"] == changed
            command(159, "plan validate", "ok")
            original_id = command(160, "plan tree rospec.ROSpecID", "ok")["data"]["fields"][0]["value"]
            next_id = "43" if original_id == "42" else "42"
            command(161, "plan edit set rospec.ROSpecID " + next_id, "invalid_command")
            paired = command(162, "plan edit set rospec.ROSpecID " + next_id + " --then set accessspecs.0.ROSpecID " + next_id, "ok")["data"]["plan"]["definition"]
            assert paired["roSpecHex"] != changed["roSpecHex"]
            command(163, "plan edit insert accessspecs 1 @accessspecs.0", "invalid_command")
            assert command(164, "plan show", "ok")["data"]["plan"]["definition"] == paired
            original_access_id = command(165, "plan tree accessspecs.0.AccessSpecID", "ok")["data"]["fields"][0]["value"]
            next_access_id = "43" if original_access_id == "42" else "42"
            doubled = command(166, "plan edit insert accessspecs 1 @accessspecs.0 --then set accessspecs.1.AccessSpecID " + next_access_id, "ok")["data"]["plan"]["definition"]
            assert doubled["accessSpecCount"] == 2
            moved = command(167, "plan edit move accessspecs 1 0", "ok")["data"]["plan"]["definition"]
            assert moved["accessSpecHex"] == list(reversed(doubled["accessSpecHex"]))
            assert command(168, "plan edit remove accessspecs 0", "ok")["data"]["plan"]["definition"] == paired
            command(169, "plan validate", "ok")
            command(170, "plan clear", "ok")
            assert command(171, "rospec list", "ok")["data"]["total"] == 0
            command(172, "rospec add --id 100", "invalid_command")
            command(173, "rospec add --id 100 --yes", "ok")
            rows = command(174, "rospec list", "ok")["data"]["items"]
            assert len(rows) == 1 and rows[0]["id"] == 100 and rows[0]["state"] == "Disabled"
            command(175, "accessspec add --id 101 --rospec 100 --count 3 --yes", "ok")
            rows = command(176, "accessspec list", "ok")["data"]["items"]
            assert len(rows) == 1 and rows[0]["id"] == 101 and rows[0]["roSpecId"] == 100
            command(177, "rospec enable 100", "ok")
            command(178, "accessspec enable 101", "ok")
            command(179, "rospec start 100", "ok")
            assert command(180, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            command(181, "rospec stop 100", "ok")
            command(182, "accessspec disable 101", "ok")
            command(183, "accessspec delete 101 --yes", "invalid_command")
            preview = command(184, "accessspec delete 101", "ok")["data"]["deletion"]
            assert preview["outcome"] == "preview" and preview["target"]["id"] == 101
            assert command(185, "accessspec list", "ok")["data"]["total"] == 1
            command(186, "accessspec delete 101 --confirm " + preview["confirmation"], "invalid_command")
            preview = command(187, "accessspec delete 101", "ok")["data"]["deletion"]
            command(188, "accessspec delete 101 --confirm " + preview["confirmation"], "ok")
            command(189, "rospec disable 100", "ok")
            preview = command(190, "rospec delete 100", "ok")["data"]["deletion"]
            assert preview["outcome"] == "preview" and preview["target"]["id"] == 100
            command(191, "rospec delete 100 --confirm " + preview["confirmation"], "ok")
            command(192, "rospec delete 0", "invalid_command")
            assert command(193, "rospec list", "ok")["data"]["total"] == 0
            assert command(194, "accessspec list", "ok")["data"]["total"] == 0
            command(195, "rospec add --id 600 --yes", "ok")
            command(196, "rospec attach 600", "failed")
            run = command(197, "rospec run 600", "ok")["data"]
            assert run["mode"] == "AttachedControl" and run["roSpecId"] == 600 and not run["completed"]
            state = command(198, "inventory status --refresh", "ok")["data"]
            assert state["sessionMode"] == "AttachedControl" and state["sessionRoSpecId"] == 600
            command(199, "inventory stop", "failed")
            command(200, "inventory clear --yes", "failed")
            command(201, "inventory restart", "failed")
            command(202, "rospec detach 600", "failed")
            command(203, "rospec stop 601", "failed")
            command(204, "rospec attach 600", "failed")
            stopped = command(205, "rospec stop 600", "ok")["data"]
            assert stopped["mode"] == "AttachedControl" and stopped["completed"]
            assert command(206, "rospec list", "ok")["data"]["items"][0]["state"] == "Inactive"
            command(207, "rospec start 600", "ok")
            assert command(208, "inventory status", "ok")["data"]["sessionMode"] is None
            attached = command(209, "rospec attach 600", "ok")["data"]
            assert attached["mode"] == "ObservationOnly" and not attached["completed"]
            command(210, "rospec stop 600", "failed")
            command(211, "rospec detach 601", "failed")
            command(212, "rospec delete 600", "failed")
            detached = command(213, "rospec detach 600", "ok")["data"]
            assert detached["mode"] == "ObservationOnly" and detached["completed"]
            assert command(214, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            command(215, "rospec attach 600", "ok")
            command(216, "disconnect", "ok")
            command(217, "reconnect", "ok")
            assert command(218, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            assert command(219, "inventory status", "ok")["data"]["sessionMode"] is None
            command(220, "rospec stop 600", "ok")
            command(221, "rospec disable 600", "ok")
            preview = command(222, "rospec delete 600", "ok")["data"]["deletion"]
            assert preview["outcome"] == "preview" and preview["target"]["id"] == 600
            command(223, "rospec delete 600 --confirm " + preview["confirmation"], "ok")
            assert command(224, "rospec draft show", "ok")["data"]["definition"]["id"] is None
            draft = command(225, "rospec draft new --id 700", "ok")["data"]["definition"]
            assert draft["id"] == 700
            command(226, "rospec draft new --id 800", "invalid_command")
            changed = command(227, "rospec draft edit set rospec.Priority 2", "ok")["data"]["definition"]
            assert changed["id"] == 700
            command(228, "rospec draft edit set rospec.ROSpecID 0", "invalid_command")
            assert command(229, "rospec draft show", "ok")["data"]["definition"] == changed
            access = command(230, "accessspec draft new --id 701 --rospec 700 --count 3", "ok")["data"]["definition"]
            assert access["roSpecId"] == 700 and access["id"] == 701
            tree = command(231, "accessspec draft tree accessspec.ROSpecID", "ok")["data"]
            assert tree["scope"] == "local" and tree["fields"][0]["editable"]
            assert command(232, "rospec list", "ok")["data"]["total"] == 0
            with tempfile.TemporaryDirectory(prefix="llrp resource ") as directory:
                path = Path(directory) / "local rospec.json"
                command(233, f'rospec draft export "{path}"', "ok")
                saved = json.loads(path.read_text(encoding="utf-8"))
                assert saved["format"] == "llrpcsharp.expert-resource" and saved["parameterHex"] == changed["parameterHex"]
                command(234, f'accessspec draft import "{path}" --replace', "invalid_command")
                command(235, "rospec draft clear", "ok")
                assert command(236, f'rospec draft import "{path}"', "ok")["data"]["definition"] == changed
                saved["parameterHex"] += "00"
                path.write_text(json.dumps(saved), encoding="utf-8")
                command(237, f'rospec draft import "{path}" --replace', "invalid_command")
                assert command(238, "rospec draft show", "ok")["data"]["definition"] == changed
            command(239, "rospec draft add invalid", "invalid_command")
            command(240, "rospec draft add", "ok")
            command(241, "accessspec draft add --yes", "ok")
            observed = command(242, "rospec tree 700 rospec.Priority", "ok")["data"]
            assert observed["scope"] == "observed" and observed["fields"][0]["value"] == "2" and not observed["fields"][0]["editable"]
            observed_access = command(243, "accessspec tree 701 accessspec.ROSpecID", "ok")["data"]
            assert observed_access["fields"][0]["value"] == "700" and not observed_access["fields"][0]["editable"]
            command(244, "rospec enable 700", "ok")
            command(245, "rospec start 700", "ok")
            assert command(246, "rospec draft copy 700 --replace", "ok")["data"]["definition"] == changed
            assert command(247, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            command(248, "rospec stop 700", "ok")
            preview = command(249, "accessspec delete 701", "ok")["data"]["deletion"]
            assert preview["outcome"] == "preview" and preview["target"]["id"] == 701
            command(250, "accessspec delete 701 --confirm " + preview["confirmation"], "ok")
            command(251, "rospec disable 700", "ok")
            preview = command(252, "rospec delete 700", "ok")["data"]["deletion"]
            assert preview["outcome"] == "preview" and preview["target"]["id"] == 700
            command(253, "rospec delete 700 --confirm " + preview["confirmation"], "ok")
            command(254, "reconnect", "failed")
            command(255, "disconnect", "ok")
            command(256, "reconnect", "ok")
            assert command(257, "rospec draft show", "ok")["data"]["definition"]["id"] is None
            assert command(258, "accessspec draft show", "ok")["data"]["definition"]["id"] is None
            review = command(259, "resources review", "ok")["data"]
            assert review["kind"] == "expert_review" and not review["reviewRequired"]
            assert review["roSpecs"]["total"] == 0 and review["accessSpecs"]["total"] == 0
            command(260, "rospec add --id 700 --yes", "ok")
            command(261, "rospec add --id 700 --yes", "failed")
            command(262, "rospec delete 700", "failed")
            review = command(263, "resources review", "ok")["data"]
            assert review["reviewRequired"] and review["pending"]["id"] == 700
            assert review["roSpecs"]["total"] == 1
            command(264, "inventory prepare", "failed")
            assert not command(265, "resources review --yes", "ok")["data"]["reviewRequired"]
            preview = command(266, "rospec delete 700", "ok")["data"]["deletion"]
            assert preview["outcome"] == "preview" and preview["target"]["id"] == 700
            command(267, "rospec delete 700 --confirm " + preview["confirmation"], "ok")
            assert command(268, "tag targets", "ok")["data"]["total"] == 0
            command(269, "tag read --count 1", "invalid_command")
            command(270, "tag read-tid tid:", "invalid_command")
            write = "tag write epc:1234 --bank user --word 0 --data CAFE"
            p1 = command(271, write, "ok")["data"]["mutation"]
            assert p1["outcome"] == "preview" and p1["selector"] == "epc:1234"
            command(272, write + " --yes", "invalid_command")
            command(273, write.replace("CAFE", "BEEF") + " --confirm " + p1["confirmation"], "invalid_command")
            command(274, write + " --confirm " + p1["confirmation"], "invalid_command")
            p2 = command(275, write, "ok")["data"]["mutation"]
            command(276, "tag targets", "ok")
            command(277, write + " --confirm " + p2["confirmation"], "invalid_command")
            assert command(278, write + " --dry-run", "ok")["data"]["mutation"]["outcome"] == "dry_run"
            assert command(279, "tag write-epc epc:1234 5678", "ok")["data"]["mutation"]["outcome"] == "preview"
            assert command(280, "tag lock epc:1234 --target user --privilege lock", "ok")["data"]["mutation"]["outcome"] == "preview"
            command(281, "tag lock epc:1234", "invalid_command")
            assert command(282, "tag erase epc:1234 --bank user --count 1", "ok")["data"]["mutation"]["outcome"] == "preview"
            assert command(283, "tag sequence epc:1234 --write user:0:CAFE --read user:0:1", "ok")["data"]["mutation"]["expectedCount"] == 2
            assert not command(284, "tag review", "ok")["data"]["mutation"]["reviewRequired"]
            assert command(285, "rospec list", "ok")["data"]["total"] == 0
            assert command(286, "accessspec list", "ok")["data"]["total"] == 0
            command(287, "exit", "ok")
            p.stdin.close()
            assert p.wait(timeout=20) == 0
            print(f"PASS: {version} isolated Plan lifecycle", flush=True)
            return
        command(1, f"connect 127.0.0.1 {port} --vendor none --vendor auto", "invalid_command")
        command(2, f"reader connect 127.0.0.1 {port} --llrp {version} --vendor none", "ok")
        status = command(3, "READER  STATUS", "ok")["data"]
        assert status["connected"]
        reader = status["reader"]
        assert reader["negotiatedVersion"] == {"1.0.1": "Version101", "1.1": "Version11", "2.0": "Version20"}[version]
        assert reader["connectionState"] == "Ready"
        assert reader["operationState"] == status["inventory"] == "Idle"
        assert reader["host"] == "127.0.0.1" and reader["port"] == port
        assert reader["activeExtensions"] == []
        assert reader["connectionId"]
        connect = f"connect 127.0.0.1 {port} --llrp {version} --vendor none"
        first_id = reader["connectionId"]
        command(4, connect, "ok")
        assert command(5, "status", "ok")["data"]["reader"]["connectionId"] == first_id
        command(6, "reconnect", "ok")
        fresh = command(7, "status", "ok")["data"]["reader"]
        assert fresh["connectionId"] != first_id and fresh["operationState"] == "Idle"
        initial = command(8, "inventory get", "ok")["data"]
        assert initial["kind"] == "inventory_intent"
        basic = {p["option"]: p for p in initial["intent"]["basicParameters"]}
        assert basic["--session"]["choices"] == ["0", "1", "2", "3"]
        assert basic["--antennas"]["choices"][0] == "all"
        assert basic["--antennas"]["maxValue"] > 0
        assert basic["--mode"]["choiceSource"] == "reader"
        assert str(initial["intent"]["modeIndex"]) in basic["--mode"]["choices"]
        assert basic["--tari"]["unit"] == "ns"
        assert basic["--tari"]["ranges"]
        assert any(r["min"] <= initial["intent"]["tari"] <= r["max"] for r in basic["--tari"]["ranges"])
        changed = command(9, "inventory set --antennas 1 --session 1 --population 64", "ok")["data"]
        assert changed["pending"] and changed["intent"]["session"] == 1 and changed["applied"] is None
        validation = command(10, "inventory validate", "ok")["data"]
        assert validation["isValid"] and isinstance(validation["diagnostics"], list)
        assert isinstance(changed["diagnostics"], list)
        prepared = command(11, "inventory prepare", "ok")["data"]
        assert not prepared["pending"] and prepared["applied"]["session"] == 1
        assert command(12, "status", "ok")["data"]["reader"]["operationState"] == "Idle"
        started = command(13, "start", "ok")["data"]
        assert started["kind"] == "inventory_intent" and started["action"] == "inventory.start"
        assert started["isValid"] and isinstance(started["diagnostics"], list) and not started["pending"]
        changed = command(14, "inventory set --session 2", "ok")["data"]
        assert changed["pending"] and changed["intent"]["session"] == 2 and changed["applied"]["session"] == 1
        command(15, "inventory set --session 4", "invalid_command")
        invalid = command(16, "inventory set --antennas 65535 --mode 65535", "failed")["data"]
        assert invalid["kind"] == "settings_validation" and not invalid["isValid"]
        assert invalid["action"] == "inventory.set"
        diagnostics = {d["code"]: d for d in invalid["diagnostics"]}
        assert diagnostics["SET-INV-009"]["severity"] == "Error"
        assert diagnostics["SET-INV-009"]["path"] == "inventory.antennaIds"
        assert diagnostics["SET-INV-033"]["path"] == "inventory.modeIndex"
        assert all(d["message"] for d in diagnostics.values())
        unchanged = command(17, "inventory get", "ok")["data"]
        assert unchanged["intent"] == changed["intent"] and unchanged["applied"] == changed["applied"]
        command(18, "inventory prepare", "failed")
        assert command(19, "status", "ok")["data"]["reader"]["operationState"] == "Inventorying"
        state = command(20, "inventory status --refresh", "ok")["data"]
        assert state["kind"] == "inventory_status" and state["pending"]
        assert state["status"]["operationState"] == "Inventorying"
        assert state["sessionState"] == "Running" and state["intent"]["session"] == 2, state
        assert state["applied"]["session"] == 1
        reports = command(21, "inventory reports", "ok")["data"]
        assert reports["kind"] == "inventory_reports" and reports["total"] == len(reports["reports"]) == 0
        command(22, "inventory restart --unexpected", "invalid_command")
        restart_result = command(23, "inventory restart", "ok")["data"]
        assert restart_result["action"] == "inventory.restart" and restart_result["isValid"]
        assert isinstance(restart_result["diagnostics"], list) and restart_result["applied"]["session"] == 2
        restarted = command(24, "inventory status --refresh", "ok")["data"]
        assert not restarted["pending"] and restarted["applied"]["session"] == 2
        assert restarted["status"]["operationState"] == "Inventorying"
        command(25, "inventory restart", "ok")
        assert command(26, "inventory status", "ok")["data"]["status"]["operationState"] == "Inventorying"
        # Restore pending state for the existing stop/reconnect checks.
        command(27, "inventory set --session 1", "ok")
        command(28, "inventory set --session 2", "ok")
        command(29, "stop", "ok")
        command(30, "reconnect", "failed")
        command(31, "start", "ok")
        deployed = command(32, "inventory get", "ok")["data"]
        assert not deployed["pending"] and deployed["applied"]["session"] == 2
        command(33, "stop", "ok")
        command(34, "start", "ok")
        command(35, "stop", "ok")
        reset = command(36, "inventory reset", "ok")["data"]
        assert reset["pending"] and reset["intent"] == initial["intent"] and reset["applied"]["session"] == 2
        command(37, "inventory clear --yes", "invalid_command")
        preview = command(38, "inventory clear", "ok")["data"]["preview"]
        assert preview["action"] == "inventory.clear" and preview["resources"]
        assert command(39, "inventory get", "ok")["data"]["applied"]["session"] == 2
        command(40, "inventory clear --confirm " + preview["confirmation"], "invalid_command")
        preview = command(41, "inventory clear", "ok")["data"]["preview"]
        cleared = command(42, "inventory clear --confirm " + preview["confirmation"], "ok")["data"]
        assert cleared["pending"] and cleared["intent"] == reset["intent"] and cleared["applied"] is None
        command(43, "start", "ok")
        assert command(44, "inventory get", "ok")["data"]["applied"] == reset["intent"]
        command(45, "stop", "ok")
        command(46, "start", "ok")
        command(47, "reconnect", "failed")
        command(48, connect.replace("--vendor none", "--vendor auto"), "failed")
        active = command(49, "status", "ok")["data"]["reader"]
        assert active["connectionId"] == fresh["connectionId"] and active["operationState"] == "Inventorying"
        command(50, "stop", "ok")
        command(51, connect.replace("--vendor none", "--vendor auto"), "ok")
        switched = command(52, "status", "ok")["data"]["reader"]
        assert switched["connectionId"] != fresh["connectionId"] and switched["operationState"] == "Idle"
        command(53, "reader disconnect", "ok")
        status = command(54, "status", "ok")["data"]
        assert not status["connected"] and status["reader"] is None
        command(55, "reader reconnect", "ok")
        assert command(56, "status", "ok")["data"]["reader"]["operationState"] == "Idle"
        command(57, "reader status unexpected", "invalid_command")
        command(58, "inventory start --unexpected", "invalid_command")
        command(59, "reader", "invalid_command")
        caps = command(60, "caps", "ok")["data"]
        assert caps["kind"] == "capabilities"
        snapshot = caps["capabilities"]
        assert snapshot["maxNumberOfAntennas"] > 0
        assert isinstance(snapshot["txPowers"], list)
        assert isinstance(snapshot["rxSensitivities"], list)
        assert isinstance(snapshot["rfModes"], list)
        assert isinstance(snapshot["resourceLimits"], dict)
        assert command(61, "reader capabilities", "ok")["data"]["capabilities"] == snapshot
        command(62, "reader capabilities unexpected", "invalid_command")
        assert command(63, "inventory prepare", "ok")["data"]["preview"]["action"] == "inventory.prepare takeover"
        command(64, "disconnect", "ok")
        command(65, "caps", "failed")
        command(66, "inventory get", "failed")
        command(67, "reconnect", "ok")
        assert not command(68, "inventory get", "ok")["data"]["pending"]
        with tempfile.TemporaryDirectory(prefix="llrp intent ") as directory:
            path = Path(directory) / "inventory intent.json"
            saved = command(69, f'inventory save "{path}"', "ok")["data"]
            assert path.is_file() and not saved["pending"]
            command(70, "inventory set --session 2", "ok")
            loaded = command(71, f'inventory load "{path}"', "ok")["data"]
            assert loaded["pending"] and loaded["intent"] == saved["intent"] and loaded["applied"] is None
            command(72, "inventory load", "invalid_command")
        # Explicit restart must never adopt resources left by an earlier connection.
        command(73, "inventory restart", "failed")
        foreign = command(74, "inventory status --refresh", "ok")["data"]
        assert foreign["kind"] == "inventory_status"
        assert foreign["status"]["observedState"] == "Synchronized"
        assert foreign["status"]["hasForeignResources"] is True
        assert foreign["status"]["appliedRoSpecId"] is None
        command(75, "inventory status --unexpected", "invalid_command")
        advanced = command(76, "inventory set --start-period-ms 500 --start-trigger periodic --stop-duration-ms 150 --stop-trigger duration --attached-data on --attached-bank 2 --attached-word-count 4 --report-trigger rospec --report-every 0 --report-pc-bits on --report-peak-rssi off", "ok")["data"]
        fields = {p["option"]: p for p in advanced["intent"]["advancedParameters"]}
        assert fields["--start-trigger"]["value"] == "periodic"
        assert fields["--start-period-ms"]["value"] == "500"
        assert fields["--stop-duration-ms"]["value"] == "150"
        assert fields["--attached-word-count"]["value"] == "4"
        assert fields["--report-trigger"]["value"] == "rospec"
        assert fields["--report-pc-bits"]["value"] == "on"
        assert fields["--report-peak-rssi"]["value"] == "off"
        assert fields["--start-gpi-port"]["applicable"] is False
        assert fields["--start-trigger"]["choices"] == ["none", "immediate", "periodic", "gpi"]
        assert "password" not in json.dumps(advanced).lower()
        command(77, "inventory set --start-trigger none --start-period-ms 500", "invalid_command")
        bad = command(78, "inventory set --start-period-ms 0", "failed")["data"]
        assert any(d["code"] == "SET-INV-021" for d in bad["diagnostics"])
        assert command(79, "inventory get", "ok")["data"]["intent"] == advanced["intent"]
        command(80, "inventory reset", "ok")
        denied = command(81, "inventory set --impinj-serialized-tid on", "invalid_command")
        assert "inactive" in denied["text"].lower()
        denied = command(82, "inventory set --zebra-phase on", "invalid_command")
        assert "inactive" in denied["text"].lower()
        generic = command(83, "inventory get", "ok")["data"]
        assert not any(p["option"].startswith(("--impinj-", "--zebra-")) for p in generic["intent"]["advancedParameters"])
        rf = command(84, "inventory set --antennas 1,2 --antenna-rf set,1,1,none,none,none", "ok")["data"]["intent"]
        expected = {"antennaId": 1, "receiverSensitivityIndex": 1, "transmitPowerIndex": None, "hopTableId": None, "channelIndex": None}
        assert expected in rf["antennaConfigurations"], rf["antennaConfigurations"]
        other_rf = [a for a in rf["antennaConfigurations"] if a["antennaId"] != 1]
        command(85, "inventory set --antenna-rf set,1,keep,1,none,none", "failed")
        assert command(86, "inventory get", "ok")["data"]["intent"] == rf
        first = command(87, "inventory set --filter add,1,32,E2,7,Select,Unselect", "ok")["data"]["intent"]
        assert first["filters"][0]["maskHex"] == "E2" and first["filters"][0]["bitLength"] == 7
        second = command(88, "inventory set --filter add,2,0,ABCD,16,DoNothing,Select", "ok")["data"]["intent"]
        moved = command(89, "inventory set --filter move,2,1", "ok")["data"]["intent"]
        assert moved["filters"][0]["maskHex"] == second["filters"][1]["maskHex"]
        assert moved["filters"][1]["maskHex"] == first["filters"][0]["maskHex"]
        command(90, "inventory set --filter remove,3", "invalid_command")
        aware_command = "inventory set --filter set,1,1,32,AA,8,aware,SelectedFlag,AssertSelectedOrStateAAndDeassertSelectedOrStateB --state-aware on --inventory-target StateB --selected-flag Set"
        if moved["collectionMetadata"]["supportsStateAwareSingulation"] is True:
            aware = command(91, aware_command, "ok")["data"]["intent"]
            assert aware["stateAwareSingulation"] == {"target": "StateB", "selectedFlag": "Set"}
            assert aware["filters"][0]["stateAwareAction"]["target"] == "SelectedFlag"
            invalid = command(92, "inventory set --state-aware off", "failed")["data"]
            assert any(d["code"] == "SET-INV-017" for d in invalid["diagnostics"])
            if version == "1.0.1":
                invalid = command(93, "inventory set --selected-flag All", "failed")["data"]
                assert any(d["code"] == "SET-INV-019" for d in invalid["diagnostics"])
            else:
                assert command(94, "inventory set --selected-flag All", "ok")["data"]["intent"]["stateAwareSingulation"]["selectedFlag"] == "All"
        else:
            invalid = command(95, aware_command, "failed")["data"]
            assert any(d["code"] == "SET-INV-018" for d in invalid["diagnostics"])
            assert command(96, "inventory get", "ok")["data"]["intent"] == moved
            assert command(97, "inventory validate", "ok")["data"]["isValid"]
        cleared = command(98, "inventory set --filter clear --state-aware off --antenna-rf remove,1", "ok")["data"]["intent"]
        assert cleared["filters"] == [] and cleared["stateAwareSingulation"] is None and cleared["antennaConfigurations"] == other_rf
        utc_command = "inventory set --start-at-utc 2030-01-01T08:00:00+08:00 --start-period-ms 500 --start-trigger periodic"
        assert isinstance(cleared["collectionMetadata"]["hopTableIds"], list)
        if cleared["collectionMetadata"]["hasUtcClockCapability"] is True:
            utc = command(99, utc_command, "ok")["data"]["intent"]
            fields = {p["option"]: p for p in utc["advancedParameters"]}
            assert fields["--start-at-utc"]["value"] == "2030-01-01T00:00:00.0000000+00:00"
            command(100, "inventory set --start-at-utc 2030-01-01T00:00:00", "invalid_command")
            assert command(101, "inventory get", "ok")["data"]["intent"] == utc
            reset_utc = command(102, "inventory set --start-at-utc none", "ok")["data"]["intent"]
            assert next(p for p in reset_utc["advancedParameters"] if p["option"] == "--start-at-utc")["value"] == "none"
        else:
            invalid = command(103, utc_command, "failed")["data"]
            assert any(d["code"] == "SET-INV-023" for d in invalid["diagnostics"])
        observed = command(104, "configuration show", "ok")["data"]
        assert observed["kind"] == "configuration_read"
        assert observed["vendorParameters"] == []
        metadata = observed["metadata"]
        assert metadata["transmitterTupleRequired"]
        assert "gpi" in metadata["eventNames"]
        assert 1 in metadata["reportedGpoPorts"]
        assert isinstance(metadata["hopTableIds"]["values"], list)
        assert observed["settings"]["settings"]["inventory"] is None
        initial_config = observed["settings"]["settings"]["configuration"]
        before = command(105, "configuration get keepalive", "ok")["data"]["value"]
        assert before["intervalMs"] == initial_config["keepalive"]["intervalMs"]
        preview = command(106, "configuration set keepalive 5000", "ok")["data"]
        assert preview["outcome"] == "preview" and preview["confirmation"]
        assert preview["candidate"]["settings"]["configuration"]["keepalive"]["intervalMs"] == 5000
        assert command(107, "configuration get keepalive", "ok")["data"]["value"] == before
        command(108, "configuration set keepalive 5000 --yes", "invalid_command")
        command(109, "configuration set keepalive 6000 --confirm " + preview["confirmation"], "failed")
        command(110, "configuration set keepalive 5000 --confirm " + preview["confirmation"], "failed")
        preview = command(111, "configuration set keepalive 5000", "ok")["data"]
        result = command(112, "configuration set keepalive 5000 --confirm " + preview["confirmation"], "ok")["data"]
        assert result["outcome"] == "verified"
        assert result["readback"]["settings"]["configuration"]["keepalive"]["intervalMs"] == 5000
        assert result["readback"]["settings"]["configuration"]["events"] == initial_config["events"]
        assert result["readback"]["settings"]["configuration"]["antennas"] == initial_config["antennas"]
        assert command(113, "configuration get keepalive", "ok")["data"]["value"]["intervalMs"] == 5000
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "configuration.json"
            command(114, f'configuration save "{path}"', "ok")
            assert command(115, f'configuration validate "{path}"', "ok")["data"]["isValid"]
            saved = json.loads(path.read_text(encoding="utf-8"))
            saved["settings"]["configuration"]["keepalive"]["intervalMs"] = 6000
            path.write_text(json.dumps(saved), encoding="utf-8")
            file_preview = command(116, f'configuration apply "{path}"', "ok")["data"]
            assert file_preview["outcome"] == "preview"
            saved["settings"]["configuration"]["keepalive"]["intervalMs"] = 7000
            path.write_text(json.dumps(saved), encoding="utf-8")
            command(117, f'configuration apply "{path}" --confirm ' + file_preview["confirmation"], "failed")
            assert command(118, "configuration get keepalive", "ok")["data"]["value"]["intervalMs"] == 5000
        gpi = command(119, "gpi list", "ok")["data"]
        assert gpi["kind"] == "gpio_ports" and gpi["direction"] == "input"
        assert command(120, "gpi status", "ok")["data"]["ports"] == gpi["ports"]
        gpo = command(121, "gpo list", "ok")["data"]
        assert gpo["direction"] == "output"
        assert any(row["port"] == 1 and row["state"] is False for row in gpo["ports"])
        command(122, "gpo set 0 on", "invalid_command")
        command(123, "gpo set 1 on --yes", "invalid_command")
        gp = command(124, "gpo set 1 on", "ok")["data"]
        assert gp["outcome"] == "preview" and gp["before"] is False and gp["requested"] is True
        assert command(125, "gpo list", "ok")["data"]["ports"] == gpo["ports"]
        command(126, "gpo set 2 on --confirm " + gp["confirmation"], "failed")
        command(127, "gpo set 1 on --confirm " + gp["confirmation"], "failed")
        gp = command(128, "gpo set 1 on", "ok")["data"]
        applied = command(129, "gpo set 1 on --confirm " + gp["confirmation"], "ok")["data"]
        assert applied["outcome"] == "verified" and applied["readback"] is True
        assert command(130, "configuration get keepalive", "ok")["data"]["value"]["intervalMs"] == 5000
        assert command(131, "gpo set 1 on", "ok")["data"]["outcome"] == "unchanged"
        local = command(132, "plan compile", "ok")["data"]["plan"]
        rejected = command(133, "plan start", "failed")
        assert "Plan review required" in rejected["text"]
        failed_plan = command(134, "plan show", "ok")["data"]["plan"]
        assert failed_plan["definition"] == local["definition"]
        assert failed_plan["authority"] == "review_required" and not failed_plan["confirmedDeployment"]
        assert command(135, "inventory status --refresh", "ok")["data"]["status"]["hasForeignResources"] is True
        command(136, "exit", "ok")
        p.stdin.close()
        assert p.wait(timeout=20) == 0
        print(f"PASS: {version} connection options, status and disconnect", flush=True)
    finally:
        for process in (p, device):
            if process is not None:
                if process.poll() is None:
                    process.kill()
                process.wait(timeout=10)
                for stream in (process.stdin, process.stdout, process.stderr):
                    if stream and not stream.closed:
                        stream.close()

if __name__ == "__main__":
    for version in ("1.0.1", "1.1", "2.0"):
        exercise(version)
        exercise(version, plan_only=True)
        exercise(version, tag_only=True)
