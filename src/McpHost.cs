using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace LucyAI
{
    // 0.7: serves McpPipe while the user allows external assistants (tray → Assistenti esterni, MCP).
    // Each connection carries one tool call. The call runs on the desktop thread through the same
    // code as a spoken request, so the user's mode, the Act mode safety checks and the spoken
    // confirmations all apply; an assistant can never confirm for the user.
    internal sealed class McpHost : IDisposable
    {
        internal delegate void Handler(string tool, IDictionary<string, object> args, Action<Dictionary<string, object>> reply);

        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(75);
        private readonly Dispatcher ui;
        private readonly Handler handler;
        private Thread thread;
        private volatile bool running;
        private NamedPipeServerStream current;

        internal McpHost(Dispatcher dispatcher, Handler handler)
        {
            ui = dispatcher;
            this.handler = handler;
        }

        internal bool Running { get { return running; } }

        internal void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Serve) { IsBackground = true, Name = "LucyAI MCP" };
            thread.Start();
        }

        internal void Stop()
        {
            running = false;
            var pipe = current;
            if (pipe != null) { try { pipe.Dispose(); } catch (Exception) { } }
        }

        public void Dispose() { Stop(); }

        private static PipeSecurity Security()
        {
            var security = new PipeSecurity();
            using (var identity = WindowsIdentity.GetCurrent())
                security.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
            // Named pipes are reachable over SMB by default: refuse every network logon.
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            return security;
        }

        private void Serve()
        {
            while (running)
            {
                try
                {
                    using (var pipe = new NamedPipeServerStream(McpPipe.Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 4096, 4096, Security()))
                    {
                        current = pipe;
                        pipe.WaitForConnection();
                        if (!running) return;
                        Answer(pipe);
                    }
                }
                catch (Exception)
                {
                    // A client that hangs up, or Stop() closing the pipe: wait a moment and serve again.
                    if (running) Thread.Sleep(200);
                }
                finally { current = null; }
            }
        }

        private void Answer(NamedPipeServerStream pipe)
        {
            var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, true);
            string line = ReadLine(reader);
            Dictionary<string, object> result;
            object parsed;
            var request = line != null && MiniJson.TryParse(line, out parsed) ? parsed as IDictionary<string, object> : null;
            string tool = MiniJson.Str(request, "tool");
            if (tool == null) result = Error("Bad request.");
            else
            {
                var args = MiniJson.Obj(request, "args") ?? new Dictionary<string, object>();
                var done = new ManualResetEvent(false);
                Dictionary<string, object> answer = null;
                int replied = 0;
                Action<Dictionary<string, object>> reply = delegate(Dictionary<string, object> value) {
                    if (Interlocked.Exchange(ref replied, 1) != 0) return; // Exactly one answer per call.
                    answer = value;
                    done.Set();
                };
                ui.BeginInvoke(new Action(delegate {
                    try { handler(tool, args, reply); }
                    catch (Exception ex) { reply(Error("Lucy could not run " + tool + ": " + ex.GetType().Name)); }
                }));
                result = done.WaitOne(Timeout) ? answer : Error("Lucy did not answer in time. The user may be busy; try again.");
                if (Interlocked.Exchange(ref replied, 1) == 0 && answer == null) { } // Late replies are dropped.
            }
            byte[] bytes = new UTF8Encoding(false).GetBytes(MiniJson.Write(result) + "\n");
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
            try { pipe.WaitForPipeDrain(); } catch (IOException) { }
        }

        private static string ReadLine(StreamReader reader)
        {
            var text = new StringBuilder();
            while (text.Length < McpPipe.MaxLine)
            {
                int c = reader.Read();
                if (c < 0 || c == '\n') return text.Length > 0 ? text.ToString() : null;
                text.Append((char)c);
            }
            return null;
        }

        internal static Dictionary<string, object> Ok(string text, object data = null)
        {
            var map = MiniJson.Map("ok", true, "text", text ?? "");
            if (data != null) map["data"] = data;
            return map;
        }

        internal static Dictionary<string, object> Error(string text)
        {
            return MiniJson.Map("ok", false, "text", text ?? "");
        }
    }
}
