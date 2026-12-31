using System;
using System.IO;
using System.Text;

namespace LucyAI
{
    // 1.7.1: why Lucy could not open, for Installa.cmd and support. Overwritten each time; no requests or screen text.
    internal static class Startup
    {
        internal static readonly string File = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LucyAI", "startup.log");

        internal static string Describe(Exception error, DateTime utc)
        {
            string text = utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") + "  LucyAI 1.12.0  " + Environment.OSVersion.VersionString +
                (Environment.Is64BitProcess ? "  x64" : "  x86") + Environment.NewLine + (error == null ? "unknown" : error.ToString());
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!String.IsNullOrEmpty(profile) && profile.Length > 3) text = text.Replace(profile, "%USERPROFILE%");
            return text.Length > 8000 ? text.Substring(0, 8000) : text;
        }

        internal static void Write(Exception error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File));
                System.IO.File.WriteAllText(File, Describe(error, DateTime.UtcNow), new UTF8Encoding(false));
            }
            catch (Exception) { } // The message on screen still says what happened.
        }

        // Lucy opened: an old report would be misleading.
        internal static void Clear()
        {
            try { System.IO.File.Delete(File); }
            catch (Exception) { }
        }
    }
}
