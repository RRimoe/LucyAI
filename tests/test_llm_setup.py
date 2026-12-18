"""Network-free checks of the optional local model setup (voice/llm_setup.py)."""
import io
import json
import re
import socket
import tempfile
import unittest
import zipfile
from contextlib import redirect_stdout
from pathlib import Path
from unittest.mock import patch

from voice import brain, llm_setup

REPO = Path(__file__).resolve().parents[1]


class ProfileTests(unittest.TestCase):
    def test_profiles_by_memory(self):
        cases = [
            (4, 0, None), (5.9, 8, None),
            (7.8, 0, "lite"), (7.8, 2, "lite"), (11.9, 0, "lite"),
            (15.8, 0, "standard"), (7.8, 6, "standard"), (31.7, 0, "standard"), (15.8, 6, "standard"),
            (15.8, 8, "performance"), (31.7, 12, "performance"), (7.8, 8, "standard"),
        ]
        for ram, vram, expected in cases:
            self.assertEqual(llm_setup.pick_profile(ram, vram), expected, (ram, vram))

    def test_build(self):
        self.assertEqual(llm_setup.pick_build(0, gpu=True), "cpu")
        self.assertEqual(llm_setup.pick_build(2, gpu=True), "cpu")
        self.assertEqual(llm_setup.pick_build(6, gpu=True), "vulkan")
        self.assertEqual(llm_setup.pick_build(6, gpu=False), "cpu")

    def test_pins(self):
        for name, spec in llm_setup.PROFILES.items():
            self.assertRegex(spec["sha256"], r"^[0-9a-f]{64}$", name)
            self.assertRegex(spec["revision"], r"^[0-9a-f]{40}$", name)
            self.assertTrue(spec["file"].endswith(".gguf") and "Q4_K_M" in spec["file"], name)
            self.assertGreater(spec["size"], 500_000_000, name)
            self.assertRegex(spec["model"], r"^[A-Za-z0-9._-]{1,64}$", name)
            url = llm_setup.HF_URL.format(**spec)
            self.assertTrue(url.startswith("https://huggingface.co/") and spec["revision"] in url, url)
        self.assertRegex(llm_setup.LLAMA_TAG, r"^b\d+$")
        for build, (size, digest) in llm_setup.LLAMA_BUILDS.items():
            self.assertRegex(digest, r"^[0-9a-f]{64}$", build)
            self.assertGreater(size, 1_000_000, build)
            self.assertTrue(llm_setup.LLAMA_URL.format(tag="b1", build=build).startswith("https://github.com/ggml-org/"))


class PathTests(unittest.TestCase):
    def test_confinement(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder).resolve()
            self.assertEqual(llm_setup.inside(root, "tools\\llama\\llama-server.exe"),
                             root / "tools" / "llama" / "llama-server.exe")
            for bad in ("..\\x.exe", "tools/../../x.exe", "/etc/passwd", "\\x.exe", "C:\\Windows\\x.exe",
                        "C:x.exe", "", ".", "a\0b"):
                with self.assertRaises(ValueError, msg=bad):
                    llm_setup.inside(root, bad)

    def test_symlink_escape_is_refused(self):
        with tempfile.TemporaryDirectory() as folder, tempfile.TemporaryDirectory() as elsewhere:
            root = Path(folder)
            try:
                (root / "tools").symlink_to(elsewhere, target_is_directory=True)
            except (OSError, NotImplementedError):
                self.skipTest("symlinks not available")
            with self.assertRaises(ValueError):
                llm_setup.inside(root, "tools\\llama\\llama-server.exe")


class ConfigTests(unittest.TestCase):
    def test_written_config_is_accepted_by_the_planner(self):
        with tempfile.TemporaryDirectory() as folder:
            config = llm_setup.config_for("standard", "cpu", 8081)
            path = llm_setup.write_config(folder, config)
            self.assertEqual(path, Path(folder).resolve() / "models" / "llm.json")
            data = json.loads(path.read_text(encoding="utf-8"))
            self.assertEqual(data, {
                "url": "http://127.0.0.1:8081/v1", "model": "qwen3.5-4b",
                "server": "tools\\llama\\llama-server.exe", "gguf": "models\\llm\\Qwen3.5-4B-Q4_K_M.gguf",
                "ctx": 8192, "profile": "standard", "build": "cpu"})
            self.assertEqual(brain.load_config(path), {"url": "http://127.0.0.1:8081/v1", "model": "qwen3.5-4b"})
            self.assertFalse((path.parent / "llm.json.tmp").exists())

    def test_hand_made_config_is_backed_up(self):
        with tempfile.TemporaryDirectory() as folder:
            models = Path(folder) / "models"
            models.mkdir()
            mine = '{"url": "http://127.0.0.1:9000/v1", "model": "mine"}'
            (models / "llm.json").write_text(mine, encoding="utf-8")
            llm_setup.write_config(folder, llm_setup.config_for("lite", "cpu", 8080))
            self.assertEqual((models / "llm.json.bak").read_text(encoding="utf-8"), mine)
            # A second run replaces our own file without touching the backup.
            llm_setup.write_config(folder, llm_setup.config_for("standard", "cpu", 8080))
            self.assertEqual((models / "llm.json.bak").read_text(encoding="utf-8"), mine)

    def test_config_paths_are_checked(self):
        with tempfile.TemporaryDirectory() as folder:
            config = llm_setup.config_for("lite", "cpu", 8080)
            config["server"] = "..\\..\\evil.exe"
            with self.assertRaises(ValueError):
                llm_setup.write_config(folder, config)
            self.assertFalse((Path(folder) / "models" / "llm.json").exists())

    def test_free_port_skips_busy_ports(self):
        with socket.socket() as busy:
            busy.bind(("127.0.0.1", 0))
            busy.listen(1)
            taken = busy.getsockname()[1]
            self.assertNotEqual(llm_setup.free_port([taken, 0]), taken)
            with self.assertRaises(OSError):
                llm_setup.free_port([taken])


