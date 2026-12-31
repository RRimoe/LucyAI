namespace LucyAI.Apps.Explorer
{
    // Placeholder: the thread that builds this program replaces this file. The class name, Id and constructor stay.
    internal sealed class ExplorerProgram : MiniProgram
    {
        internal override string Id { get { return "explorer"; } }
        internal override string Name { get { return Lang.T("File", "Files"); } }
        internal override string[] Words { get { return new[] { "i miei file", "file manager", "gestore file", "my files" }; } }
        internal override string About { get { return "folders and files on this PC"; } }
        internal override MiniAction[] Actions { get { return new MiniAction[0]; } }
        internal override bool Ready { get { return false; } }
        internal override MiniCommand Read(string text, bool open) { return null; }
        internal override MiniView Create(IMiniHost host) { return null; }
    }
}
