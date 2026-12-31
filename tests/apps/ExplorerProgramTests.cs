using System;

namespace LucyAI
{
    // The checks of src\apps\explorer. Owned by that program's thread. Run alone with: Tests.exe --app explorer
    internal static class ExplorerProgramTests
    {
        internal static void Run(Action<bool, string> check) { }
    }
}
