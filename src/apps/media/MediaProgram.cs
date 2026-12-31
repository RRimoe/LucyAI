namespace LucyAI.Apps.Media
{
    // Placeholder: the thread that builds this program replaces this file. The class name, Id and constructor stay.
    internal sealed class MediaProgram : MiniProgram
    {
        internal override string Id { get { return "media"; } }
        internal override string Name { get { return Lang.T("Foto e video", "Photos and videos"); } }
        internal override string[] Words { get { return new[] { "foto", "immagini", "video", "photos", "pictures", "videos" }; } }
        internal override string About { get { return "pictures and videos on this PC"; } }
        internal override MiniAction[] Actions { get { return new MiniAction[0]; } }
        internal override bool Ready { get { return false; } }
        internal override MiniCommand Read(string text, bool open) { return null; }
        internal override MiniView Create(IMiniHost host) { return null; }
    }
}
