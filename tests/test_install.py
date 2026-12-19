"""Network-free checks of the model installer and of the install scripts' invariants."""
import hashlib
import http.server
import io
import re
import tarfile
import tempfile
import threading
import unittest
import urllib.error
from pathlib import Path
from unittest.mock import patch

from voice import install

REPO = Path(__file__).resolve().parents[1]


class Handler(http.server.BaseHTTPRequestHandler):
    """Serves in-memory files, with optional Range support and failure injection."""
    files = {}
    ranges = True
    fail_after = None  # Drop the connection after this many body bytes, once.
    log = []

    def do_GET(self):
        type(self).log.append((self.path, self.headers.get("Range")))
        if self.path.startswith("/redirect-http"):
            self.send_response(302)
            self.send_header("Location", "http://127.0.0.1:1/evil")
            self.end_headers()
            return
        data = self.files.get(self.path)
        if data is None:
            self.send_error(404)
            return
        start = 0
        header = self.headers.get("Range")
        if header and self.ranges:
            start = int(re.match(r"bytes=(\d+)-", header).group(1))
            if start >= len(data):
                self.send_response(416)
                self.end_headers()
                return
            self.send_response(206)
            self.send_header("Content-Range", f"bytes {start}-{len(data) - 1}/{len(data)}")
        else:
            self.send_response(200)
        body = data[start:]
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        if type(self).fail_after is not None:
            cut = type(self).fail_after
            type(self).fail_after = None
            self.wfile.write(body[:cut])
            self.wfile.flush()
            self.close_connection = True
            return
        self.wfile.write(body)

    def log_message(self, *args):
        pass


class DownloadTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        cls.url = f"http://127.0.0.1:{cls.server.server_port}"
        threading.Thread(target=cls.server.serve_forever, daemon=True).start()

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.server.server_close()

    def setUp(self):
        self.data = bytes(range(256)) * 4000  # About 1 MB, several chunks.
        self.digest = hashlib.sha256(self.data).hexdigest()
        Handler.files = {"/model.bin": self.data}
        Handler.ranges = True
        Handler.fail_after = None
        Handler.log = []
        self.tmp = tempfile.TemporaryDirectory()
        self.folder = Path(self.tmp.name)
        for patcher in (patch.object(install, "SCHEMES", ("https", "http")),
                        patch.object(install.time, "sleep"),
                        patch("builtins.print")):
            patcher.start()
            self.addCleanup(patcher.stop)

    def tearDown(self):
        self.tmp.cleanup()

    def get(self, digest=None, attempts=3):
        return install.download(self.url + "/model.bin", len(self.data), digest or self.digest,
                                folder=self.folder, attempts=attempts)

    def test_download_verifies_hash(self):
        dest = self.get()
        self.assertEqual(dest.read_bytes(), self.data)
        self.assertFalse((self.folder / "model.bin.part").exists())

    def test_hash_mismatch_is_rejected(self):
        with self.assertRaises(ValueError):
            self.get(digest="0" * 64)
        self.assertFalse((self.folder / "model.bin").exists())
        self.assertFalse((self.folder / "model.bin.part").exists())

    def test_valid_file_is_not_downloaded_again(self):
        (self.folder / "model.bin").write_bytes(self.data)
        self.get()
        self.assertEqual(Handler.log, [])

    def test_corrupt_file_is_replaced(self):
        (self.folder / "model.bin").write_bytes(b"x" * len(self.data))
        self.assertEqual(self.get().read_bytes(), self.data)

    def test_resume_with_range(self):
        (self.folder / "model.bin.part").write_bytes(self.data[:300_000])
        self.assertEqual(self.get().read_bytes(), self.data)
        self.assertEqual(Handler.log, [("/model.bin", "bytes=300000-")])

    def test_resume_without_range_support_starts_again(self):
        Handler.ranges = False
        (self.folder / "model.bin.part").write_bytes(b"garbage")
        self.assertEqual(self.get().read_bytes(), self.data)

    def test_interrupted_download_retries_and_resumes(self):
        Handler.fail_after = 200_000
        self.assertEqual(self.get().read_bytes(), self.data)
        self.assertEqual(Handler.log[0], ("/model.bin", None))
        self.assertEqual(Handler.log[1][0], "/model.bin")
        self.assertRegex(Handler.log[1][1], r"bytes=\d+-")

    def test_oversized_partial_file_is_discarded(self):
        (self.folder / "model.bin.part").write_bytes(self.data + b"extra")
        self.assertEqual(self.get().read_bytes(), self.data)

    def test_missing_file_is_not_retried(self):
        with self.assertRaises(urllib.error.HTTPError):
            install.download(self.url + "/missing.bin", 10, "0" * 64, folder=self.folder, attempts=3)
        self.assertEqual(len(Handler.log), 1)

    def test_plain_http_is_refused(self):
        with patch.object(install, "SCHEMES", ("https",)), self.assertRaises(ValueError):
            self.get()
        self.assertEqual(Handler.log, [])

    def test_redirect_to_other_scheme_is_refused(self):
        with patch.object(install, "SCHEMES", ("https",)), self.assertRaises(ValueError):
            install.SafeRedirects().redirect_request(None, None, 302, "Found", {}, "http://x/evil")

    def test_redirect_is_checked_during_download(self):
        with patch.object(install, "SCHEMES", ("https", "http")), \
                patch.object(install, "check_scheme", side_effect=[None, ValueError("insecure")]):
            with self.assertRaises(ValueError):
                install.download(self.url + "/redirect-http", 10, "0" * 64, folder=self.folder, attempts=1)


