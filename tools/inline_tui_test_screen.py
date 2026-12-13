"""Small cursor-addressed screen assertion helper, not a full terminal emulator."""
import os
import re
import time

# English screen fixtures must not depend on a user's saved /language choice.
# The language-specific test explicitly removes this override.
os.environ["LLRP_TUI_LANG"] = "en-US"

def painted_contains(data, needle):
    """True when the needle is contiguous, or its words were painted with unchanged spaces skipped."""
    if needle in data:
        return True
    stripped = re.sub(r'\x1b\[[0-?]*[ -/]*[@-~]', '', data)
    return ''.join(needle.split()) in ''.join(stripped.split())

def shown(data, needle, rows=32, cols=120):
    return painted_contains(data, needle) or needle in visible_text(data, rows, cols)

def shown_since(data, needle, after=0, rows=32, cols=120):
    if painted_contains(data[after:], needle):
        return True
    if needle not in visible_text(data, rows, cols):
        return False
    if after == 0:
        return True
    return needle not in visible_text(data[:after], rows, cols)

def visible_text(data, rows=32, cols=120):
    # Reconstruct cursor-addressed terminal cells for this ASCII footer assertion.
    # SGR and private mode switches do not change text; this is not a full terminal emulator.
    import re
    import unicodedata
    cells = [[' '] * cols for _ in range(rows)]
    y = x = 0
    for token in re.findall(r'\x1b\[[0-?]*[ -/]*[@-~]|\x1b[^\[]|[^\x1b]', data):
        if token.startswith('\x1b['):
            end = token[-1]
            raw = token[2:-1]
            if raw.startswith(('?', '>', '<', '=')):
                continue
            try:
                args = [int(v or '0') for v in raw.split(';')]
            except ValueError:
                continue
            n = args[0] or 1
            if end in 'Hf':
                y = min(rows-1, max(0, n-1))
                x = min(cols-1, max(0, (args[1] if len(args)>1 else 1)-1))
            elif end == 'G':
                x = min(cols-1, n-1)
            elif end == 'd':
                y = min(rows-1, n-1)
            elif end == 'A':
                y = max(0, y-n)
            elif end == 'B':
                y = min(rows-1, y+n)
            elif end == 'C':
                x = min(cols-1, x+n)
            elif end == 'D':
                x = max(0, x-n)
            elif end == 'K':
                start, stop = (x,cols) if args[0]==0 else ((0,x+1) if args[0]==1 else (0,cols))
                cells[y][start:stop] = [' '] * (stop-start)
            elif end == 'J':
                if args[0] in (2,3):
                    cells = [[' '] * cols for _ in range(rows)]
                elif args[0] == 0:
                    cells[y][x:] = [' '] * (cols-x)
                    for i in range(y+1,rows):cells[i]=[' '] * cols
                elif args[0] == 1:
                    cells[y][:x+1] = [' '] * (x+1)
                    for i in range(y):cells[i]=[' '] * cols
            continue
        if token.startswith('\x1b'):
            continue
        if token == '\r':
            x = 0
        elif token == '\n':
            y = min(rows-1, y+1)
        elif token == '\b':
            x = max(0,x-1)
        elif token.isprintable() and not unicodedata.combining(token):
            if x >= cols:
                x = 0
                y = min(rows-1,y+1)
            cells[y][x] = token
            # A wide glyph replaces both columns, including old narrow text.
            wide = unicodedata.east_asian_width(token) in ('W','F')
            if wide and x+1 < cols:
                cells[y][x+1] = ''
            x += 2 if wide else 1
    return '\n'.join(''.join(row) for row in cells)

def expect_ready(transcript, needle, rows=32, cols=120, timeout=15):
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        if needle in visible_text(transcript(),rows,cols):
            print("PASS:",needle,flush=True)
            return
        time.sleep(.025)
    raise AssertionError("Missing visible readiness "+repr(needle)+"; screen="+ascii(visible_text(transcript(),rows,cols)))


def expect_sim_status(transcript, inventory, frames, rows=32, cols=120, timeout=8):
    """Assert typed fields in the current frame, not unrelated historical text."""
    import re
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        screen=visible_text(transcript(),rows,cols)
        lines=screen.splitlines()
        # Associate the fields with the newest visible status heading.
        headings=[i for i,line in enumerate(lines) if "SIMULATED host | Reader status" in line]
        if headings:
            block=[line.replace("│"," ").replace("|"," ") for line in lines[headings[-1]+1:headings[-1]+15]]
            if any(re.fullmatch(r"\s*Inventory\s+"+re.escape(inventory)+r"\s*",line,re.I) for line in block) and any(re.fullmatch(r"\s*Frame observation\s+"+("On" if frames else "Off")+r"\s*",line) for line in block):
                return
        time.sleep(.05)
    raise AssertionError("Missing current typed SIM status: "+ascii(visible_text(transcript(),rows,cols)))


def sdk_launch_args():
    """Use --package DIR to exercise the actual bundled Host resolution path."""
    import argparse
    from pathlib import Path
    parser=argparse.ArgumentParser()
    parser.add_argument("--package",type=Path,help="Self-contained llrp.exe directory")
    package=parser.parse_args().package
    if package is not None:
        package=package.resolve()
        for item in ("llrp.exe","host/LlrpCli.Host.exe","host/coreclr.dll"):
            if not (package/item).is_file():
                parser.error(f"Missing {package/item}")
        return [str(package/"llrp.exe"),"--sdk"]
    src=Path(__file__).resolve().parents[1]/"src"
    return [str(src/"LlrpCli.Tui/target/debug/llrp-tui.exe"),"--sdk","--host",
            str(src/"LlrpCli.Host/bin/Debug/net10.0/LlrpCli.Host.dll")]
