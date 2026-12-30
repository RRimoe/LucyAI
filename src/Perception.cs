using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace LucyAI
{
    // A command-like control Lucy may point at. Plain data so matching and serialization
    // are testable without a live UI Automation provider.
    internal sealed class Element
    {
        internal string Id, Kind, Name;
        internal ControlType Type;
        internal Rect Bounds;
        internal bool Enabled;
        internal bool Far; // 1.10: further down in the page, only when asked for (Capture's far).
        internal AutomationElement Ref; // Only touch on an MTA worker: providers can block.
    }

    // Cached UIA properties as read, before any privacy filtering.
    internal sealed class Raw
    {
        internal ControlType Type;
        internal string Name, AutomationId;
        internal Rect Bounds;
        internal bool Enabled = true, Offscreen, Password, HasValue;
        internal AutomationElement Ref;
        // 1.0, text fields only: their content (compared with the label, never kept) and read-only state.
        // null when it was not read, and then the field is not listed.
        internal string Value;
        internal bool ReadOnly;
    }

    internal sealed class Snapshot
    {
        internal IntPtr Window;
        internal long Epoch;
        internal DateTime Taken;
        internal bool Truncated;
        internal List<Element> Elements = new List<Element>();
        internal string Focused = ""; // 1.0: role and label of the control with keyboard focus.

        internal Element Find(string id)
        {
            foreach (var element in Elements)
                if (element.Id == id) return element;
            return null;
        }

        // Short-lived: menus and ribbons change after every click.
        internal bool Fresh(IntPtr window, long epoch, DateTime now)
        {
            return window != IntPtr.Zero && window == Window && epoch == Epoch && now >= Taken &&
                (now - Taken).TotalSeconds < Perception.Lifetime;
        }
    }

    internal static class Perception
    {
        internal const int Limit = 1500, BudgetMs = 1500;
        internal const double Lifetime = 3;

        private static readonly ControlType[] Kinds = {
            ControlType.Button, ControlType.MenuItem, ControlType.TabItem, ControlType.CheckBox,
            ControlType.RadioButton, ControlType.Hyperlink, ControlType.SplitButton,
            ControlType.ListItem, ControlType.TreeItem, ControlType.Edit
        };
        private static readonly string[] Keys = {
            "button", "menuitem", "tab", "checkbox", "radio", "link", "splitbutton", "listitem", "treeitem", "edit"
        };
        private const int MaxFields = 40;
        private static readonly AutomationProperty[] Properties = {
            AutomationElement.NameProperty, AutomationElement.ControlTypeProperty,
            AutomationElement.BoundingRectangleProperty, AutomationElement.IsEnabledProperty,
            AutomationElement.IsOffscreenProperty, AutomationElement.AutomationIdProperty,
            AutomationElement.IsPasswordProperty, AutomationElement.ProcessIdProperty,
            AutomationElement.IsValuePatternAvailableProperty
        };

        internal static string Kind(ControlType type)
        {
            for (int i = 0; i < Kinds.Length; i++)
                if (Kinds[i] == type) return Keys[i];
            return null;
        }

        // UI Automation provider calls can block. Only call this on an MTA worker.
        internal static Snapshot Capture(IntPtr window, uint pid, long epoch, bool far = false)
        {
            var clock = Stopwatch.StartNew();
            var root = AutomationElement.FromHandle(window);
            var request = new CacheRequest();
            request.TreeScope = TreeScope.Element;
            foreach (var property in Properties) request.Add(property);
            // Qualified: System.Windows also defines a (trigger) Condition.
            var types = new System.Windows.Automation.Condition[Kinds.Length];
            for (int i = 0; i < Kinds.Length; i++)
                types[i] = new PropertyCondition(AutomationElement.ControlTypeProperty, Kinds[i]);
            // far: also what a long page shows only after scrolling.
            System.Windows.Automation.Condition filter = new OrCondition(types);
            if (!far) filter = new AndCondition(filter, new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
            // One cross-process search returns every match with its properties already cached.
            AutomationElementCollection found;
            using (request.Activate()) found = root.FindAll(TreeScope.Descendants, filter);
            var raws = new List<Raw>();
            var hosts = new Dictionary<int, bool>();
            bool truncated = false;
            int fields = 0;
            foreach (AutomationElement element in found)
            {
                if (raws.Count >= Limit * 2 || clock.ElapsedMilliseconds > BudgetMs) { truncated = true; break; }
                try
                {
                    var info = element.Cached;
                    int provider = info.ProcessId;
                    if (provider != (int)pid)
                    {
                        // Same rule as inspection: a foreign provider needs a verified child HWND.
                        bool allowed;
                        if (!hosts.TryGetValue(provider, out allowed))
                            hosts[provider] = allowed = Desktop.Hosted(element, window, provider);
                        if (!allowed) continue;
                    }
                    object value = element.GetCachedPropertyValue(AutomationElement.IsValuePatternAvailableProperty);
                    var raw = new Raw {
                        Type = info.ControlType, Name = info.Name, AutomationId = info.AutomationId,
                        Bounds = info.BoundingRectangle, Enabled = info.IsEnabled, Offscreen = info.IsOffscreen,
                        Password = info.IsPassword, HasValue = value is bool && (bool)value, Ref = element
                    };
                    // A text field is listed by its label only if the label is not its content: read the
                    // content to compare, here and nowhere else, and drop it right away (Build).
                    if (info.ControlType == ControlType.Edit && !info.IsPassword && fields++ < MaxFields)
                    {
                        raw.Value = element.GetCurrentPropertyValue(ValuePattern.ValueProperty, true) as string;
                        raw.ReadOnly = element.GetCurrentPropertyValue(ValuePattern.IsReadOnlyProperty, true) as bool? ?? true;
                    }
                    raws.Add(raw);
                }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }
            }
            var snapshot = Build(window, epoch, raws, Limit, far);
            snapshot.Truncated |= truncated;
            snapshot.Focused = Focused(window, pid);
            return snapshot;
        }

        // The control with keyboard focus in this window, as "role label" (Typing.Focused): never
        // its content, nothing for password fields or focus in another app. MTA worker only.
        internal static string Focused(IntPtr window, uint pid)
        {
            try
            {
                var focused = AutomationElement.FocusedElement;
                if (focused == null) return "";
                var info = focused.Current;
                if (info.ProcessId != (int)pid && !Desktop.Hosted(focused, window, info.ProcessId)) return "";
                if (info.IsPassword) return "";
                string value = String.IsNullOrEmpty(info.Name) ? "" :
                    focused.GetCurrentPropertyValue(ValuePattern.ValueProperty, true) as string;
                return Typing.Focused(Typing.Role(info.ControlType.ProgrammaticName), info.Name, false, value);
            }
            catch (ElementNotAvailableException) { return ""; }
            catch (InvalidOperationException) { return ""; }
            catch (System.Runtime.InteropServices.COMException) { return ""; }
        }

        // Privacy filter: command labels as in inspection; list and tree items only when named and
        // not value-bearing (editable cells and fields never contribute text).
        internal static Snapshot Build(IntPtr window, long epoch, IEnumerable<Raw> raws, int limit, bool far = false)
        {
            var snapshot = new Snapshot { Window = window, Epoch = epoch, Taken = DateTime.UtcNow };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in raws)
            {
                if (raw == null) continue;
                string kind = Kind(raw.Type);
                if (kind == null || raw.Password || (raw.Offscreen && !far) || raw.Bounds.IsEmpty ||
                    raw.Bounds.Width < 2 || raw.Bounds.Height < 2) continue;
                string name = kind == "listitem" || kind == "treeitem" ?
                    (raw.HasValue ? "" : Target.Clean(raw.Name)) :
                    kind == "edit" ? Typing.FieldName(raw.Name, raw.Value, raw.ReadOnly) :
                    Desktop.CommandLabel(raw.Type, false, raw.AutomationId, raw.Name);
                if (name.Length == 0) continue;
                if (name.Length > 80) name = name.Substring(0, 80).TrimEnd();
                if (!seen.Add(kind + "|" + name + "|" + raw.Bounds.ToString(CultureInfo.InvariantCulture))) continue;
                if (snapshot.Elements.Count >= limit) { snapshot.Truncated = true; break; }
                snapshot.Elements.Add(new Element {
                    Id = "e" + (snapshot.Elements.Count + 1), Kind = kind, Name = name, Type = raw.Type,
                    Bounds = raw.Bounds, Enabled = raw.Enabled, Far = raw.Offscreen, Ref = raw.Ref
                });
            }
            return snapshot;
        }

        private static readonly HashSet<string> Chrome = new HashSet<string>(StringComparer.Ordinal) {
            "riduci a icona", "ingrandisci", "ripristina", "ripristina giu", "chiudi", "sistema",
            "minimize", "maximize", "restore", "restore down", "close", "system"
        };

        // Tabs and menus give the best overview, then buttons; window chrome is not a command.
        internal static List<Element> Highlights(IList<Element> elements, int count)
        {
            var main = new List<Element>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (elements == null) return main;
            for (int pass = 0; pass < 3 && main.Count < count; pass++)
                foreach (var element in elements)
                {
                    if (main.Count >= count) break;
                    int rank = element.Kind == "tab" || element.Kind == "menuitem" ? 0 :
                               element.Kind == "button" || element.Kind == "splitbutton" ? 1 :
                               element.Kind == "listitem" || element.Kind == "treeitem" || element.Kind == "edit" ? -1 : 2;
                    if (rank != pass || !element.Enabled) continue;
                    string name = Intent.Normalize(element.Name);
                    if (name.Length == 0 || Chrome.Contains(name) || !names.Add(name)) continue;
                    main.Add(element);
                }
            return main;
        }

        internal static string Here(Element element)
        {
            string role = Desktop.Role(element.Type, "").ToLowerInvariant();
            bool feminine = element.Type == ControlType.MenuItem || element.Type == ControlType.TabItem ||
                            element.Type == ControlType.CheckBox;
            string sentence = Lang.English ?
                "Here it is: the " + element.Name + (role.Length == 0 ? "" : " " + role) + "." :
                (feminine ? "Eccola: " : "Eccolo: ") + (role.Length == 0 ? "" : role + " ") + element.Name + ".";
            if (!element.Enabled) sentence += Lang.T(" Ora è disattivato.", " It’s disabled right now.");
            return sentence;
        }

        // --- 1.0.1 speed: fewer, better controls for the model -----------------------------------

        internal const int MissionElements = 60, PlanElements = 150;

        // Short words that say nothing about a control, Italian and English.
        private static readonly HashSet<string> Filler = new HashSet<string>(StringComparer.Ordinal) {
            "il", "lo", "la", "le", "gli", "un", "una", "uno", "di", "da", "in", "con", "su", "per", "tra", "fra",
            "del", "della", "dei", "delle", "nel", "nella", "che", "come", "dove", "poi", "sul", "sulla", "mi", "fai",
            "the", "and", "for", "with", "into", "then", "that", "this", "where", "how", "what", "please", "make"
        };

        // The controls a model should see first, at most max of them: those whose name matches words of the
        // request (goal, steps, latest words) or the focused control, then text fields, then tabs and menus,
        // then buttons, then the rest; ties keep the window's order. Window chrome and disabled controls last.
        internal static List<Element> Rank(IList<Element> elements, string context, string focused, int max)
        {
            var result = new List<Element>();
            if (elements == null || max <= 0) return result;
            string query = " " + Intent.Normalize(context) + " ";
            var words = new List<string>();
            foreach (string word in query.Split(' '))
                if (word.Length >= 3 && !Filler.Contains(word) && !words.Contains(word)) words.Add(word);
            string focus = " " + Intent.Normalize(focused) + " ";
            var order = new List<KeyValuePair<int, int>>(elements.Count);
            for (int i = 0; i < elements.Count; i++)
                if (elements[i] != null) order.Add(new KeyValuePair<int, int>(Score(elements[i], query, words, focus), i));
            order.Sort(delegate(KeyValuePair<int, int> a, KeyValuePair<int, int> b) {
                return a.Key != b.Key ? b.Key.CompareTo(a.Key) : a.Value.CompareTo(b.Value);
            });
            for (int i = 0; i < order.Count && result.Count < max; i++) result.Add(elements[order[i].Value]);
            return result;
        }

        internal static int Score(Element element, string query, IList<string> words, string focus)
        {
            string name = Intent.Normalize(element.Name);
            if (name.Length == 0) return -100;
            int score = 0;
            if (name.Length >= 3 && query.Contains(" " + name + " ")) score += 100;
            else
            {
                int hits = 0;
                foreach (string part in name.Split(' '))
                {
                    if (part.Length < 3 || Filler.Contains(part)) continue;
                    foreach (string word in words)
                        if (word == part || Akin(word, part)) { hits++; break; }
                }
                if (hits > 0) score += 40 + 10 * Math.Min(hits, 4);
            }
            if (name.Length >= 2 && focus.Contains(" " + name + " ")) score += 50;
            switch (element.Kind)
            {
                case "edit": score += 30; break;
                case "tab": case "menuitem": score += 20; break;
                case "button": case "splitbutton": score += 10; break;
                case "checkbox": case "radio": case "link": score += 5; break;
            }
            if (!element.Enabled) score -= 15;
            if (Chrome.Contains(name)) score -= 50;
            return score;
        }

        // "tabella" and "tabelle", "inserisci" and "inserire": the same word in another form.
        private static bool Akin(string a, string b)
        {
            int shortest = Math.Min(a.Length, b.Length);
            if (shortest < 4) return false;
            int common = 0;
            while (common < shortest && a[common] == b[common]) common++;
            return common >= Math.Min(5, shortest);
        }

        internal static string Serialize(Element element)
        {
            return "{\"id\":" + Json.Quote(element.Id) + ",\"role\":" + Json.Quote(element.Kind) +
                ",\"name\":" + Json.Quote(element.Name) + (element.Enabled ? "" : ",\"enabled\":false") + "}";
        }

        // Request for the optional local model. Screen names travel as data only; the model
        // re-validates everything and fences them off from its instructions.
        internal static string Payload(string text, string app, Snapshot snapshot, int budget)
        {
            return Payload(text, app, snapshot, budget, null, 0);
        }

        // 1.0.1 speed: with context (the request, or a task's goal and steps), the controls that matter for it
        // go first and at most max of them are sent (Rank); a slow CPU-only model reads every one of them.
        internal static string Payload(string text, string app, Snapshot snapshot, int budget, string context, int max)
        {
            text = Target.Clean(text);
            if (text.Length > 300) text = text.Substring(0, 300);
            var json = new StringBuilder();
            json.Append("{\"lang\":").Append(Json.Quote(Lang.T("it", "en")))
                .Append(",\"text\":").Append(Json.Quote(text))
                .Append(",\"app\":").Append(Json.Quote(Target.Clean(app)))
                .Append(",\"elements\":[");
            bool first = true, cut = snapshot != null && snapshot.Truncated;
            IList<Element> chosen = snapshot == null ? null : max > 0 ? Rank(snapshot.Elements, context, snapshot.Focused, max) : (IList<Element>)snapshot.Elements;
            if (chosen != null && snapshot.Elements.Count > chosen.Count) cut = true;
            if (chosen != null)
                foreach (var element in chosen)
                {
                    string item = Serialize(element);
                    if (json.Length + item.Length + 32 > budget) { cut = true; break; }
                    if (!first) json.Append(',');
                    json.Append(item);
                    first = false;
                }
            return json.Append("],\"truncated\":").Append(cut ? "true" : "false").Append('}').ToString();
        }
    }

    // Waits for a press of the primary button inside the highlighted bounds. Lucy never clicks.
    internal sealed class ClickWatch
    {
        private readonly Rect area;
        private bool wasDown;

        internal ClickWatch(Rect bounds, bool downNow)
        {
            var inflated = bounds;
            if (!inflated.IsEmpty) inflated.Inflate(4, 4);
            area = inflated;
            wasDown = downNow;
        }

        // down: button held now. recent: pressed since the previous poll (catches quick clicks
        // between ticks; Windows may hand that bit to another caller, so it is only a hint).
        internal bool Step(bool down, bool recent, Point cursor)
        {
            bool press = !wasDown && (down || recent);
            wasDown = down;
            return press && !area.IsEmpty && area.Contains(cursor);
        }
    }

    // Minimal JSON: quoting for requests, and a strict reader for flat objects of strings (plans).
    internal static class Json
    {
        internal static string Quote(string value)
        {
            var quoted = new StringBuilder("\"");
            foreach (char c in value ?? "")
            {
                if (c == '"') quoted.Append("\\\"");
                else if (c == '\\') quoted.Append("\\\\");
                else if (c < ' ' || c == '\u2028' || c == '\u2029' || c == '\u007f')
                    quoted.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else quoted.Append(c);
            }
            return quoted.Append('"').ToString();
        }

        internal static Dictionary<string, string> Flat(string json)
        {
            if (json == null) return null;
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            int i = 0;
            Skip(json, ref i);
            if (i >= json.Length || json[i] != '{') return null;
            i++;
            Skip(json, ref i);
            if (i < json.Length && json[i] == '}') i++;
            else
                while (true)
                {
                    string key = ReadString(json, ref i);
                    if (key == null) return null;
                    Skip(json, ref i);
                    if (i >= json.Length || json[i] != ':') return null;
                    i++;
                    Skip(json, ref i);
                    string value = ReadString(json, ref i);
                    if (value == null || result.ContainsKey(key)) return null;
                    result[key] = value;
                    Skip(json, ref i);
                    if (i >= json.Length) return null;
                    if (json[i] == '}') { i++; break; }
                    if (json[i] != ',') return null;
                    i++;
                    Skip(json, ref i);
                }
            Skip(json, ref i);
            return i == json.Length ? result : null;
        }

        private static void Skip(string json, ref int i)
        {
            while (i < json.Length && (json[i] == ' ' || json[i] == '\t' || json[i] == '\r' || json[i] == '\n')) i++;
        }

        private static string ReadString(string json, ref int i)
        {
            if (i >= json.Length || json[i] != '"') return null;
            var text = new StringBuilder();
            for (i++; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '"') { i++; return text.ToString(); }
                if (c < ' ') return null;
                if (c != '\\') { text.Append(c); continue; }
                if (++i >= json.Length) return null;
                switch (json[i])
                {
                    case '"': text.Append('"'); break;
                    case '\\': text.Append('\\'); break;
                    case '/': text.Append('/'); break;
                    case 'b': text.Append('\b'); break;
                    case 'f': text.Append('\f'); break;
                    case 'n': text.Append('\n'); break;
                    case 'r': text.Append('\r'); break;
                    case 't': text.Append('\t'); break;
                    case 'u':
                        int code;
                        if (i + 4 >= json.Length || !Int32.TryParse(json.Substring(i + 1, 4), NumberStyles.AllowHexSpecifier,
                            CultureInfo.InvariantCulture, out code)) return null;
                        text.Append((char)code);
                        i += 4;
                        break;
                    default: return null;
                }
            }
            return null;
        }
    }
}
