using System;
using System.Collections.Generic;

namespace LucyAI
{
    // The tools LucyMcp.exe offers, in a fixed order. Every call is decided by LucyAI.exe.
    internal static class Tools
    {
        private static readonly string[] Actions = {
            "minimize", "maximize", "restore", "close", "scroll-down", "scroll-up", "back", "copy", "volume-up", "volume-down", "mute"
        };

        internal static bool Known(string name)
        {
            foreach (var tool in List())
                if ((string)((Dictionary<string, object>)tool)["name"] == name) return true;
            return false;
        }

        private static Dictionary<string, object> Schema(params object[] properties)
        {
            var props = new Dictionary<string, object>(StringComparer.Ordinal);
            var required = new List<object>();
            for (int i = 0; i + 3 < properties.Length; i += 4)
            {
                var spec = MiniJson.Map("type", properties[i + 1], "description", properties[i + 2]);
                var extra = properties[i + 3] as Dictionary<string, object>;
                if (extra != null) foreach (var pair in extra) spec[pair.Key] = pair.Value;
                bool optional = extra != null && extra.ContainsKey("default");
                props[(string)properties[i]] = spec;
                if (!optional) required.Add(properties[i]);
            }
            var schema = MiniJson.Map("type", "object", "properties", props, "additionalProperties", false);
            if (required.Count > 0) schema["required"] = required;
            return schema;
        }

        private static Dictionary<string, object> Tool(string name, string title, string description, Dictionary<string, object> schema, bool readOnly, bool destructive)
        {
            return MiniJson.Map("name", name, "title", title, "description", description, "inputSchema", schema,
                "annotations", MiniJson.Map("readOnlyHint", readOnly, "destructiveHint", destructive, "openWorldHint", false));
        }

        internal static List<object> List()
        {
            return new List<object> {
                Tool("lucy_status", "Lucy status",
                    "Lucy's mode (observe, guide or act), the app in front, whether she is paused, which local parts are installed " +
                    "and which brain plans her steps (brain: local or external, brain_host: the external server's host).",
                    Schema(), true, false),
                Tool("read_window", "Read the window",
                    "Named controls (buttons, menus, tabs, links...) of the window in front, with ids for highlight_control and press_control. " +
                    "Field contents, documents and password fields are never included; private apps (password managers, banking) are refused.",
                    Schema(), true, false),
                Tool("highlight_control", "Show a control",
                    "Frames a control from the last read_window with Lucy's amber outline and tells the user to click it. " +
                    "By default waits up to 30 seconds and reports whether the user clicked it.",
                    Schema("id", "string", "Control id from read_window, like e12.", null,
                           "message", "string", "Optional short sentence Lucy says to the user (at most 200 characters).", MiniJson.Map("default", ""),
                           "wait_for_click", "boolean", "Wait for the user's click (default true).", MiniJson.Map("default", true)),
                    false, false),
                Tool("press_control", "Press a control",
                    "Asks Lucy to press a control from the last read_window. Only in the user's Act mode; in Guide me mode Lucy highlights it instead, " +
                    "in Observe mode she refuses. Sensitive controls wait for the user's spoken yes.",
                    Schema("id", "string", "Control id from read_window.", null), false, true),
                Tool("window_action", "Window or system action",
                    "One fixed action on the window in front or the system, with the same mode rules as press_control.",
                    Schema("action", "string", "The action.", MiniJson.Map("enum", new List<object>(Actions))), false, true),
                Tool("open_app", "Open an app",
                    "Opens an app from the user's Start menu shortcuts (never a path or a command), with the same mode rules.",
                    Schema("name", "string", "App name as in the Start menu, like Notepad or Blocco note.", null), false, false),
                Tool("switch_window", "Switch window",
                    "Brings another open window to the front, by app or title, with the same mode rules.",
                    Schema("name", "string", "App or window name.", null), false, false),
                Tool("say", "Say something",
                    "Lucy shows and speaks one short sentence to the user, marked as coming from an external assistant.",
                    Schema("text", "string", "At most 300 characters.", null), false, false),
                Tool("list_procedures", "Saved procedures",
                    "Procedures the user taught Lucy, with their app and steps.",
                    Schema(), true, false),
                Tool("run_procedure", "Run a procedure",
                    "Runs a saved procedure step by step in the window in front, with the user's mode rules (Guide me highlights each step).",
                    Schema("name", "string", "Procedure name from list_procedures.", null), false, true)
            };
        }
    }
}