def make_tar(path, members):
    with tarfile.open(path, "w:bz2") as tar:
        for name, kind, data in members:
            info = tarfile.TarInfo(name)
            if kind == "file":
                info.size = len(data)
                tar.addfile(info, io.BytesIO(data))
            elif kind == "symlink":
                info.type = tarfile.SYMTYPE
                info.linkname = data
                tar.addfile(info)
            elif kind == "hardlink":
                info.type = tarfile.LNKTYPE
                info.linkname = data
                tar.addfile(info)


class ExtractTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.base = Path(self.tmp.name)
        self.out = self.base / "models" / "parakeet"

    def tearDown(self):
        self.tmp.cleanup()

    def test_expected_files_are_extracted(self):
        archive = self.base / "a.tar.bz2"
        make_tar(archive, [(f"{install.ASR}/{name}", "file", name.encode()) for name in install.FILES]
                 + [(f"{install.ASR}/test_wavs/0.wav", "file", b"wav")])
        install.extract(archive, self.out)
        self.assertEqual(sorted(p.name for p in self.out.iterdir()), sorted(install.FILES))
        self.assertEqual((self.out / "tokens.txt").read_bytes(), b"tokens.txt")

    def test_unsafe_members_are_never_written(self):
        archive = self.base / "evil.tar.bz2"
        make_tar(archive, [
            ("../tokens.txt", "file", b"evil"),
            (f"{install.ASR}/../../tokens.txt", "file", b"evil"),
            ("/tmp/tokens.txt", "file", b"evil"),
            (f"{install.ASR}/../escape.txt", "file", b"evil"),
            (f"{install.ASR}/tokens.txt", "symlink", "/etc/passwd"),
            (f"{install.ASR}/encoder.int8.onnx", "hardlink", "/etc/passwd"),
        ])
        with self.assertRaises(ValueError):
            install.extract(archive, self.out)
        self.assertEqual(list(self.out.iterdir()), [])
        written = {p.relative_to(self.base) for p in self.base.rglob("*")}
        self.assertEqual(written, {Path("evil.tar.bz2"), Path("models"), Path("models/parakeet")})


