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
        assert len(ops) == 71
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
            epc = "300833B2DDD901400000CAFE"
            command(1, f"connect 127.0.0.1 {port} --llrp {version} --vendor none", "ok")
            base = f"tag write {epc} --bank user --word 0 --data CAFE --timeout 5"
            preview = command(2, base, "ok")["data"]["mutation"]
            challenge = preview["confirmation"]
            assert preview["outcome"] == "preview" and len(challenge) == 64
            done = command(3, base + " --confirm " + challenge, "ok")["data"]["mutation"]
            assert done["outcome"] == "acknowledged" and done["results"][0]["success"]
            command(4, base + " --confirm " + challenge, "invalid_command")
            assert command(5, f"tag read {epc} --bank user --count 1 --timeout 5", "ok")["data"]["read"]["readDataHex"] == "CAFE"
            sequence = f"tag sequence {epc} --write user:0:BEEF --read user:0:1 --timeout 5"
            preview = command(6, sequence, "ok")["data"]["mutation"]
            result = command(7, sequence + " --confirm " + preview["confirmation"], "ok")["data"]["mutation"]
            assert result["outcome"] == "acknowledged" and result["results"][1]["readDataHex"] == "BEEF"
            assert command(8, "rospec list", "ok")["data"]["total"] == 0
            assert command(9, "accessspec list", "ok")["data"]["total"] == 0
            command(10, "exit", "ok")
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
            command(128, "plan release --yes", "failed")
            stopped = command(129, "plan stop", "ok")["data"]["plan"]
            assert stopped["definition"] == local["definition"] and not stopped["confirmedDeployment"]
            retained = command(130, "plan start --retain", "ok")["data"]["plan"]
            assert retained["lifetime"] == "RetainOnStop"
            command(131, "plan stop", "ok")
            command(132, "plan compile --replace", "failed")
            command(133, "plan start", "invalid_command")
            assert command(134, "plan start --retain", "ok")["data"]["plan"]["confirmedDeployment"]
            command(135, "plan stop", "ok")
            assert command(136, "plan clear --yes", "ok")["data"]["plan"]["definition"] is None
            command(137, "plan compile", "ok")
            command(138, "reconnect", "failed")
            command(139, "disconnect", "ok")
            command(140, "reconnect", "ok")
            assert command(141, "plan show", "ok")["data"]["plan"]["definition"] is None
            command(142, "inventory set --attached-data on --attached-bank 2 --attached-word-count 4", "ok")
            original = command(143, "plan compile", "ok")["data"]["plan"]["definition"]
            assert original["accessSpecCount"] == 1
            with tempfile.TemporaryDirectory(prefix="llrp plan ") as directory:
                path = Path(directory) / "local plan.json"
                command(144, f'plan export "{path}"', "ok")
                saved = json.loads(path.read_text(encoding="utf-8"))
                assert saved["format"] == "llrpcsharp.inventory-plan"
                assert saved["schemaVersion"] == 1 and saved["protocolVersion"] == reader["negotiatedVersion"]
                assert saved["roSpecHex"] == original["roSpecHex"] and saved["accessSpecHex"] == original["accessSpecHex"]
                command(145, f'plan export "{path}"', "failed")
                command(146, f'plan import "{path}"', "invalid_command")
                command(147, f'plan export "{path}" --overwrite', "ok")
                command(148, "plan clear --yes", "ok")
                imported = command(149, f'plan import "{path}"', "ok")["data"]["plan"]
                assert imported["definition"] == original and not imported["confirmedDeployment"]
                command(150, "plan validate", "ok")
                saved["roSpecHex"] += "00"
                path.write_text(json.dumps(saved), encoding="utf-8")
                command(151, f'plan import "{path}" --replace', "invalid_command")
                assert command(152, "plan show", "ok")["data"]["plan"]["definition"] == original
            tree = command(153, "plan tree", "ok")["data"]
            assert tree["kind"] == "plan_tree"
            priority = command(154, "plan tree rospec.Priority", "ok")["data"]["fields"][0]
            assert priority["editable"] and priority["type"] == "Byte"
            next_priority = "2" if priority["value"] == "1" else "1"
            changed = command(155, "plan set rospec.Priority " + next_priority, "ok")["data"]["plan"]["definition"]
            assert changed["roSpecHex"] != original["roSpecHex"]
            assert changed["accessSpecHex"] == original["accessSpecHex"]
            command(156, "plan set rospec.ROSpecID 0", "invalid_command")
            assert command(157, "plan show", "ok")["data"]["plan"]["definition"] == changed
            command(158, "plan validate", "ok")
            original_id = command(159, "plan tree rospec.ROSpecID", "ok")["data"]["fields"][0]["value"]
            next_id = "43" if original_id == "42" else "42"
            command(160, "plan edit set rospec.ROSpecID " + next_id, "invalid_command")
            paired = command(161, "plan edit set rospec.ROSpecID " + next_id + " --then set accessspecs.0.ROSpecID " + next_id, "ok")["data"]["plan"]["definition"]
            assert paired["roSpecHex"] != changed["roSpecHex"]
            command(162, "plan edit insert accessspecs 1 @accessspecs.0", "invalid_command")
            assert command(163, "plan show", "ok")["data"]["plan"]["definition"] == paired
            original_access_id = command(164, "plan tree accessspecs.0.AccessSpecID", "ok")["data"]["fields"][0]["value"]
            next_access_id = "43" if original_access_id == "42" else "42"
            doubled = command(165, "plan edit insert accessspecs 1 @accessspecs.0 --then set accessspecs.1.AccessSpecID " + next_access_id, "ok")["data"]["plan"]["definition"]
            assert doubled["accessSpecCount"] == 2
            moved = command(166, "plan edit move accessspecs 1 0", "ok")["data"]["plan"]["definition"]
            assert moved["accessSpecHex"] == list(reversed(doubled["accessSpecHex"]))
            assert command(167, "plan edit remove accessspecs 0", "ok")["data"]["plan"]["definition"] == paired
            command(168, "plan validate", "ok")
            command(169, "plan clear --yes", "ok")
            assert command(170, "rospec list", "ok")["data"]["total"] == 0
            command(171, "rospec add --id 100", "invalid_command")
            command(172, "rospec add --id 100 --yes", "ok")
            rows = command(173, "rospec list", "ok")["data"]["items"]
            assert len(rows) == 1 and rows[0]["id"] == 100 and rows[0]["state"] == "Disabled"
            command(174, "accessspec add --id 101 --rospec 100 --count 3 --yes", "ok")
            rows = command(175, "accessspec list", "ok")["data"]["items"]
            assert len(rows) == 1 and rows[0]["id"] == 101 and rows[0]["roSpecId"] == 100
            command(176, "rospec enable 100 --yes", "ok")
            command(177, "accessspec enable 101 --yes", "ok")
            command(178, "rospec start 100 --yes", "ok")
            assert command(179, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            command(180, "rospec stop 100 --yes", "ok")
            command(181, "accessspec disable 101 --yes", "ok")
            command(182, "accessspec delete 101 --yes", "ok")
            command(183, "rospec disable 100 --yes", "ok")
            command(184, "rospec delete 100 --yes", "ok")
            command(185, "rospec delete 0 --yes", "invalid_command")
            assert command(186, "rospec list", "ok")["data"]["total"] == 0
            assert command(187, "accessspec list", "ok")["data"]["total"] == 0
            command(188, "rospec add --id 600 --yes", "ok")
            command(189, "rospec attach 600", "failed")
            command(190, "rospec run 600", "invalid_command")
            run = command(191, "rospec run 600 --yes", "ok")["data"]
            assert run["mode"] == "AttachedControl" and run["roSpecId"] == 600 and not run["completed"]
            state = command(192, "inventory status --refresh", "ok")["data"]
            assert state["sessionMode"] == "AttachedControl" and state["sessionRoSpecId"] == 600
            command(193, "inventory stop", "failed")
            command(194, "inventory clear --yes", "failed")
            command(195, "inventory restart", "failed")
            command(196, "rospec detach 600", "failed")
            command(197, "rospec stop 601 --yes", "failed")
            command(198, "rospec attach 600", "failed")
            stopped = command(199, "rospec stop 600 --yes", "ok")["data"]
            assert stopped["mode"] == "AttachedControl" and stopped["completed"]
            assert command(200, "rospec list", "ok")["data"]["items"][0]["state"] == "Inactive"
            command(201, "rospec start 600 --yes", "ok")
            assert command(202, "inventory status", "ok")["data"]["sessionMode"] is None
            attached = command(203, "rospec attach 600", "ok")["data"]
            assert attached["mode"] == "ObservationOnly" and not attached["completed"]
            command(204, "rospec stop 600 --yes", "failed")
            command(205, "rospec detach 601", "failed")
            command(206, "rospec delete 600 --yes", "failed")
            detached = command(207, "rospec detach 600", "ok")["data"]
            assert detached["mode"] == "ObservationOnly" and detached["completed"]
            assert command(208, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            command(209, "rospec attach 600", "ok")
            command(210, "disconnect", "ok")
            command(211, "reconnect", "ok")
            assert command(212, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            assert command(213, "inventory status", "ok")["data"]["sessionMode"] is None
            command(214, "rospec stop 600 --yes", "ok")
            command(215, "rospec disable 600 --yes", "ok")
            command(216, "rospec delete 600 --yes", "ok")
            assert command(217, "rospec draft show", "ok")["data"]["definition"]["id"] is None
            draft = command(218, "rospec draft new --id 700", "ok")["data"]["definition"]
            assert draft["id"] == 700
            command(219, "rospec draft new --id 800", "invalid_command")
            changed = command(220, "rospec draft edit set rospec.Priority 2", "ok")["data"]["definition"]
            assert changed["id"] == 700
            command(221, "rospec draft edit set rospec.ROSpecID 0", "invalid_command")
            assert command(222, "rospec draft show", "ok")["data"]["definition"] == changed
            access = command(223, "accessspec draft new --id 701 --rospec 700 --count 3", "ok")["data"]["definition"]
            assert access["roSpecId"] == 700 and access["id"] == 701
            tree = command(224, "accessspec draft tree accessspec.ROSpecID", "ok")["data"]
            assert tree["scope"] == "local" and tree["fields"][0]["editable"]
            assert command(225, "rospec list", "ok")["data"]["total"] == 0
            with tempfile.TemporaryDirectory(prefix="llrp resource ") as directory:
                path = Path(directory) / "local rospec.json"
                command(226, f'rospec draft export "{path}"', "ok")
                saved = json.loads(path.read_text(encoding="utf-8"))
                assert saved["format"] == "llrpcsharp.expert-resource" and saved["parameterHex"] == changed["parameterHex"]
                command(227, f'accessspec draft import "{path}" --replace', "invalid_command")
                command(228, "rospec draft clear", "ok")
                assert command(229, f'rospec draft import "{path}"', "ok")["data"]["definition"] == changed
                saved["parameterHex"] += "00"
                path.write_text(json.dumps(saved), encoding="utf-8")
                command(230, f'rospec draft import "{path}" --replace', "invalid_command")
                assert command(231, "rospec draft show", "ok")["data"]["definition"] == changed
            command(232, "rospec draft add", "invalid_command")
            command(233, "rospec draft add --yes", "ok")
            command(234, "accessspec draft add --yes", "ok")
            observed = command(235, "rospec tree 700 rospec.Priority", "ok")["data"]
            assert observed["scope"] == "observed" and observed["fields"][0]["value"] == "2" and not observed["fields"][0]["editable"]
            observed_access = command(236, "accessspec tree 701 accessspec.ROSpecID", "ok")["data"]
            assert observed_access["fields"][0]["value"] == "700" and not observed_access["fields"][0]["editable"]
            command(237, "rospec enable 700 --yes", "ok")
            command(238, "rospec start 700 --yes", "ok")
            assert command(239, "rospec draft copy 700 --replace", "ok")["data"]["definition"] == changed
            assert command(240, "rospec list", "ok")["data"]["items"][0]["state"] == "Active"
            command(241, "rospec stop 700 --yes", "ok")
            command(242, "accessspec delete 701 --yes", "ok")
            command(243, "rospec disable 700 --yes", "ok")
            command(244, "rospec delete 700 --yes", "ok")
            command(245, "reconnect", "failed")
            command(246, "disconnect", "ok")
            command(247, "reconnect", "ok")
            assert command(248, "rospec draft show", "ok")["data"]["definition"]["id"] is None
            assert command(249, "accessspec draft show", "ok")["data"]["definition"]["id"] is None
            review = command(250, "resources review", "ok")["data"]
            assert review["kind"] == "expert_review" and not review["reviewRequired"]
            assert review["roSpecs"]["total"] == 0 and review["accessSpecs"]["total"] == 0
            command(251, "rospec add --id 700 --yes", "ok")
            command(252, "rospec add --id 700 --yes", "failed")
            command(253, "rospec delete 700 --yes", "failed")
            review = command(254, "resources review", "ok")["data"]
            assert review["reviewRequired"] and review["pending"]["id"] == 700
            assert review["roSpecs"]["total"] == 1
            command(255, "inventory prepare", "failed")
            assert not command(256, "resources review --yes", "ok")["data"]["reviewRequired"]
            command(257, "rospec delete 700 --yes", "ok")
            assert command(258, "tag targets", "ok")["data"]["total"] == 0
            command(259, "tag read --count 1", "invalid_command")
            command(260, "tag read-tid tid:", "invalid_command")
            write = "tag write epc:1234 --bank user --word 0 --data CAFE"
            p1 = command(261, write, "ok")["data"]["mutation"]
            assert p1["outcome"] == "preview" and p1["selector"] == "epc:1234"
            command(262, write + " --yes", "invalid_command")
            command(263, write.replace("CAFE", "BEEF") + " --confirm " + p1["confirmation"], "invalid_command")
            command(264, write + " --confirm " + p1["confirmation"], "invalid_command")
            p2 = command(265, write, "ok")["data"]["mutation"]
            command(266, "tag targets", "ok")
            command(267, write + " --confirm " + p2["confirmation"], "invalid_command")
            assert command(268, write + " --dry-run", "ok")["data"]["mutation"]["outcome"] == "dry_run"
            assert command(269, "tag write-epc epc:1234 5678", "ok")["data"]["mutation"]["outcome"] == "preview"
            assert command(270, "tag lock epc:1234 --target user --privilege lock", "ok")["data"]["mutation"]["outcome"] == "preview"
            command(271, "tag lock epc:1234", "invalid_command")
            assert command(272, "tag erase epc:1234 --bank user --count 1", "ok")["data"]["mutation"]["outcome"] == "preview"
            assert command(273, "tag sequence epc:1234 --write user:0:CAFE --read user:0:1", "ok")["data"]["mutation"]["expectedCount"] == 2
            assert not command(274, "tag review", "ok")["data"]["mutation"]["reviewRequired"]
            assert command(275, "rospec list", "ok")["data"]["total"] == 0
            assert command(276, "accessspec list", "ok")["data"]["total"] == 0
            command(277, "exit", "ok")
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
        command(37, "inventory clear", "invalid_command")
        assert command(38, "inventory get", "ok")["data"]["applied"]["session"] == 2
        cleared = command(39, "inventory clear --yes", "ok")["data"]
        assert cleared["pending"] and cleared["intent"] == reset["intent"] and cleared["applied"] is None
        command(40, "start", "ok")
        assert command(41, "inventory get", "ok")["data"]["applied"] == reset["intent"]
        command(42, "stop", "ok")
        command(43, "start", "ok")
        command(44, "reconnect", "failed")
        command(45, connect.replace("--vendor none", "--vendor auto"), "failed")
        active = command(46, "status", "ok")["data"]["reader"]
        assert active["connectionId"] == fresh["connectionId"] and active["operationState"] == "Inventorying"
        command(47, "stop", "ok")
        command(48, connect.replace("--vendor none", "--vendor auto"), "ok")
        switched = command(49, "status", "ok")["data"]["reader"]
        assert switched["connectionId"] != fresh["connectionId"] and switched["operationState"] == "Idle"
        command(50, "reader disconnect", "ok")
        status = command(51, "status", "ok")["data"]
        assert not status["connected"] and status["reader"] is None
        command(52, "reader reconnect", "ok")
        assert command(53, "status", "ok")["data"]["reader"]["operationState"] == "Idle"
        command(54, "reader status unexpected", "invalid_command")
        command(55, "inventory start --unexpected", "invalid_command")
        command(56, "reader", "invalid_command")
        caps = command(57, "caps", "ok")["data"]
        assert caps["kind"] == "capabilities"
        snapshot = caps["capabilities"]
        assert snapshot["maxNumberOfAntennas"] > 0
        assert isinstance(snapshot["txPowers"], list)
        assert isinstance(snapshot["rxSensitivities"], list)
        assert isinstance(snapshot["rfModes"], list)
        assert isinstance(snapshot["resourceLimits"], dict)
        assert command(58, "reader capabilities", "ok")["data"]["capabilities"] == snapshot
        command(59, "reader capabilities unexpected", "invalid_command")
        command(60, "inventory prepare", "failed")
        command(61, "disconnect", "ok")
        command(62, "caps", "failed")
        command(63, "inventory get", "failed")
        command(64, "reconnect", "ok")
        assert not command(65, "inventory get", "ok")["data"]["pending"]
        with tempfile.TemporaryDirectory(prefix="llrp intent ") as directory:
            path = Path(directory) / "inventory intent.json"
            saved = command(66, f'inventory save "{path}"', "ok")["data"]
            assert path.is_file() and not saved["pending"]
            command(67, "inventory set --session 2", "ok")
            loaded = command(68, f'inventory load "{path}"', "ok")["data"]
            assert loaded["pending"] and loaded["intent"] == saved["intent"] and loaded["applied"] is None
            command(69, "inventory load", "invalid_command")
        # Explicit restart must never adopt resources left by an earlier connection.
        command(70, "inventory restart", "failed")
        foreign = command(71, "inventory status --refresh", "ok")["data"]
        assert foreign["kind"] == "inventory_status"
        assert foreign["status"]["observedState"] == "Synchronized"
        assert foreign["status"]["hasForeignResources"] is True
        assert foreign["status"]["appliedRoSpecId"] is None
        command(72, "inventory status --unexpected", "invalid_command")
        advanced = command(73, "inventory set --start-period-ms 500 --start-trigger periodic --stop-duration-ms 150 --stop-trigger duration --attached-data on --attached-bank 2 --attached-word-count 4 --report-trigger rospec --report-every 0 --report-pc-bits on --report-peak-rssi off", "ok")["data"]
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
        command(74, "inventory set --start-trigger none --start-period-ms 500", "invalid_command")
        bad = command(75, "inventory set --start-period-ms 0", "failed")["data"]
        assert any(d["code"] == "SET-INV-021" for d in bad["diagnostics"])
        assert command(76, "inventory get", "ok")["data"]["intent"] == advanced["intent"]
        command(77, "inventory reset", "ok")
        denied = command(78, "inventory set --impinj-serialized-tid on", "invalid_command")
        assert "inactive" in denied["text"].lower()
        denied = command(79, "inventory set --zebra-phase on", "invalid_command")
        assert "inactive" in denied["text"].lower()
        generic = command(80, "inventory get", "ok")["data"]
        assert not any(p["option"].startswith(("--impinj-", "--zebra-")) for p in generic["intent"]["advancedParameters"])
        rf = command(81, "inventory set --antennas 1,2 --antenna-rf set,1,1,none,none,none", "ok")["data"]["intent"]
        expected = {"antennaId": 1, "receiverSensitivityIndex": 1, "transmitPowerIndex": None, "hopTableId": None, "channelIndex": None}
        assert expected in rf["antennaConfigurations"], rf["antennaConfigurations"]
        other_rf = [a for a in rf["antennaConfigurations"] if a["antennaId"] != 1]
        command(82, "inventory set --antenna-rf set,1,keep,1,none,none", "failed")
        assert command(83, "inventory get", "ok")["data"]["intent"] == rf
        first = command(84, "inventory set --filter add,1,32,E2,7,Select,Unselect", "ok")["data"]["intent"]
        assert first["filters"][0]["maskHex"] == "E2" and first["filters"][0]["bitLength"] == 7
        second = command(85, "inventory set --filter add,2,0,ABCD,16,DoNothing,Select", "ok")["data"]["intent"]
        moved = command(86, "inventory set --filter move,2,1", "ok")["data"]["intent"]
        assert moved["filters"][0]["maskHex"] == second["filters"][1]["maskHex"]
        assert moved["filters"][1]["maskHex"] == first["filters"][0]["maskHex"]
        command(87, "inventory set --filter remove,3", "invalid_command")
        aware_command = "inventory set --filter set,1,1,32,AA,8,aware,SelectedFlag,AssertSelectedOrStateAAndDeassertSelectedOrStateB --state-aware on --inventory-target StateB --selected-flag Set"
        if moved["collectionMetadata"]["supportsStateAwareSingulation"] is True:
            aware = command(88, aware_command, "ok")["data"]["intent"]
            assert aware["stateAwareSingulation"] == {"target": "StateB", "selectedFlag": "Set"}
            assert aware["filters"][0]["stateAwareAction"]["target"] == "SelectedFlag"
            invalid = command(89, "inventory set --state-aware off", "failed")["data"]
            assert any(d["code"] == "SET-INV-017" for d in invalid["diagnostics"])
            if version == "1.0.1":
                invalid = command(90, "inventory set --selected-flag All", "failed")["data"]
                assert any(d["code"] == "SET-INV-019" for d in invalid["diagnostics"])
            else:
                assert command(90, "inventory set --selected-flag All", "ok")["data"]["intent"]["stateAwareSingulation"]["selectedFlag"] == "All"
        else:
            invalid = command(88, aware_command, "failed")["data"]
            assert any(d["code"] == "SET-INV-018" for d in invalid["diagnostics"])
            assert command(89, "inventory get", "ok")["data"]["intent"] == moved
            assert command(90, "inventory validate", "ok")["data"]["isValid"]
        cleared = command(91, "inventory set --filter clear --state-aware off --antenna-rf remove,1", "ok")["data"]["intent"]
        assert cleared["filters"] == [] and cleared["stateAwareSingulation"] is None and cleared["antennaConfigurations"] == other_rf
        utc_command = "inventory set --start-at-utc 2030-01-01T08:00:00+08:00 --start-period-ms 500 --start-trigger periodic"
        assert isinstance(cleared["collectionMetadata"]["hopTableIds"], list)
        if cleared["collectionMetadata"]["hasUtcClockCapability"] is True:
            utc = command(92, utc_command, "ok")["data"]["intent"]
            fields = {p["option"]: p for p in utc["advancedParameters"]}
            assert fields["--start-at-utc"]["value"] == "2030-01-01T00:00:00.0000000+00:00"
            command(93, "inventory set --start-at-utc 2030-01-01T00:00:00", "invalid_command")
            assert command(94, "inventory get", "ok")["data"]["intent"] == utc
            reset_utc = command(95, "inventory set --start-at-utc none", "ok")["data"]["intent"]
            assert next(p for p in reset_utc["advancedParameters"] if p["option"] == "--start-at-utc")["value"] == "none"
        else:
            invalid = command(92, utc_command, "failed")["data"]
            assert any(d["code"] == "SET-INV-023" for d in invalid["diagnostics"])
        observed = command(96, "configuration show", "ok")["data"]
        assert observed["kind"] == "configuration_read"
        assert observed["vendorParameters"] == []
        metadata = observed["metadata"]
        assert metadata["transmitterTupleRequired"]
        assert "gpi" in metadata["eventNames"]
        assert 1 in metadata["reportedGpoPorts"]
        assert isinstance(metadata["hopTableIds"]["values"], list)
        assert observed["settings"]["settings"]["inventory"] is None
        initial_config = observed["settings"]["settings"]["configuration"]
        before = command(97, "configuration get keepalive", "ok")["data"]["value"]
        assert before["intervalMs"] == initial_config["keepalive"]["intervalMs"]
        preview = command(98, "configuration set keepalive 5000", "ok")["data"]
        assert preview["outcome"] == "preview" and preview["confirmation"]
        assert preview["candidate"]["settings"]["configuration"]["keepalive"]["intervalMs"] == 5000
        assert command(99, "configuration get keepalive", "ok")["data"]["value"] == before
        command(100, "configuration set keepalive 5000 --yes", "invalid_command")
        command(101, "configuration set keepalive 6000 --confirm " + preview["confirmation"], "failed")
        result = command(102, "configuration set keepalive 5000 --confirm " + preview["confirmation"], "ok")["data"]
        assert result["outcome"] == "verified"
        assert result["readback"]["settings"]["configuration"]["keepalive"]["intervalMs"] == 5000
        assert result["readback"]["settings"]["configuration"]["events"] == initial_config["events"]
        assert result["readback"]["settings"]["configuration"]["antennas"] == initial_config["antennas"]
        assert command(103, "configuration get keepalive", "ok")["data"]["value"]["intervalMs"] == 5000
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "configuration.json"
            command(104, f'configuration save "{path}"', "ok")
            assert command(105, f'configuration validate "{path}"', "ok")["data"]["isValid"]
            saved = json.loads(path.read_text(encoding="utf-8"))
            saved["settings"]["configuration"]["keepalive"]["intervalMs"] = 6000
            path.write_text(json.dumps(saved), encoding="utf-8")
            file_preview = command(106, f'configuration apply "{path}"', "ok")["data"]
            assert file_preview["outcome"] == "preview"
            saved["settings"]["configuration"]["keepalive"]["intervalMs"] = 7000
            path.write_text(json.dumps(saved), encoding="utf-8")
            command(107, f'configuration apply "{path}" --confirm ' + file_preview["confirmation"], "failed")
            assert command(108, "configuration get keepalive", "ok")["data"]["value"]["intervalMs"] == 5000
        gpi = command(109, "gpi list", "ok")["data"]
        assert gpi["kind"] == "gpio_ports" and gpi["direction"] == "input"
        assert command(110, "gpi status", "ok")["data"]["ports"] == gpi["ports"]
        gpo = command(111, "gpo list", "ok")["data"]
        assert gpo["direction"] == "output"
        assert any(row["port"] == 1 and row["state"] is False for row in gpo["ports"])
        command(112, "gpo set 0 on", "invalid_command")
        command(113, "gpo set 1 on --yes", "invalid_command")
        gp = command(114, "gpo set 1 on", "ok")["data"]
        assert gp["outcome"] == "preview" and gp["before"] is False and gp["requested"] is True
        assert command(115, "gpo list", "ok")["data"]["ports"] == gpo["ports"]
        command(116, "gpo set 2 on --confirm " + gp["confirmation"], "failed")
        applied = command(117, "gpo set 1 on --confirm " + gp["confirmation"], "ok")["data"]
        assert applied["outcome"] == "verified" and applied["readback"] is True
        assert command(118, "configuration get keepalive", "ok")["data"]["value"]["intervalMs"] == 5000
        assert command(119, "gpo set 1 on", "ok")["data"]["outcome"] == "unchanged"
        local = command(120, "plan compile", "ok")["data"]["plan"]
        rejected = command(121, "plan start", "failed")
        assert "Plan review required" in rejected["text"]
        failed_plan = command(122, "plan show", "ok")["data"]["plan"]
        assert failed_plan["definition"] == local["definition"]
        assert failed_plan["authority"] == "review_required" and not failed_plan["confirmedDeployment"]
        assert command(123, "inventory status --refresh", "ok")["data"]["status"]["hasForeignResources"] is True
        command(124, "exit", "ok")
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
