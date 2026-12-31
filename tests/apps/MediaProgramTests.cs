using System;

namespace LucyAI
{
    // The checks of src\apps\media. Owned by that program's thread. Run alone with: Tests.exe --app media
    internal static class MediaProgramTests
    {
        internal static void Run(Action<bool, string> check) { }
    }
}
