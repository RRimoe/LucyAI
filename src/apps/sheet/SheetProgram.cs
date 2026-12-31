namespace LucyAI.Apps.Sheet
{
    // Placeholder: the thread that builds this program replaces this file. The class name, Id and constructor stay.
    internal sealed class SheetProgram : MiniProgram
    {
        internal override string Id { get { return "sheet"; } }
        internal override string Name { get { return Lang.T("Foglio", "Spreadsheet"); } }
        internal override string[] Words { get { return new[] { "foglio", "tabella", "foglio di calcolo", "spreadsheet", "table" }; } }
        internal override string About { get { return "tables with numbers, totals and sorting"; } }
        internal override MiniAction[] Actions { get { return new MiniAction[0]; } }
        internal override bool Ready { get { return false; } }
        internal override MiniCommand Read(string text, bool open) { return null; }
        internal override MiniView Create(IMiniHost host) { return null; }
    }
}
