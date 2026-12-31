using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using LucyAI.Apps.Browser;

namespace LucyAI
{
    // Temporary: which real sites open in the embedded engine.
    internal static class BrowserProbe
    {
        internal static void Run()
        {
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            BrowserEngine.Folder = Path.Combine(Path.GetTempPath(), "lucy-probe");
            var pane = (BrowserPane)MiniApps.Find("browser").Create(new FakeHost { Yes = true });
            var window = new Window { Content = pane.Body, Width = 1100, Height = 760 };
            window.Show();
            Action<string> show = what => {
                AppTests.Pump(2500);
                string text = AppTests.Wait(pane.Text(400, CancellationToken.None), 30).Replace("\n", " / ");
                var items = AppTests.Wait(pane.Controls(CancellationToken.None), 30);
                Console.WriteLine("PROBE " + what + "\n  url " + pane.Active.Url.Split('?')[0] + "\n  title " + pane.Active.Name + "\n  text " + text + "\n  controls " + items.Count + ": " + String.Join(", ", items.Skip(pane.Tabs.Count).Take(12).Select(i => i.Role + " " + i.Name)));
            };
            Func<string, object[], MiniResult> run = (a, p) => { var r = AppTests.Wait(pane.Run(a, MiniJson.Map(p), CancellationToken.None), 60); Console.WriteLine("  > " + a + ": " + r.Say); return r; };
            Action<string> shot = name => {
                Directory.CreateDirectory("probe");
                var a = window.PointToScreen(new Point(0, 0)); var b = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
                using (var image = new System.Drawing.Bitmap((int)(b.X - a.X), (int)(b.Y - a.Y)))
                {
                    using (var canvas = System.Drawing.Graphics.FromImage(image)) canvas.CopyFromScreen((int)a.X, (int)a.Y, 0, 0, image.Size);
                    image.Save("probe\\" + name + ".jpg", System.Drawing.Imaging.ImageFormat.Jpeg);
                }
            };
            window.Topmost = true;
            pane.Load(MiniJson.Map("bookmarks", new System.Collections.Generic.List<object> { MiniJson.Map("name", "Gmail", "url", "https://mail.google.com/"), MiniJson.Map("name", "Wikipedia", "url", "https://it.wikipedia.org/") }));
            run("go_to", new object[] { "place", "wikipedia" });
            show("wikipedia");
            shot("page");
            run("search_web", new object[] { "query", "meteo Palermo domani" });
            show("search");
            window.Width = 440;
            try
            {
                // An address that does not exist: enough to see whether Google accepts the browser. No account is used.
                run("go_to", new object[] { "place", "accounts.google.com" });
                show("google sign-in, first step");
                Console.WriteLine("PROBE notice " + pane.Noticed);
                shot("google");
                var field = AppTests.Wait(pane.Controls(CancellationToken.None), 30).First(i => i.Role == "edit");
                run("type_text", new object[] { "id", field.Id, "text", "prova.inesistente." + Guid.NewGuid().ToString("N").Substring(0, 12) });
                var next = AppTests.Wait(pane.Controls(CancellationToken.None), 30).First(i => i.Name == "Avanti" || i.Name == "Next");
                run("press", new object[] { "id", next.Id });
                AppTests.Pump(4000);
                show("google sign-in, after an address that does not exist");
            }
            catch (Exception e) { Console.WriteLine("PROBE google failed " + e.Message); }
            Console.WriteLine("PROBE memory " + (Process.GetProcessesByName("msedgewebview2").Sum(p => p.PrivateMemorySize64) >> 20) + " MB with " + pane.Tabs.Count(t => t.Live) + " live tabs of " + pane.Tabs.Count);
            pane.Dispose();
            window.Close();
        }
    }
}
