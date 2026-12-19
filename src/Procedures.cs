using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LucyAI
{
    // 0.7 saved procedures: a named list of control names in one app, taught by showing Lucy the clicks
    // ("registra una procedura") or by finishing a task with her, then replayed step by step with the
    // user's mode rules ("esegui la procedura report mensile"). Stored in %APPDATA%\LucyAI\procedures.json:
    // only app names and control names, never field contents or typed text.
    internal sealed class Procedure
    {
        internal string Name = "";
        internal string App = "";
        internal readonly List<string> Steps = new List<string>();
    }

    internal static class Procedures
    {
        internal const int MaxProcedures = 50, MaxSteps = 20, MaxName = 60, MaxStep = 80;
        internal const int MaxBytes = 256 * 1024;

        internal static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"LucyAI\procedures.json");
            }
        }

        internal static string CleanName(string value, int limit)
        {
            string text = Target.Clean(value);
            var plain = new StringBuilder(text.Length);
            foreach (char c in text) plain.Append(Char.IsControl(c) ? ' ' : c);
            text = plain.ToString().Trim();
            return text.Length <= limit ? text : text.Substring(0, limit).Trim();
        }

        // Never throws: a missing, damaged or oversized file gives an empty list.
        internal static List<Procedure> Load(string path = null)
        {
            try
            {
                var file = new FileInfo(path ?? FilePath);
                if (!file.Exists || file.Length > MaxBytes) return new List<Procedure>();
                return Parse(File.ReadAllText(file.FullName, Encoding.UTF8));
            }
            catch (Exception) { return new List<Procedure>(); }
        }

        internal static List<Procedure> Parse(string json)
        {
            var result = new List<Procedure>();
            var root = MiniJson.Parse(json) as Dictionary<string, object>;
            object items;
            if (root == null || !root.TryGetValue("procedures", out items) || !(items is List<object>)) return result;
            foreach (object item in (List<object>)items)
            {
                var map = item as Dictionary<string, object>;
                if (map == null || result.Count >= MaxProcedures) continue;
                var procedure = new Procedure {
                    Name = CleanName(MiniJson.Str(map, "name"), MaxName),
                    App = CleanName(MiniJson.Str(map, "app"), MaxName)
                };
                object steps;
                if (map.TryGetValue("steps", out steps) && steps is List<object>)
                    foreach (object step in (List<object>)steps)
                    {
                        string name = CleanName(step as string, MaxStep);
                        if (name.Length > 0 && procedure.Steps.Count < MaxSteps) procedure.Steps.Add(name);
                    }
                if (procedure.Name.Length > 0 && procedure.Steps.Count > 0 && Find(result, procedure.Name) == null) result.Add(procedure);
            }
            return result;
        }

        internal static string ToJson(List<Procedure> list)
        {
            var items = new List<object>();
            foreach (var procedure in list)
                items.Add(MiniJson.Map("name", procedure.Name, "app", procedure.App, "steps", new List<object>(procedure.Steps.ToArray())));
            return MiniJson.Write(MiniJson.Map("procedures", items)) + "\n";
        }

        // Atomic like Settings.Save: a crash leaves the old or the new file. Returns false on I/O errors.
        internal static bool Save(List<Procedure> list, string path = null)
        {
            try
            {
                path = path ?? FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + ".tmp";
                File.WriteAllText(temp, ToJson(list), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
                return true;
            }
            catch (Exception) { return false; }
        }

        // Same spelling rules as spoken commands: accents, case and punctuation do not matter.
        internal static Procedure Find(List<Procedure> list, string name)
        {
            string wanted = Intent.Normalize(name);
            if (wanted.Length == 0) return null;
            foreach (var procedure in list)
                if (Intent.Normalize(procedure.Name) == wanted) return procedure;
            Procedure partial = null;
            foreach (var procedure in list)
                if (Intent.Normalize(procedure.Name).Contains(wanted))
                {
                    if (partial != null) return null; // Ambiguous.
                    partial = procedure;
                }
            return partial;
        }

        // Adds or replaces by name; refuses beyond MaxProcedures.
        internal static bool Put(List<Procedure> list, Procedure procedure)
        {
            for (int i = 0; i < list.Count; i++)
                if (Intent.Normalize(list[i].Name) == Intent.Normalize(procedure.Name)) { list[i] = procedure; return true; }
            if (list.Count >= MaxProcedures) return false;
            list.Add(procedure);
            return true;
        }

        internal static bool Remove(List<Procedure> list, string name)
        {
            var found = Find(list, name);
            return found != null && list.Remove(found);
        }
    }
}