def make_zip(path, names):
    with zipfile.ZipFile(path, "w") as bundle:
        for name in names:
            bundle.writestr(name, b"x")


class ExtractTests(unittest.TestCase):
    def test_only_flat_names(self):
        with tempfile.TemporaryDirectory() as folder:
            archive = Path(folder) / "llama.zip"
            make_zip(archive, ["llama-server.exe", "ggml.dll", "../evil.dll", "sub/x.dll", "/abs.dll",
                               "..\\win.dll", "C:evil.dll", ".hidden"])
            target = Path(folder) / "out"
            llm_setup.extract_llama(archive, target)
            self.assertEqual(sorted(p.name for p in target.iterdir()), ["ggml.dll", "llama-server.exe"])
            self.assertFalse((Path(folder) / "evil.dll").exists())

    def test_server_required(self):
        with tempfile.TemporaryDirectory() as folder:
            archive = Path(folder) / "llama.zip"
            make_zip(archive, ["llama-cli.exe"])
            with self.assertRaises(ValueError):
                llm_setup.extract_llama(archive, Path(folder) / "out")


class FlowTests(unittest.TestCase):
    """main() with the downloads replaced by local files."""

    def fake_download(self, url, size, digest, folder=None, attempts=None):
        self.urls.append(url)
        dest = Path(folder) / url.split("/")[-1]
        if dest.suffix == ".zip":
            make_zip(dest, ["llama-server.exe", "ggml.dll"])
        else:
            dest.write_bytes(b"gguf")
        return dest

    def run_main(self, root, *argv):
        self.urls = []
        out = io.StringIO()
        with patch.object(llm_setup.install, "download", side_effect=self.fake_download), \
                patch.object(llm_setup, "needed_bytes", return_value=0), redirect_stdout(out):
            code = llm_setup.main(list(argv), root=root)
        return code, out.getvalue()

    def test_full_setup(self):
        with tempfile.TemporaryDirectory() as folder:
            code, text = self.run_main(folder, "--ram-gb", "15.8", "--vram-gb", "6", "--gpu", "--yes")
            self.assertEqual(code, 0, text)
            self.assertIn("circa", text)
            root = Path(folder)
            config = json.loads((root / "models" / "llm.json").read_text(encoding="utf-8"))
            self.assertEqual((config["profile"], config["build"]), ("standard", "vulkan"))
            self.assertTrue((root / "tools" / "llama" / "llama-server.exe").is_file())
            self.assertEqual((root / "tools" / "llama" / "lucy-build.txt").read_text().strip(),
                             llm_setup.LLAMA_TAG + " vulkan")
            self.assertFalse(list((root / "tools").glob("*.zip")))
            self.assertTrue(any("huggingface.co/unsloth/Qwen3.5-4B-GGUF/resolve/" in url for url in self.urls))
            self.assertTrue(re.match(r"http://127\.0\.0\.1:80[89]\d/v1$", config["url"]))
            # Second run: llama.cpp is kept, only the model is checked again.
            code, text = self.run_main(folder, "--ram-gb", "15.8", "--vram-gb", "6", "--gpu", "--yes")
            self.assertEqual(code, 0, text)
            self.assertFalse(any(url.endswith(".zip") for url in self.urls))

    def test_switching_profile_removes_the_old_model(self):
        with tempfile.TemporaryDirectory() as folder:
            self.run_main(folder, "--profile", "lite", "--yes", "--ram-gb", "8")
            llm = Path(folder) / "models" / "llm"
            self.assertTrue((llm / "Qwen3.5-2B-Q4_K_M.gguf").exists())
            self.run_main(folder, "--profile", "standard", "--yes", "--ram-gb", "8", "--cpu-only")
            self.assertEqual([p.name for p in llm.iterdir()], ["Qwen3.5-4B-Q4_K_M.gguf"])

    def test_small_pc_and_refusal(self):
        with tempfile.TemporaryDirectory() as folder:
            code, text = self.run_main(folder, "--ram-gb", "4", "--yes")
            self.assertEqual(code, 3)
            self.assertIn("8 GB", text)
            with patch("builtins.input", return_value="n"):
                code, _ = self.run_main(folder, "--ram-gb", "16")
            self.assertEqual(code, 4)
            self.assertEqual(self.urls, [])
            self.assertFalse((Path(folder) / "models" / "llm.json").exists())


class ScriptTests(unittest.TestCase):
    def test_installer_switch_and_wrappers(self):
        text = (REPO / "scripts" / "install.ps1").read_text(encoding="utf-8")
        self.assertIn("[switch]$Llm", text)
        self.assertIn("voice\\llm_setup.py", text)
        for name in ("InstallaModello.cmd", "InstallModel.cmd"):
            body = (REPO / name).read_text(encoding="utf-8")
            self.assertTrue(body.isascii(), name)
        self.assertIn("-Llm", (REPO / "InstallaModello.cmd").read_text())
        self.assertIn("InstallaModello.cmd", (REPO / "InstallModel.cmd").read_text())


if __name__ == "__main__":
    unittest.main()
