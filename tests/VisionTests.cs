using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace LucyAI
{
    // 0.5 reading and seeing: pure logic only (no screen, no OCR engine, no window).
    internal static class VisionTests
    {
        internal static void Run(Action<bool, string> check)
        {
            Pure(check);
            Host(check);
        }

        private static bool Is(string text, string kind)
        {
            var intent = Intent.Parse(text);
            return intent.Kind == kind && intent.Argument == "";
        }

        private static OcrLine Line(string text, int x, int y, int w, int h)
        {
            return new OcrLine { Text = text, Box = new Rectangle(x, y, w, h), Conf = .99 };
        }

        internal static void Pure(Action<bool, string> check)
        {
            // Intents, Italian and English. "read this" and "leggi" keep inspecting the control.
            check(Is("Lucy, leggi qui", "read"), "read: leggi qui");
            check(Is("Cosa c’è scritto qui?", "read"), "read: cosa c'è scritto qui");
            check(Is("che c'è scritto", "read"), "read: che c'è scritto");
            check(Is("Read this text, please", "read"), "read: read this text");
            check(Is("What does this say?", "read"), "read: what does this say");
            check(Is("Leggi l’errore", "read-error"), "read error: leggi l'errore");
            check(Is("Cosa dice il messaggio?", "read-error"), "read error: cosa dice il messaggio");
            check(Is("Hey Lucy, read the error message", "read-error"), "read error: English");
            check(Is("Cosa vedi?", "see"), "see: cosa vedi");
            check(Is("Descrivi questa immagine", "see"), "see: descrivi questa immagine");
            check(Is("What do you see?", "see"), "see: what do you see");
            check(Is("Describe this picture.", "see"), "see: describe this picture");
            check(Is("Read this", "inspect") && Is("Leggi", "inspect"), "read this / leggi still inspect");
            check(Intent.Parse("non leggere qui").Kind == "unknown", "read: no substring match");
            check(Intent.Parse("dov'è Esporta?").Kind == "guide", "guide unchanged");

            // Private apps: password managers and banking, by process or title, both languages.
            check(Capture.Private("Cassaforte – Bitwarden", "Bitwarden"), "private: Bitwarden process");
            check(Capture.Private("Database.kdbx - KeePassXC", "KeePassXC.exe"), "private: KeePassXC");
            check(Capture.Private("Accedi – Intesa Sanpaolo - Google Chrome", "chrome"), "private: bank title");
            check(Capture.Private("Home Banking | La mia Banca - Microsoft Edge", "msedge"), "private: banca");
            check(Capture.Private("Online Banking - Firefox", "firefox"), "private: banking");
            check(Capture.Private("Modifica password", "explorer"), "private: password title");
            check(Capture.Private("1Password", "chrome"), "private: 1Password title");
            check(Capture.Private("Windows Security", "CredentialUIBroker"), "private: credential prompt");
            check(!Capture.Private("Documento1 - Word", "WINWORD"), "private: ordinary document");
            check(!Capture.Private("Thames Embankment - Wikipedia", "chrome"), "private: no substring of a word");
            check(!Capture.Private("", ""), "private: empty");
            check(Capture.Refusal(true, "Blocco note", "notepad") == "refused:own", "refusal: Lucy's own window");
            check(Capture.Refusal(false, "Bitwarden", "bitwarden") == "refused:private", "refusal: private app");
            check(Capture.Refusal(false, "Senza titolo - Blocco note", "notepad") == null, "refusal: none");

            // Regions in physical pixels: logical size scaled with the window's DPI, kept inside bounds.
            check(Capture.Scale(96) == 1 && Capture.Scale(144) == 1.5 && Capture.Scale(0) == 1, "DPI scale");
            var screen = new Rectangle(0, 0, 1920, 1080);
            check(Capture.AroundPointer(new Point(960, 540), new Size(560, 150), 1, screen) == new Rectangle(680, 465, 560, 150),
                "region: centred on the pointer");
            check(Capture.AroundPointer(new Point(960, 540), new Size(560, 150), 1.5, screen) == new Rectangle(540, 428, 840, 225),
                "region: scaled at 150%");
            check(Capture.AroundPointer(new Point(5, 5), new Size(560, 150), 1, screen) == new Rectangle(0, 0, 560, 150),
                "region: moved inside at the top-left corner");
            check(Capture.AroundPointer(new Point(1915, 1075), new Size(560, 150), 1, screen) == new Rectangle(1360, 930, 560, 150),
                "region: moved inside at the bottom-right corner");
            var left = new Rectangle(-1920, 0, 1920, 1080);
            check(Capture.AroundPointer(new Point(-100, 300), new Size(560, 150), 1, left) == new Rectangle(-560, 225, 560, 150),
                "region: secondary monitor with negative coordinates");
            var small = new Rectangle(100, 100, 300, 80);
            check(Capture.AroundPointer(new Point(200, 120), new Size(560, 150), 1, small) == small, "region: clipped to a small window");
            check(Capture.AroundPointer(new Point(50, 50), new Size(560, 150), 1, small).IsEmpty, "region: pointer outside the window");
            check(Capture.Clip(new Rectangle(0, 0, 100, 100), new Rectangle(96, 0, 100, 100)).IsEmpty, "clip: slivers are empty");
            check(Capture.Around(new System.Windows.Rect(10.5, 20.2, 30, 10), 2) == Rectangle.FromLTRB(8, 18, 43, 33),
                "element bounds to pixels with a margin");
            check(Capture.Around(System.Windows.Rect.Empty, 2).IsEmpty, "empty element bounds");

            // Downscaling and mapping OCR boxes back to the screen.
            check(Capture.Fit(new Size(2000, 1000), 1024) == new Size(1024, 512), "fit: landscape");
            check(Capture.Fit(new Size(700, 3000), 1024) == new Size(239, 1024), "fit: portrait");
            check(Capture.Fit(new Size(800, 600), 1024) == new Size(800, 600), "fit: never enlarges");
            var region = new Rectangle(100, 200, 1024, 512);
            check(Capture.ToScreen(new Rectangle(10, 20, 30, 40), region, new Size(512, 256)) ==
                new System.Windows.Rect(120, 240, 60, 80), "box to screen with a 2x downscale");
            check(Capture.ToScreen(new Rectangle(10, 20, 30, 40), region, new Size(1024, 512)) ==
                new System.Windows.Rect(110, 220, 30, 40), "box to screen, same size");
            check(Capture.ToScreen(new Rectangle(1000, 500, 100, 100), region, new Size(1024, 512)) ==
                new System.Windows.Rect(1100, 700, 24, 12), "box clipped to the region");
            check(Capture.ToScreen(Rectangle.Empty, region, new Size(1024, 512)).IsEmpty, "empty box");
            check(Capture.ToImage(new Point(612, 456), region, new Size(512, 256)) == new Point(256, 128), "pointer to image");

            // Masks: Lucy's overlay and password fields, relative to the capture.
            var masks = Capture.Masks(region, new[] {
                new Rectangle(1000, 600, 300, 300), new Rectangle(0, 0, 50, 50), new Rectangle(150, 250, 100, 20) });
            check(masks.Count == 2 && masks[0] == new Rectangle(900, 400, 124, 112) && masks[1] == new Rectangle(50, 50, 100, 20),
                "masks: overlay corner and a password field, outside ones dropped");
            check(Capture.Masks(region, null).Count == 0, "masks: none");
            check(Capture.IsCaptureName("cap-0123456789abcdef0123456789abcdef.png") && !Capture.IsCaptureName("cap-x.png") &&
                !Capture.IsCaptureName("..\\cap-0123456789abcdef0123456789abcdef.png"), "capture file names");

            // Worker replies.
            var parsed = OcrText.Parse("{\"lines\":[{\"text\":\"Salva\\u00e8\",\"box\":[1,2,30,10],\"conf\":0.9}," +
                "{\"text\":\"bad\",\"box\":[1,2,3]},{\"text\":\"\\t\",\"box\":[0,0,5,5]},{\"box\":[0,0,5,5]}," +
                "{\"text\":\"neg\",\"box\":[0,0,-4,5]},{\"text\":\"Annulla\",\"box\":[40,2,50,10]}]}");
            check(parsed != null && parsed.Count == 2 && parsed[0].Text == "Salvaè" && parsed[0].Box == new Rectangle(1, 2, 30, 10) &&
                Math.Abs(parsed[0].Conf - .9) < 1e-9 && parsed[1].Conf == 1, "OCR reply: valid lines kept, bad ones dropped");
            check(OcrText.Parse("{\"lines\":[]}").Count == 0, "OCR reply: empty");
            foreach (string bad in new[] { "", "[]", "{\"lines\":{}}", "{\"lines\":[] } x", "{\"lines\":[],\"lines\":[]}", "{lines:[]}" })
                check(OcrText.Parse(bad) == null, "OCR reply rejected: " + bad);
            var big = new System.Text.StringBuilder("{\"lines\":[");
            for (int i = 0; i < 300; i++) big.Append(i == 0 ? "" : ",").Append("{\"text\":\"x\",\"box\":[0," + i + ",4,4]}");
            check(OcrText.Parse(big.Append("]}").ToString()).Count == OcrText.MaxLines, "OCR reply: bounded");
            var nested = MiniJson.Parse("{\"a\":[1,-2.5e1,true,false,null,{\"b\":\"\\\"q\\\"\"}]}") as Dictionary<string, object>;
            var list = nested == null ? null : nested["a"] as List<object>;
            check(list != null && list.Count == 6 && (double)list[1] == -25 && (bool)list[2] && list[4] == null &&
                (string)((Dictionary<string, object>)list[5])["b"] == "\"q\"", "mini JSON: nested values");
            var deep = new string('[', 40) + new string(']', 40);
            check(MiniJson.Parse(deep) == null, "mini JSON: depth limit");

            // Reading order and what to say.
            var lines = new List<OcrLine> {
                Line("seconda riga.", 10, 40, 120, 16), Line("Destra", 200, 11, 60, 16),
                Line("Prima riga, sinistra", 10, 10, 150, 18), Line("Terza riga. Quarta frase!", 10, 70, 200, 16)
            };
            var ordered = OcrText.Order(lines);
            check(ordered[0].Text == "Prima riga, sinistra" && ordered[1].Text == "Destra" && ordered[2].Text == "seconda riga.",
                "order: rows top to bottom, left to right");
            check(OcrText.Speakable(ordered, 2, 240) == "Prima riga, sinistra Destra seconda riga. Terza riga.", "speak: two sentences");
            check(OcrText.Speakable(ordered, 1, 240) == "Prima riga, sinistra Destra seconda riga.", "speak: one sentence");
            var from = OcrText.From(ordered, new Point(300, 45));
            check(from.Count == 2 && from[0].Text == "seconda riga.", "from: the row nearest the pointer");
            from = OcrText.From(ordered, new Point(230, 15));
            check(from.Count == 4 && from[0].Text == "Prima riga, sinistra", "from: the whole row under the pointer");
            check(OcrText.From(new List<OcrLine>(), Point.Empty).Count == 0, "from: no text");
            string longText = OcrText.Speakable(new[] { Line(new string('a', 30) + " " + new string('b', 300), 0, 0, 10, 10) }, 2, 100);
            check(longText == new string('a', 30) + " " + new string('b', 69) + "…" || longText.EndsWith("…"), "speak: long text is cut");
            check(OcrText.Speakable(new[] { Line("Impossibile salva-", 0, 0, 10, 10), Line("re il file.", 0, 12, 10, 10) }, 2, 200) ==
                "Impossibile salvare il file.", "speak: hyphenated line break joined");
            check(OcrText.Speakable(null, 2, 200) == "", "speak: nothing");
            check(OcrText.Bounds(lines) == Rectangle.FromLTRB(10, 10, 260, 86), "bounds of lines");

            // Guide me through text read on the screen.
            var screenLines = new List<OcrLine> {
                Line("File Modifica Visualizza", 0, 0, 240, 20), Line("Esporta in PDF", 0, 30, 140, 20),
                Line("Salva con nome Annulla", 0, 60, 220, 20)
            };
            var elements = OcrText.Elements(screenLines, new Rectangle(100, 100, 500, 400), new Size(500, 400));
            check(elements.Count == 3 && elements[1].Bounds == new System.Windows.Rect(100, 130, 140, 20) && elements[1].Kind == "text",
                "OCR lines as elements in screen pixels");
            var chosen = Intent.Choose(Intent.Rank(elements, "esporta"));
            check(chosen.Count == 1 && chosen[0].Name == "Esporta in PDF", "find: esporta");
            chosen = Intent.Choose(Intent.Rank(elements, "annulla"));
            check(chosen.Count == 1 && OcrText.LineOf(screenLines, chosen[0]) == screenLines[2], "find: annulla, line found again");
            var part = OcrText.Narrow(screenLines[2], "annulla");
            check(part.Left >= 140 && part.Left <= 152 && part.Right >= 210 && part.Right <= 220 && part.Top == 60,
                "narrow: estimated from character positions");
            var worded = Line("Salva con nome Annulla", 0, 60, 220, 20);
            worded.Words.Add(new OcrWord { Text = "Salva", Box = new Rectangle(0, 60, 50, 20) });
            worded.Words.Add(new OcrWord { Text = "Annulla", Box = new Rectangle(160, 60, 60, 20) });
            check(OcrText.Narrow(worded, "annullare") == new Rectangle(160, 60, 60, 20), "narrow: word boxes and Italian forms");
            check(OcrText.Narrow(worded, "stampa") == worded.Box, "narrow: no match keeps the line");
            check(OcrText.LineOf(screenLines, new Element { Id = "e1" }) == null && OcrText.LineOf(screenLines, new Element { Id = "t9" }) == null,
                "line of: only OCR elements");
            var unsure = new List<OcrLine> { Line("Esporta", 0, 0, 50, 10) };
            unsure[0].Conf = .3;
            check(OcrText.Elements(unsure, new Rectangle(0, 0, 100, 100), new Size(100, 100)).Count == 0, "low-confidence text is not a target");
        }

        private static void Host(Action<bool, string> check)
        {
            // Optional vision: llama-server gets --mmproj only for a projector inside the Lucy folder.
            string root = @"C:\Lucy";
            string json = "{\"url\":\"http://127.0.0.1:8080/v1\",\"model\":\"qwen3.5-2b\",\"server\":\"tools\\\\llama\\\\llama-server.exe\"," +
                "\"gguf\":\"models\\\\llm\\\\Qwen3.5-2B-Q4_K_M.gguf\",\"ctx\":4096,\"mmproj\":\"models\\\\llm\\\\mmproj-qwen3.5-2b\\\\mmproj-F16.gguf\"}";
            var config = LocalModel.Parse(json, root);
            check(config != null && config.Mmproj == @"C:\Lucy\models\llm\mmproj-qwen3.5-2b\mmproj-F16.gguf", "vision: projector path");
            check(config != null && LocalModel.Arguments(config).EndsWith(
                "--mmproj \"C:\\Lucy\\models\\llm\\mmproj-qwen3.5-2b\\mmproj-F16.gguf\"", StringComparison.Ordinal), "vision: --mmproj argument");
            var outside = LocalModel.Parse(json.Replace("models\\\\llm\\\\mmproj-qwen3.5-2b", "..\\\\..\\\\x"), root);
            check(outside != null && outside.Mmproj == null && LocalModel.Arguments(outside).IndexOf("--mmproj", StringComparison.Ordinal) < 0,
                "vision: projector outside the folder is ignored");
            var plain = LocalModel.Parse(json.Replace(",\"mmproj\":\"models\\\\llm\\\\mmproj-qwen3.5-2b\\\\mmproj-F16.gguf\"", ""), root);
            check(plain != null && plain.Mmproj == null, "vision: off without a projector");
            check(LocalModel.VisionConfigured("{\"url\":\"http://127.0.0.1:9000/v1\",\"model\":\"mine\",\"vision\":true}", root),
                "vision: your own server says vision true");
            check(!LocalModel.VisionConfigured("{\"url\":\"http://10.0.0.2:9000/v1\",\"model\":\"mine\",\"vision\":true}", root),
                "vision: never a remote server");
            string folder = Path.Combine(Path.GetTempPath(), "lucy-vision-" + Guid.NewGuid().ToString("N"));
            check(!LocalModel.VisionConfigured(json.Replace("\"ctx\"", "\"vision\":true,\"ctx\""), folder),
                "vision: a managed server needs the projector file, whatever llm.json says");
            try
            {
                Directory.CreateDirectory(Path.Combine(folder, @"models\llm\mmproj-qwen3.5-2b"));
                File.WriteAllText(Path.Combine(folder, @"models\llm\mmproj-qwen3.5-2b\mmproj-F16.gguf"), "x");
                check(LocalModel.VisionConfigured(json, folder), "vision: projector present");
            }
            finally { try { Directory.Delete(folder, true); } catch (IOException) { } }

            check(Sight.Clean("Lucy, vedo un gatto.\n\nLucy") == "Vedo un gatto." && Sight.Clean(" ") == null && Sight.Clean("<think>x</think>") == null && Sight.Clean("734,20") == "734,20" &&
                Sight.Clean(new string('a', 200) + ". " + new string('b', 200)).Length == 201, "sight: words to say");
            string look = MiniJson.Write(Sight.Messages(new byte[] { 1, 2, 3 }, "", false));
            check(look.Contains("data:image/png;base64,AQID") && look.Contains("Cosa vedi?"), "sight: request");
            check(Sight.See(Path.Combine(Path.GetTempPath(), "none.png"), "", false, null, System.Threading.CancellationToken.None) == "seen-none", "sight: no picture");

            // Every outcome has a spoken explanation in both languages.
            bool english = Lang.English;
            foreach (bool language in new[] { false, true })
            {
                Lang.English = language;
                foreach (string outcome in new[] { "refused:own", "refused:private", "unsafe", "vision-off", "vision-failed",
                                                   "ocr-off", "outside", "empty", "timeout", "failed" })
                    check(Program.ReadReport(outcome).Length > 10, "read report " + outcome + (language ? " en" : " it"));
            }
            Lang.English = english;

            // 1.13: areas of text on the map of the first network, and how much a small picture is enlarged.
            var map = new float[64 * 32];
            for (int y = 10; y < 16; y++) for (int x = 8; x < 40; x++) map[y * 64 + x] = .9f;
            map[25 * 64 + 60] = .9f;
            var areas = ScreenReader.Boxes(map, 64, 32);
            check(areas.Count == 1 && areas[0].Left < 8 && areas[0].Right > 40 && areas[0].Top < 10 && areas[0].Bottom > 16, "reader: one area, grown, dust ignored");
            check(ScreenReader.Zoom(560, 150) == 2 && ScreenReader.Zoom(1920, 1080) == 1 && ScreenReader.Zoom(3840, 2160) == .5, "reader: picture size");
        }

        // The real networks on Windows: text drawn as programs draw it, read by Lucy and by Windows.
        internal static void Read(string root, Action<bool, string> check)
        {
            check(ScreenReader.Installed(root), "reader: installed");
            var wanted = new[] { "Impossibile salvare «Città.docx»", "Verifica che non sia già in uso, quindi riprova.", "Codice errore: 0x80070020", "Più tardi", "Totale € 1.548,75 (IVA 22%)", "Perché no?" };
            foreach (float points in new[] { 8.25f, 9f, 13.5f })
                foreach (bool dark in new[] { false, true })
                {
                    using (var picture = new Bitmap(620, 320))
                    using (var graphics = Graphics.FromImage(picture))
                    using (var font = new Font("Segoe UI", points))
                    {
                        graphics.Clear(dark ? Color.FromArgb(32, 32, 32) : Color.White);
                        for (int i = 0; i < wanted.Length; i++)
                            System.Windows.Forms.TextRenderer.DrawText(graphics, wanted[i], font, new Point(20, 10 + i * 48), dark ? Color.FromArgb(200, 200, 200) : Color.Black);
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var ours = OcrText.Order(ScreenReader.Recognize(root, picture, "it"));
                        double seconds = watch.Elapsed.TotalSeconds;
                        var windows = WindowsOcr.Recognize(picture, "it") ?? new List<OcrLine>();
                        int right = wanted.Count(w => ours.Any(l => l.Text == w)), theirs = wanted.Count(w => windows.Any(l => l.Text == w));
                        Console.WriteLine("READER " + points + (dark ? " dark" : " light") + ": Lucy " + right + "/6 in " + seconds.ToString("0.00") + " s, Windows " + theirs + "/6; " +
                                          String.Join(" | ", ours.Select(l => l.Text)));
                        // The build machine draws letters without smoothing, harder than on a normal PC: a few wrong letters are accepted.
                        int wrong = wanted.Sum(w => ours.Count == 0 ? w.Length : ours.Min(l => EarsTests.Distance(w.Select(c => c.ToString()).ToArray(), l.Text.Select(c => c.ToString()).ToArray())));
                        Console.WriteLine("  wrong letters " + wrong + " of " + wanted.Sum(w => w.Length));
                        check(wrong * 10 <= wanted.Sum(w => w.Length), "reader: text " + points + (dark ? " dark" : " light"));
                        var late = ours.FirstOrDefault(l => l.Text == wanted[3]);
                        check(late == null || late.Words.Count == 2 && late.Words[1].Box.Left > late.Words[0].Box.Left + 10 && Math.Abs(late.Box.Top + late.Box.Height / 2 - 10 - 3 * 48 - font.Height / 2) < 12,
                              "reader: place of the words");
                    }
                }
        }
    }
}
