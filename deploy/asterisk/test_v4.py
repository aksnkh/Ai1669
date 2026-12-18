import contextlib
import io
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import install_v4 as v4


CONF = """[pilot]
exten => 600,1,Answer()
 same => n,Echo()
exten => 610,1,Answer()
 same => n,Playback(/var/lib/asterisk/sounds/custom/ai1669-welcome)
 same => n(listen),Set(ATTEMPT=$[${ATTEMPT}+1])
 same => n,Record(/var/lib/asterisk/ai1669/${AIID}.wav,1,20)
 same => n,TrySystem(/usr/local/bin/ai1669.sh ${AIID})
 same => n,GotoIf($[${ATTEMPT} >= 3]?finish)
 same => n(finish),Hangup()
exten => 610,100,TrySystem(cleanup)
"""


class PilotTests(unittest.TestCase):
    def test_patch(self):
        conf, script = v4.prepare(CONF, v4.ORIGINAL)
        self.assertEqual((conf, script), v4.prepare(conf, script))
        self.assertEqual(conf.replace(v4.NEW, v4.OLD), CONF)
        self.assertLess(conf.index("MixMonitor("), conf.index("WaitForNoise"))
        self.assertLess(conf.index("StopMixMonitor"), conf.index("ai1669.sh"))
        with self.assertRaises(ValueError):
            v4.prepare(CONF.replace("1,20", "2,20"), script)

    def test_retry(self):
        with tempfile.TemporaryDirectory() as folder:
            flag = Path(folder, "1.retry")
            for status in ("Active", "Inactive", "NoSpeech", "UnknownCity", "MultipleCities"):
                Path(folder, "1.headers").write_text("X-Coverage-Status: " + status + "\r\n")
                subprocess.run(["bash", "-ec", "id=1; " + v4.RETRY], cwd=folder, check=True)
                self.assertEqual(flag.exists(), status not in ("Active", "Inactive"))
                flag.unlink(missing_ok=True)

    def test_reload_and_rollback(self):
        with tempfile.TemporaryDirectory() as folder:
            conf, script = Path(folder, "extensions.conf"), Path(folder, "ai1669.sh")
            conf.write_text(CONF)
            script.write_text(v4.ORIGINAL)
            def cli(command):
                if command.startswith("core show application"):
                    return command.split()[-1] + "("
                if command.startswith("core show channels"):
                    return "0 active channels"
                return conf.read_text().replace("610,100,", "100. ") if valid else ""
            with patch.multiple(v4, CONF=conf, SCRIPT=script, cli=cli), patch("os.geteuid", return_value=0):
                valid = False
                with self.assertRaises(RuntimeError):
                    v4.main()
                self.assertEqual((conf.read_text(), script.read_text()), (CONF, v4.ORIGINAL))
                valid = True
                with contextlib.redirect_stdout(io.StringIO()):
                    v4.main()
                self.assertEqual((conf.read_text(), script.read_text()), v4.prepare(CONF, v4.ORIGINAL))


if __name__ == "__main__":
    unittest.main()
