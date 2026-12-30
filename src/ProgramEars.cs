using System;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    // 1.11: the voice model at the first start, and «Ehi Lucy».
    internal sealed partial class Program
    {
        private Forms.MenuItem wakeItem;
        private bool locked;
        private Window wakeWindow;

        private Forms.MenuItem WakeItem()
        {
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
            return wakeItem = new Forms.MenuItem("", delegate { ToggleWake(); });
        }

        private void LocalizeWake()
        {
            wakeItem.Text = Lang.T("Rispondi a «Ehi Lucy» (microfono in ascolto)", "Answer to “Hey Lucy” (microphone listening)");
            wakeItem.Checked = settings.Wake;
            ShowMic();
        }

        private void ToggleWake()
        {
            if (wakeWindow != null) wakeWindow.Close(); // The click is the answer.
            settings.Wake = !settings.Wake;
            settings.WakeAsked = true;
            Persist();
            ApplyWake();
            LocalizeWake();
            if (settings.Wake && !Ears.Installed(Voice.Root)) DownloadSpeech();
        }

        // The icon next to the character: turns the microphone off and on again.
        private void OnMicClicked()
        {
            if (disposed) return;
            if (session.Paused)
            {
                overlay.Message("LUCY", Lang.T("Sono in pausa", "I’m paused"), Lang.T("Il microfono è spento.", "The microphone is off."), Lang.T("Ctrl + Alt + P per riprendere", "Ctrl + Alt + P to resume"), 5);
                return;
            }
            if (voice.Hearing) { voice.Stop(); overlay.Clear(); overlay.Audio(null); if (!settings.Wake) return; }
            ToggleWake();
            if (settings.Wake && Ears.Installed(Voice.Root))
                overlay.Message("LUCY", Lang.T("Microfono acceso", "Microphone on"), Lang.T("Di’ «Ehi Lucy» e poi cosa ti serve.", "Say “Hey Lucy”, then what you need."), Lang.T("L’audio resta sul PC", "Audio stays on this PC"), 5);
            else if (!settings.Wake)
                overlay.Message("LUCY", Lang.T("Microfono spento", "Microphone off"), Lang.T("Ctrl + Alt + V lo accende per una frase sola.", "Ctrl + Alt + V turns it on for one request."), "", 5);
        }

        private void ShowMic()
        {
            bool on = voice.MicrophoneOn, hearing = voice.Hearing && on;
            overlay.Mic(on, hearing, hearing ? Lang.T("Ti ascolto. Clic: spegni il microfono", "Listening. Click: turn the microphone off") :
                on ? Lang.T("Microfono acceso, aspetto «Ehi Lucy». Clic: spegni", "Microphone on, waiting for “Hey Lucy”. Click: turn off") :
                voice.Wake ? Lang.T("Non trovo il microfono. Controlla che sia collegato", "I can’t find the microphone. Check that it is connected") :
                Lang.T("Microfono spento. Clic: accendi e di’ «Ehi Lucy»", "Microphone off. Click: turn it on and say “Hey Lucy”"));
        }

        // Never while paused or with the PC locked: nobody should give commands past the lock screen.
        private void ApplyWake()
        {
            voice.Wake = settings.Wake && !session.Paused && !locked && !disposed && Ears.Installed(Voice.Root);
        }

        private void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            bool now = e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock;
            if (!now && e.Reason != Microsoft.Win32.SessionSwitchReason.SessionUnlock) return;
            dispatcher.BeginInvoke(new Action(delegate {
                if (disposed) return;
                locked = now;
                if (now) voice.Stop();
                ApplyWake();
            }));
        }

        private void StopWake()
        {
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            if (wakeWindow != null) wakeWindow.Close();
        }

        // At startup: what is missing for the basic commands, then the voice, offered by itself only once.
        private void PrepareModels()
        {
            if (!OnnxDecisionEngine.Installed(Voice.Root))
            {
                OpenModels(false);
                modelsWindow.Begin(ModelsWindow.Commands, delegate { PrepareSpeech(); });
            }
            else PrepareSpeech();
        }

        private void PrepareSpeech()
        {
            if (disposed) return;
            if (Ears.Installed(Voice.Root)) AskWake();
            else if (!settings.SpeechOffered) DownloadSpeech();
        }

        private void DownloadSpeech()
        {
            OpenModels(false);
            modelsWindow.Begin(ModelsWindow.Speech, delegate(bool ready) {
                if (disposed) return;
                if (ready || modelsWindow == null || !modelsWindow.Failed) { settings.SpeechOffered = true; Persist(); } // Without network, offer it again next time.
                if (!ready) return;
                ApplyWake();
                AskWake();
            });
        }

        private void AskWake()
        {
            if (settings.WakeAsked || wakeWindow != null) return;
            // A window of its own, not a message box: that would keep Lucy open when the installer asks her to close.
            var body = new StackPanel { Margin = new Thickness(24) };
            var window = wakeWindow = new Window { Title = "LucyAI", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true, Content = body, FontFamily = new FontFamily("Segoe UI"),
                Background = new SolidColorBrush(Color.FromRgb(19, 23, 45)) };
            body.Children.Add(ModelsWindow.Label(Lang.T("Vuoi chiamarmi dicendo «Ehi Lucy»?", "Would you like to call me by saying “Hey Lucy”?"), 20, ModelsWindow.White));
            body.Children.Add(ModelsWindow.Label(Lang.T("Con «Sì» il microfono resta in ascolto mentre sono aperta. Aspetto solo il mio nome: l’audio non lascia il PC e non viene salvato.",
                "With “Yes” the microphone keeps listening while I’m open. I only wait for my name: the audio never leaves this PC and is not saved."), 13, ModelsWindow.White));
            body.Children.Add(ModelsWindow.Label(Lang.T("Puoi spegnerlo quando vuoi con l’icona del microfono accanto a me. Con «No» resta Ctrl + Alt + V.",
                "You can turn it off at any time with the microphone icon next to me. With “No” there is still Ctrl + Alt + V."), 13, ModelsWindow.Muted));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            body.Children.Add(row);
            bool yes = false;
            var accept = ModelsWindow.ButtonFor(Lang.T("Sì, ascolta il mio «Ehi Lucy»", "Yes, listen for “Hey Lucy”"), delegate { yes = true; window.Close(); });
            var refuse = ModelsWindow.ButtonFor("No", delegate { window.Close(); });
            refuse.Background = ModelsWindow.Muted;
            refuse.Margin = new Thickness(12, 10, 0, 0);
            row.Children.Add(accept);
            row.Children.Add(refuse);
            window.Closed += delegate {
                wakeWindow = null;
                if (disposed) return; // Lucy is closing: ask again next time.
                settings.WakeAsked = true;
                settings.Wake = yes;
                Persist();
                ApplyWake();
                LocalizeWake();
            };
            window.Show();
        }

        private void OnWoken(string request)
        {
            if (disposed || session.Paused || locked) return;
            Tone();
            if (request.Length == 0) { Listen(true); return; }
            Sync(false);
            Quiet(); // As in Listen: a confirmation Lucy is waiting for stays.
            Spoken(request);
        }

        // Two short notes: heard without looking at the screen.
        private void Tone()
        {
            if (voice.Speaker == "mute") return;
            try { new SoundPlayer(new MemoryStream(ToneWave())).Play(); } catch (Exception) { }
        }

        internal static byte[] ToneWave()
        {
            const int rate = 16000, count = rate * 16 / 100;
            var file = new MemoryStream();
            var write = new BinaryWriter(file);
            write.Write(new[] { 'R', 'I', 'F', 'F' }); write.Write(36 + count * 2);
            write.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' }); write.Write(16);
            write.Write((short)1); write.Write((short)1); write.Write(rate); write.Write(rate * 2); write.Write((short)2); write.Write((short)16);
            write.Write(new[] { 'd', 'a', 't', 'a' }); write.Write(count * 2);
            for (int i = 0; i < count; i++)
            {
                int note = i % (count / 2);
                double fade = Math.Sin(Math.PI * note / (count / 2));
                write.Write((short)(5000 * fade * Math.Sin(2 * Math.PI * (i < count / 2 ? 660 : 880) * i / rate)));
            }
            write.Flush();
            return file.ToArray();
        }
    }
}
