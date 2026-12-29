using System;

namespace LucyAI
{
    internal static class Lang
    {
        internal static volatile bool English =
            System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "it";
        internal static string T(string it, string en) { return English ? en : it; }
        internal static string Primary { get { return T("if_sara", "af_heart"); } }
    }
}