class ManifestTests(unittest.TestCase):
    """Pins in pyproject.toml, requirements.txt and the Windows lock must agree."""

    def pins(self, text):
        return dict(re.findall(r"^\s*\"?([A-Za-z0-9_.-]+)==([^\s\"\\;,]+)", text, re.M))

    def test_requirements_match_pyproject(self):
        project = (REPO / "pyproject.toml").read_text(encoding="utf-8")
        block = re.search(r"dependencies = \[(.*?)\]", project, re.S).group(1)
        requirements = self.pins((REPO / "voice" / "requirements.txt").read_text(encoding="utf-8"))
        self.assertEqual(self.pins(block), requirements)
        self.assertIn('requires-python = ">=3.10,<3.14"', project)

    def test_lock_contains_every_pin_with_hashes(self):
        requirements = self.pins((REPO / "voice" / "requirements.txt").read_text(encoding="utf-8"))
        lock = (REPO / "voice" / "requirements-windows.lock").read_text(encoding="utf-8")
        locked = self.pins(lock)
        for name, version in requirements.items():
            self.assertEqual(locked.get(name), version, name)
        for entry in re.split(r"\n(?=[A-Za-z])", lock.split("\n", 2)[2]):
            self.assertIn("--hash=sha256:", entry, entry.splitlines()[0])

    def test_model_hashes_are_pinned(self):
        for name, (size, digest) in install.MODELS.items():
            self.assertGreater(size, 100_000, name)
            self.assertRegex(digest, r"^[0-9a-f]{64}$", name)


class ScriptTests(unittest.TestCase):
    """Windows PowerShell 5.1 reads BOM-less scripts as ANSI and lacks newer operators."""

    def test_scripts_are_ascii_and_powershell_51_compatible(self):
        for name in ("scripts/install.ps1", "scripts/bootstrap.ps1", "Installa.cmd", "Install.cmd", "build.cmd"):
            text = (REPO / name).read_text(encoding="utf-8")
            self.assertTrue(text.isascii(), name)
            if name.endswith(".ps1"):
                code = "\n".join(line for line in text.splitlines() if not line.lstrip().startswith("#"))
                for token in ("&&", "||", "??", "?.", "-Parallel"):
                    self.assertNotIn(token, code, f"{name}: {token}")
                self.assertIn("Tls12", text, name)
                self.assertIn("-UseBasicParsing", text, name)

    def test_uv_is_pinned_with_checksum(self):
        text = (REPO / "scripts" / "install.ps1").read_text(encoding="utf-8")
        self.assertRegex(text, r"\$UvVersion = '\d+\.\d+\.\d+'")
        self.assertRegex(text, r"\$UvSha256 = '[0-9a-f]{64}'")
        self.assertIn("only-managed", text)
        self.assertIn("--no-registry", text)

    def test_one_installer_with_parts(self):
        body = (REPO / "Installa.cmd").read_text()
        self.assertIn(r"scripts\install.ps1", body)
        for word, switch in (("voce", "-VoiceOnly"), ("voice", "-VoiceOnly"), ("ocr", "-Ocr"), ("modello", "-Llm"),
                             ("model", "-Llm"), ("visione", "-Vision"), ("vision", "-Vision"), ("test", "-Test")):
            self.assertRegex(body, r'if /i "%%~a"=="' + word + r'" \(?set "\w+=' + switch + '"', word)
        self.assertIn("Installa.cmd", (REPO / "Install.cmd").read_text())
        # One installer at the top level: the optional parts are arguments and tray menu items.
        self.assertEqual(sorted(p.name for p in REPO.glob("*.cmd")), ["Install.cmd", "Installa.cmd", "build.cmd"])

    def test_desktop_builds_with_the_dotnet_sdk(self):
        text = (REPO / "scripts" / "install.ps1").read_text(encoding="utf-8")
        for needle in ("'LucyAI.csproj'", "'Directory.Build.props'", "Get-AuthenticodeSignature", "-NoPath",
                       "NUGET_PACKAGES", "DOTNET_CLI_HOME"):
            self.assertIn(needle, text)
        build = (REPO / "build.cmd").read_text()
        self.assertIn("LucyAI.csproj", build)
        self.assertIn(r"tests\Tests.csproj", build)
        props = (REPO / "Directory.Build.props").read_text()
        self.assertIn("<TargetFramework>net48</TargetFramework>", props)
        self.assertIn("<LangVersion>latest</LangVersion>", props)


if __name__ == "__main__":
    unittest.main()
