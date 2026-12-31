namespace LucyAI.Apps.Pdf
{
    // Placeholder: the thread that builds this program replaces this file. The class name, Id and constructor stay.
    internal sealed class PdfProgram : MiniProgram
    {
        internal override string Id { get { return "pdf"; } }
        internal override string Name { get { return Lang.T("PDF", "PDF"); } }
        internal override string[] Words { get { return new[] { "pdf" }; } }
        internal override string About { get { return "PDF files: reading, searching"; } }
        internal override MiniAction[] Actions { get { return new MiniAction[0]; } }
        internal override bool Ready { get { return false; } }
        internal override MiniCommand Read(string text, bool open) { return null; }
        internal override MiniView Create(IMiniHost host) { return null; }
    }
}
