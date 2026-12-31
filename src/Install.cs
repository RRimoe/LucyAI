using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace LucyAI
{
    // 1.9.0: puts Lucy on the PC for the current user, as any installed program: no administrator, no service.
    // Compiled into the installer (setup\) and into LucyAI.exe, which removes itself with --uninstall.
    internal static class Install
    {
        internal const string Version = "1.13.0";
        internal const string QuitEvent = @"Local\LucyAI.Quit", ReadyEvent = @"Local\LucyAI.Ready", Running = @"Local\LucyAI.Desktop";
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LucyAI";
        private const string Sums = "SHA256SUMS.txt";

        private static string Local { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        internal static string Folder { get { return Path.Combine(Local, "Programs", "LucyAI"); } }
        internal static string Exe { get { return Path.Combine(Folder, "bin", "LucyAI.exe"); } }
        internal static string Log { get { return Path.Combine(Local, "LucyAI", "install.log"); } }
        private static string Menu { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LucyAI.lnk"); } }
        private static string Desktop { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "LucyAI.lnk"); } }

        // The version on this PC, or null.
        internal static string Installed()
        {
            if (!File.Exists(Exe)) return null;
            try { using (var key = Registry.CurrentUser.OpenSubKey(Key)) return key?.GetValue("DisplayVersion") as string ?? "0.0.0"; }
            catch (Exception) { return "0.0.0"; }
        }

        internal static bool IsNewer(string a, string b)
        {
            System.Version x, y;
            return System.Version.TryParse(a, out x) && System.Version.TryParse(b, out y) && x > y;
        }

        // Only Lucy's own files are replaced: downloaded models and their settings stay. Nothing changes until
        // every file has been written and verified.
        internal static void Run(Stream package, bool? desktop, Action<int> progress)
        {
            CheckSystem();
            Unpack(package, Folder, n => progress(n * 80 / 100), Quit);
            // Shortcuts are a convenience: a redirected or locked folder must not undo the installation.
            foreach (string link in (desktop ?? File.Exists(Desktop)) ? new[] { Menu, Desktop } : new[] { Menu })
                try { Shortcut(link); } catch (Exception) { }
            Register();
            progress(100);
        }

        internal static void Unpack(Stream package, string folder, Action<int> progress, Action before)
        {
            var written = new List<string>();
            string root = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            try
            {
                using (var zip = new ZipArchive(package, ZipArchiveMode.Read, true))
                {
                    var sums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    using (var reader = new StreamReader(zip.GetEntry(Sums).Open()))
                        for (string line; (line = reader.ReadLine()) != null;)
                            if (line.Length > 66) sums[line.Substring(66).Replace('\\', '/')] = line.Substring(0, 64);
                    if (sums.Count == 0) throw new InvalidDataException(Sums);
                    long total = Math.Max(1, zip.Entries.Sum(e => e.Length)), done = 0;
                    foreach (var sum in sums)
                    {
                        var entry = zip.GetEntry(sum.Key);
                        string target = Path.GetFullPath(Path.Combine(root, sum.Key));
                        if (entry == null || !target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(sum.Key);
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        written.Add(target);
                        using (var hash = SHA256.Create())
                        using (var source = entry.Open())
                        using (var output = File.Create(target + ".new"))
                        {
                            var buffer = new byte[1 << 17];
                            for (int n; (n = source.Read(buffer, 0, buffer.Length)) > 0;)
                            {
                                output.Write(buffer, 0, n);
                                hash.TransformBlock(buffer, 0, n, null, 0);
                                progress((int)((done += n) * 100 / total));
                            }
                            hash.TransformFinalBlock(buffer, 0, 0);
                            if (!String.Equals(BitConverter.ToString(hash.Hash).Replace("-", ""), sum.Value, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException(sum.Key);
                        }
                    }
                }
                before();
                Swap(written);
            }
            finally { foreach (string file in written) Delete(file + ".new"); }
        }

        // A program still in use can be renamed but not overwritten. If one file fails, the old copy comes back.
        private static void Swap(List<string> files)
        {
            var moved = new List<string>();
            try
            {
                foreach (string file in files)
                {
                    string old = file + ".old";
                    Delete(old);
                    if (File.Exists(old)) old = file + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".old";
                    if (File.Exists(file)) Retry(() => File.Move(file, old));
                    moved.Add(file); moved.Add(old);
                    Retry(() => File.Move(file + ".new", file));
                }
            }
            catch (Exception)
            {
                for (int i = moved.Count - 2; i >= 0; i -= 2)
                    try { if (File.Exists(moved[i + 1])) { Delete(moved[i]); File.Move(moved[i + 1], moved[i]); } else Delete(moved[i]); }
                    catch (Exception) { }
                throw;
            }
            for (int i = 1; i < moved.Count; i += 2) Delete(moved[i]);
        }

        private static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                // An antivirus often holds a new file for a moment.
                catch (Exception e) when (i < 20 && !(e is FileNotFoundException) && (e is IOException || e is UnauthorizedAccessException)) { Thread.Sleep(250); }
            }
        }

        private static void Delete(string file) { try { File.Delete(file); } catch (Exception) { } }

        internal sealed class Problem : Exception { internal Problem(string text) : base(text) { } }

        private static void CheckSystem()
        {
            if (!Environment.Is64BitOperatingSystem)
                throw new Problem(Lang.T("Serve una versione a 64 bit di Windows 10 o 11.", "Lucy needs 64-bit Windows 10 or 11."));
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                if (((key?.GetValue("Release") as int?) ?? 0) < 528040)
                    throw new Problem(Lang.T("Serve .NET Framework 4.8: installa gli aggiornamenti di Windows e riprova.",
                        "Lucy needs .NET Framework 4.8: install the Windows updates and try again."));
        }

        private static bool Open()
        {
            Mutex mutex;
            if (!Mutex.TryOpenExisting(Running, out mutex)) return false;
            mutex.Dispose();
            return true;
        }

        // Asks a running Lucy to close by herself.
        internal static void Quit()
        {
            if (!Open()) return;
            EventWaitHandle quit;
            if (EventWaitHandle.TryOpenExisting(QuitEvent, out quit)) using (quit) quit.Set();
            for (int i = 0; i < 60 && Open(); i++) Thread.Sleep(250);
            if (Open()) throw new Problem(Lang.T("Lucy è ancora aperta. Chiudila con Esci dall’icona vicino all’orologio, poi riprova.",
                "Lucy is still open. Choose Quit from the icon near the clock, then try again."));
        }

        // Starts the installed Lucy. True when she reports that her chat is open.
        internal static bool Start(int seconds)
        {
            if (!File.Exists(Exe)) throw new FileNotFoundException("LucyAI.exe");
            bool created;
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEvent, out created))
            {
                ready.Reset();
                using (var process = Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = Folder }))
                    for (int i = 0; i < seconds * 4; i++)
                    {
                        if (ready.WaitOne(250)) return true;
                        if (process.HasExited)
                            throw new Problem(Lang.T("Lucy si è aperta e si è chiusa subito.", "Lucy started and closed right away.") +
                                " (0x" + process.ExitCode.ToString("X") + ")");
                    }
                return false;
            }
        }

        internal static void Remove(bool keepData)
        {
            Quit();
            StopOwn();
            Delete(Menu);
            Delete(Desktop);
            if (!keepData)
                foreach (string data in new[] { Path.Combine(Local, "LucyAI"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LucyAI") })
                    try { if (Directory.Exists(data)) Directory.Delete(data, true); } catch (Exception) { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Key, false); } catch (Exception) { }
            foreach (string file in Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*", SearchOption.AllDirectories) : new string[0]) Delete(file);
            try { Directory.Delete(Folder, true); } catch (Exception) { }
        }

        // The program that is removing itself is still in use: Windows deletes the rest once it closes.
        internal static void RemoveRest()
        {
            if (!Directory.Exists(Folder)) return;
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /s /c \"for /l %i in (1,1,30) do @if exist \"%LUCY_OLD%\" (ping -n 2 127.0.0.1 >nul & rmdir /s /q \"%LUCY_OLD%\")\"")
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
            info.EnvironmentVariables["LUCY_OLD"] = Folder;
            try { Process.Start(info).Dispose(); } catch (Exception) { }
        }

        // Helpers left running from Lucy's own folder (MCP bridge, model server).
        private static void StopOwn()
        {
            string root = Folder + Path.DirectorySeparatorChar;
            int me = Process.GetCurrentProcess().Id;
            foreach (string name in new[] { "LucyMcp", "llama-server" })
                foreach (var process in Process.GetProcessesByName(name))
                    using (process)
                        try
                        {
                            if (process.Id == me || !process.MainModule.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                            process.Kill();
                            process.WaitForExit(3000);
                        }
                        catch (Exception) { }
        }

        private static void Register()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                key.SetValue("DisplayName", "LucyAI");
                key.SetValue("DisplayVersion", Version);
                key.SetValue("Publisher", "RRimoe");
                key.SetValue("DisplayIcon", Exe + ",0");
                key.SetValue("InstallLocation", Folder);
                key.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                key.SetValue("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet");
                key.SetValue("URLInfoAbout", "https://github.com/RRimoe/LucyAI");
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
                key.SetValue("EstimatedSize", (int)(Directory.GetFiles(Folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // What went wrong, in words the user can act on.
        internal static string Explain(Exception error)
        {
            var native = error as Win32Exception;
            int code = native != null ? native.NativeErrorCode : error is IOException ? error.HResult & 0xFFFF : 0;
            if (error is Problem) return error.Message;
            if (error is InvalidDataException)
                return Lang.T("Il file scaricato è incompleto o danneggiato. Scaricalo di nuovo.", "The downloaded file is incomplete or damaged. Download it again.");
            if (error is FileNotFoundException || code == 2)
                return Lang.T("LucyAI.exe è sparito subito dopo la copia: probabilmente l’antivirus lo ha messo in quarantena. Guarda la sua cronologia o chiedi all’IT.",
                    "LucyAI.exe disappeared right after being copied: the antivirus probably quarantined it. Check its history or ask IT.");
            if (code == 1260)
                return Lang.T("Una regola dell’azienda consente solo i programmi approvati. Serve l’autorizzazione dell’IT: copia i dettagli e mandali a loro.",
                    "A company rule allows approved programs only. Copy the details and send them to IT.");
            if (code == 4551 || code == 577)
                return Lang.T("Il controllo delle app di Windows blocca i programmi senza firma digitale. Sul PC aziendale decide l’IT: copia i dettagli e mandali a loro.",
                    "Windows application control blocks unsigned programs. On a company PC this is IT’s decision: copy the details and send them.");
            if (code == 225 || code == 226)
                return Lang.T("L’antivirus ha fermato Lucy. Lascialo attivo e manda i dettagli a chi ti segue.",
                    "The antivirus stopped Lucy. Leave it on and send the details for support.");
            if (code == 112 || code == 39) return Lang.T("Il disco è pieno. Libera un po’ di spazio e riprova.", "The disk is full. Free some space and try again.");
            if (error is UnauthorizedAccessException || error is IOException || code == 5)
                return Lang.T("Windows ha negato l’accesso: può essere una regola dell’azienda, l’antivirus o un file ancora in uso.",
                    "Windows denied access: a company rule, the antivirus or a file still in use.");
            return error.Message;
        }

        // Technical facts for IT: no user name and no personal folder.
        internal static string Details(Exception error)
        {
            var text = new StringBuilder();
            var native = error as Win32Exception;
            text.AppendLine("LucyAI " + Version + " - " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss'Z'"));
            text.AppendLine(Environment.OSVersion.VersionString);
            text.AppendLine("Codice / Code: " + (native != null ? native.NativeErrorCode.ToString() : "0x" + error.HResult.ToString("X8")));
            text.AppendLine(error.GetType().Name + ": " + error.Message);
            try
            {
                using (var hash = SHA256.Create())
                using (var file = File.OpenRead(Exe))
                    text.AppendLine("LucyAI.exe SHA-256: " + BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant());
            }
            catch (Exception e) { text.AppendLine("LucyAI.exe: " + e.GetType().Name); }
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CI\Policy"))
                    text.AppendLine("Smart App Control (0 off, 1 on, 2 evaluation): " + (key?.GetValue("VerifiedAndReputablePolicyState") ?? "-"));
            }
            catch (Exception) { }
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), result = text.ToString();
            return profile.Length > 3 ? result.Replace(profile, "%USERPROFILE%") : result;
        }

        internal static void Record(Exception error)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(Log)); File.WriteAllText(Log, Details(error), new UTF8Encoding(false)); }
            catch (Exception) { }
        }

        private static void Shortcut(string path)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(Exe);
                link.SetWorkingDirectory(Folder);
                link.SetIconLocation(Exe, 0);
                link.SetDescription("LucyAI");
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(path, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, int flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
            void Resolve(IntPtr hwnd, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
