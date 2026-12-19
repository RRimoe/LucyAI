using System;
using System.Collections.Generic;

namespace LucyAI
{
    // 0.7: the MCP bridge (no pipe, a fake desktop), the JSON writer, saved procedures and their phrases.
    internal static class McpTests
    {
        private static Dictionary<string, object> Answer(string line, Bridge.Caller call)
        {
            return MiniJson.Parse(Bridge.Handle(line, call)) as Dictionary<string, object>;
        }

        internal static void Run(Action<bool, string> check)
        {
            // JSON writer and reader agree.
            var value = MiniJson.Map("a", "x\"\n\u2028", "b", new List<object> { 1, 2.5, true, null }, "c", MiniJson.Map());
            var back = MiniJson.Parse(MiniJson.Write(value)) as Dictionary<string, object>;
            check(back != null && (string)back["a"] == "x\"\n\u2028" && ((List<object>)back["b"]).Count == 4 && (double)((List<object>)back["b"])[1] == 2.5,
                "mini JSON: write and read back");
            check(MiniJson.Parse("{\"a\":1,\"a\":2}") == null, "mini JSON: duplicate keys refused");
            // 0.7.1 written chat: one clean line, never longer than the limit.
            check(ChatBox.Clean("  clicca\r\n  Salva\t ") == "clicca Salva", "chat: line cleaned");
            check(ChatBox.Clean("\u0007\n ") == "" && ChatBox.Clean(null) == "", "chat: empty line ignored");
            check(ChatBox.Clean(new string('a', 900)).Length == ChatBox.MaxText, "chat: long line shortened");

            string seen = null;
            Bridge.Caller fake = delegate(string tool, IDictionary<string, object> args) {
                seen = tool + " " + MiniJson.Write(args);
                return MiniJson.Map("ok", tool != "press_control", "text", "done", "data", MiniJson.Map("mode", "guide"));
            };
            var init = Answer("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"t\",\"version\":\"1\"}}}", fake);
            var result = init == null ? null : init["result"] as Dictionary<string, object>;
            check(result != null && (string)result["protocolVersion"] == "2025-06-18" && result.ContainsKey("instructions"), "mcp: initialize keeps a supported version");
            init = Answer("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2099-01-01\"}}", fake);
            check((string)((Dictionary<string, object>)init["result"])["protocolVersion"] == "2025-11-25", "mcp: initialize falls back to 2025-11-25");
            check(Bridge.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", fake) == null, "mcp: notifications get no reply");
            var discover = Answer("{\"jsonrpc\":\"2.0\",\"id\":\"d\",\"method\":\"server/discover\",\"params\":{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"}}}", fake);
            var found = discover["result"] as Dictionary<string, object>;
            check(found != null && (string)found["resultType"] == "complete" && ((List<object>)found["supportedVersions"]).Contains("2026-07-28"), "mcp: server/discover");
            var wrong = Answer("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\",\"params\":{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"1999-01-01\"}}}", fake);
            check(wrong.ContainsKey("error") && (double)((Dictionary<string, object>)wrong["error"])["code"] == -32022, "mcp: unsupported version error");
            var list = Answer("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/list\"}", fake);
            var tools = (List<object>)((Dictionary<string, object>)list["result"])["tools"];
            var names = new List<string>();
            foreach (Dictionary<string, object> tool in tools) names.Add((string)tool["name"]);
            check(String.Join(",", names.ToArray()).StartsWith("lucy_status,read_window,highlight_control,press_control,window_action,open_app,switch_window,say,list_procedures,run_procedure", StringComparison.Ordinal),
                "mcp: tools in a fixed order"); // 1.0 background tools follow (BackgroundTests).
            var call = Answer("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"read_window\",\"arguments\":{}}}", fake);
            var called = (Dictionary<string, object>)call["result"];
            check(seen == "read_window {}" && !(bool)called["isError"] && called.ContainsKey("structuredContent"), "mcp: tool call forwarded");
            call = Answer("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"press_control\",\"arguments\":{\"id\":\"e2\"}}}", fake);
            check((bool)((Dictionary<string, object>)call["result"])["isError"], "mcp: refusal is a tool error");
            seen = null;
            var unknown = Answer("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"run_command\",\"arguments\":{\"cmd\":\"format c:\"}}}", fake);
            check(unknown.ContainsKey("error") && seen == null, "mcp: unknown tools never reach Lucy");
            check(Answer("not json", fake).ContainsKey("error"), "mcp: parse error");

            // Saved procedures.
            var procedures = Procedures.Parse("{\"procedures\":[{\"name\":\"Report mensile\",\"app\":\"EXCEL\",\"steps\":[\"Inserisci\",\"Tabella pivot\",\"\",5]}," +
                                              "{\"name\":\"\",\"steps\":[\"x\"]},{\"name\":\"report MENSILE\",\"steps\":[\"y\"]},{\"name\":\"Vuota\",\"steps\":[]}]}");
            check(procedures.Count == 1 && procedures[0].Steps.Count == 2, "procedures: invalid and duplicate entries dropped");
            check(Procedures.Find(procedures, "report mensile") == procedures[0] && Procedures.Find(procedures, "mensile") == procedures[0], "procedures: find by name");
            check(Procedures.Parse(Procedures.ToJson(procedures))[0].Steps[1] == "Tabella pivot", "procedures: round trip");
            var replaced = new Procedure { Name = "REPORT mensile", App = "EXCEL" };
            replaced.Steps.Add("Dati");
            check(Procedures.Put(procedures, replaced) && procedures.Count == 1 && procedures[0].Steps[0] == "Dati", "procedures: same name replaces");
            check(Procedures.Remove(procedures, "report mensile") && procedures.Count == 0, "procedures: forget");
            check(Procedures.Parse("[]").Count == 0 && Procedures.Parse("{\"procedures\":{}}").Count == 0, "procedures: damaged file is empty");

            Func<string, string> kind = delegate(string text) { var intent = Intent.Parse(text); return intent.Kind + ":" + intent.Argument; };
            check(kind("Registra una procedura") == "record:", "procedure: record");
            check(kind("Record a procedure") == "record:", "procedure: record in English");
            check(kind("Salva questa procedura come report mensile") == "save-procedure:report mensile", "procedure: save");
            check(kind("Save the procedure as monthly report") == "save-procedure:monthly report", "procedure: save in English");
            check(kind("Esegui la procedura report mensile") == "run-procedure:report mensile", "procedure: run");
            check(kind("Avvia la procedura report mensile") == "run-procedure:report mensile", "procedure: avvia is not open");
            check(kind("Avvia Calcolatrice") == "open:calcolatrice", "open still works");
            check(kind("Quali procedure conosci?") == "procedures:", "procedure: list");
            check(kind("Dimentica la procedura report mensile") == "forget-procedure:report mensile", "procedure: forget");
            check(kind("Fine registrazione") == "record-end:", "procedure: end recording");
        }
    }
}
