using System;
using System.IO;
using System.Text;

namespace LucyAI
{
    // 1.0 optional external brain: brain.json parsing and normalizing, the url rule, the key file and the
    // payload budget. No window, no network.
    internal static class BrainTests
    {
        // Reversible stand-in for DPAPI, so the key file logic runs on any machine.
        private sealed class Flip : IProtector
        {
            public byte[] Protect(byte[] data) { var copy = (byte[])data.Clone(); Array.Reverse(copy); return copy; }
            public byte[] Unprotect(byte[] data) { return Protect(data); }
        }

        internal static void Run(Action<bool, string> check)
        {
            var none = BrainConfig.Parse(null);
            check(none.Mode == BrainConfig.Local && !none.Active && !none.Configured && none.Url == "", "brain: local by default");

            var good = BrainConfig.Parse("{\"mode\":\"external\",\"url\":\"https://api.openai.com/v1/\",\"model\":\" gpt-4o-mini \"," +
                                         "\"consent\":\"2026-12-19\",\"vision\":true,\"future\":1}");
            check(good.Active && good.Url == "https://api.openai.com/v1" && good.Model == "gpt-4o-mini" && good.Vision &&
                  good.Consent == "2026-12-19", "brain: external config parsed and normalized");
            check(good.Host == "api.openai.com", "brain: host for the consent text " + good.Host);
            check(BrainConfig.HostOf("http://127.0.0.1:11434/v1") == "127.0.0.1:11434", "brain: host keeps a non-default port");

            check(!BrainConfig.Parse("{\"mode\":\"external\",\"url\":\"https://api.openai.com/v1\",\"model\":\"m\"}").Active,
                  "brain: no consent, no external");
            check(!BrainConfig.Parse("{\"mode\":\"external\",\"url\":\"https://api.openai.com/v1\",\"model\":\"m\",\"consent\":\"yes\"}").Active,
                  "brain: consent must be a date");
            check(!BrainConfig.Parse("{\"mode\":\"external\",\"url\":\"http://api.openai.com/v1\",\"model\":\"m\",\"consent\":\"2026-12-19\"}").Active,
                  "brain: remote http refused");
            check(!BrainConfig.Parse("{\"mode\":\"cloud\",\"url\":\"https://x.example/v1\",\"model\":\"m\",\"consent\":\"2026-12-19\"}").Active,
                  "brain: unknown mode is local");
            var local = BrainConfig.Parse("{\"mode\":\"local\",\"url\":\"https://x.example/v1\",\"model\":\"m\",\"consent\":\"2026-12-19\"}");
            check(!local.Active && local.Configured && local.Url == "https://x.example/v1", "brain: local keeps the saved external config");
            foreach (string corrupt in new[] { "", "{", "[1]", "{\"mode\":[\"external\"]}", "{\"url\":{\"a\":1}}", "\0" })
                check(!BrainConfig.Parse(corrupt).Active, "brain: corrupt input " + corrupt.Length);

            foreach (string url in new[] { "https://api.openai.com/v1", "https://openrouter.ai/api/v1", "http://127.0.0.1:11434/v1",
                                           "http://localhost:1234/v1", "http://[::1]:8080/v1", "https://example.com:8443/v1" })
                check(BrainConfig.NormalizeUrl(url) == url, "brain: url allowed " + url);
            foreach (string url in new[] { "http://example.com/v1", "http://192.168.1.10:11434/v1", "http://0.0.0.0:11434/v1",
                                           "file:///C:/Windows/win.ini", "ftp://example.com/v1", "https://user:pw@example.com/v1",
                                           "https://example.com/v1?x=1", "https://example.com/v1#a", "https://exa mple.com/v1",
                                           "https://example.com/v1\r\nX: y", "javascript:alert(1)", "", null, "api.openai.com/v1",
                                           "http://127.0.0.1.evil.com/v1", "https://é.example/v1", "https://example.com\\v1" })
                check(BrainConfig.NormalizeUrl(url) == null, "brain: url refused " + url);
            check(BrainConfig.OnThisPc("http://127.0.0.1:11434/v1") && !BrainConfig.OnThisPc("https://api.openai.com/v1"),
                  "brain: on this PC");

            var round = new BrainConfig { Mode = BrainConfig.External, Url = "http://127.0.0.1:1234/v1/", Model = "qwen", Consent = "2026-12-19" };
            string json = round.ToJson();
            var again = BrainConfig.Parse(json);
            check(again.Active && again.Url == "http://127.0.0.1:1234/v1" && again.Model == "qwen" && !again.Vision, "brain: round trip");
            check(json.IndexOf("key", StringComparison.OrdinalIgnoreCase) < 0, "brain: brain.json never has a key");
            check(json.Contains("\"escalate\": false") && !again.Escalate && !again.Escalating, "1.1 brain: escalation off by default");
            round.Escalate = true;
            var hybrid = BrainConfig.Parse(round.ToJson());
            check(hybrid.Escalate && hybrid.Escalating && !hybrid.Active && hybrid.Configured,
                  "1.1 brain: local first, the external brain only when needed");
            hybrid.Mode = BrainConfig.Local;
            check(!hybrid.Escalating && !hybrid.Active, "1.1 brain: local mode never escalates");
            var incomplete = new BrainConfig { Mode = BrainConfig.External, Url = "http://example.com", Model = "m", Consent = "2026-12-19" };
            check(BrainConfig.Parse(incomplete.ToJson()).Mode == BrainConfig.Local, "brain: an invalid config is saved as local");

            foreach (string key in new[] { "", " ", "a b", "sk\r\nHost: x", "é", new string('k', 600), null })
                check(BrainConfig.CleanKey(key) == null, "brain: bad key refused");
            check(BrainConfig.CleanKey(" sk-abc ") == "sk-abc", "brain: key trimmed");

            check(BrainConfig.PayloadBudget(false, 4096) == 6000 && BrainConfig.PayloadBudget(false, 8192) == 12000 &&
                  BrainConfig.PayloadBudget(true, 4096) == 12000 && BrainConfig.PayloadBudget(false, 0) == 12000,
                  "brain: payload budget");
            check(BrainConfig.ContextOf("{\"url\":\"http://127.0.0.1:8081/v1\",\"ctx\":4096}") == 4096 &&
                  BrainConfig.ContextOf("{\"ctx\":\"x\"}") == 0 && BrainConfig.ContextOf(null) == 0, "brain: llm.json context");

            Lang.English = true;
            check(BrainConfig.ConsentText("api.openai.com", false) == "With an external brain, the names of the controls on screen and your " +
                  "requests leave this PC and go to api.openai.com. Passwords and field contents are never sent.", "brain: consent text");
            Lang.English = false;
            check(BrainConfig.ConsentText("openrouter.ai", false).Contains("vanno a openrouter.ai"), "brain: Italian consent text");
            check(BrainConfig.ProbeText("auth") != BrainConfig.ProbeText("network") &&
                  BrainConfig.ProbeText("Bearer sk-x") == BrainConfig.ProbeText("server"), "brain: test results are fixed texts");
            foreach (var preset in BrainConfig.Presets)
                check(BrainConfig.NormalizeUrl(preset[1]) == preset[1], "brain: preset " + preset[0]);

            string folder = Path.Combine(Path.GetTempPath(), "lucy-brain-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = Path.Combine(folder, "brain.json"), keyPath = Path.Combine(folder, "brain.key");
                check(!BrainConfig.Load(path).Active, "brain: missing file is local");
                check(good.Save(path) && BrainConfig.Load(path).Active, "brain: save and load");
                File.WriteAllText(path, "garbage");
                check(!BrainConfig.Load(path).Active, "brain: damaged file is local");
                var flip = new Flip();
                check(!BrainConfig.SaveKey("bad key", keyPath, flip) && !BrainConfig.HasKey(keyPath), "brain: invalid key not stored");
                check(BrainConfig.SaveKey("sk-SECRET", keyPath, flip) && BrainConfig.HasKey(keyPath), "brain: key stored");
                check(Encoding.UTF8.GetString(File.ReadAllBytes(keyPath)).IndexOf("sk-SECRET", StringComparison.Ordinal) < 0,
                      "brain: key not stored in clear");
                check(BrainConfig.LoadKey(keyPath, flip) == "sk-SECRET", "brain: key read back");
                check(BrainConfig.DeleteKey(keyPath) && !BrainConfig.HasKey(keyPath) && BrainConfig.LoadKey(keyPath, flip) == null,
                      "brain: key deleted");
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception) { }
            }
        }
    }
}
