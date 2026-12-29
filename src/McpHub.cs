using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI
{
    // The open connections, one per server. Called from worker threads; each server handles one request at a time.
    internal sealed class McpHub : IDisposable
    {
        private readonly Func<McpServer, IMcpLink> open;
        private readonly Dictionary<McpServer, McpClient> clients = new Dictionary<McpServer, McpClient>();
        private bool disposed;

        internal McpHub(Func<McpServer, IMcpLink> open = null) { this.open = open ?? Open; }

        private static IMcpLink Open(McpServer server)
        {
            return server.Local ? (IMcpLink)new McpProcess(server) : new McpHttp(server.Url, server.Headers);
        }

        internal bool Any { get { lock (clients) return clients.Count > 0; } }

        private T With<T>(McpServer server, Func<McpClient, T> work)
        {
            McpClient client;
            lock (clients)
            {
                if (disposed) throw new OperationCanceledException();
                if (!clients.TryGetValue(server, out client)) clients[server] = client = new McpClient(() => open(server));
            }
            lock (client)
            {
                try { return work(client); }
                catch (Exception e)
                {
                    // Keep the session only when the server itself answered.
                    var known = e as McpException;
                    if (known == null || !(known.Kind == "refused" || known.Kind == "changed" || known.Kind == "missing" || known.Kind == "input")) Stop(server);
                    throw;
                }
            }
        }

        internal List<McpTool> List(McpServer server, CancellationToken token) { return With(server, c => c.List(token)); }

        internal McpResult Call(McpServer server, McpTool tool, Map arguments, CancellationToken token)
        {
            return With(server, c => c.Call(tool, arguments, token));
        }

        // Never waits for a request in progress: the caller cancels it first.
        internal void Stop(McpServer server)
        {
            McpClient client;
            lock (clients)
            {
                if (!clients.TryGetValue(server, out client)) return;
                clients.Remove(server);
            }
            Task.Run(delegate { lock (client) client.Dispose(); });
        }

        internal void StopAll()
        {
            McpServer[] open;
            lock (clients) open = clients.Keys.ToArray();
            foreach (var server in open) Stop(server);
        }

        public void Dispose()
        {
            McpClient[] open;
            lock (clients) { disposed = true; open = clients.Values.ToArray(); clients.Clear(); }
            Task.WaitAll(open.Select(c => Task.Run(delegate { lock (c) c.Dispose(); })).ToArray(), 2500); // Windows ends what is left with Lucy.
        }
    }

    internal static class McpSay
    {
        internal static string Problem(McpServer server, Exception error)
        {
            string name = server.Name;
            var known = error as McpException;
            string more = known == null || known.Detail.Length == 0 ? "" : " (" + known.Detail + ")";
            switch (known == null ? "" : known.Kind)
            {
                case "command": return Lang.T("Per " + name + " serve il programma «" + known.Detail + "», che su questo PC non trovo. Installalo e riprova.",
                                              name + " needs the program “" + known.Detail + "”, which I can’t find on this PC. Install it and try again.");
                case "arguments": return Lang.T("Il comando di " + name + " contiene virgolette o il segno % che Windows non può passare in modo sicuro. Indica direttamente il programma .exe.",
                                                "The command of " + name + " has quotes or a % sign that Windows can’t pass safely. Point to the .exe program directly.");
                case "start": return Lang.T("Windows non ha avviato " + name + more + ".", "Windows did not start " + name + more + ".");
                case "exit": return Lang.T(name + " si è chiuso senza rispondere. Controlla il comando e le chiavi.", name + " closed without answering. Check its command and keys.");
                case "auth": return Lang.T(name + " chiede di autenticarsi. Aggiungi la chiave d’accesso nelle intestazioni della configurazione. L’accesso con finestra del browser (OAuth) non è ancora disponibile.",
                                           name + " asks for authentication. Add the access key to the headers in its configuration. Browser sign-in (OAuth) is not available yet.");
                case "redirect": return Lang.T(name + " rimanda a un altro indirizzo. Per sicurezza non lo seguo: inserisci quello definitivo.", name + " points to another address. For safety I don’t follow it: enter the final one.");
                case "timeout": return Lang.T(name + " non ha risposto in tempo.", name + " did not answer in time.");
                case "network": return Lang.T("Non raggiungo " + name + ". Controlla la rete e l’indirizzo.", "I can’t reach " + name + ". Check the network and the address.");
                case "http": return Lang.T(name + " non ha accettato la richiesta" + more + ". Controlla l’indirizzo.", name + " did not accept the request" + more + ". Check the address.");
                case "version": return Lang.T(name + " usa una versione del protocollo che non conosco.", name + " uses a protocol version I don’t know.");
                case "large": return Lang.T("La risposta di " + name + " è troppo grande.", "The answer from " + name + " is too large.");
                case "missing": return Lang.T("Questo strumento di " + name + " non c’è più.", "This tool of " + name + " is gone.");
                case "changed": return Lang.T("Lo strumento di " + name + " è cambiato da quando lo hai approvato, quindi non l’ho usato. Ripeti la richiesta e controlla i dati prima di dire sì.",
                                              "The tool of " + name + " changed since you approved it, so I didn’t use it. Ask again and check the data before you say yes.");
                case "input": return Lang.T(name + " chiede altre informazioni durante la richiesta, e questo non lo gestisco ancora. Non risulta completata.", name + " asks for more information along the way, which I can’t handle yet. The request was not completed.");
                case "refused": return Lang.T(name + " ha rifiutato la richiesta" + more + ".", name + " refused the request" + more + ".");
                default: return Lang.T("La risposta di " + name + " non è valida.", "The answer from " + name + " is not valid.");
            }
        }

        // Whether something may have happened on the other side although no answer arrived.
        internal static bool Unsure(Exception error)
        {
            var known = error as McpException;
            return known == null || known.Kind == "timeout" || known.Kind == "exit" || known.Kind == "network" || known.Kind == "protocol" || known.Kind == "large" || known.Kind == "http";
        }

        internal static string Clip(string text, int limit) { return text.Length > limit ? text.Substring(0, limit).TrimEnd() + "…" : text; }
    }
}
