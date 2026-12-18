import contextlib
import io
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import install_620
from install_620 import edit, BLOCK
from test_v4 import CONF
import install_v4


class StreamTests(unittest.TestCase):
    def test_isolated_and_reversible(self):
        original, _ = install_v4.prepare(CONF, install_v4.ORIGINAL)
        result = edit(original)
        self.assertEqual(result.replace(BLOCK, ""), original)
        legacy = result.replace(BLOCK, install_620.LEGACY)
        self.assertEqual(edit(legacy), result)
        self.assertEqual(edit(legacy, True), original)
        self.assertNotIn("Playback(", BLOCK)
        self.assertEqual(edit(result), result)
        self.assertEqual(edit(result, True), original)
        self.assertEqual(edit(original, True), original)
        with self.assertRaises(ValueError):
            edit(result.replace("9092", "9999"))
        with self.assertRaises(ValueError):
            edit(original + "exten => 620,1,Answer()\n")

    def test_reload_checks_live_610_and_rolls_back(self):
        original, _ = install_v4.prepare(CONF, install_v4.ORIGINAL)
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder, "extensions.conf")
            path.write_text(original)

            def cli(command):
                installed = BLOCK in path.read_text()
                if command.startswith("core show"):
                    return "0 active channels"
                if command.startswith("module show"):
                    return command.split()[-1] + " Audio 0 Running core"
                if "610@pilot" in command:
                    number = 30 if installed else 24
                    if installed and broken:
                        return "1. Hangup()"
                    return f"1. WaitForNoise(120,1,5) [extensions.conf:{number}]"
                if "620@pilot" in command and installed:
                    return "4. AudioSocket(16690620${AIUUID:8},192.168.77.10:9092)"
                return ""

            with patch.multiple(install_620, CONF=path, cli=cli), patch("os.geteuid", return_value=0):
                broken = True
                with self.assertRaises(RuntimeError):
                    install_620.main(False)
                self.assertEqual(original, path.read_text())
                broken = False
                with contextlib.redirect_stdout(io.StringIO()):
                    install_620.main(False)
                    install_620.main(False)
                    install_620.main(True)
                self.assertEqual(original, path.read_text())


if __name__ == "__main__":
    unittest.main()
