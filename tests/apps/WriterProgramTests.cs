using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using LucyAI.Apps.Writer;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // The checks of src\apps\writer. Owned by that program's thread. Run alone with: Tests.exe --app writer
    internal static class WriterProgramTests
    {
        private static readonly WriterProgram Writer = new WriterProgram();
        private static MiniResult Do(MiniView view, string action, params object[] pairs) { return AppTests.Do(Writer, view, action, pairs); }
        private static string Text(MiniView view) { return AppTests.Wait(view.Text(100000, CancellationToken.None)); }
        private static byte[] Docx_(MiniView view) { return Convert.FromBase64String(MiniJson.Str(view.Save(), "docx")); }
        private static string Xml(MiniView view) { return WriterDocxTests.Part(Docx_(view), "word/document.xml"); }
        private static RichTextBox Page(MiniView view) { return ((DockPanel)view.Body).Children.OfType<RichTextBox>().Single(); }

        internal static void Run(Action<bool, string> check)
        {
            WriterDocxTests.Run(check);
            bool english = Lang.English;
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "lucy-writer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            // In Lucy every action starts from the window's own loop, which brings it back to this thread after a file is read.
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            try { Lang.English = false; Actions(check); Undo(check); Shared(check); Files(check, folder); }
            finally { SynchronizationContext.SetSynchronizationContext(context); Lang.English = english; Directory.Delete(folder, true); }
        }

        private static void Actions(Action<bool, string> check)
        {
            var host = new FakeHost();
            using (var view = Writer.Create(host))
            {
                check(Do(view, "write", "text", "# Avviso\nIl signor Rossi avvisa tutti.\nSecondo paragrafo.\nTerzo.").Ok && Text(view) == "Avviso\nIl signor Rossi avvisa tutti.\nSecondo paragrafo.\nTerzo.", "writer: Lucy writes a document");
                check(view.Title == "Avviso" && view.State().Contains("[title] Avviso") && view.State().Contains("2. Secondo"), "writer: the state names title and paragraphs");
                check(Do(view, "replace_words", "find", "rossi", "with", "Bianchi").Ok && Text(view).Contains("signor Bianchi avvisa"), "writer: words are replaced");
                check(!Do(view, "replace_words", "find", "Verdi", "with", "x").Ok, "writer: words that are not there are said");
                Do(view, "style", "style", "bold", "where", "Bianchi");
                Do(view, "style", "style", "underline", "where", "2");
                Do(view, "align", "side", "center", "where", "title");
                Do(view, "look", "size", 14, "color", "red", "where", "last");
                string xml = Xml(view);
                check(xml.Contains("<w:b /></w:rPr><w:t xml:space=\"preserve\">Bianchi</w:t>") && xml.Contains("<w:u w:val=\"single\" /></w:rPr><w:t xml:space=\"preserve\">Secondo paragrafo.</w:t>") &&
                    xml.Contains("<w:jc w:val=\"center\" />") && xml.Contains("<w:color w:val=\"C00000\" /><w:sz w:val=\"28\" />"), "writer: looks reach the file: " + xml);
                Do(view, "style", "style", "bold", "where", "Bianchi", "off", true);
                check(!Xml(view).Contains("<w:b />"), "writer: and go away");
                check(Do(view, "heading", "level", "heading1", "where", "3").Ok && Xml(view).Contains("w:val=\"Heading1\""), "writer: a paragraph becomes a heading");
                check(!Do(view, "align", "side", "left", "where", "9").Ok, "writer: a paragraph that is not there is said");
                Do(view, "write", "text", "uno\ndue\ntre");
                Do(view, "list", "kind", "numbers", "where", "all");
                xml = Xml(view);
                check(xml.Split(new[] { "<w:numPr>" }, StringSplitOptions.None).Length == 4, "writer: paragraphs become a list: " + xml);
                Do(view, "list", "kind", "bullets", "where", "all");
                check(Text(view) == "- uno\n- due\n- tre" && Docx.Open(Docx_(view)).Blocks.Take(3).All(b => ((DocPara)b).List == "bullet"), "writer: numbers become bullets");
                Do(view, "list", "kind", "none", "where", "all");
                check(!Xml(view).Contains("<w:numPr>") && Text(view) == "uno\ndue\ntre", "writer: a list becomes text again");
                Do(view, "add_text", "text", "quattro\n- cinque", "where", "end");
                Do(view, "add_text", "text", "zero", "where", "start");
                check(Text(view) == "zero\nuno\ndue\ntre\nquattro\n- cinque", "writer: text is added at the ends");
                Do(view, "set_title", "title", "Numeri");
                Do(view, "set_title", "title", "Numeri nuovi");
                check(Text(view).StartsWith("Numeri nuovi\nzero"), "writer: one title, changed when it is there");
                Do(view, "remove_text", "where", "last");
                Do(view, "remove_text", "where", "1");
                check(Text(view) == "Numeri nuovi\nuno\ndue\ntre\nquattro", "writer: paragraphs are removed");
                check(Do(view, "count_words").Say.Contains("6"), "writer: words are counted");

                host.Written = null;
                check(!Do(view, "rewrite", "how", "più formale", "where", "2").Ok, "writer: without a model the rewrite says why");
                host.Written = "Due, con rispetto";
                check(Do(view, "rewrite", "how", "più formale", "where", "2").Ok && Text(view) == "Numeri nuovi\nuno\nDue, con rispetto\ntre\nquattro", "writer: only the chosen paragraph is rewritten");
            }
        }

        private static void Undo(Action<bool, string> check)
        {
            var host = new FakeHost();
            using (var view = Writer.Create(host))
            {
                var window = new Window { Content = view.Body, Width = 700, Height = 500, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
                window.Show();
                try
                {
                    view.Load(MiniJson.Map("name", "Contratto", "docx", Convert.ToBase64String(WriterDocxTests.Make(WriterDocxTests.Rich))));
                    AppTests.Pump(300);
                    string before = Xml(view);
                    check(WriterDocxTests.Part(new Docx_Copy().Save(), "word/document.xml") == before, "writer: a document goes to the screen and back without a change");
                    host.Written = "Tutto nuovo.";
                    var steps = new Dictionary<string, object[]> {
                        { "replace_words", new object[] { "find", "a", "with", "aa" } }, { "style", new object[] { "style", "bold", "where", "all" } }, { "heading", new object[] { "level", "heading2", "where", "all" } },
                        { "align", new object[] { "side", "right", "where", "all" } }, { "look", new object[] { "size", 20, "font", "Arial", "color", "blue", "highlight", "yellow", "where", "all" } },
                        { "list", new object[] { "kind", "bullets", "where", "1" } }, { "insert_table", new object[] { "rows", 2, "columns", 2 } }, { "set_title", new object[] { "title", "Altro" } },
                        { "add_text", new object[] { "text", "a\n- b\n- c" } }, { "remove_text", new object[] { "where", "last" } }, { "rewrite", new object[] { "how", "x", "where", "all" } } };
                    foreach (var step in steps)
                    {
                        var done = Do(view, step.Key, step.Value);
                        bool did = Xml(view) != before;
                        Do(view, "undo");
                        string after = Xml(view);
                        check(done.Ok && did && after == before, "writer: one undo takes back " + step.Key + (after == before ? "" : "\n" + before + "\n" + after));
                    }
                    // Everything removed by hand, locked parts included, then brought back.
                    var page = Page(view);
                    page.SelectAll();
                    page.Selection.Text = "";
                    check(((WriterView)view).Losses(new List<DocBlock>()).Contains("tabell"), "writer: what is gone is named");
                    page.Undo();
                    string back = Xml(view);
                    check(back == before, "writer: undo brings back locked parts too" + (back == before ? "" : "\n" + before + "\n" + back));
                    // Enter in the middle of a paragraph: both halves keep the style of the file.
                    var last = page.Document.Blocks.OfType<Paragraph>().First();
                    page.CaretPosition = last.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetPositionAtOffset(4);
                    page.CaretPosition.InsertParagraphBreak(); // What the Enter key does; the command itself wants the keyboard focus.
                    string split = Xml(view);
                    check(split.Split(new[] { "w:val=\"Heading1\"" }, StringSplitOptions.None).Length == 3 && split.Contains(">Cont<") && split.Contains(">ratto<"), "writer: a split heading stays a heading: " + split);
                }
                finally { window.Content = null; window.Close(); }
            }
        }

        // The same document without a screen in between.
        private sealed class Docx_Copy { internal byte[] Save() { var doc = Docx.Open(WriterDocxTests.Make(WriterDocxTests.Rich)); return doc.Save(doc.Blocks); } }

        private static void Shared(Action<bool, string> check)
        {
            var host = new FakeHost();
            var table = new MiniShared { Kind = MiniKind.Rows, Name = "spese", Ref = "sheet/1/main", Version = 1, Value = new List<List<object>> { new List<object> { "Voce", "Euro" }, new List<object> { "Affitto", 1800.5 } } };
            using (var view = Writer.Create(host))
            {
                Do(view, "write", "text", "Ecco le spese.");
                check(Do(view, "insert_table", "table", table).Ok && Text(view).Contains("Affitto\t" + 1800.5.ToString("#,0.##", System.Globalization.CultureInfo.CurrentCulture)), "writer: a table from another program arrives: " + Text(view));
                host.Things.Add(table);
                check(Do(view, "refresh_table").Say.Contains("già"), "writer: a table that did not change stays");
                var saved = (Map)MiniJson.Parse(MiniJson.Write(view.Save()));
                using (var other = Writer.Create(host))
                {
                    other.Load(saved);
                    host.Things[0] = new MiniShared { Kind = MiniKind.Rows, Name = "spese", Ref = "sheet/1/main", Version = 2, Value = new List<List<object>> { new List<object> { "Voce", "Euro" }, new List<object> { "Affitto", 900.0 }, new List<object> { "Luce", 60.0 } } };
                    check(Do(other, "refresh_table").Ok && Text(other).Contains("Affitto\t900") && Text(other).Contains("Luce\t60") && !Text(other).Contains("800"), "writer: when asked, it follows the original, also after reopening");
                    host.Things.Clear();
                    check(!Do(other, "refresh_table").Ok && Text(other).Contains("Affitto\t900"), "writer: when the original is gone the values stay");
                }
                var offered = Writer.Share(saved);
                check(offered.Count == 1 && offered[0].Kind == MiniKind.Prose && ((string)offered[0].Value).StartsWith("Ecco le spese."), "writer: its text is offered to the others");
            }
        }

        private static void Files(Action<bool, string> check, string folder)
        {
            var host = new FakeHost();
            host.Allowed.Add(folder);
            string path = Path.Combine(folder, "Contratto.docx"), note = Path.Combine(folder, "nota.txt");
            var original = WriterDocxTests.Make(WriterDocxTests.Rich);
            File.WriteAllBytes(path, original);
            File.WriteAllBytes(note, Encoding.GetEncoding(1252).GetBytes("perché\r\nno"));
            using (var view = Writer.Create(host))
            {
                check(Do(view, "open_file", "path", path).Ok && view.Title == "Contratto", "writer: a Word file opens");
                check(!view.Save().ContainsKey("docx"), "writer: an untouched file is not copied into Lucy");
                Do(view, "replace_words", "find", "Rossi", "with", "Neri");
                Do(view, "remove_text", "where", "Ultimo");
                host.Yes = false;
                check(!Do(view, "save_file").Ok && host.Asked.Count == 1 && File.ReadAllBytes(path).SequenceEqual(original), "writer: the original is not replaced without a yes");
                host.Yes = true;
                var page = Page(view);
                foreach (var gone in page.Document.Blocks.OfType<BlockUIContainer>().ToList()) page.Document.Blocks.Remove(gone);
                var result = Do(view, "save_file");
                check(result.Ok && host.Asked.Last().Contains("mancheranno") && host.Asked.Last().Contains("1 tabella"), "writer: before replacing it says what would be missing: " + host.Asked.Last());
                check(WriterDocxTests.Part(File.ReadAllBytes(path), "word/document.xml").Contains("Neri") && Directory.GetFiles(folder).Length == 2, "writer: then it saves, and leaves nothing behind");
                int asked = host.Asked.Count;
                Do(view, "replace_words", "find", "Neri", "with", "Verdi");
                check(Do(view, "save_file").Ok && host.Asked.Count == asked, "writer: the same file is not asked about twice");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
                Do(view, "replace_words", "find", "Verdi", "with", "Gialli");
                Do(view, "save_file");
                check(host.Asked.Count == asked + 1 && host.Asked.Last().Contains("Qualcuno"), "writer: a file changed by someone else is asked about");
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) check(!Do(view, "save_file").Ok && MiniJson.Str(view.Save(), "docx") != null, "writer: a file in use is said, and the changes stay");

                check(Do(view, "open_file", "path", note).Ok && Text(view) == "perché\nno", "writer: an old text file opens");
                Do(view, "add_text", "text", "fine");
                Do(view, "save_file");
                check(File.ReadAllText(note) == "perché\r\nno\r\nfine", "writer: and is saved as text");
                check(!Do(view, "open_file", "path", @"C:\Windows\win.ini").Ok && !Do(view, "open_file", "path", Path.Combine(folder, "manca.docx")).Ok && !Do(view, "save_file", "name", @"..\x").Ok, "writer: other folders and missing files are refused");
                check(WriterView.Safe("a/b: c?") == "a b c" && WriterView.Safe("con") == "con_" && WriterView.Free(note).EndsWith("nota (2).txt"), "writer: safe file names");
            }
        }
    }
}
