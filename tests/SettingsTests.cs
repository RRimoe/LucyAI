using System;
using System.IO;

namespace LucyAI
{
    // Persistent settings and the local model launcher's configuration: no window, no network.
    internal static class SettingsTests
    {
        internal static void Run(Action<bool, string> check)
        {
            var learn = Settings.Parse("{\"mcp\":true}");
            check(!learn.LearnSearch, "Learn permission independent of MCP server");
            learn.LearnSearch = true;
            check(Settings.Parse(learn.ToJson()).LearnSearch, "Learn permission round trip");
            var defaults = Settings.Parse(null);
            check(defaults.Mode == Settings.Guide && !defaults.Mute && !defaults.Duplex && !defaults.TopRight &&
                  !defaults.FirstRunDone, "settings: defaults");
            check(Settings.IsVoice(defaults.Language, defaults.Voice), "settings: default voice matches language");

            var parsed = Settings.Parse("{\"language\":\"it\",\"voice\":\"im_nicola\",\"mute\":true,\"duplex\":true," +
                "\"topRight\":true,\"mode\":\"act\",\"firstRunDone\":true,\"future\":42,\"other\":null}");
            check(parsed.Language == "it" && parsed.Voice == "if_sara" && parsed.Mute && parsed.Duplex &&
                  parsed.TopRight && parsed.Mode == Settings.Act && parsed.FirstRunDone, "settings: all keys, unknown ignored");
            check(parsed.Speaker == "mute", "settings: mute wins over the voice");
            check(Settings.Parse("{\"language\":\"en\",\"voice\":\"am_michael\"}").Voice == "af_heart", "settings: old male voice falls back to the female one");

            var bad = Settings.Parse("{\"language\":\"fr\",\"voice\":\"evil\",\"mode\":\"root\",\"mute\":\"yes\",\"duplex\":1}");
            check(bad.Mode == Settings.Guide && !bad.Mute && !bad.Duplex && Settings.IsVoice(bad.Language, bad.Voice),
                  "settings: invalid values fall back to defaults");
            var mixed = Settings.Parse("{\"language\":\"en\",\"voice\":\"if_sara\"}");
            check(mixed.Voice == "af_heart", "settings: voice of the other language rejected");

            foreach (string corrupt in new[] { "", "{", "not json", "[1,2]", "{\"mode\":\"act\"", "{\"mode\":[\"act\"]}",
                                               "{\"a\":{\"b\":1}}", "{\"mode\":\"act\",\"mode\":\"act\"}", "\0\0\0" })
                check(Settings.Parse(corrupt).Mode == Settings.Guide, "settings: corrupt input " + corrupt.Length);
            check(Settings.Parse("\uFEFF{ \"mode\" : \"observe\" }").Mode == Settings.Observe, "settings: BOM and spaces");

            var round = Settings.Defaults("en");
            round.Voice = "af_heart"; round.Duplex = true; round.Mode = Settings.Observe; round.FirstRunDone = true;
            var again = Settings.Parse(round.ToJson());
            check(again.Language == "en" && again.Voice == "af_heart" && again.Duplex && !again.Mute &&
                  again.Mode == Settings.Observe && again.FirstRunDone, "settings: round trip");
            round.Language = "it";
            round.Normalize();
            check(round.Voice == "if_sara", "settings: switching language resets the voice");

            // 0.5 screen memory: RAM-only by default, "disk" only when chosen, private apps sanitized.
            check(defaults.Memory == Memory.Ram && defaults.PrivateApps == "", "settings: memory defaults to RAM only");
            check(Settings.Parse("{\"memory\":\"disk\"}").Memory == Memory.Disk &&
                  Settings.Parse("{\"memory\":\"off\"}").Memory == Memory.Off, "settings: memory modes");
            check(Settings.Parse("{\"memory\":\"cloud\"}").Memory == Memory.Ram &&
                  Settings.Parse("{\"memory\":true}").Memory == Memory.Ram, "settings: invalid memory falls back to RAM");
            var apps = Settings.Parse("{\"privateApps\":\" KeePassXC.exe, my-bank ;evil\\\\path, ,a\\\"b, my-bank\"}");
            check(apps.PrivateApps == "KeePassXC, my-bank", "settings: private apps sanitized " + apps.PrivateApps);
            check(Settings.Parse("{\"privateApps\":[\"x\"]}").Mode == Settings.Guide, "settings: array is not accepted");
            var memoryRound = Settings.Defaults("it");
            memoryRound.Memory = Memory.Disk; memoryRound.PrivateApps = "Signal, Banca.exe";
            var memoryAgain = Settings.Parse(memoryRound.ToJson());
            check(memoryAgain.Memory == Memory.Disk && memoryAgain.PrivateApps == "Signal, Banca", "settings: memory round trip");

            string folder = Path.Combine(Path.GetTempPath(), "lucy-settings-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = Path.Combine(folder, @"LucyAI\settings.json");
                check(Settings.Load(path).Mode == Settings.Guide, "settings: missing file");
                var saved = Settings.Defaults("it");
                saved.TopRight = true;
                saved.Place = "-1200,340";
                check(saved.Save(path), "settings: save creates the folder");
                saved.Mode = Settings.Act;
                check(saved.Save(path), "settings: save replaces");
                var loaded = Settings.Load(path);
                check(loaded.TopRight && loaded.Place == "-1200,340" && Settings.Parse("{\"place\":\"9,x\"}").Place == "" && loaded.Mode == Settings.Act && loaded.Language == "it", "settings: load saved");
                check(Directory.GetFiles(Path.GetDirectoryName(path)).Length == 1, "settings: no temporary files left");
                File.WriteAllText(path, "{\"mode\":");
                check(Settings.Load(path).Mode == Settings.Guide, "settings: corrupt file");
                File.WriteAllText(path, "{\"mode\":\"observe\",\"pad\":\"" + new string('x', Settings.MaxBytes) + "\"}");
                check(Settings.Load(path).Mode == Settings.Guide, "settings: oversized file ignored");
                check(!saved.Save(folder + "\\a\0b"), "settings: bad path does not throw");
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception) { }
            }

