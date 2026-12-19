using System;
using System.Security.Principal;

namespace LucyAI
{
    // 0.7: the local channel between LucyMcp.exe (the MCP server an assistant starts) and the running
    // LucyAI.exe. One JSON line in ({"tool":..., "args":{...}}), one JSON line out
    // ({"ok":true|false, "text":..., "data":...}). The pipe is per user and refuses network clients.
    internal static class McpPipe
    {
        internal const int MaxLine = 64 * 1024;

        internal static string Name
        {
            get
            {
                string sid;
                using (var identity = WindowsIdentity.GetCurrent()) sid = identity.User.Value;
                return "LucyAI.Mcp." + sid;
            }
        }
    }
}
