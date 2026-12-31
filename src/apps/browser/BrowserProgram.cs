namespace LucyAI.Apps.Browser
{
    // Placeholder: the thread that builds this program replaces this file. The class name, Id and constructor stay.
    internal sealed class BrowserProgram : MiniProgram
    {
        internal override string Id { get { return "browser"; } }
        internal override string Name { get { return Lang.T("Browser", "Browser"); } }
        internal override string[] Words { get { return new[] { "browser", "browser di lucy", "lucy browser" }; } }
        internal override string About { get { return "web pages"; } }
        internal override MiniAction[] Actions { get { return new MiniAction[0]; } }
        internal override bool Ready { get { return false; } }
        internal override MiniCommand Read(string text, bool open) { return null; }
        internal override MiniView Create(IMiniHost host) { return null; }
    }
}
