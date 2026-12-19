using System;
using System.Globalization;
using System.IO;
using System.Text;

// 1.0 optional external brain: off by default, Lucy stays local.
//
// %APPDATA%\LucyAI\brain.json, written only here and read by voice\brain.py:
//   {"mode": "local"|"external", "url": "https://.../v1" or "http://127.0.0.1:11434/v1",
//    "model": "...", "consent": "2026-12-19", "vision": false, "escalate": false}
// 1.1 brain: "escalate": true keeps the local model first; brain.py asks the external brain only when the
// local plan is unsure, invalid twice or the task is stuck, and says so ("brain escalated").
// The API key is never in that file, in settings.json, in MCP output or in an exception: it is in
// %APPDATA%\LucyAI\brain.key, DPAPI-encrypted for the current Windows user (purpose "LucyAI.brain.v1"),
// and only voice\brain.py decrypts it, to send it as an Authorization header to that url.
// Choosing "local" keeps url, model and key, so switching back is one click.
// The url rule matches brain.py: https for any named host, plain http only on this PC.
namespace LucyAI
{
    internal sealed class BrainConfig
    {
        internal const string Local = "local", External = "external", KeyPurpose = "LucyAI.brain.v1";
        internal const int MaxUrl = 300, MaxModel = 200, MaxKey = 512;
        // Characters of screen data sent with one plan: the 2B profile has a 4096-token context and the
        // mission prompt alone takes about 1.2k tokens of it.
        internal const int FullBudget = 12000, SmallBudget = 6000, SmallContext = 4096;
        // 1.0.1 speed: a CPU-only local model reads about 40-80 tokens a second, so a task step gets less.
        internal const int CpuMissionBudget = 3500, CpuPlanBudget = 5000;

        internal string Mode = Local;
        internal string Url = "";
        internal string Model = "";
        internal string Consent = "";
        internal bool Vision;
        internal bool Escalate;         // 1.1 brain: local first, external only when needed.
        internal bool Facts;            // 1.2 memory: the user's remembered facts may go to the external brain too (off by default).

        internal static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LucyAI"); }
        }

        internal static string FilePath { get { return Path.Combine(Folder, "brain.json"); } }
        internal static string KeyPath { get { return Path.Combine(Folder, "brain.key"); } }

        // External mode is on and complete: a valid url, a model and the user's consent, and the external
        // brain answers first. 1.1 brain: with Escalate the local model answers first (Escalating).
        internal bool Active { get { return Mode == External && Configured && !Escalate; } }

        internal bool Escalating { get { return Mode == External && Configured && Escalate; } }

        // Enough saved to switch to external with one click.
        internal bool Configured { get { return NormalizeUrl(Url) != null && Model.Length > 0 && Consent.Length > 0; } }

        internal string Host { get { return HostOf(Url); } }

        // Never null. Anything invalid falls back to "local" with empty fields.
        internal static BrainConfig Parse(string json)
        {
            var config = new BrainConfig();
            var values = LooseJson.Flat(json);
            if (values == null) return config;
            string value;
            if (values.TryGetValue("url", out value)) config.Url = NormalizeUrl(value) ?? "";
            if (values.TryGetValue("model", out value)) config.Model = CleanModel(value);
            if (values.TryGetValue("consent", out value)) config.Consent = CleanConsent(value);
            if (values.TryGetValue("vision", out value)) config.Vision = value == "true";
            if (values.TryGetValue("escalate", out value)) config.Escalate = value == "true";
            if (values.TryGetValue("facts", out value)) config.Facts = value == "true"; // 1.2 memory
            if (values.TryGetValue("mode", out value) && value == External && config.Configured) config.Mode = External;
            return config;
        }

        internal string ToJson()
        {
            Url = NormalizeUrl(Url) ?? "";
            Model = CleanModel(Model);
            Consent = CleanConsent(Consent);
            if (!Configured) Mode = Local;
            return "{\n" +
                "  \"mode\": " + Json.Quote(Mode == External ? External : Local) + ",\n" +
                "  \"url\": " + Json.Quote(Url) + ",\n" +
                "  \"model\": " + Json.Quote(Model) + ",\n" +
                "  \"consent\": " + Json.Quote(Consent) + ",\n" +
                "  \"vision\": " + (Vision ? "true" : "false") + ",\n" +
                "  \"escalate\": " + (Escalate ? "true" : "false") + ",\n" +
                "  \"facts\": " + (Facts ? "true" : "false") + "\n" + // 1.2 memory
                "}\n";
        }

