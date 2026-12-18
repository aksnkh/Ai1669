"""Install the pilot 610 recording changes on Debian as root, between calls."""
import os
from pathlib import Path
import re
import subprocess
import tempfile

CONF = Path("/etc/asterisk/extensions.conf")
SCRIPT = Path("/usr/local/bin/ai1669.sh")
OLD = "same => n,Record(/var/lib/asterisk/ai1669/${AIID}.wav,1,20)"
NEW = """same => n,Playback(beep)
 same => n,Set(AI_START=${EPOCH})
 same => n,Set(AI_MON=)
 same => n,MixMonitor(,r(/var/lib/asterisk/ai1669/${AIID}.wav)i(AI_MON))
 same => n,GotoIf($["${AI_MON}" = ""]?finish)
 same => n,WaitForNoise(120,1,5)
 same => n,GotoIf($["${WAITSTATUS}" != "NOISE"]?ai_stop)
 same => n,Set(AI_LEFT=$[20 - (${EPOCH} - ${AI_START})])
 same => n,GotoIf($[${AI_LEFT} <= 0]?ai_stop)
 same => n,WaitForSilence(1000,1,${AI_LEFT})
 same => n(ai_stop),StopMixMonitor(${AI_MON})
 same => n,GotoIf($[${STAT(s,/var/lib/asterisk/ai1669/${AIID}.wav)} <= 44]?finish)"""
RETRY = 'if grep -Eqi "^X-Coverage-Status: *(UnknownCity|NoSpeech|MultipleCities)" "${id}.headers"; then touch "${id}.retry"; fi'
ORIGINAL = RETRY.replace('-Eqi', '-qi').replace('(UnknownCity|NoSpeech|MultipleCities)', 'UnknownCity')


def prepare(conf, script):
    start = conf.index("exten => 610,1,Answer()", conf.index("[pilot]"))
    end = conf.index("exten => 610,100,", start)
    block = conf[start:end]
    if not (block.index("ai1669-welcome)") < block.index("n(listen)") < block.index("TrySystem(/usr/local/bin/ai1669.sh")):
        raise ValueError("Unexpected 610 flow")
    if NEW not in block:
        if block.count(OLD) != 1 or "MixMonitor(" in block or "ai_stop" in block:
            raise ValueError("Unexpected recording rule")
        block = block.replace(OLD, NEW)
    if ORIGINAL in script.splitlines():
        script = script.replace(ORIGINAL, RETRY)
    if script.splitlines().count(RETRY) != 1:
        raise ValueError("Unexpected retry rule")
    subprocess.run(["bash", "-n"], input=script, text=True, check=True)
    return conf[:start] + block + conf[end:], script


def cli(command):
    return subprocess.check_output(["asterisk", "-rx", command], text=True)


def replace(path, text):
    metadata = path.stat()
    with tempfile.NamedTemporaryFile(dir=path.parent, mode="w", delete=False) as tmp:
        tmp.write(text)
        os.fchown(tmp.fileno(), metadata.st_uid, metadata.st_gid)
        os.fchmod(tmp.fileno(), metadata.st_mode & 0o777)
    os.replace(tmp.name, path)


def main():
    if os.geteuid() != 0:
        raise SystemExit("Run as root")
    if not re.search(r"^0 active channels", cli("core show channels count"), re.M):
        raise SystemExit("Wait until there are no active channels")
    for app in ("MixMonitor", "StopMixMonitor", "WaitForNoise", "WaitForSilence"):
        if app + "(" not in cli("core show application " + app):
            raise SystemExit("Missing application " + app)
    before = CONF.read_text(), SCRIPT.read_text()
    after = prepare(*before)
    changed = []
    try:
        for path, old, new in zip((CONF, SCRIPT), before, after):
            if old != new:
                replace(path, new)
                changed.append((path, old))
        cli("dialplan reload")
        live = cli("dialplan show 610@pilot")
        for marker in ("ai1669-welcome", "MixMonitor(", "WaitForNoise(120,1,5)",
                       "WaitForSilence(", "StopMixMonitor(", "ai1669.sh", "100. TrySystem"):
            if marker not in live:
                raise RuntimeError("Missing dialplan entry " + marker)
        print(live)
        print("V4 OK")
    except BaseException:
        for path, old in changed:
            replace(path, old)
        if changed:
            cli("dialplan reload")
        raise


if __name__ == "__main__":
    main()
