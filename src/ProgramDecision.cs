using System;
using Forms = System.Windows.Forms;

namespace LucyAI
{
    internal sealed partial class Program
    {
        private readonly DecisionShadow shadow = new DecisionShadow(
            new OnnxDecisionEngine(Voice.Root));
        private Forms.MenuItem decisionOff, decisionRules, decisionShadow, decisionInstall, decisionLast;
        private bool Routing { get { return settings.DecisionMode != "off"; } }

        private Forms.MenuItem DecisionMenu()
        {
            decisionOff = new Forms.MenuItem("", delegate { SetDecision("off"); }) { RadioCheck = true };
            decisionRules = new Forms.MenuItem("", delegate { SetDecision("rules"); }) { RadioCheck = true };
            decisionShadow = new Forms.MenuItem("", delegate { SetDecision("shadow"); }) { RadioCheck = true };
            decisionInstall = new Forms.MenuItem("");
            decisionLast = new Forms.MenuItem("") { Enabled = false };
            return new Forms.MenuItem("Decision Engine", new[] {
                decisionOff, decisionRules, decisionShadow, decisionLast, new Forms.MenuItem("-"), decisionInstall
            });
        }

        private void SetDecision(string value)
        {
            shadow.Stop();
            settings.DecisionMode = value;
            Persist();
            LocalizeDecision();
        }

        private void LocalizeDecision()
        {
            decisionOff.Text = Lang.T("Disattivato (parser classico)", "Off (classic parser)");
            decisionOff.Checked = !Routing;
            decisionRules.Text = Lang.T("Regole locali", "Local rules");
            decisionShadow.Text = Lang.T("Regole + ONNX in prova (Lucy resta attiva)", "Rules + ONNX shadow (Lucy stays active)");
            decisionShadow.Enabled = OnnxDecisionEngine.Installed(Voice.Root);
            decisionShadow.Checked = decisionShadow.Enabled && settings.DecisionMode == "shadow";
            decisionRules.Checked = Routing && !decisionShadow.Checked;
            decisionLast.Visible = decisionShadow.Checked;
            decisionLast.Text = Lang.T("Ultima stima: ", "Last estimate: ") + shadow.Last;
            decisionInstall.Enabled = false;
            decisionInstall.Text = decisionShadow.Enabled ? "MiniLM · Rust + ONNX" :
                Lang.T("MiniLM non incluso", "MiniLM not included");
        }

        private Capability[] Capabilities()
        {
            return DecisionCatalog.Available(mode, CanReadText, voice.Planner && (localModel.Vision || ExternalVision),
                                             settings.WebSearch && voice.Planner, settings.Terminal,
                                             settings.LearnSearch && learnAvailable != false);
        }

        private void SampleUnknown(string text)
        {
            if (settings.DecisionMode != "shadow" || whyScheduled || mcpAfter != null || mission != null ||
                !OnnxDecisionEngine.Installed(Voice.Root) || !DecisionRouter.MaySample(text)) return;
            if (Memory.Private(app, Desktop.Title(session.Window), Settings.AppList(settings.PrivateApps))) return;
            shadow.Observe(text, Capabilities());
        }

        private string Clarify(string reason)
        {
            if (reason == "negative") return Lang.T("Va bene, non lo faccio.", "Okay, I won’t do that.");
            if (reason == "volume") return Lang.T("Vuoi alzare o abbassare il volume?", "Turn the volume up or down?");
            return Lang.T("Quale app o pulsante intendi? Ripeti il comando con il nome.",
                          "Which app or button do you mean? Repeat the command with its name.");
        }
    }
}
