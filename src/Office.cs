using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LucyAI
{
    // 1.0 background jobs, the Windows side: classic Outlook and Excel through late-bound COM, on the job
    // thread (STA). Nothing here moves the mouse or presses keys, a window opens only when the user asked to see the draft,
    // and nothing is ever sent: a mail is only saved (Drafts). Kept thin: the rules live in Sheets.cs and
    // Background.cs, where they are tested.
    internal static class Com
    {
        // RPC_E_CALL_REJECTED, RPC_E_SERVERCALL_RETRYLATER, and Excel's "busy" while the user edits a cell.
        private static readonly int[] Busy = { unchecked((int)0x80010001), unchecked((int)0x8001010A), unchecked((int)0x800AC472) };

        internal static bool Retryable(Exception ex)
        {
            for (; ex != null; ex = ex.InnerException)
            {
                var com = ex as COMException;
                if (com != null && Array.IndexOf(Busy, com.ErrorCode) >= 0) return true;
            }
            return false;
        }

        // Calls again while the Office app is busy (the user typing in a cell), with backoff, up to about a minute.
        internal static T Retry<T>(Job job, Func<T> call)
        {
            var end = DateTime.UtcNow.AddSeconds(60);
            for (int attempt = 0; ; attempt++)
            {
                job.Check();
                try { return call(); }
                catch (Exception ex)
                {
                    if (!Retryable(ex) || DateTime.UtcNow > end) throw;
                }
                if (!job.Sleep(JobRunner.Backoff(attempt))) throw new OperationCanceledException();
            }
        }

        internal static void Retry(Job job, Action call)
        {
            Retry<object>(job, delegate { call(); return null; });
        }

        internal static void Release(object value)
        {
            try { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }
            catch (Exception) { }
        }

        internal static object Running(string progId)
        {
            try { return Marshal.GetActiveObject(progId); }
            catch (Exception) { return null; }
        }
    }

    internal sealed class DraftResult
    {
        internal bool Shown;         // Its window was opened.
        internal string To = "";     // The address put in To, "" when left empty.
        internal string Id = "";     // Outlook's own id, to open the draft later.
        internal string Note = "";   // "ambiguous" or "unknown" when a spoken name was not resolved.
    }

    internal static class OutlookDrafts
    {
        // Opens a saved draft for the user to read. Call on an STA thread.
        internal static bool Show(string id)
        {
            dynamic outlook = null, space = null, item = null;
            try
            {
                outlook = Activator.CreateInstance(Type.GetTypeFromProgID("Outlook.Application"));
                space = outlook.GetNamespace("MAPI");
                item = space.GetItemFromID(id);
                item.Display(false);
                return true;
            }
            catch (Exception) { return false; }
            finally { Com.Release(item); Com.Release(space); Com.Release(outlook); }
        }

        // Classic Outlook with a mail profile. The new Outlook has no COM: then the .eml fallback is used.
        internal static bool Available()
        {
            if (Type.GetTypeFromProgID("Outlook.Application") == null) return false;
            foreach (string version in new[] { "16.0", "15.0" })
                try
                {
                    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Office\" + version + @"\Outlook\Profiles"))
                        if (key != null && key.SubKeyCount > 0) return true;
                }
                catch (Exception) { }
            return false;
        }

        // Saves a new mail in Drafts. Never calls Send. Null when Outlook could not be used.
        internal static DraftResult Save(Job job, string to, string subject, string body, bool show)
        {
            if (!Available()) return null;
            dynamic outlook = null, mail = null;
            try
            {
                outlook = Com.Retry<object>(job, delegate { return Activator.CreateInstance(Type.GetTypeFromProgID("Outlook.Application")); });
                job.Check();
                var result = new DraftResult();
                Resolve(job, outlook, to, result);
                job.Check();
                dynamic app = outlook;
                mail = Com.Retry<object>(job, delegate { return app.CreateItem(0); }); // olMailItem
                dynamic item = mail;
                Com.Retry(job, delegate {
                    if (result.To.Length > 0) item.To = result.To;
                    item.Subject = subject;
                    item.Body = body;
                });
                job.Check();
                Com.Retry(job, delegate { item.Save(); }); // Lands in Drafts.
                try { result.Id = Convert.ToString(item.EntryID) ?? ""; } catch (Exception) { }
                if (show) try { Com.Retry(job, delegate { item.Display(false); }); result.Shown = true; } catch (OperationCanceledException) { throw; } catch (Exception) { }
                return result;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return null; }
            finally
            {
                Com.Release(mail);
                Com.Release(outlook);
            }
        }

        // Only what the user said: an address as is; a name only if exactly one contact has it.
        private static void Resolve(Job job, dynamic outlook, string to, DraftResult result)
        {
            to = (to ?? "").Trim();
            if (to.Length == 0) return;
            var addresses = Eml.Addresses(to);
            if (addresses != null) { result.To = String.Join("; ", addresses.ToArray()); return; }
            result.Note = "unknown";
            dynamic space = null, folder = null, items = null, found = null, contact = null;
            try
            {
                space = outlook.GetNamespace("MAPI");
                folder = space.GetDefaultFolder(10); // olFolderContacts
                items = folder.Items;
                string name = to.Replace("'", "''");
                found = items.Restrict("[FullName] = '" + name + "' OR [FirstName] = '" + name + "' OR [LastName] = '" + name + "' OR [CompanyName] = '" + name + "'");
                int count = found.Count;
                if (count > 1) { result.Note = "ambiguous"; return; }
                if (count == 0) return;
                contact = found.Item(1);
                string address = Convert.ToString(contact.Email1Address) ?? "";
                if (Eml.IsAddress(address)) { result.To = address.Trim(); result.Note = ""; }
            }
            catch (Exception) { }
            finally
            {
                Com.Release(contact);
                Com.Release(found);
                Com.Release(items);
                Com.Release(folder);
                Com.Release(space);
            }
        }
    }

    internal sealed class SheetTask
    {
        internal string Path = "";
        internal string Sheet = "";   // "" = a new sheet "Lucy" (the first sheet of a new file).
        internal string Cell = "";    // "" = column A, first empty row under the data.
        internal List<List<object>> Rows;
        internal bool AsTable;
        internal bool IsNew;
    }

    internal sealed class SheetOutcome
    {
        internal string Where = "";   // "open" (the user's Excel, not saved), "file" (saved), "csv".
        internal string Sheet = "";
        internal string Address = "";
        internal string Backup = "";
        internal bool Formatted;
        internal List<List<object>> Values;
    }

    internal static class ExcelFiles
    {
        internal const string LucySheet = "Lucy";

        internal static bool Installed() { return Type.GetTypeFromProgID("Excel.Application") != null; }

        private static bool Csv(string path) { return String.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase); }

        internal static SheetOutcome Write(Job job, SheetTask task)
        {
            object excel = Com.Running("Excel.Application");
            try
            {
                object book = excel == null ? null : Com.Retry(job, delegate { return FindOpen(excel, task.Path); });
                if (book != null)
                    try { return WriteOpen(job, excel, book, task); }
                    finally { Com.Release(book); }
            }
            finally { Com.Release(excel); }
            if (Csv(task.Path)) return WriteCsv(job, task);
            if (!Installed()) throw new JobFailure(Lang.T("Excel non è installato, quindi non posso scrivere file .xlsx: posso scrivere un file .csv.",
                                                          "Excel isn’t installed, so I can’t write .xlsx files: I can write a .csv file."));
            string backup = "";
            if (File.Exists(task.Path))
            {
                if (Locked(task.Path)) throw new JobFailure(Lang.T("Il file è aperto in un altro programma: chiudilo e riprova.", "The file is open in another program: close it and try again."));
                backup = Places.Backup(task.Path, Places.BackupFolder, DateTime.Now);
            }
            var outcome = WriteHidden(job, task);
            outcome.Backup = backup;
            return outcome;
        }

        internal static SheetOutcome Read(Job job, string path, string sheetName, string range)
        {
            object excel = Com.Running("Excel.Application");
            try
            {
                object book = excel == null ? null : Com.Retry(job, delegate { return FindOpen(excel, path); });
                if (book != null)
                    try { return ReadBook(job, book, sheetName, range, "open"); }
                    finally { Com.Release(book); }
            }
            finally { Com.Release(excel); }
            if (!File.Exists(path)) throw new JobFailure(Lang.T("Non trovo il file.", "I can’t find the file."));
            if (Csv(path)) return ReadCsv(path, range);
            if (!Installed()) throw new JobFailure(Lang.T("Excel non è installato: posso leggere solo file .csv.", "Excel isn’t installed: I can only read .csv files."));
            dynamic app = null, book2 = null;
            try
            {
                app = Hidden();
                dynamic books = app.Workbooks;
                book2 = books.Open(path, 0, true, Type.Missing, "", "", true, Type.Missing, Type.Missing, false, false, Type.Missing, false);
                Com.Release(books);
                return ReadBook(job, book2, sheetName, range, "file");
            }
            finally { Close(book2, app); }
        }

        // The workbook among those open in the user's Excel, by full path. Null when it is not open there.
        private static object FindOpen(dynamic excel, string path)
        {
            dynamic books = excel.Workbooks;
            try
            {
                int count = books.Count;
                for (int i = 1; i <= count; i++)
                {
                    dynamic book = books.Item(i);
                    string name = Convert.ToString(book.FullName) ?? "";
                    if (String.Equals(name, path, StringComparison.OrdinalIgnoreCase)) return book;
                    Com.Release(book);
                }
                return null;
            }
            finally { Com.Release(books); }
        }

        private static dynamic Hidden()
        {
            dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application"));
            app.Visible = false;
            app.DisplayAlerts = false;
            app.ScreenUpdating = false;
            app.EnableEvents = false;
            app.AskToUpdateLinks = false;
            app.AutomationSecurity = 3; // msoAutomationSecurityForceDisable: no macro ever runs.
            return app;
        }

        private static void Close(object book, object app)
        {
            try { if (book != null) ((dynamic)book).Close(false); } catch (Exception) { }
            Com.Release(book);
            try { if (app != null) ((dynamic)app).Quit(); } catch (Exception) { }
            Com.Release(app);
            GC.Collect();
            GC.WaitForPendingFinalizers(); // Lets the hidden EXCEL.EXE exit.
        }

        private static bool Locked(string path)
        {
            try { using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        // The user's own open workbook: written in place, never saved, no window activated.
        private static SheetOutcome WriteOpen(Job job, object excel, object bookObject, SheetTask task)
        {
            dynamic book = bookObject;
            dynamic app = excel;
            var outcome = new SheetOutcome { Where = "open" };
            dynamic sheet = Com.Retry<object>(job, delegate { return PickSheet(app, book, task.Sheet, false, true); });
            try
            {
                Place(job, app, sheet, task, outcome);
            }
            finally { Com.Release(sheet); }
            return outcome;
        }

        private static SheetOutcome WriteHidden(Job job, SheetTask task)
        {
            dynamic app = null, book = null, sheet = null;
            var outcome = new SheetOutcome { Where = "file" };
            try
            {
                app = Hidden();
                dynamic books = app.Workbooks;
                bool created = !File.Exists(task.Path);
                book = created ? books.Add() :
                    books.Open(task.Path, 0, false, Type.Missing, "", "", true, Type.Missing, Type.Missing, false, false, Type.Missing, false);
                Com.Release(books);
                if (!created && (bool)book.ReadOnly)
                    throw new JobFailure(Lang.T("Il file è di sola lettura: non posso modificarlo.", "The file is read-only, so I can’t change it."));
                sheet = PickSheet(app, book, task.Sheet, created, false);
                Place(job, app, sheet, task, outcome);
                job.Check(); // Cancelled before saving: the file stays as it was.
                if (created)
                {
                    string ext = Path.GetExtension(task.Path).ToLowerInvariant();
                    book.SaveAs(task.Path, ext == ".xlsm" ? 52 : 51); // xlOpenXMLWorkbookMacroEnabled / xlOpenXMLWorkbook
                }
                else book.Save();
                return outcome;
            }
            finally
            {
                Com.Release(sheet);
                Close(book, app);
            }
        }

        // The named sheet (created when missing), or for a new file its first sheet, otherwise "Lucy".
        // In the user's own Excel the sheet they were on stays the active one.
        private static object PickSheet(dynamic app, dynamic book, string name, bool created, bool keepActive)
        {
            dynamic sheets = book.Worksheets;
            if (String.IsNullOrEmpty(name))
            {
                if (created) return sheets.Item(1);
                name = LucySheet;
            }
            int count = sheets.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic sheet = sheets.Item(i);
                if (String.Equals(Convert.ToString(sheet.Name), name, StringComparison.OrdinalIgnoreCase)) return sheet;
                Com.Release(sheet);
            }
            dynamic before = keepActive ? book.ActiveSheet : null;
            dynamic activeBook = keepActive ? app.ActiveWorkbook : null;
            dynamic last = sheets.Item(count);
            dynamic added = sheets.Add(Type.Missing, last);
            added.Name = name;
            if (keepActive)
            {
                try { if (before != null) before.Activate(); } catch (Exception) { }
                try { if (activeBook != null && !String.Equals(Convert.ToString(activeBook.FullName), Convert.ToString(book.FullName), StringComparison.OrdinalIgnoreCase)) activeBook.Activate(); }
                catch (Exception) { }
            }
            Com.Release(last);
            return added;
        }

        private static void Place(Job job, dynamic app, dynamic sheet, SheetTask task, SheetOutcome outcome)
        {
            int width;
            object[,] grid = Sheets.Grid(task.Rows, out width);
            int rows = task.Rows.Count, row, col;
            if (task.Cell.Length > 0)
            {
                if (!Sheets.ParseCell(task.Cell, out row, out col)) throw new JobFailure("Invalid cell.");
            }
            else
            {
                col = 1;
                row = Com.Retry(job, delegate {
                    double filled = app.WorksheetFunction.CountA(sheet.Cells);
                    dynamic used = sheet.UsedRange;
                    int top = used.Row, count = used.Rows.Count;
                    Com.Release(used);
                    return Sheets.NextRow(top, count, filled == 0, task.AsTable);
                });
            }
            if (!Sheets.Fits(row, col, rows, width)) throw new JobFailure(Lang.T("La tabella non entra nel foglio.", "The table doesn’t fit in the sheet."));
            string address = Sheets.Address(row, col, rows, width);
            job.Check();
            dynamic range = Com.Retry<object>(job, delegate { return sheet.Range[address]; });
            try
            {
                Com.Retry(job, delegate { range.Value2 = grid; });
                outcome.Sheet = Convert.ToString(sheet.Name);
                outcome.Address = address;
                if (task.AsTable)
                    try
                    {
                        Com.Retry(job, delegate { sheet.ListObjects.Add(1, range, Type.Missing, 1); }); // xlSrcRange, xlYes (header row)
                        outcome.Formatted = true;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception) { } // Overlapping tables or merged cells: the data stays, unformatted.
            }
            finally { Com.Release(range); }
        }

        private static SheetOutcome WriteCsv(Job job, SheetTask task)
        {
            var culture = CultureInfo.CurrentCulture;
            var outcome = new SheetOutcome { Where = "csv", Sheet = Path.GetFileNameWithoutExtension(task.Path) };
            job.Check();
            if (File.Exists(task.Path))
            {
                if (Locked(task.Path)) throw new JobFailure(Lang.T("Il file è aperto in un altro programma: chiudilo e riprova.", "The file is open in another program: close it and try again."));
                string existing = File.ReadAllText(task.Path);
                outcome.Backup = Places.Backup(task.Path, Places.BackupFolder, DateTime.Now);
                char separator = Sheets.DetectSeparator(existing, Sheets.Separator(culture));
                int line = Sheets.ReadCsv(existing, separator, Int32.MaxValue).Count + 1;
                File.AppendAllText(task.Path, Sheets.CsvAppend(existing, task.Rows, separator, culture), new UTF8Encoding(false));
                int width;
                Sheets.Grid(task.Rows, out width);
                outcome.Address = Sheets.Address(line, 1, task.Rows.Count, width);
                return outcome;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(task.Path));
            File.WriteAllText(task.Path, Sheets.CsvText(task.Rows, Sheets.Separator(culture), culture), new UTF8Encoding(true));
            int columns;
            Sheets.Grid(task.Rows, out columns);
            outcome.Address = Sheets.Address(1, 1, task.Rows.Count, columns);
            return outcome;
        }

        private static SheetOutcome ReadCsv(string path, string range)
        {
            string text = File.ReadAllText(path);
            var all = Sheets.ReadCsv(text, Sheets.DetectSeparator(text, Sheets.Separator(CultureInfo.CurrentCulture)), 200000);
            int top = 1, left = 1, bottom, right = 1;
            foreach (var line in all) right = Math.Max(right, line.Count);
            bottom = Math.Max(all.Count, 1);
            if (!String.IsNullOrEmpty(range) && !Sheets.ParseRange(range, out top, out left, out bottom, out right))
                throw new JobFailure("Invalid range.");
            int width = right - left + 1;
            bottom = top + Sheets.ClipRows(bottom - top + 1, Math.Min(width, Sheets.MaxReadCells), Sheets.MaxReadCells) - 1;
            if (width > Sheets.MaxReadCells) right = left + Sheets.MaxReadCells - 1;
            return new SheetOutcome { Where = "csv", Sheet = Path.GetFileNameWithoutExtension(path),
                                      Address = Sheets.Address(top, left, bottom - top + 1, right - left + 1), Values = Sheets.Slice(all, top, left, bottom, right) };
        }

        private static SheetOutcome ReadBook(Job job, dynamic book, string sheetName, string range, string where)
        {
            dynamic sheet = null, area = null;
            try
            {
                sheet = Com.Retry<object>(job, delegate {
                    if (String.IsNullOrEmpty(sheetName)) return book.ActiveSheet;
                    dynamic sheets = book.Worksheets;
                    try
                    {
                        int count = sheets.Count;
                        for (int i = 1; i <= count; i++)
                        {
                            dynamic candidate = sheets.Item(i);
                            if (String.Equals(Convert.ToString(candidate.Name), sheetName, StringComparison.OrdinalIgnoreCase)) return candidate;
                            Com.Release(candidate);
                        }
                    }
                    finally { Com.Release(sheets); }
                    throw new JobFailure(Lang.T("Non trovo il foglio «", "I can’t find the sheet “") + sheetName + Lang.T("».", "”."));
                });
                int top, left, bottom, right;
                if (!String.IsNullOrEmpty(range))
                {
                    if (!Sheets.ParseRange(range, out top, out left, out bottom, out right)) throw new JobFailure("Invalid range.");
                }
                else
                {
                    dynamic used = Com.Retry<object>(job, delegate { return sheet.UsedRange; });
                    top = used.Row; left = used.Column;
                    bottom = top + (int)used.Rows.Count - 1;
                    right = left + (int)used.Columns.Count - 1;
                    Com.Release(used);
                }
                if (right - left + 1 > Sheets.MaxReadCells) right = left + Sheets.MaxReadCells - 1;
                bottom = top + Sheets.ClipRows(bottom - top + 1, right - left + 1, Sheets.MaxReadCells) - 1;
                string address = Sheets.Address(top, left, bottom - top + 1, right - left + 1);
                area = Com.Retry<object>(job, delegate { return sheet.Range[address]; });
                object value = Com.Retry<object>(job, delegate { return area.Value2; });
                return new SheetOutcome { Where = where, Sheet = Convert.ToString(sheet.Name), Address = address, Values = Values(value) };
            }
            finally
            {
                Com.Release(area);
                Com.Release(sheet);
            }
        }

        // Range.Value2: one value, or a 1-based 2D array. Errors (#N/A…) come as Int32 codes.
        private static List<List<object>> Values(object value)
        {
            var rows = new List<List<object>>();
            var grid = value as object[,];
            if (grid == null) { rows.Add(new List<object> { Plain(value) }); return rows; }
            for (int r = grid.GetLowerBound(0); r <= grid.GetUpperBound(0); r++)
            {
                var line = new List<object>();
                for (int c = grid.GetLowerBound(1); c <= grid.GetUpperBound(1); c++) line.Add(Plain(grid[r, c]));
                rows.Add(line);
            }
            return rows;
        }

        private static object Plain(object value)
        {
            if (value == null || value is string || value is bool || value is double) return value;
            if (value is int) return "#ERROR";
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }
}