            const string root = @"C:\Lucy";
            check(LocalModel.Inside(root, @"tools\llama\llama-server.exe") == @"C:\Lucy\tools\llama\llama-server.exe",
                  "local model: path inside");
            foreach (string outside in new[] { @"..\x.exe", @"tools\..\..\x.exe", @"C:\Windows\x.exe", @"\x.exe",
                                               @"C:x.exe", @"\\server\share\x.exe", "", null, "a\"b.exe", "." })
                check(LocalModel.Inside(root, outside) == null, "local model: path outside " + outside);
            check(LocalModel.Inside(@"C:\Lucy", @"..\LucyEvil\x.exe") == null, "local model: sibling prefix");

            check(LocalModel.LoopbackPort("http://127.0.0.1:8080/v1") == 8080, "local model: loopback url");
            check(LocalModel.LoopbackPort("http://localhost:8081/v1") == 8081, "local model: localhost url");
            foreach (string url in new[] { "http://192.168.1.2:8080/v1", "https://127.0.0.1:8080/v1", "http://u@127.0.0.1:8080/v1",
                                           "http://127.0.0.1.evil.com:8080/v1", "ftp://127.0.0.1:8080", "", null, "127.0.0.1:8080" })
                check(LocalModel.LoopbackPort(url) == 0, "local model: rejected url " + url);

            string json = "{\"url\":\"http://127.0.0.1:8080/v1\",\"model\":\"qwen3.5-4b\",\"server\":\"tools\\\\llama\\\\llama-server.exe\"," +
                          "\"gguf\":\"models\\\\llm\\\\Qwen3.5-4B-Q4_K_M.gguf\",\"ctx\":8192,\"profile\":\"standard\"}";
            var config = LocalModel.Parse(json, root);
            check(config != null && config.Port == 8080 && config.Ctx == 8192 && config.Model == "qwen3.5-4b" &&
                  config.Gguf == @"C:\Lucy\models\llm\Qwen3.5-4B-Q4_K_M.gguf", "local model: config");
            string args = LocalModel.Arguments(config);
            check(args == "-m \"C:\\Lucy\\models\\llm\\Qwen3.5-4B-Q4_K_M.gguf\" --host 127.0.0.1 --port 8080 -c 8192 -np 1 --no-webui --cache-ram 512 -a qwen3.5-4b",
                  "local model: arguments");
            string own = LocalModel.Arguments(LocalModel.Parse(json.Replace("\"ctx\"", "\"reasoning\":\"off\",\"draft\":\"models\\\\llm\\\\d.gguf\",\"drafts\":99,\"cache\":128,\"args\":\"--host 0.0.0.0\",\"ctx\""), root));
            check(own.Contains(" --cache-ram 128 --reasoning-budget 0 -md \"C:\\Lucy\\models\\llm\\d.gguf\" --spec-type draft-mtp --spec-draft-n-max 8") && !own.Contains("0.0.0.0"), "local model: flags of the model " + own);
            string free = LocalModel.Arguments(LocalModel.Parse(json.Replace("\"ctx\"", "\"reasoning\":\"off --host 0.0.0.0\",\"draft\":\"..\\\\d.gguf\",\"drafts\":2,\"cache\":\"1 --host 0.0.0.0\",\"ctx\""), root));
            check(free == args, "local model: only known values " + free);
            check(LocalModel.Parse("{\"url\":\"http://127.0.0.1:8080/v1\",\"model\":\"m\"}", root) == null,
                  "local model: user's own server is not managed");
            check(LocalModel.Parse(json.Replace("tools\\\\llama", "..\\\\..\\\\Windows"), root) == null, "local model: server outside");
            check(LocalModel.Parse(json.Replace("127.0.0.1", "10.0.0.2"), root) == null, "local model: remote url");
            check(LocalModel.Parse(json.Replace(".gguf", ".exe"), root) == null, "local model: model must be gguf");
            var odd = LocalModel.Parse(json.Replace("8192", "99999999").Replace("qwen3.5-4b", "a b"), root);
            check(odd != null && odd.Ctx == LocalModel.MaxCtx && odd.Model == null, "local model: ctx clamped, odd alias dropped");
        }
    }
}
