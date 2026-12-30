using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using LucyAI;

[assembly: AssemblyTitle("LucyAI Setup")]
[assembly: AssemblyProduct("LucyAI")]
[assembly: AssemblyCompany("RRimoe")]
[assembly: AssemblyVersion("1.10.0.0")]
[assembly: AssemblyFileVersion("1.10.0.0")]
[assembly: AssemblyInformationalVersion("1.10.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

internal static class Setup
{
    // LucyAI-<version>-Windows-x64.exe: double-click for the window, --quiet to install without it.
    [STAThread]
    private static int Main(string[] args)
    {
        Func<Stream> package = () => Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip") ?? throw new InvalidDataException("package.zip");
        return Array.IndexOf(args, "--quiet") >= 0 ? SetupWindow.Quiet(package) : SetupWindow.Show(package);
    }
}
