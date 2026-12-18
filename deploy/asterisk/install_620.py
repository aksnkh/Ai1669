"""Add or remove only the marked 620 extension in the existing pilot context."""
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

CONF = Path("/etc/asterisk/extensions.conf")
MARK = "; Ai1669 stream 620"
LEGACY = """; Ai1669 stream 620 begin
exten => 620,1,Answer()
 same => n,Wait(1)
 same => n,Playback(/var/lib/asterisk/sounds/custom/ai1669-welcome)
 same => n,Playback(beep)
 same => n,AudioSocket(${UUID()},192.168.77.10:9092)
 same => n,Hangup()
; Ai1669 stream 620 end
"""


BLOCK = """; Ai1669 stream 620 begin
exten => 620,1,Answer()
 same => n,Wait(1)
 same => n,Set(AIUUID=${UUID()})
 same => n,AudioSocket(16690620${AIUUID:8},192.168.77.10:9092)
 same => n,Hangup()
; Ai1669 stream 620 end
"""


def edit(text, remove=False):
    pilot = list(re.finditer(r"(?m)^\[pilot\][ \t]*\n", text))
    if len(pilot) != 1:
        raise ValueError("Expected one [pilot] context")
    pos = pilot[0].end()
    if MARK in text:
        existing = LEGACY if text.startswith(LEGACY, pos) else BLOCK
        if not text.startswith(existing, pos) or text.count(MARK) != 2:
            raise ValueError("620 block was edited; refusing to overwrite")
        return text[:pos] + ("" if remove else BLOCK) + text[pos + len(existing):]
    if remove:
        return text
    if re.search(r"(?mi)^\s*exten\s*=>\s*620\s*,", text):
        raise ValueError("620 already configured")
    return text[:pos] + BLOCK + text[pos:]


def cli(command):
    return subprocess.check_output(["asterisk", "-rx", command], text=True, timeout=12)


def require_module(name):
    for attempt in range(2):
        for line in cli("module show like " + name).splitlines():
            if line.split()[:1] == [name] and "Running" in line and "Not Running" not in line:
                return
        if not attempt:
            cli("module load " + name)
    raise RuntimeError("Unavailable Asterisk module: " + name)


def replace(data):
    info = CONF.stat()
    with tempfile.NamedTemporaryFile(dir=CONF.parent, delete=False) as tmp:
        tmp.write(data)
        os.fchown(tmp.fileno(), info.st_uid, info.st_gid)
        os.fchmod(tmp.fileno(), info.st_mode & 0o777)
    os.replace(tmp.name, CONF)


def priorities(number):
    # Source line numbers change when a block is inserted.
    result = cli("dialplan show " + number + "@pilot")
    return [line.split(" [extensions.conf:")[0].strip() for line in result.splitlines()
            if re.search(r"\d+\.\s+\w+\(", line)]


def main(remove):
    if os.geteuid() != 0:
        raise SystemExit("Run as root")
    if not re.search(r"(?m)^\s*0 active channels", cli("core show channels count")):
        raise SystemExit("Wait until there are no active channels")
    old = CONF.read_bytes()
    new = edit(old.decode(), remove).encode()
    original = priorities("610")
    if not any("WaitForNoise(" in line for line in original):
        raise SystemExit("610 V4 not found")
    if not remove:
        if MARK.encode() not in old and priorities("620"):
            raise SystemExit("620 is already routed")
        for module in ("res_audiosocket.so", "app_audiosocket.so", "func_uuid.so"):
            require_module(module)
    try:
        if new != old:
            replace(new)
        cli("dialplan reload")
        active = priorities("620")
        if priorities("610") != original:
            raise RuntimeError("Unexpected change to 610")
        if remove and active:
            raise RuntimeError("620 still present")
        if not remove and not any("AudioSocket(" in line and "16690620" in line and "192.168.77.10:9092" in line for line in active):
            raise RuntimeError("620 did not load")
        print("620 removed" if remove else "620 OK", "- 610 unchanged")
    except BaseException:
        if old != new:
            replace(old)
            cli("dialplan reload")
        raise


if __name__ == "__main__":
    if sys.argv[1:] not in ([], ["--remove"]):
        raise SystemExit("Usage: install_620.py [--remove]")
    main("--remove" in sys.argv)
