using System;

namespace LucyAI
{
    // The checks of src\apps\sheet. Owned by that program's thread. Run alone with: Tests.exe --app sheet
    internal static class SheetProgramTests
    {
        internal static void Run(Action<bool, string> check) { }
    }
}
