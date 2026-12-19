using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

namespace LucyAI
{
    // Pure logic of Observe / Guide me / Act: parsing, gating, safety rules and the log format.
    // Nothing here sends input or touches a real window.
    internal static class ActionTests
    {
        private static bool Is(string text, string kind, string argument)
        {
            var intent = Intent.Parse(text);
            return intent.Kind == kind && intent.Argument == argument;
        }

        private static Element Make(string name)
        {
            return new Element { Id = "e1", Kind = "button", Type = ControlType.Button, Name = name, Enabled = true,
                                 Bounds = new Rect(0, 0, 40, 20) };
        }

        internal static void Run(Action<bool, string> check)
        {
            // Intents, Italian and English.
            check(Is("Clicca Salva", "click", "salva") && Is("Lucy, clicca su Salva", "click", "salva") &&
                Is("Premi OK", "click", "ok") && Is("premi il pulsante OK", "click", "ok") &&
                Is("Click Save", "click", "save") && Is("Click on the OK button", "click", "ok"), "click intents");
            check(Is("Apri Calcolatrice", "open", "calcolatrice") && Is("Open Notepad", "open", "notepad") &&
                Is("Avvia l'app Paint", "open", "paint") && Is("Apri il menu File", "click", "file"), "open intents; menus are clicked");
            check(Is("Passa a Chrome", "switch", "chrome") && Is("Switch to Chrome", "switch", "chrome") &&
                Is("vai alla finestra di Word", "switch", "word"), "switch intents");
            check(Is("Chiudi questa finestra", "do", "close") && Is("Close this window", "do", "close") &&
                Is("Chiudi", "do", "close"), "close window");
            check(Is("Riduci a icona", "do", "minimize") && Is("Minimize", "do", "minimize") &&
                Is("Ingrandisci la finestra", "do", "maximize") && Is("Maximize this window", "do", "maximize") &&
                Is("Ripristina", "do", "restore"), "window state");
            check(Is("Scorri giù", "do", "scroll-down") && Is("scorri in su", "do", "scroll-up") &&
                Is("Scroll down", "do", "scroll-down") && Is("Scroll up the page", "do", "scroll-up"), "scroll");
            check(Is("Torna indietro", "do", "back") && Is("Go back", "do", "back"), "back");
            check(Is("Copia", "do", "copy") && Is("Copy this", "do", "copy"), "copy");
            check(Is("Alza il volume", "do", "volume-up") && Is("Abbassa il volume", "do", "volume-down") &&
                Is("Volume up", "do", "volume-up") && Is("Turn the volume down", "do", "volume-down") &&
                Is("Muto", "do", "mute") && Is("Mute", "do", "mute") && Is("Togli l’audio", "do", "mute"), "volume");
            check(Is("Modalità agisci", "mode", "act") && Is("Guidami", "mode", "guide") && Is("Solo osserva", "mode", "observe") &&
                Is("Act mode", "mode", "act") && Is("Guide me", "mode", "guide") && Is("Observe mode", "mode", "observe"), "mode switch");
            check(Is("Sì", "yes", "") && Is("Conferma", "yes", "") && Is("Procedi", "yes", "") && Is("Yes", "yes", "") &&
                Is("Go ahead", "yes", "") && Is("No", "no", "") && Is("No grazie", "no", "") && Is("Don't", "no", ""), "confirmations");
            check(Is("Dov'è Copia?", "guide", "copia") && Is("Come faccio a chiudere?", "guide", "chiudere") &&
                Is("How do I go back?", "guide", "go back") && Is("Annulla", "cancel", "") && Is("Stop", "stop", "") &&
                Is("Silenzio", "stop", ""), "questions still guide; stop and cancel unchanged");
            check(Is("Clicca", "unknown", "") && Is("Apri la", "unknown", "") && Is("Non chiudere la finestra", "unknown", "") &&
                Is("Chiudi tutto e cancella i file", "unknown", ""), "no target, negations and free-form requests do nothing");
            Verb verb;
            check(Actions.FromIntent(Intent.Parse("chiudi"), out verb) && verb == Verb.Close &&
                Actions.FromIntent(Intent.Parse("passa a word"), out verb) && verb == Verb.Switch &&
                Actions.FromIntent(Intent.Parse("muto"), out verb) && verb == Verb.Mute &&
                !Actions.FromIntent(Intent.Parse("dov'è salva"), out verb) && !Actions.FromIntent(Intent.Parse("sì"), out verb),
                "intent to verb");

            // Modes.
            check(Actions.ParseMode("mode-observe") == Mode.Observe && Actions.ParseMode("mode-guide") == Mode.Guide &&
                Actions.ParseMode("mode-act") == Mode.Act && Actions.ParseMode("act") == Mode.Act &&
                Actions.ParseMode("mode-evil") == null && Actions.ParseMode(null) == null, "settings messages");
            check(Actions.Key(Mode.Observe) == "observe" && Actions.Key(Mode.Guide) == "guide" && Actions.Key(Mode.Act) == "act", "mode keys");

            // Sensitive names ask for confirmation; harmless ones do not.
            foreach (string name in new[] { "Invia", "Send now", "Elimina definitivamente", "Cancella", "Delete", "Remove",
                "Acquista ora", "Buy now", "Paga", "Pay", "Ordina", "Place order", "Pubblica", "Post", "Conferma pagamento",
                "Esci", "Sign out", "Log out", "Formatta", "Disinstalla", "Uninstall", "Non salvare", "Don't save", "Svuota cestino" })
                check(Actions.Sensitive(name), "sensitive: " + name);
            foreach (string name in new[] { "Salva", "Save", "OK", "Annulla", "Cancel", "Postazione", "Inviato da", "Stampa", "", null })
                check(!Actions.Sensitive(name), "not sensitive: " + name);
            check(Actions.Sensitive(new Plan { Verb = Verb.Close }) && !Actions.Sensitive(new Plan { Verb = Verb.Minimize }) &&
                Actions.Sensitive(new Plan { Verb = Verb.Invoke, Element = Make("Invia") }) &&
                !Actions.Sensitive(new Plan { Verb = Verb.Invoke, Element = Make("Salva") }), "close always asks");

            // Mode gating decision table: every mode × verb × sensitivity.
            foreach (Verb each in Enum.GetValues(typeof(Verb)))
                foreach (bool sensitive in new[] { false, true })
                {
                    check(Actions.Decide(Mode.Observe, each, sensitive) == Gate.Describe, "observe never acts: " + each);
                    check(Actions.Decide(Mode.Guide, each, sensitive) == (each == Verb.Invoke ? Gate.Highlight :
                                                                           each == Verb.Type || each == Verb.Keys ? Gate.Tell : Gate.AskAct),
                        "guide highlights, tells what to type or explains: " + each);
                    check(Actions.Decide(Mode.Act, each, sensitive) == (sensitive ? Gate.Confirm : Gate.Execute),
                        "act executes, confirming sensitive: " + each);
                }

            // Hard refusals.
            check(Actions.Refusal(true, false, false, false) == "refused:own", "never Lucy's own windows");
            check(Actions.Refusal(false, false, false, true) == "refused:password", "never password fields");
            check(Actions.Refusal(false, true, false, false) == "refused:elevated", "never elevated windows");
            check(Actions.Refusal(false, null, false, false) == "refused:protected", "unknown elevation is refused");
            check(Actions.Refusal(false, true, true, false) == null && Actions.Refusal(false, false, false, false) == null,
                "elevated Lucy may act on elevated apps; normal apps allowed");
            check(Actions.Terminal("ConsoleWindowClass", "cmd") && Actions.Terminal("CASCADIA_HOSTING_WINDOW_CLASS", "") &&
                Actions.Terminal("Chrome_WidgetWin_1", "WindowsTerminal") && !Actions.Terminal("Notepad", "notepad"),
                "no Ctrl+C in terminals");

            // Physical input wins; Lucy's own injected input does not count.
            check(!Actions.UserActive(1000, 1500, 0, 400), "idle for 500 ms");
            check(Actions.UserActive(1300, 1500, 0, 400), "user input 200 ms ago");
            check(!Actions.UserActive(1300, 1500, 1250, 400), "input right after Lucy's injection is Lucy's");
            check(Actions.UserActive(1300, 1500, 900, 400), "user input long after Lucy's injection");
            check(Actions.UserActive(1200, 1500, 1250, 400), "user input just before Lucy's injection");
            check(Actions.UserActive(4294967200u, 100, 0, 400) && !Actions.UserActive(4294967000u, 500, 0, 400), "tick count wraps");

            // SendInput layout for anycpu.
            check(Marshal.SizeOf(typeof(INPUT)) == (IntPtr.Size == 8 ? 40 : 28), "INPUT struct size " + Marshal.SizeOf(typeof(INPUT)));
            check(Input.Size == Marshal.SizeOf(typeof(INPUT)), "SendInput cbSize");
            check(Actions.Absolute(0, 0, 1920) == 0 && Actions.Absolute(1919, 0, 1920) == 65535 &&
                Actions.Absolute(-1920, -1920, 3840) == 0 && Actions.Absolute(960, 0, 1920) == 32785 &&
                Actions.Absolute(5000, 0, 1920) == 65535, "absolute pointer coordinates");

            // Start Menu matching on a fake list.
            var shortcuts = new List<Shortcut> {
                new Shortcut { Name = "Word", Launch = @"C:\S\Word.lnk" },
                new Shortcut { Name = "Google Chrome", Launch = @"C:\S\Google Chrome.lnk" },
                new Shortcut { Name = "Blocco note", Launch = @"C:\S\Accessori\Blocco note.lnk" },
                new Shortcut { Name = "Calcolatrice", Launch = "shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" },
                new Shortcut { Name = "Calculator", Launch = "shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" },
                new Shortcut { Name = "Visual Studio Code", Launch = @"C:\S\Code.lnk" },
                new Shortcut { Name = "Visual Studio 2022", Launch = @"C:\S\VS.lnk" }
            };
            List<string> ambiguous;
            var found = Shortcuts.Find(shortcuts, "calcolatrice", out ambiguous);
            check(found != null && found.Name == "Calcolatrice", "open an app by Italian name");
            found = Shortcuts.Find(shortcuts, "calculator", out ambiguous);
            check(found != null && found.Launch.EndsWith("WindowsCalculator_8wekyb3d8bbwe!App"), "same app by English name");
            found = Shortcuts.Find(shortcuts, "chrome", out ambiguous);
            check(found != null && found.Name == "Google Chrome", "partial app name");
            found = Shortcuts.Find(shortcuts, "bloco note", out ambiguous);
            check(found != null && found.Name == "Blocco note", "spelling slip");
            found = Shortcuts.Find(shortcuts, "visual studio", out ambiguous);
            check(found == null && ambiguous.Count == 2, "two apps match: ask which");
            check(Shortcuts.Find(shortcuts, "zebra", out ambiguous) == null && ambiguous.Count == 0, "unknown app");
            check(!Actions.Offered("Uninstall Foo") && !Actions.Offered("Disinstalla Foo") && !Actions.Offered("Foo Setup") &&
                Actions.Offered("Word"), "uninstallers and installers are never offered");
            var roots = new[] { @"C:\Users\u\AppData\Roaming\Microsoft\Windows\Start Menu\Programs", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs" };
            check(Actions.Launchable(@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Word.lnk", roots) &&
                Actions.Launchable("shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", roots), "Start Menu shortcuts launch");
            check(!Actions.Launchable(@"C:\Windows\System32\cmd.exe", roots) &&
                !Actions.Launchable(@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\x.exe", roots) &&
                !Actions.Launchable(@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\..\..\evil.lnk", roots) &&
                !Actions.Launchable(@"C:\Temp\Word.lnk", roots) && !Actions.Launchable("shell:AppsFolder\\Evil!App", roots) &&
                !Actions.Launchable("calc.exe & del", roots) && !Actions.Launchable("", roots), "nothing else launches");

            // Switching windows on a fake list, topmost first.
            var windows = new List<WindowInfo> {
                new WindowInfo { Handle = new IntPtr(1), Pid = 10, Process = "chrome", Title = "Posta - Google Chrome" },
                new WindowInfo { Handle = new IntPtr(2), Pid = 11, Process = "WINWORD", Title = "Relazione.docx - Word" },
                new WindowInfo { Handle = new IntPtr(3), Pid = 10, Process = "chrome", Title = "Notizie - Google Chrome" },
                new WindowInfo { Handle = new IntPtr(4), Pid = 12, Process = "ApplicationFrameHost", Title = "Calcolatrice" }
            };
            var window = TopWindows.Find(windows, "chrome", out ambiguous);
            check(window != null && window.Handle == new IntPtr(1), "switch to the most recent Chrome window");
            window = TopWindows.Find(windows, "word", out ambiguous);
            check(window != null && window.Handle == new IntPtr(2), "switch by title app name");
            window = TopWindows.Find(windows, "calcolatrice", out ambiguous);
            check(window != null && window.Handle == new IntPtr(4), "packaged app by title");
            check(TopWindows.TitleApp("Relazione.docx - Word") == "Word" && TopWindows.TitleApp("Calcolatrice") == "Calcolatrice", "title app name");

            // Log lines: one line, six fields, no secrets beyond the visible label.
            var line = Actions.LogLine(new DateTime(2026, 12, 18, 9, 30, 5, DateTimeKind.Utc), Mode.Act, Verb.Invoke,
                "chrome", "button", "Invia\tora\r\nsegreto", "done");
            check(line == "2026-12-18T09:30:05Z\tact\tinvoke\tchrome\tbutton Invia ora segreto\tdone", "log line format " + line);
            check(line.Split('\t').Length == 6 && line.IndexOf('\n') < 0 && line.IndexOf('\r') < 0, "log fields cannot be forged");
            string longName = new string('x', 300);
            check(Actions.LogLine(DateTime.UtcNow, Mode.Guide, Verb.Close, longName, "", longName, "declined").Length < 260, "log fields bounded");
            var plan = new Plan { Verb = Verb.Open, Mode = Mode.Act, App = "explorer", Label = "Word", Launch = @"C:\secret\path.lnk" };
            check(!Actions.LogLine(DateTime.UtcNow, plan.Mode, plan.Verb, plan.App, "", plan.Label, "done").Contains("secret"),
                "launch paths are not logged");

            // Sentences.
            Lang.English = false;
            check(Actions.Describe(Gate.Describe, Verb.Invoke, "Salva") ==
                "Sono in modalità Osserva, quindi non agisco. Altrimenti potrei premere «Salva».", "Italian observe sentence");
            check(Actions.Describe(Gate.Confirm, Verb.Close, "") == "Devo davvero chiudere questa finestra? Dì «sì» entro 10 secondi.",
                "Italian confirmation");
            check(Actions.Report(Verb.Invoke, "Salva", "done") == "Fatto: ho premuto «Salva».", "Italian report");
            Lang.English = true;
            check(Actions.Describe(Gate.AskAct, Verb.Minimize, "") ==
                "I can minimize the window in Act mode. Say “act mode” or choose it from the tray menu.", "English ask for Act mode");
            check(Actions.Report(Verb.Close, "", "unverified") == "The window is still open: the app may be asking you something.",
                "close may be waiting for the user");
            check(Actions.Report(Verb.Copy, "", "refused:terminal").Contains("Ctrl+C"), "terminal refusal explained");
        }
    }
}
