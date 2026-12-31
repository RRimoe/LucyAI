using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // 1.12: the programs Lucy has inside. The contract is described in docs/MINIAPPS.md: read it before changing anything here,
    // because every program in src\apps depends on it.

    // What an action touches. It decides in which modes it runs and when Lucy asks first.
    internal enum MiniRisk
    {
        Read,    // Shows or tells something: every mode.
        Edit,    // Changes only the open document, and "undo" brings it back: Guide me and Act.
        Outside  // Writes, moves or opens something outside Lucy, or uses the network: a "yes" first, unless the user's own words were exact and the mode is Act.
    }

    internal static class MiniKind
    {
        // Simple values: in Args a string, a double, a bool, or a List<object> of strings.
        internal const string Text = "string", Number = "number", Integer = "integer", Flag = "boolean", Texts = "strings";
        // Content the writing model prepares from the request when Args lacks it: a string, or a List<List<object>>
        // whose cells are strings or doubles and whose first row holds the headings.
        internal const string Prose = "prose", Rows = "rows";
        // Something another program made. Read gives its name in words ("" for the last one); Run receives the MiniShared itself.
        internal const string Shared = "shared";
        internal const string File = "file"; // Only as the kind of a MiniShared: the path of a file.
    }

    internal sealed class MiniParam
    {
        internal string Name = "", About = "", Kind = MiniKind.Text; // About: one short line in English, read by the model.
        internal bool Required;
        internal string[] Choices; // Only for Text.
        internal string Of = MiniKind.Rows; // Only for Shared: Rows, Prose or File.
    }

    internal sealed class MiniAction
    {
        internal string Id = "";           // "add_row": lower case, unique in its program, never renamed.
        internal string It = "", En = "";  // What it does, in a few words. En is also what the decision model reads.
        internal MiniRisk Risk = MiniRisk.Edit;
        internal bool Opens;               // Can start with the program closed (create, open…). The others need it open.
        internal MiniParam[] Params = new MiniParam[0];
        internal string Label { get { return Lang.T(It, En); } }
    }

    // One action with its values, as read from the user's words.
    internal sealed class MiniCommand
    {
        internal string Action = "";
        internal Map Args = new Dictionary<string, object>();
        internal MiniCommand() { }
        internal MiniCommand(string action, params object[] pairs) { Action = action; Args = MiniJson.Map(pairs); }
    }

    internal sealed class MiniResult
    {
        internal bool Ok;
        internal string Say = "";  // One or two sentences for the chat and the voice, already in the user's language.
        internal object Data;      // Optional, for an external assistant: only what MiniJson.Write accepts.
        internal static MiniResult Done(string say, object data = null) { return new MiniResult { Ok = true, Say = say, Data = data }; }
        internal static MiniResult No(string say) { return new MiniResult { Say = say }; }
    }

    // Something a program made that the others can use directly: a table, a text, a file. No model reads or copies it.
    internal sealed class MiniShared
    {
        internal string Part = "";              // Which one inside the document, stable: "main", "sheet2". Set by the program.
        internal string Kind = MiniKind.Rows;   // Rows, Prose or File. Set by the program.
        internal string Name = "";              // What the user would call it. Set by the program.
        internal object Value;                  // List<List<object>>, a string, or a path. Set by the program; whoever receives it only reads it.
        internal string Ref = "";               // "sheet/<document>/<part>": keep it to find the same thing again. Set by Lucy.
        internal int Version;                   // Grows every time the document is saved with changes. Set by Lucy.
    }

    // What a program may ask of Lucy. Everything here is called on the desktop thread.
    internal interface IMiniHost
    {
        void Say(string text);                                    // A line in the chat, for something that ended later.
        void Ask(string question, Action<bool> answer);           // A yes or no in the chat. false also when nobody answers, and always in Observe.
        bool OpenFile(string path);                               // In the program of Lucy's that reads that kind of file; false if none does.
        void Run(string program, MiniCommand command);            // An action of another program, with the same rules as a spoken one.
        MiniShared Get(string reference);                         // The current state of something shared, from its Ref; null when it is gone.
        IList<MiniShared> Shared(string kind);                    // What the other programs offer now, the most recent first, for a choice made by hand.
        string SearchEngine { get; }                              // The one the user chose, for Web.SearchUrl.
        IList<string> Roots { get; }                              // The folders Lucy may work in, as for files (FileSafety.Allowed).
        Task<string> Write(string request, CancellationToken token); // A short text by the local writing model; null when there is none.
    }

    // The description of a program: created when Lucy starts, so it holds no window, file or library.
    internal abstract class MiniProgram
    {
        internal abstract string Id { get; }              // "sheet": also the folder of its saved documents. Never renamed.
        internal abstract string Name { get; }            // In the user's language: "Foglio".
        internal abstract string[] Words { get; }         // What people call it, Italian and English, lower case: "foglio", "tabella", "spreadsheet".
        internal abstract string About { get; }           // One line in English for the decision model.
        internal virtual string[] Extensions { get { return new string[0]; } } // ".csv": files it opens.
        internal abstract MiniAction[] Actions { get; }
        internal virtual bool Documents { get { return false; } } // Its documents have a name and stay in Lucy (sheet, writer).
        internal virtual bool Ready { get { return true; } }      // false: not shown and never chosen.
        internal virtual string[] Examples { get { return new string[0]; } } // Two or three phrases, in the user's language, for the help.

        // The exact phrases, without a model: "aggiungi una riga", "fai il totale". null unless sure.
        // open: the program is on screen. When it is not, only phrases that name what it makes count.
        internal abstract MiniCommand Read(string text, bool open);

        // What the others can use of a document, from the map its view saves: it works with the program closed too.
        internal virtual IList<MiniShared> Share(Map saved) { return new MiniShared[0]; }

        // The program itself. Heavy things are loaded here or later, and freed in Dispose.
        internal abstract MiniView Create(IMiniHost host);

        internal MiniAction Find(string id) { return Actions.FirstOrDefault(a => a.Id == id); }
        internal bool Opens(string extension) { return Extensions.Contains((extension ?? "").ToLowerInvariant()); }
    }

    // An open program. Every member is called on the desktop thread.
    internal abstract class MiniView : IDisposable
    {
        internal abstract FrameworkElement Body { get; }   // Fills Lucy's window. No Window of its own.
        internal virtual string Title { get { return ""; } } // Document or file name, shown after the program's name.
        internal event Action Changed;                     // The document or the title changed: Lucy saves shortly after.
        protected void OnChanged() { var changed = Changed; if (changed != null) changed(); }

        // Runs one action of the program. Long work leaves the desktop thread and observes token.
        // Args are already checked against Params. An expected problem is MiniResult.No, not an exception.
        internal abstract Task<MiniResult> Run(string action, Map args, CancellationToken token);

        // What is on screen, in a few lines and at most 1200 characters: names, sizes, the selection. The models read it.
        internal abstract string State();
        // The readable content, for "riassumi" and questions about it; "" when there is none. It may need reading from a file.
        internal virtual Task<string> Text(int limit, CancellationToken token) { return Task.FromResult(""); }

        // The buttons, links and fields of the content, when Lucy can use them by name (a web page). null: none.
        // A program that lists them has the actions press (id) and type_text (id, text).
        internal virtual Task<List<PlanRequest.Item>> Controls(CancellationToken token) { return Task.FromResult<List<PlanRequest.Item>>(null); }

        // What is needed to come back here (only what MiniJson.Write accepts); null: nothing to keep.
        internal virtual Map Save() { return null; }
        internal virtual void Load(Map saved) { }

        // Realistic content for the screenshots of the tests. No network, no personal files.
        internal virtual void Sample() { }
        public virtual void Dispose() { }
    }

    internal static class MiniApps
    {
        // Each program lives in its own folder and replaces its own class: this list does not change.
        internal static readonly MiniProgram[] All = {
            new LucyAI.Apps.Sheet.SheetProgram(),
            new LucyAI.Apps.Writer.WriterProgram(),
            new LucyAI.Apps.Browser.BrowserProgram(),
            new LucyAI.Apps.Explorer.ExplorerProgram(),
            new LucyAI.Apps.Media.MediaProgram(),
            new LucyAI.Apps.Pdf.PdfProgram()
        };

        // After a Windows Forms menu or dialog the thread is left with a context that resumes an await on another thread:
        // called before a program works, so that it always comes back to its window.
        internal static void Desk()
        {
            var current = SynchronizationContext.Current;
            if (current == null || current.GetType() == typeof(SynchronizationContext))
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        }

        internal static IEnumerable<MiniProgram> Ready { get { return All.Where(p => p.Ready); } }
        internal static MiniProgram Find(string id) { return All.FirstOrDefault(p => p.Id == id); }
        internal static MiniProgram ForFile(string path)
        {
            string extension;
            try { extension = System.IO.Path.GetExtension(path ?? ""); } catch (ArgumentException) { return null; }
            return extension.Length == 0 ? null : Ready.FirstOrDefault(p => p.Opens(extension) && p.Find(OpenFile) != null);
        }

        // Reserved ids. A program that reads files has open_file with a required "path"; one that edits has undo.
        internal const string OpenFile = "open_file", Undo = "undo", Press = "press", TypeText = "type_text";

        // The simple values of an action, checked the same way as the ones for a connected server.
        internal static Map Schema(MiniAction action)
        {
            var properties = new Dictionary<string, object>();
            foreach (var p in action.Params.Where(p => !Content(p)))
            {
                var shape = p.Kind == MiniKind.Texts ? MiniJson.Map("type", "array", "items", MiniJson.Map("type", "string")) : MiniJson.Map("type", p.Kind == MiniKind.Shared ? MiniKind.Text : p.Kind);
                shape["description"] = p.About;
                if (p.Choices != null) shape["enum"] = p.Choices.Cast<object>().ToList();
                properties[p.Name] = shape;
            }
            return MiniJson.Map("type", "object", "properties", properties, "required", action.Params.Where(p => p.Required && !Content(p)).Select(p => (object)p.Name).ToList());
        }

        internal static bool Content(MiniParam p) { return p.Kind == MiniKind.Prose || p.Kind == MiniKind.Rows; }

        // The values as the program may use them, or null. missing: required ones that nobody gave, content included.
        internal static Map Check(MiniAction action, Map args, out List<string> missing)
        {
            args = args ?? new Dictionary<string, object>();
            var content = action.Params.Where(p => Content(p) || p.Kind == MiniKind.Shared).ToArray();
            // Programs write numbers as they like; the check knows the double of the JSON reader.
            var simple = args.Where(a => !content.Any(c => c.Name == a.Key))
                             .ToDictionary(a => a.Key, a => a.Value is int || a.Value is long || a.Value is float || a.Value is decimal ? Convert.ToDouble(a.Value) :
                                 a.Value is IEnumerable<string> && !(a.Value is string) ? ((IEnumerable<string>)a.Value).Cast<object>().ToList() : a.Value);
            // Long lists and texts written by the user are content, not something a model guessed: only the shape matters there.
            var clean = new McpArgs(Schema(new MiniAction { Params = action.Params.Except(content).ToArray() })).Check(simple, out missing);
            foreach (var p in content)
            {
                object value;
                bool given = args.TryGetValue(p.Name, out value) && value != null;
                if (given && !(p.Kind == MiniKind.Prose ? value is string :
                    p.Kind == MiniKind.Rows ? value is List<List<object>> : value is MiniShared && ((MiniShared)value).Kind == p.Of)) return null;
                if (!given && p.Required) { missing.Add(p.Name); clean = null; }
                if (given && clean != null) clean[p.Name] = value;
            }
            return clean;
        }
    }

    // A library inside LucyAI.exe (an EmbeddedResource of the program's own .props), written to disk the first time it is needed.
    internal static class MiniLibrary
    {
        internal static string Root = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LucyAI", "lib");

        // The path of the file, always identical to the embedded one. gzip: the resource is compressed. May take a moment: not on the desktop thread.
        internal static string Extract(string resource, string file, bool gzip = false)
        {
            byte[] bytes;
            using (var stream = typeof(MiniLibrary).Assembly.GetManifestResourceStream(resource))
            {
                if (stream == null) throw new System.IO.FileNotFoundException(resource);
                using (var plain = gzip ? new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress) : stream)
                using (var memory = new System.IO.MemoryStream()) { plain.CopyTo(memory); bytes = memory.ToArray(); }
            }
            string hash;
            using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            string folder = System.IO.Path.Combine(Root, hash.Substring(0, 16)), path = System.IO.Path.Combine(folder, file);
            if (System.IO.File.Exists(path) && Same(path, hash)) return path;
            System.IO.Directory.CreateDirectory(folder);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            System.IO.File.WriteAllBytes(temp, bytes);
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            System.IO.File.Move(temp, path);
            return path;
        }

        private static bool Same(string path, string hash)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var file = System.IO.File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant() == hash;
        }
    }
}
