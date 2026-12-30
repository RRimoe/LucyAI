using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

// Persistent user settings in %APPDATA%\LucyAI\settings.json.
//
// Intended usage (desktop thread only; the class is not thread-safe):
//   var settings = Settings.Load();          // never throws, never null: defaults when missing or corrupt
//   Lang.English = settings.Language == "en";
//   voice.Speaker = settings.Speaker;        // "mute" or a voice id that belongs to settings.Language
//   voice.Duplex = settings.Duplex; top = settings.TopRight; mode = settings.Mode;
//   ... when the user changes something:
//   settings.Mode = Settings.Act; settings.Save();   // atomic; returns false on I/O errors, never throws
// Unknown keys are ignored and every value is checked against its allowed set, so a hand-edited
// or damaged file can only fall back to defaults. Nothing secret or personal is stored here.
namespace LucyAI
{
    internal sealed class Settings
    {
        internal const string Observe = "observe", Guide = "guide", Act = "act";
        internal const int MaxBytes = 64 * 1024;
        private static readonly string[] Modes = { Observe, Guide, Act };
        // Lucy is a woman: one female voice per language. A saved male voice from 0.7 falls back to these.
        private static readonly string[] ItalianVoices = { "if_sara" };
        private static readonly string[] EnglishVoices = { "af_heart" };

        // "it" or "en".
        internal string Language;
        // A Kokoro voice id of Language ("if_sara", "af_heart").
        internal string Voice;
        internal bool Mute;
        internal bool Duplex;
        internal bool TopRight;
        // 1.9.2: where the user dragged Lucy, "x,y" in screen pixels; "" for the corner.
        internal string Place = "";
        // "observe", "guide" (default) or "act".
        internal string Mode;
        internal bool FirstRunDone;
        // Screen memory: "off", "ram" (default, nothing on disk) or "disk" (opt-in, encrypted, 24 h).
        internal string Memory;
        // Extra process names memory never records, comma-separated ("keepassxc, mybank").
        internal string PrivateApps;
        // 0.7: external assistants (MCP, LucyMcp.exe) may use Lucy's tools. Off by default.
        internal bool Mcp;
        // 1.2 files: terminal commands (tray → Modalità → Comandi del terminale). Off by default.
        internal bool Terminal;
        // Only a deliberate selection of "shadow" starts the optional encoder.
        internal string DecisionMode = "rules";
        // 1.1 sensors ("Suggerimenti" menu): each off by default; a file without these keys keeps them off.
        internal bool SuggestDownloads, SuggestErrors, SuggestClipboard;
        // "Silenzia per oggi": the local day (yyyy-MM-dd) on which suggestions stay quiet, or "".
        internal string SuggestMutedOn = "";
        internal bool LearnSearch; // Separate outbound permission, independent of the inbound bridge.
        // 1.2 web: answers from the web (html.duckduckgo.com) off by default; the engine «cerca su internet» opens.
        internal bool WebSearch;
        internal string SearchEngine = Web.Google;
        // 1.11 «Ehi Lucy»: the microphone waits for the name only after the user said yes. WakeAsked: already asked.
        internal bool Wake, WakeAsked, SpeechOffered;

