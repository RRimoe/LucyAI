using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

// Starts the optional local language model (llama.cpp llama-server) on demand.
//
// Intended usage (desktop thread):
//   localModel = new LocalModel(Voice.Root);
//   if (voice.Planner) localModel.Start();   // before voice.Think(...); cheap when already running
//   localModel.Dispose();                   // on quit: stops the server
// It acts only when models\llm.json has a
// "server" entry; a hand-made llm.json that points at a server you run yourself is left alone.
// The server binary and the model must be inside the Lucy folder, the server listens on 127.0.0.1
// only, runs without a window and is tied to Lucy with a job object, so it also ends if Lucy crashes.
namespace LucyAI
{
    internal sealed class LocalModelConfig
    {
        internal string Url, Model, Server, Gguf, Mmproj; // Mmproj: optional vision projector (full path)
        internal int Port, Ctx;
        internal bool Decision; // 1.7: a decision model reads each question in one batch.
        // Flags that belong to the model: fixed names and bounded numbers, never free arguments from the file.
        internal bool NoReasoning; // "reasoning": "off", for models that think even when asked not to.
        internal string Draft; // "draft": a small model that guesses the next words (full path).
        internal int Drafts; // "drafts": how many words at a time, 1 to 8. Without "draft" the model guesses by itself (MTP).
        internal int Cache = DefaultCache; // "cache": MB of memory for instructions already read.
        internal const int DefaultCache = 512, MaxCache = 8192, MaxDrafts = 8;
        internal LocalModelConfig Copy() { return (LocalModelConfig)MemberwiseClone(); }
        internal bool SmallCard; // Less than 4 GB of its own.
        internal int Reserve; // MB of the card to leave for the decision model, when it is not there yet.
        // What the card keeps free. llama.cpp's own margin, 1 GB, is half of a 2 GB card.
        internal int Margin { get { return (SmallCard ? 512 : 1024) + Reserve; } }
        internal bool Helper; // The model stays in the PC's memory and the card reads the long texts.
        internal bool? Gpu; // 1.13: what Engine measured on this PC. Null: a file written by hand or before 1.13, left to llama.cpp.
    }

    internal sealed class LocalModel : IDisposable
    {
        internal const int DefaultCtx = 4096, MinCtx = 512, MaxCtx = 131072;
        private static readonly Regex ModelName = new Regex(@"^[A-Za-z0-9._-]{1,64}$");
        private readonly string root;
        private Process process;
        private IntPtr job;
        private DateTime started = DateTime.MinValue;
        private bool disposed;

        private readonly string name;

        internal LocalModel(string root, string name = "llm.json") { this.root = root; this.name = name; }

        internal string ConfigPath { get { return Path.Combine(root, "models", name); } }

        // True when llm.json asks Lucy to run the bundled server and both files are present.
        internal bool Configured
        {
            get
            {
                var config = Load();
                return config != null && File.Exists(config.Server) && File.Exists(config.Gguf);
            }
        }

        internal bool Running { get { return process != null && !HasExited(process); } }

        // 1.0.1: how many times this Lucy started llama-server. A new server has an empty prompt cache, so
        // Program warms it again (Voice.Warm) when this changes.
        internal int Starts { get; private set; }

        // Whether llm.json runs the GPU build (BrainConfig.GpuOf); false when unknown.
        internal bool Gpu
        {
            get
            {
                try
                {
                    var info = new FileInfo(ConfigPath);
                    return info.Exists && info.Length <= Settings.MaxBytes && BrainConfig.GpuOf(File.ReadAllText(ConfigPath));
                }
                catch (Exception) { return false; }
            }
        }

        // Optional vision ("cosa vedi?"): llm.json names a projector file that exists,
        // or, for a server you run yourself, says "vision": true.
        internal bool Vision
        {
            get
            {
                try
                {
                    var info = new FileInfo(ConfigPath);
                    return info.Exists && info.Length <= Settings.MaxBytes && VisionConfigured(File.ReadAllText(ConfigPath), root);
                }
                catch (Exception) { return false; }
            }
        }