        // https with a named host, or http/https on this PC (127.x, ::1, localhost). No user:password,
        // no query, no fragment, no spaces. The trailing slash is dropped. Null when refused.
        internal static string NormalizeUrl(string url)
        {
            if (url == null) return null;
            url = url.Trim();
            while (url.EndsWith("/", StringComparison.Ordinal)) url = url.Substring(0, url.Length - 1);
            if (url.Length == 0 || url.Length > MaxUrl) return null;
            foreach (char c in url) if (c <= ' ' || c > '~') return null;
            if (url.IndexOf('#') >= 0 || url.IndexOf('?') >= 0 || url.IndexOf('\\') >= 0) return null;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.UserInfo.Length > 0 || uri.Host.Length == 0) return null;
            if (url.IndexOf('@') >= 0 || uri.Host.IndexOf('%') >= 0) return null;
            if (uri.Scheme == Uri.UriSchemeHttps) return url;
            if (uri.Scheme == Uri.UriSchemeHttp && IsLoopback(uri)) return url;
            return null;
        }

        internal static bool IsLoopback(Uri uri)
        {
            if (String.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            System.Net.IPAddress address;
            string host = uri.Host.Trim('[', ']');
            return System.Net.IPAddress.TryParse(host, out address) && System.Net.IPAddress.IsLoopback(address);
        }

        // "api.openai.com" or "127.0.0.1:11434": what the consent text and the status show. Never a path or key.
        internal static string HostOf(string url)
        {
            string normal = NormalizeUrl(url);
            Uri uri;
            if (normal == null || !Uri.TryCreate(normal, UriKind.Absolute, out uri)) return "";
            return uri.IsDefaultPort ? uri.Host : uri.Host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool OnThisPc(string url)
        {
            string normal = NormalizeUrl(url);
            Uri uri;
            return normal != null && Uri.TryCreate(normal, UriKind.Absolute, out uri) && IsLoopback(uri);
        }

        internal static string CleanModel(string model)
        {
            if (model == null) return "";
            model = model.Trim();
            if (model.Length == 0 || model.Length > MaxModel) return "";
            foreach (char c in model) if (Char.IsControl(c)) return "";
            return model;
        }

        private static string CleanConsent(string consent)
        {
            DateTime date;
            return consent != null && DateTime.TryParseExact(consent.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date) ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        }

        internal static string Today() { return DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        // A key as an HTTP header may carry it: printable ASCII without spaces. Null otherwise.
        internal static string CleanKey(string key)
        {
            if (key == null) return null;
            key = key.Trim();
            if (key.Length == 0 || key.Length > MaxKey) return null;
            foreach (char c in key) if (c <= ' ' || c > '~') return null;
            return key;
        }

        // Characters of screen data for one plan: the full budget for an external brain or a bigger local
        // model, less for a small local context (llm.json "ctx" <= 4096). ctx 0: unknown, full budget.
        internal static int PayloadBudget(bool external, int ctx)
        {
            return !external && ctx > 0 && ctx <= SmallContext ? SmallBudget : FullBudget;
        }

        // 1.0.1: by request kind and hardware. External brain: the full budget. Local model without a GPU
        // (llm.json "build": "cpu", or unknown): CpuMissionBudget for a task step, CpuPlanBudget otherwise.
        // With a GPU: a task step gets SmallBudget, a single request the budget of its context as before.
        internal static int PayloadBudget(bool external, int ctx, bool gpu, bool mission)
        {
            if (external) return FullBudget;
            if (!gpu) return mission ? CpuMissionBudget : CpuPlanBudget;
            return mission ? SmallBudget : PayloadBudget(false, ctx);
        }

        // Whether models\llm.json runs llama.cpp on a graphics card: llm_setup.py writes "build": "vulkan"
        // (or "cuda"); a hand-made file may say "gpu": true. Anything else, or no file: false (CPU budget).
        internal static bool GpuOf(string json)
        {
            var values = LooseJson.Flat(json);
            string build, gpu;
            if (values == null) return false;
            if (values.TryGetValue("gpu", out gpu) && gpu == "true") return true;
            return values.TryGetValue("build", out build) && (build == "vulkan" || build == "cuda");
        }

        // 1.0.1: what Lucy says when the worker replies "plan-none <reason>" (voice\brain.py PLAN_REASONS).
        // null for an unknown or missing reason (an older worker): the caller says it did not understand.
        internal static string PlanFailure(string reason, bool external)
        {
            switch (reason)
            {
                case "timeout":
                    return external ?
                        Lang.T("Il cervello esterno ci sta mettendo troppo. Riprova tra poco, magari con una richiesta più corta.",
                               "The external brain is taking too long. Try again in a moment, maybe with a shorter request.") :
                        Lang.T("Ci sto mettendo troppo: il modello su questo PC è lento. Prova con una richiesta più corta, oppure collega un cervello esterno dal menu Cervello.",
                               "This is taking too long: the model on this PC is slow. Try a shorter request, or connect an external brain from the Brain menu.");
                case "server":
                    return external ?
                        Lang.T("Il cervello esterno non risponde. Controlla la connessione o la chiave nel menu Cervello.",
                               "The external brain is not answering. Check the connection or the key in the Brain menu.") :
                        Lang.T("Il modello locale non risponde. Riavvia Lucy o reinstalla il modello dal menu Componenti.",
                               "The local model is not answering. Restart Lucy or reinstall the model from the Add-ons menu.");
                case "invalid":
                    return Lang.T("Il modello mi ha dato una risposta che non capisco. Riprova con parole diverse.",
                                  "The model gave me an answer I can’t understand. Try again with different words.");
                case "busy":
                    return Lang.T("Il cervello è occupato in questo momento. Riprova tra poco.",
                                  "The brain is busy right now. Try again in a moment.");
                case "no-model":
                    return Lang.T("Non trovo un modello linguistico. Installalo dal menu Componenti, oppure collega un cervello esterno dal menu Cervello.",
                                  "I can’t find a language model. Install one from the Add-ons menu, or connect an external brain from the Brain menu.");
                case "cancelled":
                    return Lang.T("Va bene, ho lasciato stare.", "Okay, I dropped it.");
                default:
                    return null;
            }
        }

        // ctx of models\llm.json, or 0 when it is missing or unreadable.
        internal static int ContextOf(string json)
        {
            var values = LooseJson.Flat(json);
            string ctx;
            int size;
            if (values == null || !values.TryGetValue("ctx", out ctx) ||
                !Int32.TryParse(ctx, NumberStyles.None, CultureInfo.InvariantCulture, out size)) return 0;
            return size;
        }

        // --- files ---------------------------------------------------------------------------

        internal static BrainConfig Load() { return Load(FilePath); }

        internal static BrainConfig Load(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > Settings.MaxBytes) return new BrainConfig();
                return Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception) { return new BrainConfig(); }
        }

        internal bool Save() { return Save(FilePath); }

        internal bool Save(string path) { return Write(path, new UTF8Encoding(false).GetBytes(ToJson())); }

        internal static bool HasKey() { return HasKey(KeyPath); }

        internal static bool HasKey(string path)
        {
            try { return File.Exists(path) && new FileInfo(path).Length > 0; }
            catch (Exception) { return false; }
        }

        // Encrypts and stores the key. False (and nothing stored) when the key is not valid or on errors.
        internal static bool SaveKey(string key, string path, IProtector protector)
        {
            string clean = CleanKey(key);
            if (clean == null) return false;
            try
            {
                byte[] data = protector.Protect(Encoding.UTF8.GetBytes(clean));
                return data != null && Write(path, data);
            }
            catch (Exception) { return false; }
        }

        internal static string LoadKey(string path, IProtector protector)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0 || info.Length > 8192) return null;
                byte[] plain = protector.Unprotect(File.ReadAllBytes(path));
                return plain == null ? null : CleanKey(Encoding.UTF8.GetString(plain));
            }
            catch (Exception) { return null; }
        }

        internal static bool DeleteKey(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); return true; }
            catch (Exception) { return false; }
        }

        // Temporary file next to the target, then swapped in, like Settings.Save.
        private static bool Write(string path, byte[] data)
        {
            string temp = null;
            try
            {
                string folder = Path.GetDirectoryName(Path.GetFullPath(path));
                Directory.CreateDirectory(folder);
                temp = Path.Combine(folder, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllBytes(temp, data);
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

        internal static readonly string[][] Presets = {
            new[] { "Ollama", "http://127.0.0.1:11434/v1" },
            new[] { "LM Studio", "http://127.0.0.1:1234/v1" },
            new[] { "OpenAI", "https://api.openai.com/v1" },
            new[] { "OpenRouter", "https://openrouter.ai/api/v1" },
        };

        // The consent sentence the owner asked for, with the host the data goes to.
        internal static string ConsentText(string host, bool onThisPc)
        {
            string where = host.Length == 0 ? Lang.T("il server che indichi", "the server you enter") : host;
            string text = Lang.T(
                "Con un cervello esterno, i nomi dei comandi sullo schermo e le tue richieste escono da questo PC e vanno a " + where +
                ". Password e contenuto dei campi non vengono mai inviati.",
                "With an external brain, the names of the controls on screen and your requests leave this PC and go to " + where +
                ". Passwords and field contents are never sent.");
            if (onThisPc)
                text += Lang.T(" (Questo indirizzo è sul tuo PC: i dati restano qui, se il server non li inoltra altrove.)",
                               " (This address is on your PC: the data stays here unless that server forwards it.)");
            return text;
        }

        // What the Test button's reply means, in the user's language. code: brain.py's fixed reason codes.
        internal static string ProbeText(string code)
        {
            switch (code)
            {
                case "ok": return Lang.T("Funziona: il cervello esterno ha risposto.", "It works: the external brain answered.");
                case "url": return Lang.T("Indirizzo non valido: serve https (http solo su questo PC).", "Invalid address: https is required (http only on this PC).");
                case "model": return Lang.T("Il server non conosce questo modello (o l’indirizzo è sbagliato).", "The server does not know this model (or the address is wrong).");
                case "auth": return Lang.T("Chiave API rifiutata.", "API key refused.");
                case "network": return Lang.T("Server non raggiungibile. È acceso? C’è connessione?", "Server not reachable. Is it running? Are you online?");
                case "timeout": return Lang.T("Il server non ha risposto in tempo.", "The server did not answer in time.");
                case "busy": return Lang.T("Il server è occupato o hai finito il credito.", "The server is busy, or the credit has run out.");
                case "voice": return Lang.T("Prima installa la voce offline (menu Componenti): il cervello lavora lì.", "Install offline speech first (Add-ons menu): the brain runs there.");
                default: return Lang.T("Il server ha risposto con un errore.", "The server answered with an error.");
            }
        }
    }
}