        internal static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    @"LucyAI\native-settings.json");
            }
        }

        // What the voice bridge expects in Voice.Speaker.
        internal string Speaker { get { return Mute ? "mute" : Voice; } }

        internal static Settings Defaults()
        {
            return Defaults(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "it" ? "it" : "en");
        }

        internal static Settings Defaults(string language)
        {
            var settings = new Settings();
            settings.Language = language == "it" ? "it" : "en";
            settings.Voice = PrimaryVoice(settings.Language);
            settings.Mode = Guide;
            settings.Memory = LucyAI.Memory.Ram;
            settings.PrivateApps = "";
            return settings;
        }

        internal static string PrimaryVoice(string language) { return language == "it" ? "if_sara" : "af_heart"; }

        internal static bool IsMode(string value) { return Array.IndexOf(Modes, value) >= 0; }

        internal static bool IsVoice(string language, string value)
        {
            return Array.IndexOf(language == "it" ? ItalianVoices : EnglishVoices, value) >= 0;
        }

        internal static Settings Load() { return Load(FilePath); }

        internal static Settings Load(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxBytes) return Defaults();
                return Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception) { return Defaults(); } // Unreadable, locked, bad path: defaults.
        }

        // Never null. Valid keys override the defaults one by one; anything else is ignored.
        internal static Settings Parse(string json)
        {
            var values = LooseJson.Flat(json);
            string language = null;
            if (values != null) values.TryGetValue("language", out language);
            var settings = language == "it" || language == "en" ? Defaults(language) : Defaults();
            if (values == null) return settings;
            string value;
            if (values.TryGetValue("voice", out value) && IsVoice(settings.Language, value)) settings.Voice = value;
            if (values.TryGetValue("mode", out value) && IsMode(value)) settings.Mode = value;
            if (values.TryGetValue("memory", out value) && LucyAI.Memory.IsMode(value)) settings.Memory = value;
            if (values.TryGetValue("privateApps", out value)) settings.PrivateApps = String.Join(", ", AppList(value));
            settings.Mute = Flag(values, "mute", settings.Mute);
            settings.Duplex = Flag(values, "duplex", settings.Duplex);
            settings.TopRight = Flag(values, "topRight", settings.TopRight);
            if (values.TryGetValue("place", out value)) settings.Place = Side.Text(Side.Parse(value));
            settings.FirstRunDone = Flag(values, "firstRunDone", settings.FirstRunDone);
            settings.Mcp = Flag(values, "mcp", settings.Mcp);
            if (values.TryGetValue("decisionMode", out value) && (value == "off" || value == "shadow"))
                settings.DecisionMode = value;
            settings.Terminal = Flag(values, "terminal", false); // 1.2 files
            settings.SuggestDownloads = Flag(values, "suggestDownloads", false);
            settings.SuggestErrors = Flag(values, "suggestErrors", false);
            settings.SuggestClipboard = Flag(values, "suggestClipboard", false);
            if (values.TryGetValue("suggestMutedOn", out value) && IsDay(value)) settings.SuggestMutedOn = value;
            settings.LearnSearch = Flag(values, "learnSearch", false);
            settings.Wake = Flag(values, "wake", false);
            settings.WakeAsked = Flag(values, "wakeAsked", false);
            settings.SpeechOffered = Flag(values, "speechOffered", false);
            settings.WebSearch = Flag(values, "webSearch", false); // 1.2 web
            if (values.TryGetValue("searchEngine", out value) && Web.IsEngine(value)) settings.SearchEngine = value;
            return settings;
        }

        internal static bool IsDay(string value)
        {
            DateTime day;
            return value != null && value.Length == 10 &&
                DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
        }

        private static bool Flag(Dictionary<string, string> values, string key, bool fallback)
        {
            string value;
            if (!values.TryGetValue(key, out value)) return fallback;
            if (value == "true") return true;
            if (value == "false") return false;
            return fallback;
        }

        // Keeps the voice consistent with the language, for example after switching language.
        internal void Normalize()
        {
            if (Language != "it" && Language != "en") Language = "en";
            if (!IsVoice(Language, Voice)) Voice = PrimaryVoice(Language);
            if (!IsMode(Mode)) Mode = Guide;
            if (!LucyAI.Memory.IsMode(Memory)) Memory = LucyAI.Memory.Ram;
            PrivateApps = String.Join(", ", AppList(PrivateApps));
            if (!IsDay(SuggestMutedOn)) SuggestMutedOn = "";
            if (!Web.IsEngine(SearchEngine)) SearchEngine = Web.Google; // 1.2 web
        }

        // Process names only (letters, digits, space, . _ -), ".exe" dropped, at most 50 of 64 characters.
        internal static string[] AppList(string value)
        {
            var names = new List<string>();
            foreach (string part in (value ?? "").Split(',', ';'))
            {
                string name = part.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4).Trim();
                if (name.Length == 0 || name.Length > 64 || names.Count >= 50) continue;
                bool plain = true;
                foreach (char c in name)
                    if (!Char.IsLetterOrDigit(c) && c != ' ' && c != '.' && c != '_' && c != '-') { plain = false; break; }
                if (plain && !names.Contains(name)) names.Add(name);
            }
            return names.ToArray();
        }

        internal string ToJson()
        {
            Normalize();
            return "{\n" +
                "  \"language\": " + Json.Quote(Language) + ",\n" +
                "  \"voice\": " + Json.Quote(Voice) + ",\n" +
                "  \"mute\": " + Bool(Mute) + ",\n" +
                "  \"duplex\": " + Bool(Duplex) + ",\n" +
                "  \"topRight\": " + Bool(TopRight) + ",\n" +
                "  \"place\": " + Json.Quote(Place) + ",\n" +
                "  \"mode\": " + Json.Quote(Mode) + ",\n" +
                "  \"firstRunDone\": " + Bool(FirstRunDone) + ",\n" +
                "  \"memory\": " + Json.Quote(Memory) + ",\n" +
                "  \"privateApps\": " + Json.Quote(PrivateApps) + ",\n" +
                "  \"mcp\": " + Bool(Mcp) + ",\n" +
                "  \"decisionMode\": " + Json.Quote(DecisionMode) + ",\n" +
                "  \"terminal\": " + Bool(Terminal) + ",\n" + // 1.2 files
                "  \"suggestDownloads\": " + Bool(SuggestDownloads) + ",\n" +
                "  \"suggestErrors\": " + Bool(SuggestErrors) + ",\n" +
                "  \"suggestClipboard\": " + Bool(SuggestClipboard) + ",\n" +
                "  \"wake\": " + Bool(Wake) + ",\n" +
                "  \"wakeAsked\": " + Bool(WakeAsked) + ",\n" +
                "  \"speechOffered\": " + Bool(SpeechOffered) + ",\n" +
                "  \"webSearch\": " + Bool(WebSearch) + ",\n" +
                "  \"learnSearch\": " + Bool(LearnSearch) + ",\n" +
                "  \"searchEngine\": " + Json.Quote(SearchEngine) + ",\n" +    // 1.2 web
                "  \"suggestMutedOn\": " + Json.Quote(SuggestMutedOn) + "\n" +
                "}\n";
        }

        private static string Bool(bool value) { return value ? "true" : "false"; }

        internal bool Save() { return Save(FilePath); }

        // Writes a temporary file next to the target, then swaps it in, so a crash or a full disk
        // leaves either the old or the new file, never half of one.
        internal bool Save(string path)
        {
            string temp = null;
            try
            {
                string folder = Path.GetDirectoryName(Path.GetFullPath(path));
                Directory.CreateDirectory(folder);
                temp = Path.Combine(folder, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(temp, ToJson(), new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try { File.Replace(temp, path, null, true); }
                    catch (IOException) { File.Copy(temp, path, true); File.Delete(temp); }
                    catch (PlatformNotSupportedException) { File.Copy(temp, path, true); File.Delete(temp); }
                }
                else File.Move(temp, path);
                temp = null;
                return true;
            }
            catch (Exception) { return false; }
            finally
            {
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); }
                catch (Exception) { }
            }
        }
    }

    // Flat JSON objects whose values may be strings, numbers, true, false or null. Bare literals are
    // returned as their text ("true", "8192"); null values are dropped. Nested objects or arrays,
    // duplicate keys and any syntax error give null. Built on the strict Json.Flat reader.
    internal static class LooseJson
    {
        internal static Dictionary<string, string> Flat(string json)
        {
            if (json == null) return null;
            if (json.Length > 0 && json[0] == '\uFEFF') json = json.Substring(1);
            var quoted = new StringBuilder(json.Length + 16);
            bool sawNull = false;
            bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    quoted.Append(c);
                    if (c == '\\' && i + 1 < json.Length) quoted.Append(json[++i]);
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') { inString = true; quoted.Append(c); continue; }
                if (c == '[' || c == ']') return null;
                if (!IsLiteral(c)) { quoted.Append(c); continue; }
                int start = i;
                while (i + 1 < json.Length && IsLiteral(json[i + 1])) i++;
                string literal = json.Substring(start, i - start + 1);
                if (!ValidLiteral(literal)) return null;
                if (literal == "null") sawNull = true;
                quoted.Append('"').Append(literal).Append('"');
            }
            var values = Json.Flat(quoted.ToString());
            if (values == null) return null;
            if (sawNull)
            {
                // After quoting, a literal null reads as "null": drop those keys (no setting accepts "null").
                var drop = new List<string>();
                foreach (var pair in values) if (pair.Value == "null") drop.Add(pair.Key);
                foreach (var key in drop) values.Remove(key);
            }
            return values;
        }

        private static bool IsLiteral(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ||
                   c == '-' || c == '+' || c == '.';
        }

        private static bool ValidLiteral(string literal)
        {
            if (literal == "true" || literal == "false" || literal == "null") return true;
            double number;
            return (literal[0] == '-' || (literal[0] >= '0' && literal[0] <= '9')) &&
                Double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }
    }
}