        internal static bool VisionConfigured(string json, string root)
        {
            var values = LooseJson.Flat(json);
            string url, vision, mmproj;
            if (values == null || !values.TryGetValue("url", out url) || LoopbackPort(url) <= 0) return false;
            if (values.TryGetValue("vision", out vision) && vision == "true" && !values.ContainsKey("server")) return true;
            if (!values.TryGetValue("mmproj", out mmproj) || !mmproj.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                return false;
            string full = Inside(root, mmproj);
            return full != null && File.Exists(full);
        }

        internal LocalModelConfig Load()
        {
            try
            {
                var info = new FileInfo(ConfigPath);
                if (!info.Exists || info.Length > Settings.MaxBytes) return null;
                return Parse(File.ReadAllText(ConfigPath), root);
            }
            catch (Exception) { return null; }
        }

        // Null unless url is http on a loopback host with an explicit port and both paths are
        // relative paths that stay inside root. Server and Gguf come back as full paths.
        internal static LocalModelConfig Parse(string json, string root)
        {
            var values = LooseJson.Flat(json);
            if (values == null) return null;
            string url, server, gguf, model, ctx, mmproj;
            values.TryGetValue("url", out url);
            values.TryGetValue("server", out server);
            values.TryGetValue("gguf", out gguf);
            values.TryGetValue("model", out model);
            values.TryGetValue("ctx", out ctx);
            values.TryGetValue("mmproj", out mmproj);
            int port = LoopbackPort(url);
            if (port <= 0 || server == null || gguf == null) return null;
            if (!server.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !gguf.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) return null;
            var config = new LocalModelConfig {
                Url = url, Port = port, Server = Inside(root, server), Gguf = Inside(root, gguf),
                Model = model != null && ModelName.IsMatch(model) ? model : null, Ctx = DefaultCtx
            };
            if (config.Server == null || config.Gguf == null) return null;
            // A projector that is not a .gguf inside the folder is ignored: the text planner still works.
            if (mmproj != null && mmproj.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                config.Mmproj = Inside(root, mmproj);
            int size;
            if (ctx != null && Int32.TryParse(ctx, NumberStyles.None, CultureInfo.InvariantCulture, out size))
                config.Ctx = Math.Max(MinCtx, Math.Min(MaxCtx, size));
            string kind, reasoning, draft, number;
            int amount;
            config.NoReasoning = values.TryGetValue("reasoning", out reasoning) && reasoning == "off";
            if (values.TryGetValue("drafts", out number) && Int32.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out amount))
                config.Drafts = Math.Min(LocalModelConfig.MaxDrafts, amount);
            if (values.TryGetValue("draft", out draft) && draft.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) config.Draft = Inside(root, draft);
            if (draft != null && config.Draft == null) config.Drafts = 0; // A draft outside the folder: the model works alone.
            if (values.TryGetValue("cache", out number) && Int32.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out amount))
                config.Cache = Math.Min(LocalModelConfig.MaxCache, amount);
            config.Decision = values.TryGetValue("kind", out kind) && kind == "decision";
            string gpu;
            if (values.TryGetValue("gpu", out gpu) && (gpu == "true" || gpu == "false")) config.Gpu = gpu == "true";
            string helper;
            config.Helper = config.Gpu == true && values.TryGetValue("helper", out helper) && helper == "true";
            var card = Hardware.Current.Best;
            config.SmallCard = card != null && !card.Integrated && card.DedicatedGb < 3.6;
            return config;
        }

        // Port of an http URL whose host is 127.0.0.1 or localhost, or 0.
        internal static int LoopbackPort(string url)
        {
            Uri uri;
            if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out uri)) return 0;
            if (uri.Scheme != Uri.UriSchemeHttp || uri.UserInfo.Length > 0) return 0;
            if (uri.Host != "127.0.0.1" && !String.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
                return 0;
            return uri.Port > 0 && uri.Port <= 65535 ? uri.Port : 0;
        }

