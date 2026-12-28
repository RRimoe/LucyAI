using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    internal sealed partial class Program
    {
        private Forms.MenuItem learnToggle, learnTest, learnStatus, learnExample;
        private CancellationTokenSource learnRequest;
        private bool? learnAvailable;

        private static string LearnExample => Lang.T(LearnRoute.It, LearnRoute.En);

        private Forms.MenuItem LearnMenu()
        {
            learnStatus = new Forms.MenuItem("") { Enabled = false };
            learnToggle = new Forms.MenuItem("", delegate { ToggleLearn(); });
            learnTest = new Forms.MenuItem("", delegate { StartLearn(null); });
            learnExample = new Forms.MenuItem("", delegate {
                OpenChat();
                chat.Add(false, Lang.T("In modalità Agisci scrivimi «", "In Act mode type “") + LearnExample + Lang.T("».", "”."));
            });
            return new Forms.MenuItem("Microsoft Learn", new[] { learnStatus, learnToggle, learnTest, learnExample });
        }

        private void LocalizeLearn()
        {
            learnToggle.Text = Lang.T("Consenti ricerche in sola lettura", "Allow read-only searches");
            learnToggle.Checked = settings.LearnSearch;
            learnTest.Text = Lang.T("Verifica connessione", "Test connection");
            learnTest.Enabled = settings.LearnSearch && learnRequest == null && !session.Paused;
            learnExample.Text = Lang.T("Mostra un esempio in chat", "Show an example in chat");
            learnStatus.Text = !settings.LearnSearch ? Lang.T("Disattivato", "Off") :
                learnRequest != null ? Lang.T("Connessione in corso…", "Connecting…") :
                learnAvailable == true ? Lang.T("Ultima verifica riuscita", "Last check succeeded") :
                learnAvailable == false ? Lang.T("Ultima verifica fallita", "Last check failed") :
                Lang.T("Connessione da verificare", "Connection not tested");
        }

        private void ToggleLearn()
        {
            if (!settings.LearnSearch && Forms.MessageBox.Show(
                Lang.T("Consentire a Lucy di cercare su Microsoft Learn?\n\nIn modalità Agisci, solo quando lo chiedi, Lucy invia a Microsoft i termini di ricerca. Evita dati riservati. La verifica della connessione richiede solo l’elenco degli strumenti. Puoi revocare il permesso in questo menu.",
                       "Allow Lucy to search Microsoft Learn?\n\nIn Act mode, only when asked, Lucy sends your search terms to Microsoft. Avoid confidential data. Testing the connection only requests the tool list. Revoke permission in this menu.") +
                "\n\nhttps://learn.microsoft.com/api/mcp", "LucyAI · Microsoft Learn", Forms.MessageBoxButtons.YesNo,
                Forms.MessageBoxIcon.Question, Forms.MessageBoxDefaultButton.Button2) != Forms.DialogResult.Yes) return;
            CancelLearn();
            settings.LearnSearch = !settings.LearnSearch;
            learnAvailable = null;
            Persist();
            LocalizeLearn();
            if (settings.LearnSearch) Notify(Lang.T("In modalità Agisci prova «", "In Act mode try “") + LearnExample + Lang.T("».", "”."));
        }

        private void CancelLearn()
        {
            var pendingRequest = learnRequest;
            if (pendingRequest == null) return;
            learnRequest = null;
            pendingRequest.Cancel();
            if (!disposed) chat.Thinking(false);
        }

        // Only direct speech and typed commands enter here. No external MCP, model or scheduler calls.
        private bool TryLearn(string text, bool written)
        {
            string query = LearnRoute.Query(text);
            if (query == null) return false;
            if (disposed || session.Paused) return true;
            CancelLearn();
            voice.Stop();
            if (!written) OpenChat();
            bool sensitive = Memory.Private(app, session.Window == IntPtr.Zero ? "" : Desktop.Title(session.Window),
                Settings.AppList(settings.PrivateApps));
            switch (LearnRoute.Policy(query, settings.LearnSearch, mode, sensitive))
            {
                case "disabled":
                    chat.Add(false, Lang.T("Per cercare nella documentazione apri il menu di Lucy accanto all’orologio e scegli MCP → Microsoft Learn → Consenti ricerche in sola lettura.",
                        "To search the docs, open Lucy’s tray menu and choose MCP → Microsoft Learn → Allow read-only searches."));
                    break;
                case "refuse":
                    chat.Add(false, sensitive ? Lang.T("La finestra è privata. Non invio ricerche.", "This window is private. I won’t send a search.") :
                        Lang.T("Scrivi un solo argomento breve, senza dati riservati. Prova «", "Use one short topic without private data. Try “") + LearnExample + Lang.T("».", "”."));
                    break;
                case "preview":
                    chat.Add(false, Lang.T("Cercherei «", "I would search for “") + query +
                        Lang.T("» su Microsoft Learn. Per inviare la ricerca passa ad Agisci e ripeti il comando.",
                               "” on Microsoft Learn. Switch to Act and repeat the command to send the search."));
                    break;
                case "search": StartLearn(query); break;
            }
            return true;
        }

        private void StartLearn(string query)
        {
            if (disposed || session.Paused || !settings.LearnSearch || learnRequest != null) return;
            var request = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            learnRequest = request;
            if (query != null) chat.Thinking(true);
            Task.Run(delegate {
                List<LearnHit> hits = null;
                string failure = null;
                try
                {
                    var client = new LearnClient(new LearnHttp());
                    if (query == null) client.Discover(request.Token);
                    else hits = client.Search(query, request.Token);
                }
                catch (InvalidDataException) { failure = "schema"; }
                catch (Exception) { failure = "network"; }
                dispatcher.BeginInvoke(new Action(delegate {
                    using (request)
                    {
                        if (disposed || request != learnRequest) return;
                        learnRequest = null;
                        bool expired = request.IsCancellationRequested;
                        learnAvailable = failure == null && !expired;
                        LocalizeLearn();
                        string message = expired ? Lang.T("Microsoft Learn non ha risposto in tempo.", "Microsoft Learn timed out.") :
                            failure == "schema" ? Lang.T("Lo strumento o la risposta di Microsoft Learn non sono compatibili.", "Incompatible Microsoft Learn tool or response.") :
                            failure != null ? Lang.T("Microsoft Learn non raggiungibile. Controlla la rete e riprova.", "Microsoft Learn unreachable. Check your connection and retry.") : null;
                        if (query == null)
                        {
                            Notify(message ?? Lang.T("Microsoft Learn è disponibile in sola lettura.", "Microsoft Learn is available for read-only searches."));
                            return;
                        }
                        if (message != null) { chat.Add(false, message); return; }
                        if (hits.Count == 0) { chat.Add(false, Lang.T("Nessun risultato su Microsoft Learn.", "No results on Microsoft Learn.")); return; }
                        foreach (var hit in hits) chat.Add(false, hit.Title, hit.Url);
                    }
                }));
            });
        }
    }
}
