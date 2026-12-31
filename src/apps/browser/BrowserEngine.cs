using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace LucyAI.Apps.Browser
{
    // The engine of Lucy's browser is Microsoft Edge WebView2, already part of Windows 11 and kept up to date by Windows.
    // Its three small libraries travel inside LucyAI.exe and are loaded only when a page is opened.
    internal static class BrowserEngine
    {
        internal const string GetIt = "https://developer.microsoft.com/microsoft-edge/webview2/";

        // Sign-ins and cookies of Lucy's browser, apart from those of Chrome and Edge.
        internal static string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LucyAI", "Browser");

        private static bool ready;
        private static Task<CoreWebView2Environment> shared;

        // Before any method that names a WebView2 type runs.
        internal static void Load()
        {
            if (ready) return;
            ready = true;
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
                string name = new AssemblyName(e.Name).Name;
                if (name != "Microsoft.Web.WebView2.Core" && name != "Microsoft.Web.WebView2.Wpf") return null;
                foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies()) if (loaded.GetName().Name == name) return loaded;
                return Assembly.Load(Resource(name + ".dll"));
            };
        }

        internal static byte[] Resource(string name)
        {
            using (var stream = typeof(BrowserEngine).Assembly.GetManifestResourceStream(name))
            using (var copy = new MemoryStream()) { stream.CopyTo(copy); return copy.ToArray(); }
        }

        // One engine for all the tabs. Throws WebView2RuntimeNotFoundException when Windows does not have it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Task<CoreWebView2Environment> Start()
        {
            if (shared == null || shared.IsFaulted || shared.IsCanceled) shared = Create();
            return shared;
        }

        private static bool placed;

        private static async Task<CoreWebView2Environment> Create()
        {
            if (!placed)
            {
                string loader = await Task.Run(() => MiniLibrary.Extract("WebView2Loader.dll", "WebView2Loader.dll"));
                CoreWebView2Environment.SetLoaderDllFolderPath(Path.GetDirectoryName(loader));
                placed = true;
            }
            return await CoreWebView2Environment.CreateAsync(null, Folder, new CoreWebView2EnvironmentOptions { Language = Lang.T("it", "en-US") });
        }
    }
}
