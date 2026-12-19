using System;
using System.Windows;

namespace LucyAI
{
    // 1.0 written chat: recent lines (↑ / ↓), suggestions, the task strip text and sizes.
    internal static class ChatTests
    {
        internal static void Run(Action<bool, string> check)
        {
            var history = new ChatHistory();
            check(history.Older("bozza") == null && history.Newer() == null, "chat history: nothing to recall");
            history.Add("dove sono");
            history.Add("clicca Salva");
            history.Add("clicca Salva");
            history.Add("");
            check(history.Count == 2, "chat history: repeats and empty lines skipped");
            check(history.Older("bozza") == "clicca Salva" && history.Older("x") == "dove sono" && history.Older("x") == "dove sono",
                "chat history: up goes back and stops at the oldest");
            check(history.Newer() == "clicca Salva" && history.Newer() == "bozza" && history.Newer() == null,
                "chat history: down comes back to the draft");
            for (int i = 0; i < 30; i++) history.Add("riga " + i);
            check(history.Count == ChatHistory.Max, "chat history: at most 20 lines");
            string oldest = null;
            for (int i = 0; i < 40; i++) oldest = history.Older("");
            check(oldest == "riga 10", "chat history: the oldest lines are dropped first");
            history.Add("nuova");
            check(history.Older("") == "nuova", "chat history: sending resets the browsing");

            bool english = Lang.English;
            try
            {
                foreach (bool language in new[] { false, true })
                {
                    Lang.English = language;
                    string[] suggestions = ChatBox.Suggestions();
                    bool understood = suggestions.Length == 4;
                    foreach (string suggestion in suggestions)
                        understood &= ChatBox.Clean(suggestion) == suggestion && Intent.Parse(suggestion).Kind != "unknown";
                    check(understood, "chat: every suggestion is a request Lucy understands (" + (language ? "en" : "it") + ")");
                }
                Lang.English = false;
                check(ChatBox.StepText(2, 8) == "Passo 2 di 8" && ChatBox.StepText(12, 8) == "Passo 8 di 8" && ChatBox.StepText(0, 0) == "Passo 1",
                    "chat: step count stays in range");
                Lang.English = true;
                check(ChatBox.StepText(3, 5) == "Step 3 of 5", "chat: English step count");
            }
            finally { Lang.English = english; }
            check(ChatBox.Done(1, 8) == 0 && ChatBox.Done(5, 8) == .5 && ChatBox.Done(20, 8) == 1 && ChatBox.Done(3, 0) == 0,
                "chat: progress bar between 0 and 1");
            check(ChatBox.Fit(100, ChatBox.MinW, ChatBox.MaxW) == ChatBox.MinW && ChatBox.Fit(5000, ChatBox.MinW, ChatBox.MaxW) == ChatBox.MaxW &&
                  ChatBox.Fit(double.NaN, ChatBox.MinW, ChatBox.MaxW) == ChatBox.MinW && ChatBox.Fit(500, ChatBox.MinW, ChatBox.MaxW) == 500,
                "chat: size kept within bounds");
        }

        // Windows only (needs WPF): the window builds, shows its parts and hides on Esc's path.
        internal static void Smoke(Action<bool, string> check)
        {
            var chat = new ChatBox();
            chat.Labels();
            chat.SetMode("Agisci");
            chat.ShowQuietly();
            chat.Add(true, "dove sono?");
            chat.Thinking(true);
            chat.Progress("apri Excel e crea una tabella", 2, 4, "open Excel: done");
            chat.Add(false, "Sei in Excel.");
            chat.UpdateLayout();
            check(chat.IsVisible && chat.ActualWidth >= ChatBox.MinW, "chat window shows");
            chat.Progress(null, 0, 0, null);
            chat.Thinking(false);
            for (int i = 0; i < ChatBox.MaxLines + 5; i++) chat.Add(i % 2 == 0, "riga " + i);
            chat.ClearTranscript();
            chat.Hide();
            check(!chat.IsVisible, "chat window hides");
            chat.Quitting = true;
            chat.Close();
        }
    }
}