        // Full path of a relative path that stays inside root, or null.
        internal static string Inside(string root, string relative)
        {
            try
            {
                if (String.IsNullOrEmpty(root) || String.IsNullOrEmpty(relative)) return null;
                if (relative.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || relative.IndexOf('"') >= 0 ||
                    relative.IndexOf(':') >= 0 || Path.IsPathRooted(relative)) return null;
                string folder = Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(Path.Combine(folder, relative));
                return full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && full.Length > folder.Length ? full : null;
            }
            catch (Exception) { return null; } // ArgumentException, NotSupportedException, PathTooLongException
        }

        internal static ProcessStartInfo Launch(LocalModelConfig config)
        {
            return new ProcessStartInfo(config.Server, Arguments(config)) {
                WorkingDirectory = Path.GetDirectoryName(config.Server), UseShellExecute = false,
                CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            };
        }

        // 1.13: teaches d3-lite how Italians ask Lucy to use her own programs. Trained by us on invented phrases, see docs/DECISION.md.
        internal const string AdapterFile = @"resources\lucy-steps-lora.gguf";

        // Only for the very file it was trained on, under the name by which NativeDecision knows that it has to switch it off. A comma would split the path in two for llama.cpp: then the model works alone.
        internal static string Adapter(string root, LocalModelConfig config)
        {
            if (!config.Decision || config.Model != NativeDecision.Adapted || !String.Equals(Path.GetFileName(config.Gguf), ModelChoice.Steps[0].File, StringComparison.OrdinalIgnoreCase)) return null;
            string file = Path.Combine(root, AdapterFile);
            return file.IndexOf(',') < 0 && File.Exists(file) ? file : null;
        }

        internal static string Arguments(LocalModelConfig config)
        {
            var parts = new List<string> {
                "-m", "\"" + config.Gguf + "\"", "--host", "127.0.0.1",
                "--port", config.Port.ToString(CultureInfo.InvariantCulture),
                "-c", config.Ctx.ToString(CultureInfo.InvariantCulture), "-np", "1", "--no-webui"
            };
            if (config.Decision) parts.Add("-b 2048 -ub 2048");
            string adapter = Adapter(Voice.Root, config);
            if (adapter != null) parts.Add("--lora \"" + adapter + "\""); // It starts switched on: NativeDecision.Ask sets it before every question. --lora-scaled cannot read "C:\\".
            else parts.Add("--cache-ram " + config.Cache.ToString(CultureInfo.InvariantCulture)); // llama.cpp alone would take up to 8 GB.
            if (config.NoReasoning) parts.Add("--reasoning-budget 0");
            if (config.Drafts > 0)
            {
                if (config.Draft != null) parts.Add("-md \"" + config.Draft + "\"");
                parts.Add("--spec-type draft-mtp --spec-draft-n-max " + config.Drafts.ToString(CultureInfo.InvariantCulture));
            }
            // With a GPU llama.cpp moves there as many layers as its free memory holds (--fit, on by default).
            if (config.Gpu == false) parts.Add("--device none");
            else if (config.Gpu == true && config.Helper) parts.Add("-ngl 0 --fit off");
            else if (config.Gpu == true) parts.Add("--fit-target " + config.Margin.ToString(CultureInfo.InvariantCulture));
            if (config.Model != null) { parts.Add("-a"); parts.Add(config.Model); }
            if (config.Mmproj != null) { parts.Add("--image-max-tokens 256"); parts.Add("--mmproj"); parts.Add("\"" + config.Mmproj + "\""); }
            if (config.Mmproj != null && config.Gpu == true && config.SmallCard) parts.Add("--no-mmproj-offload"); // The card's memory goes to the model.
            return String.Join(" ", parts.ToArray());
        }

