using System;

namespace LucyAI
{
    // The checks of src\apps\writer. Owned by that program's thread. Run alone with: Tests.exe --app writer
    internal static class WriterProgramTests
    {
        internal static void Run(Action<bool, string> check) { }
    }
}
