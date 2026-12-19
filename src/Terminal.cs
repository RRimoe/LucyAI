using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace LucyAI
{
    // 1.2 files: terminal commands. Off by default (tray → Modalità → Comandi del terminale, settings.json
    // "terminal"). Every command is shown in full and runs only after the user's own "sì", each time:
    // never by itself in Act mode, from a schedule or from an assistant. A hard deny list is checked
    // before asking. One hidden, never elevated PowerShell (-NoProfile -NonInteractive) in the user's
    // profile, 60 s at most, Ctrl + Alt + X kills it; stdout and stderr together, at most 4 KB.
    internal static class CommandRules
    {
        internal const int MaxLength = 500, MaxOutput = 4096, Seconds = 60;

        // Words that end the request at once (cmdlets, their aliases, programs), case-insensitive, ".exe" ignored.
        private static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            // Deleting and wiping.
            "remove-item", "rm", "del", "erase", "rd", "rmdir", "ri", "rp", "remove-itemproperty", "clear-content", "clc", "clear-item", "cli",
            "clear-itemproperty", "clp", "clear-recyclebin", "sdelete", "cipher", "format", "format-volume", "clear-disk", "initialize-disk",
            "diskpart", "fsutil", "vssadmin", "wbadmin", "wmic",
            // Boot, policy, power, accounts, permissions, services, scheduled tasks.
            "bcdedit", "set-executionpolicy", "shutdown", "restart-computer", "stop-computer", "takeown", "icacls", "cacls", "runas",
            "sc", "schtasks", "new-localuser", "set-localuser", "add-localgroupmember", "set-mppreference", "add-mppreference",
            // Running other code: other shells, strings as code, elevation.
            "invoke-expression", "iex", "invoke-command", "icm", "start-job", "invoke-wmimethod", "invoke-cimmethod", "powershell", "pwsh",
            "cmd", "wsl", "bash", "mshta", "rundll32", "regsvr32", "frombase64string", "scriptblock", "encodedcommand"
        };
        // Lucy's own file phrases do these without ever overwriting.
        private static readonly HashSet<string> UsePhrases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "copy-item", "cpi", "cp", "copy", "move-item", "mi", "mv", "move", "rename-item", "rni", "ren", "set-content", "out-file", "tee-object"
        };
        private static readonly Regex Token = new Regex(@"[A-Za-z0-9_\-\.:$]+");
        // Calling a string or an expression: & "…", & (…), & $x, . "…".
        private static readonly Regex Dynamic = new Regex(@"(?:^|[\s;|({])[&.]\s*[""'(${]");
        // Redirection into a file (2>&1 and > $null are fine).
        private static readonly Regex Redirect = new Regex(@"\d?>>?(?!\s*(?:\$null\b|&\d))");

        // null when the command may be proposed; otherwise the sentence for the user.
        internal static string Denied(string command)
        {
            string text = (command ?? "").Trim();
            if (text.Length == 0) return Lang.T("Quale comando? Per esempio «esegui il comando Get-Date».", "Which command? For example “run the command Get-Date”.");
            if (text.Length > MaxLength) return Lang.T("Il comando è troppo lungo: al massimo 500 caratteri.", "The command is too long: 500 characters at most.");
            foreach (char c in text) if (Char.IsControl(c)) return Lang.T("Il comando deve stare su una sola riga.", "The command must be a single line.");
            // PowerShell's backtick and cmd's caret only hide words ("Re`move-Item").
            string plain = text.Replace("`", "").Replace("^", "");
            string lower = plain.ToLowerInvariant();
            if (Dynamic.IsMatch(plain)) return Refuse();
            if (Redirect.IsMatch(plain)) return Lang.T("Non scrivo su file con «>»: potrei sovrascriverli.", "I don’t write to files with “>”: it could overwrite them.");
            if (lower.Contains("hklm:") || lower.Contains("hkcu:") || lower.Contains("registry::")) return Refuse();
            string previous = "";
            foreach (Match match in Token.Matches(plain))
            {
                if (match.Value.StartsWith("-", StringComparison.Ordinal)) continue; // A parameter ("-Format"), not a command.
                string word = match.Value.Trim('.', ':');
                if (word.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) word = word.Substring(0, word.Length - 4);
                string lowerWord = word.ToLowerInvariant();
                if (Never.Contains(word) || lowerWord.Contains("delete") || lowerWord.StartsWith("remove-", StringComparison.Ordinal) ||
                    (lowerWord.StartsWith("clear-", StringComparison.Ordinal) && lowerWord != "clear-host") || lowerWord.StartsWith("uninstall-", StringComparison.Ordinal))
                    return Refuse();
                if ((previous == "reg" && lowerWord != "query") || ((previous == "net" || previous == "net1") && (lowerWord == "user" || lowerWord == "localgroup" || lowerWord == "accounts")))
                    return Refuse();
                if (UsePhrases.Contains(word))
                    return Lang.T("Per spostare, copiare o rinominare file usa le mie frasi, come «sposta preventivo.pdf in Documenti»: così non sovrascrivo niente.",
                                  "To move, copy or rename files use my phrases, like “move invoice.pdf to Documents”: that way nothing is overwritten.");
                previous = lowerWord;
            }
            return previous == "reg" ? Refuse() : null;
        }

        private static string Refuse()
        {
            return Lang.T("Questo comando non lo eseguo: cancella, modifica il sistema o esegue altro codice. Non cancello file e non tocco il sistema.",
                          "I won’t run that command: it deletes, changes the system or runs other code. I don’t delete files or touch the system.");
        }

        // The first word, for actions.log: never the arguments, which may hold names or secrets.
        internal static string Label(string command)
        {
            var match = Token.Match(command ?? "");
            string word = match.Success ? match.Value : "";
            return word.Length > 40 ? word.Substring(0, 40) : word;
        }

        internal static bool Elevated()
        {
            try { using (var identity = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator); }
            catch (Exception) { return true; } // Unknown: do not run.
        }

        // Output for the chat: at most MaxOutput characters, the end marked when cut.
        internal static string Cap(string output, out bool cut)
        {
            output = (output ?? "").TrimEnd();
            cut = output.Length > MaxOutput;
            return cut ? output.Substring(0, MaxOutput) : output;
        }
    }

    internal sealed class CommandRun
    {
        private readonly object gate = new object();
        private readonly StringBuilder output = new StringBuilder();
        private Process process;
        private volatile bool killed;
        internal int ExitCode = -1;
        internal bool TimedOut, Killed, Failed;
        internal string Output { get { lock (gate) return output.ToString(); } }

        // done runs on a worker thread when the command has ended, was killed or could not start.
        internal static CommandRun Start(string command, string folder, Action<CommandRun> done)
        {
            var run = new CommandRun();
            new Thread(delegate() { run.Work(command, folder); done(run); }) { IsBackground = true, Name = "LucyAI command" }.Start();
            return run;
        }

        private void Work(string command, string folder)
        {
            // Errors go to the output too; the exit code is the program's, or 1 when a cmdlet failed.
            string script = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;$e=$Error.Count;" +
                            "& {\n" + command + "\n} 2>&1 | Out-String -Stream -Width 160;if($LASTEXITCODE){exit $LASTEXITCODE};if($Error.Count -gt $e){exit 1};exit 0";
            string exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var info = new ProcessStartInfo(exe, "-NoProfile -NonInteractive -NoLogo -WindowStyle Hidden -EncodedCommand " +
                                            Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            try
            {
                lock (gate) { if (killed) { Killed = true; return; } process = Process.Start(info); }
                process.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { Add(e.Data); };
                process.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null && !e.Data.StartsWith("#< CLIXML", StringComparison.Ordinal) && !e.Data.StartsWith("<Objs", StringComparison.Ordinal)) Add(e.Data); };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.StandardInput.Close(); // Nothing to read: a prompt fails instead of waiting.
                if (!process.WaitForExit(CommandRules.Seconds * 1000)) { TimedOut = true; KillTree(); }
                process.WaitForExit(2000);
                Killed = killed;
                if (process.HasExited) ExitCode = process.ExitCode;
            }
            catch (Exception) { Failed = true; }
            finally { lock (gate) { if (process != null) process.Dispose(); process = null; } }
        }

        private void Add(string line)
        {
            if (line == null) return;
            lock (gate) if (output.Length <= CommandRules.MaxOutput) output.Append(line).Append('\n');
        }

        // Ctrl + Alt + X: the command and anything it started.
        internal void Kill()
        {
            killed = true;
            KillTree();
        }

        private void KillTree()
        {
            Process target;
            lock (gate) target = process;
            if (target == null) return;
            try
            {
                using (var kill = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/T /F /PID " + target.Id) {
                    UseShellExecute = false, CreateNoWindow = true })) kill.WaitForExit(5000);
            }
            catch (Exception) { }
            try { if (!target.HasExited) target.Kill(); } catch (Exception) { }
        }
    }
}
