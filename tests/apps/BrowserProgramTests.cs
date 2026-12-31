using System;

namespace LucyAI
{
    // The checks of src\apps\browser. Owned by that program's thread. Run alone with: Tests.exe --app browser
    internal static class BrowserProgramTests
    {
        internal static void Run(Action<bool, string> check) { }
    }
}
