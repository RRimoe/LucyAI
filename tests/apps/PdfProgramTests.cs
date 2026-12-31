using System;

namespace LucyAI
{
    // The checks of src\apps\pdf. Owned by that program's thread. Run alone with: Tests.exe --app pdf
    internal static class PdfProgramTests
    {
        internal static void Run(Action<bool, string> check) { }
    }
}