        // Starts the server if llm.json asks for it and nothing answers on its port yet.
        // Returns true when a server should be (or already is) listening. Does not wait for the model to load:
        // the model retries while llama-server reports that it is still loading.
        internal bool Start()
        {
            if (disposed) return false;
            if (Running) return true;
            // 1.13: a server that died while it used the graphics card (driver reset, memory full) comes back on the processor.
            bool crashed = process != null;
            Close();
            var config = Load();
            if (crashed && config != null && config.Gpu == true && Engine.Distrust(ConfigPath)) { config.Gpu = false; started = DateTime.MinValue; }
            if (config == null || !File.Exists(config.Server) || !File.Exists(config.Gguf)) return false;
            if (config.Mmproj != null && !File.Exists(config.Mmproj)) config.Mmproj = null;
            if (config.Draft != null && !File.Exists(config.Draft)) { config.Draft = null; config.Drafts = 0; }
            // Two models on one card: the memory is measured when a server starts, so the first to come must not take it all.
            if (config.Gpu == true && !config.Helper && name != NativeDecision.ConfigName)
            {
                var steps = Engine.OnCard(root);
                if (steps != null && !PortOpen(steps.Port)) config.Reserve = Engine.Room(steps);
            }
            if (PortOpen(config.Port)) return true; // Already running (a previous Lucy, or the user's own server).
            if (DateTime.UtcNow - started < TimeSpan.FromSeconds(30)) return false; // Crashed just now: do not loop.
            started = DateTime.UtcNow;
            try
            {
                process = Process.Start(Launch(config));
                if (process == null) return false;
                Starts++;
                job = Tie(process);
                return true;
            }
            catch (Win32Exception) { Close(); return false; }
            catch (InvalidOperationException) { Close(); return false; }
        }

        internal void Stop() { Close(); }

        private static bool PortOpen(int port)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var attempt = client.BeginConnect("127.0.0.1", port, null, null);
                    if (!attempt.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(250))) return false;
                    client.EndConnect(attempt);
                    return true;
                }
            }
            catch (Exception) { return false; }
        }

        private static bool HasExited(Process target)
        {
            try { return target.HasExited; }
            catch (InvalidOperationException) { return true; }
            catch (Win32Exception) { return true; }
        }

        private void Close()
        {
            if (process != null)
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
                process.Dispose();
                process = null;
            }
            Release(ref job);
        }

        // Kill-on-close job: if Lucy exits for any reason, Windows ends the server too.
        internal static IntPtr Tie(Process target)
        {
            IntPtr job = IntPtr.Zero;
            try
            {
                job = Native.CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return job;
                var limits = new Native.ExtendedLimits();
                limits.Basic.LimitFlags = Native.KillOnJobClose;
                if (!Native.SetInformationJobObject(job, Native.ExtendedLimitInformation, ref limits,
                        (uint)Marshal.SizeOf(typeof(Native.ExtendedLimits))) ||
                    !Native.AssignProcessToJobObject(job, target.Handle))
                {
                    Native.CloseHandle(job);
                    job = IntPtr.Zero;
                }
            }
            catch (Exception) { job = IntPtr.Zero; } // Best effort: Dispose still stops the server.
            return job;
        }

        internal static void Release(ref IntPtr job)
        {
            if (job != IntPtr.Zero) Native.CloseHandle(job);
            job = IntPtr.Zero;
        }

        public void Dispose()
        {
            disposed = true;
            Close();
        }

        private static class Native
        {
            internal const int ExtendedLimitInformation = 9;
            internal const uint KillOnJobClose = 0x2000;

            [StructLayout(LayoutKind.Sequential)]
            internal struct BasicLimits
            {
                internal long PerProcessUserTimeLimit, PerJobUserTimeLimit;
                internal uint LimitFlags;
                internal UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
                internal uint ActiveProcessLimit;
                internal UIntPtr Affinity;
                internal uint PriorityClass, SchedulingClass;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct IoCounters
            {
                internal ulong ReadOperationCount, WriteOperationCount, OtherOperationCount,
                    ReadTransferCount, WriteTransferCount, OtherTransferCount;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct ExtendedLimits
            {
                internal BasicLimits Basic;
                internal IoCounters Io;
                internal UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern IntPtr CreateJobObject(IntPtr attributes, string name);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, uint length);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool CloseHandle(IntPtr handle);
        }
    }
}
