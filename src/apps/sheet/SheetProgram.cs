using System;
using System.Collections.Generic;
using System.Linq;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Sheet
{
    // 1.12: Lucy's spreadsheet. A calculation engine with a few whole actions; the window is there to see and correct.
    internal sealed class SheetProgram : MiniProgram
    {
        internal override string Id { get { return "sheet"; } }
        internal override string Name { get { return Lang.T("Foglio", "Spreadsheet"); } }
        internal override string[] Words { get { return new[] { "foglio", "tabella", "foglio di calcolo", "spreadsheet", "table" }; } }
        internal override string About { get { return "tables with numbers, totals and sorting"; } }
        internal override string[] Extensions { get { return new[] { ".xlsx", ".xlsm", ".csv", ".tsv" }; } }
        internal override bool Documents { get { return true; } }
        internal override string[] Examples
        {
            get
            {
                return Lang.English ? new[] { "create a table with columns item, price and quantity", "total of price by category", "export to Excel" }
                                    : new[] { "crea una tabella con le colonne voce, prezzo e quantità", "qual è il totale del prezzo per categoria", "esporta in Excel" };
            }
        }

        private static MiniParam Param(string name, string about, bool required = false, string kind = MiniKind.Text, string[] choices = null)
        {
            return new MiniParam { Name = name, About = about, Required = required, Kind = kind, Choices = choices };
        }

        private static readonly string[] Orders = { "ascending", "descending" }, Formats = { "xlsx", "csv" };
        internal static readonly string[] Folders = { "documents", "desktop", "downloads" };

        private static readonly MiniAction[] All = {
            new MiniAction { Id = "new_table", It = "Crea una tabella già compilata", En = "Create a new table filled with content", Opens = true,
                Params = new[] { Param("rows", "The headings, then the rows", true, MiniKind.Rows), Param("title", "Short name of the table") } },
            new MiniAction { Id = "empty_table", It = "Crea una tabella vuota", En = "Create a new empty table with the given column names", Opens = true,
                Params = new[] { Param("columns", "Names of the columns", false, MiniKind.Texts), Param("title", "Short name of the table") } },
            new MiniAction { Id = MiniApps.OpenFile, It = "Apri un file Excel o CSV", En = "Open an Excel or CSV file", Opens = true, Risk = MiniRisk.Read, Params = new[] { Param("path", "Full path of the file", true) } },
            new MiniAction { Id = "aggregate", It = "Calcola un risultato, anche per gruppi", En = "Answer with a sum, average, minimum, maximum or count, also by group or with a condition", Risk = MiniRisk.Read,
                Params = new[] { Param("operation", "What to compute", true, MiniKind.Text, SheetWork.Operations), Param("column", "Column with the numbers"), Param("by", "Column to group by"), Param("condition", "Which rows, like: amount > 100, or city = Rome") } },
            new MiniAction { Id = "total", It = "Aggiungi il totale sotto la tabella", En = "Write the total or average under the table",
                Params = new[] { Param("column", "Column to total; none for all"), Param("operation", "What to compute", false, MiniKind.Text, SheetWork.Operations) } },
            new MiniAction { Id = "summary_table", It = "Crea un riepilogo per gruppi su un nuovo foglio", En = "Make a summary table on a new sheet, one row for each group",
                Params = new[] { Param("by", "Column to group by", true), Param("column", "Column with the numbers"), Param("operation", "What to compute", false, MiniKind.Text, SheetWork.Operations) } },
            new MiniAction { Id = "sort", It = "Ordina le righe", En = "Sort the rows by a column", Params = new[] { Param("column", "Column to sort by"), Param("order", "Direction", false, MiniKind.Text, Orders) } },
            new MiniAction { Id = "filter", It = "Mostra solo alcune righe", En = "Show only the rows that match a condition", Params = new[] { Param("condition", "Like: amount > 100, or city = Rome", true) } },
            new MiniAction { Id = "show_all", It = "Mostra tutte le righe", En = "Show every row again, remove the filter" },
            new MiniAction { Id = "add_row", It = "Aggiungi una riga", En = "Add a row to the table", Params = new[] { Param("values", "Values from left to right", false, MiniKind.Texts), Param("before", "Row number to insert an empty row before", false, MiniKind.Integer) } },
            new MiniAction { Id = "delete_row", It = "Togli una riga", En = "Remove a row from the table", Params = new[] { Param("row", "Row number, last, or a word in the row", true) } },
            new MiniAction { Id = "add_column", It = "Aggiungi una colonna, anche calcolata", En = "Add a column, also computed from other columns", Params = new[] { Param("name", "Heading", true), Param("formula", "Like: price * quantity") } },
            new MiniAction { Id = "delete_column", It = "Togli una colonna", En = "Remove a column", Params = new[] { Param("column", "Name of the column", true) } },
            new MiniAction { Id = "rename_column", It = "Rinomina una colonna", En = "Rename a column", Params = new[] { Param("column", "Its name now", true), Param("name", "The new name", true) } },
            new MiniAction { Id = "set_cell", It = "Scrivi in una cella", En = "Write a value in one cell", Params = new[] { Param("value", "What to write", true), Param("cell", "Like B3"), Param("row", "Row number or a word in the row"), Param("column", "Name of the column") } },
            new MiniAction { Id = "format", It = "Cambia l’aspetto di una colonna", En = "Show a column as euro, percent, number, date or bold", Params = new[] { Param("look", "How to show it", true, MiniKind.Text, SheetWork.Looks), Param("column", "Name of the column") } },
            new MiniAction { Id = "find", It = "Trova nel foglio", En = "Find a word in the sheet", Risk = MiniRisk.Read, Params = new[] { Param("text", "What to look for", true) } },
            new MiniAction { Id = "save_file", It = "Salva nel file aperto", En = "Save the changes to the file that was opened", Risk = MiniRisk.Outside },
            new MiniAction { Id = "export", It = "Esporta in Excel o CSV", En = "Export the table to a new Excel or CSV file", Risk = MiniRisk.Outside,
                Params = new[] { Param("format", "File type", false, MiniKind.Text, Formats), Param("name", "File name"), Param("folder", "Where", false, MiniKind.Text, Folders) } },
            new MiniAction { Id = MiniApps.Undo, It = "Annulla l’ultima modifica", En = "Undo the last change" },
            new MiniAction { Id = "redo", It = "Ripeti la modifica annullata", En = "Redo the change that was undone" }
        };

        internal override MiniAction[] Actions { get { return All; } }
        internal override MiniCommand Read(string text, bool open) { return SheetTalk.Read(text, open); }
        internal override MiniView Create(IMiniHost host) { return new SheetView(host); }

        // The table of each sheet, headings first. Amounts and dates are given as they look, plain numbers as numbers.
        internal override IList<MiniShared> Share(Map saved)
        {
            var list = new List<MiniShared>();
            string title;
            SheetBook book;
            try { book = SheetSaved.Open(saved, out title); } catch (SheetRefusal) { return list; }
            if (book == null) return list;
            var pages = book.Pages.Where(p => !p.Hidden && p.Used != null).ToList();
            foreach (var page in pages.OrderByDescending(p => p == book.Page))
            {
                book.Page = page;
                var table = SheetTable.Find(book, page.Used.Top, page.Used.Left);
                var rows = new List<List<object>>();
                for (int r = table.Header > 0 ? table.Header : table.First; r <= Math.Max(table.Last, table.Total) && rows.Count < 2000; r++)
                {
                    if (page.RowHidden(r) || table.Blank(r)) continue;
                    rows.Add(table.Columns.Select(c =>
                    {
                        object value = table.Value(r, c);
                        return value is double && page.At(r, c).Style.Format.Kind == SheetKind.General ? value : (object)book.Show(page, r, c);
                    }).ToList());
                }
                bool unnamed = System.Text.RegularExpressions.Regex.IsMatch(page.Name, @"^(?:Foglio|Sheet)\s*\d*$");
                string name = title.Length > 0 && (pages.Count == 1 || unnamed && page == pages[0]) ? title : page.Name;
                list.Add(new MiniShared { Part = page.Id, Kind = MiniKind.Rows, Name = name, Value = rows });
            }
            return list;
        }
    }

    // What Lucy keeps of a spreadsheet: the .xlsx itself, with the names and places around it.
    internal static class SheetSaved
    {
        internal static Map Keep(SheetBook book, string title, string path, string stamp, int row, int col, string xlsx)
        {
            return MiniJson.Map("title", title, "path", path ?? "", "stamp", stamp ?? "", "row", (double)row, "col", (double)col, "page", (double)book.Pages.IndexOf(book.Page),
                "ids", book.Pages.Select(p => (object)p.Id).ToList(), "next", (double)book.NextId, "separator", book.Separator == 0 ? "" : book.Separator.ToString(), "xlsx", xlsx);
        }

        internal static int Whole(Map map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) && value is double && (double)value >= 0 && (double)value < 1e7 ? (int)(double)value : 0;
        }

        internal static SheetBook Open(Map saved, out string title)
        {
            title = MiniJson.Str(saved, "title") ?? "";
            string data = MiniJson.Str(saved, "xlsx");
            if (String.IsNullOrEmpty(data)) return null;
            SheetBook book;
            try { book = SheetFile.FromXlsx(Convert.FromBase64String(data)); } catch (FormatException) { return null; }
            object ids;
            var list = saved.TryGetValue("ids", out ids) ? ids as List<object> : null;
            if (list != null && list.Count == book.Pages.Count) for (int i = 0; i < list.Count; i++) if (list[i] is string) book.Pages[i].Id = (string)list[i];
            book.NextId = Math.Max(book.NextId, Whole(saved, "next"));
            string separator = MiniJson.Str(saved, "separator") ?? "";
            if (separator.Length == 1) book.Separator = separator[0];
            int page = Whole(saved, "page");
            if (page < book.Pages.Count) book.Page = book.Pages[page];
            return book;
        }
    }
}
