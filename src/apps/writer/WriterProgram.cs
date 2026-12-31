namespace LucyAI.Apps.Writer
{
    // Placeholder: the thread that builds this program replaces this file. The class name, Id and constructor stay.
    internal sealed class WriterProgram : MiniProgram
    {
        internal override string Id { get { return "writer"; } }
        internal override string Name { get { return Lang.T("Documento", "Document"); } }
        internal override string[] Words { get { return new[] { "documento", "testo", "lettera", "document", "letter" }; } }
        internal override string About { get { return "written documents: letters, notes, reports"; } }
        internal override MiniAction[] Actions { get { return new MiniAction[0]; } }
        internal override bool Ready { get { return false; } }
        internal override MiniCommand Read(string text, bool open) { return null; }
        internal override MiniView Create(IMiniHost host) { return null; }
    }
}
