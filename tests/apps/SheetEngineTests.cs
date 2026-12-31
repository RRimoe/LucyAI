using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using LucyAI.Apps.Sheet;

namespace LucyAI
{
    // The spreadsheet without its window: formulas, files, table operations and phrases.
    internal static class SheetEngineTests
    {
        private static readonly SheetLocale It = new SheetLocale(',', '.', true, true), En = new SheetLocale('.', ',', false, false);
        private static Action<bool, string> check;

        internal static void Run(Action<bool, string> report)
        {
            check = report;
            bool english = Lang.English;
            var culture = CultureInfo.CurrentCulture;
            Lang.English = false;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("it-IT");
            try { Input(); Formulas(); Edits(); Chains(); Tables(); Answers(); Csv(); Xlsx(); Foreign(); Phrases(); }
            finally { Lang.English = english; CultureInfo.CurrentCulture = culture; }
        }

        private static void Same(object got, object wanted, string name)
        {
            bool fine = got is double && wanted is double ? Math.Abs((double)got - (double)wanted) < 1e-9 : Equals(got, wanted);
            check(fine, "sheet: " + name + (fine ? "" : " -> " + got + " instead of " + wanted));
        }

        private static SheetBook Book(params string[] cells)
        {
            var book = SheetBook.New();
            book.Locale = It;
            for (int i = 0; i + 1 < cells.Length; i += 2) { int r, c; Sheets.ParseCell(cells[i], out r, out c); book.Type(r, c, cells[i + 1]); }
            return book;
        }

        private static string At(SheetBook book, string cell) { int r, c; Sheets.ParseCell(cell, out r, out c); return book.Show(book.Page, r, c); }
        private static string Typed(SheetBook book, string cell) { int r, c; Sheets.ParseCell(cell, out r, out c); return book.Typed(book.Page, r, c); }

        private static string Refused(Action act) { try { act(); return null; } catch (SheetRefusal e) { return e.Message; } catch (SheetSyntaxException e) { return e.Message; } }

        private static void Input()
        {
            SheetFormat f;
            Same(SheetInput.Read("1.234,50", It, out f), 1234.5, "Italian thousands and decimals");
            Same(SheetInput.Read("1.5", It, out f), 1.5, "a point typed out of habit");
            Same(SheetInput.Read("1.234", It, out f), 1234.0, "a point before three digits divides thousands");
            Same(SheetInput.Read("1,234.5", En, out f), 1234.5, "English number");
            Same(SheetInput.Read("12,5%", It, out f), 0.125, "percentage");
            Same(SheetInput.Read("€ 12,50", It, out f), 12.5, "euro before");
            Same(SheetInput.Read("-3 €", It, out f), -3.0, "euro after");
            check(f != null && f.Symbol == "€", "sheet: an amount keeps its symbol");
            foreach (string text in new[] { "00123", "+39 333 1234567", "1234567890123456", "3/4", "1.2.3", "12 mele", "IT60X0542811101000000123456", "31/02/2026", "-" })
                Same(SheetInput.Read(text, It, out f), text, "stays text: " + text);
            Same(SheetInput.Read("31/12/2026", It, out f), new DateTime(2026, 12, 31).ToOADate(), "Italian date");
            Same(SheetInput.Read("12/31/2026", En, out f), new DateTime(2026, 12, 31).ToOADate(), "American date");
            Same(SheetInput.Read("2026-12-31", It, out f), new DateTime(2026, 12, 31).ToOADate(), "ISO date");
            var book = Book("A1", "1234,5", "A2", "€ 1234,5", "A3", "31/12/2026", "A4", "12%", "A5", "'007", "A6", "007");
            Same(At(book, "A1") + "|" + At(book, "A2") + "|" + At(book, "A3") + "|" + At(book, "A4") + "|" + At(book, "A5") + "|" + At(book, "A6"), "1234,5|1.234,50 €|31/12/2026|12%|007|007", "shown the Italian way");
            foreach (string cell in new[] { "A1", "A2", "A3", "A4", "A5", "A6" }) { string before = At(book, cell); int r, c; Sheets.ParseCell(cell, out r, out c); book.Type(r, c, Typed(book, cell)); Same(At(book, cell), before, "confirming a cell changes nothing: " + cell); }
        }

        private static void Formulas()
        {
            var book = Book("A1", "10", "A2", "20", "A3", "30", "B1", "mela", "B2", "pera", "B3", "Mela", "C1", "2,5", "D1", "31/01/2026");
            foreach (var one in new[] {
                "SOMMA(A1:A3)|60", "SUM(A1:A3)|60", "MEDIA(A1:A3)|20", "SOMMA(A:A)|60", "A1+A2*2|50", "-2^2|4", "2^3^2|64", "(1+2)*3|9", "10%|0,1", "50%*A1|5", "\"a\"&\"b\"&1,5|ab1,5", "0,1+0,2-0,3|0",
                "SE(A1>5;\"sì\";\"no\")|sì", "SE(A1>50;1)|FALSO", "SOMMA.SE(B1:B3;\"mela\";A1:A3)|40", "CONTA.SE(A1:A3;\">15\")|2", "CONTA.SE(B1:B3;\"m*\")|2", "SOMMA.PIÙ.SE(A1:A3;B1:B3;\"mela\";A1:A3;\">10\")|30",
                "ARROTONDA(2,675;2)|2,68", "ARROTONDA(-2,5;0)|-3", "ARROTONDA(1234;-2)|1200", "ARROTONDA.PER.ECC(2,01;1)|2,1", "ARROTONDA.PER.DIF(-2,09;1)|-2", "RESTO(-3;2)|1", "INT(-1,5)|-2",
                "CERCA.VERT(20;A1:B3;2;FALSO)|pera", "CERCA.VERT(25;A1:B3;2)|pera", "INDICE(B1:B3;CONFRONTA(30;A1:A3;0))|Mela", "CERCA.X(\"pera\";B1:B3;A1:A3)|20", "CERCA.X(\"uva\";B1:B3;A1:A3;\"niente\")|niente",
                "A1/0|#DIV/0!", "SE.ERRORE(A1/0;7)|7", "B1+1|#VALORE!", "CERCA.VERT(99;A1:B3;2;FALSO)|#N/D", "PIPPO(1)|#NOME?", "CONTA.VALORI(A1:B4)|6", "CONTA.VUOTE(A1:A5)|2", "MAX(A1:A3)-MIN(A1:A3)|20", "MEDIANA(A1:A3)|20",
                "E(A1=10;A2=20)|VERO", "O(A1=1;A2=2)|FALSO", "A1=\"10\"|FALSO", "\"MELA\"=\"mela\"|VERO", "MAIUSC(SINISTRA(B1;2))|ME", "LUNGHEZZA(B1)|4", "STRINGA.ESTRAI(\"abcdef\";2;3)|bcd", "MATR.SOMMA.PRODOTTO(A1:A3;A1:A3)|1400",
                "GRANDE(A1:A3;1)|30", "RANGO(20;A1:A3)|2", "SUBTOTALE(9;A1:A3)|60", "ANNO(DATA(2026;14;1))|2027", "RADQ(-1)|#NUM!", "ANNULLA.SPAZI(\"  a   b \")|a b", "SOMMA(1;\"2\";VERO)|4", "'Foglio1'!A1|10", "Altro!A1|#RIF!" })
            {
                var parts = one.Split('|');
                book.Type(9, 5, "=" + parts[0]);
                Same(book.Locale.Number(0) == "0" ? SheetFormat.General.Show(book.Value(book.Page, 9, 5), It) : "", parts[1], "=" + parts[0]);
            }
            book.Type(9, 6, "=FINE.MESE(D1;1)");
            Same(At(book, "F9"), "28/02/2026", "end of next month, shown as a date");
            book.Type(9, 6, "=RATA(0,05/12;120;-10000)");
            check(Math.Abs((double)book.Value(book.Page, 9, 6) - 106.0655) < 1e-3, "sheet: loan payment");
            foreach (string wrong in new[] { "=SOMMA(A1", "=1+", "=mela", "=A1 A2", "=SE(1)", "=)", "=\"a" }) check(Refused(() => book.Type(9, 7, wrong)) != null && At(book, "G9") == "", "sheet: refused with a reason: " + wrong);
            foreach (string f in new[] { "SUM(A1:$B$3,2.5)", "-(1+2)", "(1+2)*3", "1-(2-3)", "2^(3^2)", "(-2)^2", "'My sheet'!A1:B2", "A:A", "1:3", "IF(A1<>\"x\"\"y\",TRUE,FALSE)", "(1+2)%", "_xlfn.IFNA(A1,0)", "ROUND(1,)", "a1&b2" })
            {
                string once = SheetParser.Parse(f, SheetLocale.Xlsx).Text(SheetLocale.Xlsx);
                Same(SheetParser.Parse(SheetParser.Parse(f, SheetLocale.Xlsx).Text(It), It).Text(SheetLocale.Xlsx), once, "through Italian and back: " + f);
                if (f != "a1&b2" && f != "(-2)^2") Same(once, f, "printed as written: " + f);
            }
        }

        private static void Edits()
        {
            var book = Book("A1", "1", "A2", "2", "A3", "3", "B1", "=A1*2", "B2", "=A2*2", "B3", "=A3*2", "C1", "=SOMMA(A1:A3)", "C2", "=$A$1+A3");
            book.Insert(true, 2, 1);
            Same(Typed(book, "C1") + Typed(book, "C3") + At(book, "C1"), "=SOMMA(A1:A4)=$A$1+A46", "references follow an inserted row");
            book.Delete(true, 1, 1);
            Same(Typed(book, "C2") + "|" + At(book, "B2"), "=#RIF!+A3|4", "a removed cell is an error, not another cell");
            check(book.Undo() && book.Undo() && Typed(book, "C1") == "=SOMMA(A1:A3)" && At(book, "C1") == "6" && !(!book.CanRedo), "sheet: undo brings rows and formulas back");
            check(book.Redo() && Typed(book, "C1") == "=SOMMA(A1:A4)", "sheet: redo");
            book.Undo();
            book.Insert(false, 1, 1);
            Same(Typed(book, "D1") + At(book, "D1"), "=SOMMA(B1:B3)6", "columns too");
            book.Undo();
            book.Fill(new SheetArea(1, 2, 5, 2), true);
            Same(Typed(book, "B5"), "=A5*2", "filling down moves the references");
            book.Undo();
            int version = book.Version;
            string wrong = Refused(() => book.Do(() => { book.Type(1, 1, "99"); book.Type(1, 2, "=("); }));
            check(wrong != null && At(book, "A1") == "1" && version != book.Version, "sheet: an action that fails half way leaves nothing");
            book.AddPage("Due");
            book.Type(1, 1, "=Foglio1!A1+1");
            book.Rename(book.Pages[0], "Prima nota");
            Same(Typed(book, "A1") + At(book, "A1"), "='Prima nota'!A1+12", "a renamed sheet is followed");
            book.Remove(book.Pages[0]);
            Same(At(book, "A1"), "#RIF!", "a removed sheet is an error");
            book.Undo();
            Same(At(book, "A1"), "2", "and comes back");
        }

        private static void Chains()
        {
            var book = SheetBook.New();
            const int Rows = 20000;
            book.Do(() =>
            {
                for (int r = 1; r < Rows; r++) book.Set(r, 1, new SheetCell(null, new SheetBinary("+", new SheetRef { Top = r + 1, Bottom = r + 1, Left = 1, Right = 1 }, new SheetConstant(1.0)), null));
                book.Set(Rows, 1, new SheetCell(1.0, null, null));
            });
            object got = null;
            var thread = new System.Threading.Thread(() => got = book.Value(book.Page, 1, 1), 1024 * 1024);
            thread.Start(); thread.Join();
            Same(got, (double)Rows, "a chain of 20,000 formulas fits a normal stack");
            book.Locale = It;
            book.Type(Rows, 1, "=A1");
            thread = new System.Threading.Thread(() => got = book.Value(book.Page, 1, 1), 1024 * 1024);
            thread.Start(); thread.Join();
            Same(got, SheetFault.Circular, "a circle of 20,000 cells is an error, not a hang");
            var small = Book("A1", "=B1", "B1", "=A1", "C1", "=SOMMA(C1:C3)", "D1", "=1+1");
            Same(At(small, "A1") + At(small, "B1") + At(small, "C1") + At(small, "D1"), "#CIRC!#CIRC!#CIRC!2", "small circles");
        }

        private static SheetWork Sales()
        {
            var rows = new List<List<object>> {
                new List<object> { "Regione", "Venditore", "Anno", "Fatturato 2026", "Pezzi" },
                new List<object> { "Nord", "Anna", 2026.0, "€ 1.000,50", 3.0 }, new List<object> { "Sud", "Luca", 2026.0, "€ 200,00", 1.0 },
                new List<object> { "Nord", "Sara", 2025.0, "€ 99,50", 7.0 }, new List<object> { "Centro", "Ivo", 2025.0, "€ 500,00", 2.0 } };
            var book = SheetWork.Create(rows, "Vendite");
            book.Locale = It;
            return new SheetWork(book);
        }

        private static void Tables()
        {
            var work = Sales();
            var book = work.Book;
            var table = work.Table();
            check(table.Header == 1 && table.First == 2 && table.Last == 5 && table.Total == 0 && table.Name(4) == "Fatturato 2026", "sheet: the table is found");
            check(table.Column("fatturato") == 4 && table.Column("il venditore") == 2 && table.Column("regioni") == 1 && table.Column("D") == 4 && table.Column("prezzo") == 0, "sheet: columns by the name people say");
            Same(work.Total(null, null), "Totale: Fatturato 2026 1.800,00 €, Pezzi 13.", "totals skip the years");
            Same(Typed(book, "D6"), "=SOMMA(D2:D5)", "a total is a formula");
            work.AddRow(new List<object> { "Sud", "Pia", "2026", "100", "4" });
            Same(At(book, "D6") + "|" + At(book, "D7") + "|" + Typed(book, "D7"), "100,00 €|1.900,00 €|=SOMMA(D2:D6)", "a new row goes above the total and counts in it");
            work.AddRow(null);
            work.Row = 7;
            work.AddRow(new List<object> { "Isole", "Teo", "2026", "10", "1" });
            Same(At(book, "A7") + At(book, "D8") + At(book, "A9"), "Isole1.910,00 €", "an empty row waits for its values");
            work.Sort("fatturato", true);
            Same(At(book, "B2") + At(book, "B7") + At(book, "A8") + At(book, "D8"), "AnnaTeoTotale1.910,00 €", "sorting leaves headings and total in place");
            Same(work.AddColumn("Prezzo medio", "fatturato 2026 / pezzi"), "Ho aggiunto la colonna «Prezzo medio» e l’ho calcolata su 6 righe.", "a computed column");
            Same(Typed(book, "F2") + "|" + At(book, "F2"), "=D2/E2|333,50 €", "with formulas and the same look");
            work.Row = 2;
            work.AddRow(new List<object> { "Est", "Zoe", "2026", "50", "2" });
            Same(At(book, "F8"), "25,00 €", "a new row computes its own columns");
            int undone = 0;
            while (book.Undo()) undone++;
            Same(undone, 8, "one step of undo for each action, creation included");
            work = Sales();
            check(Refused(() => work.Sort("prezzo", false)).Contains("Regione, Venditore"), "sheet: an unknown column names the ones there are");
            Same(work.SetCell(null, "luca", "pezzi", "9") + At(work.Book, "E3"), "E3 ora è 9.9", "a cell by row and column names");
            Same(work.DeleteRow("Ivo"), "Ho tolto la riga 5 (Centro, Ivo, 2025).", "a row by a word in it");
            check(Refused(() => work.DeleteRow("Nord")).Contains("2, 4"), "sheet: two rows fit, it asks which");
            Same(work.RenameColumn("pezzi", "Quantità") + At(work.Book, "E1"), "«Pezzi» ora si chiama «Quantità».Quantità", "a renamed column");
            work.DeleteColumn("anno");
            Same(At(work.Book, "C1"), "Fatturato 2026", "a removed column");
        }

        private static void Answers()
        {
            var work = Sales();
            Same(work.Calculate("sum", "fatturato", "regione", null), "Totale di «Fatturato 2026» per «Regione»: Nord 1.100,00 €, Centro 500,00 €, Sud 200,00 €.", "sum by group");
            Same(work.Calculate("sum", "pezzi", null, "fatturato maggiore di 150"), "Totale di «Pezzi», Fatturato 2026 > 150: 6.", "sum with a condition");
            Same(work.Calculate("average", "pezzi", null, "regione = nord"), "Media di «Pezzi», Regione = nord: 5,00.", "average of some rows");
            Same(work.Calculate("count", null, null, "Nord"), "Conteggio, Regione = Nord: 2.", "a value alone finds its column");
            Same(work.Calculate("max", "fatturato", null, null), "Massimo di «Fatturato 2026»: 1.000,50 €.", "maximum");
            check(Refused(() => work.Calculate("sum", null, null, null)).Contains("Fatturato 2026, Pezzi"), "sheet: asks which column when there are two");
            work.Total(null, null);
            Same(work.Calculate("sum", "pezzi", null, null), "Totale di «Pezzi»: 13.", "the total row is not counted twice");
            work.Filter("pezzi almeno 3");
            check(work.Book.Page.RowHidden(3) && !work.Book.Page.RowHidden(2) && work.Book.Page.RowHidden(5) && !work.Book.Page.RowHidden(6), "sheet: a filter hides the other rows, not the total");
            Same(work.Calculate("sum", "pezzi", null, null), "Totale di «Pezzi», solo righe visibili: 10.", "a filtered answer says so");
            work.ShowAll();
            Same(work.Summary("sum", "fatturato", "regione"), "Ho messo in «Riepilogo» totale fatturato 2026 per Regione: 3 voci.", "a summary sheet");
            Same(At(work.Book, "A2") + At(work.Book, "B2") + "|" + Typed(work.Book, "B2"), "Nord1.100,00 €|=SOMMA.SE(Vendite!$A$2:$A$5;A2;Vendite!$D$2:$D$5)", "with live formulas");
            var many = new List<List<object>> { new List<object> { "Regione", "Fatturato" } };
            for (int i = 0; i < 100000; i++) many.Add(new List<object> { "R" + i % 20, (double)(i % 100) });
            var big = new SheetWork(SheetWork.Create(many, "Vendite"));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string answer = big.Calculate("sum", "fatturato", "regione", null);
            Console.WriteLine("    100,000 rows grouped in {0} ms", clock.ElapsedMilliseconds);
            check(answer.Length < 300 && answer.StartsWith("Totale di «Fatturato» per «Regione»: R19 "), "sheet: 100,000 rows, a short answer: " + answer);
            clock.Restart();
            byte[] file = SheetFile.ToXlsx(big.Book);
            long wrote = clock.ElapsedMilliseconds;
            clock.Restart();
            SheetFile.FromXlsx(file);
            Console.WriteLine("    written in {0} ms ({1} KB), read in {2} ms", wrote, file.Length / 1024, clock.ElapsedMilliseconds);
        }

        private static void Csv()
        {
            var book = SheetFile.FromCsv(Encoding.UTF8.GetBytes("Nome;CAP;Prezzo;Nota\r\nAnna;00184;1.234,50;\"a;b\"\r\nLuca;20100;3;=1+1\r\n"), "clienti");
            book.Locale = It;
            Same(At(book, "B2") + "|" + At(book, "D2") + "|" + At(book, "D3") + "|" + book.Page.Name, "00184|a;b|=1+1|clienti", "a CSV: postcodes and formulas stay text");
            Same(book.Value(book.Page, 2, 3), 1234.5, "a CSV: numbers");
            Same(Encoding.UTF8.GetString(SheetFile.ToCsv(book, book.Page)).TrimStart('\uFEFF'), "Nome;CAP;Prezzo;Nota\r\nAnna;00184;1.234,50;\"a;b\"\r\nLuca;20100;3;=1+1\r\n", "a CSV written back the same");
            book = SheetFile.FromCsv(Encoding.UTF8.GetBytes("a,b\n1.234,5\n"), "x");
            book.Type(2, 2, "2,5");
            Same(Encoding.UTF8.GetString(SheetFile.ToCsv(book, book.Page, true)).TrimStart('\uFEFF') + Encoding.UTF8.GetString(SheetFile.ToCsv(book, book.Page)).TrimStart('\uFEFF'), "a,b\r\n1.234,2.5\r\na;b\r\n1,234;2,5\r\n", "a CSV keeps its own separator, an exported one takes the PC's");
            Same(book.Value(book.Page, 2, 1), 1.234, "commas between fields mean a decimal point");
            book = SheetFile.FromCsv(Encoding.GetEncoding(1252).GetBytes("Città;Età\r\nForlì;3"), "x");
            Same(At(book, "A2"), "Forlì", "an old Windows CSV");
        }

        private static Dictionary<string, string> Parts(byte[] bytes)
        {
            using (var zip = new ZipArchive(new MemoryStream(bytes))) return zip.Entries.ToDictionary(e => e.FullName, e => { using (var r = new StreamReader(e.Open())) return r.ReadToEnd(); });
        }

        private static void Xlsx()
        {
            var work = Sales();
            work.Total(null, null);
            work.AddColumn("Data", null);
            work.Book.Type(2, 6, "31/12/2026");
            work.Book.Type(3, 6, " spazi ");
            work.Book.Type(4, 6, "=SE.NON.DISP.(D2;\"<x>\")");
            work.Summary("sum", "fatturato", "regione");
            byte[] file = SheetFile.ToXlsx(work.Book);
            var back = SheetFile.FromXlsx(file);
            back.Locale = It;
            check(back.Pages.Count == 2 && back.Page.Name == "Riepilogo" && back.Pages.All(p => p.Rigid == null) && !back.Named, "sheet: both sheets come back, the same one in front");
            bool same = true;
            for (int p = 0; p < 2; p++)
                for (int r = 1; r <= 8; r++)
                    for (int c = 1; c <= 7; c++)
                        same &= work.Book.Show(work.Book.Pages[p], r, c) == back.Show(back.Pages[p], r, c) && work.Book.Typed(work.Book.Pages[p], r, c) == back.Typed(back.Pages[p], r, c);
            check(same, "sheet: values, formulas and looks come back from .xlsx");
            check(back.Pages[0].At(1, 1).Style.Bold && back.Pages[0].At(1, 1).Style.Fill == 0xD9F5EF && back.Pages[0].Span(4) != null, "sheet: headings and widths come back");
            check(SheetFile.ToXlsx(back).SequenceEqual(SheetFile.ToXlsx(SheetFile.FromXlsx(SheetFile.ToXlsx(back)))), "sheet: saving again gives the same file");
            check(Parts(file)["xl/worksheets/sheet1.xml"].Contains("_xlfn.IFNA("), "sheet: newer functions written the way Excel wants");
            foreach (var bad in new[] { new byte[] { 1, 2, 3 }, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0, 0, 0, 0, 0, 0 }, file.Take(500).ToArray() }) check(Refused(() => SheetFile.FromXlsx(bad)) != null, "sheet: a bad file gets a sentence");
        }

        // A file by Excel, with things Lucy does not know.
        private static void Foreign()
        {
            var parts = Parts(SheetFile.ToXlsx(Book("A1", "1", "A2", "2", "B1", "x", "B2", "=A1+A2")));
            parts["xl/worksheets/sheet1.xml"] = "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheetPr><tabColor rgb=\"FFFF0000\"/></sheetPr><sheetData>" +
                "<row r=\"1\" ht=\"30\" customHeight=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>TEXTJOIN(\",\",TRUE,A1:A2)</f><v>12</v></c><c r=\"C1\"><f t=\"shared\" ref=\"C1:C2\" si=\"0\">A1*2</f><v>2</v></c></row>" +
                "<row r=\"2\"><c r=\"A2\"><v>2</v></c><c r=\"B2\"><f t=\"array\" ref=\"B2\">SUM(A1:A2*2)</f><v>6</v></c><c r=\"C2\"><f t=\"shared\" si=\"0\"/><v>4</v></c></row></sheetData>" +
                "<conditionalFormatting sqref=\"A1\"><cfRule type=\"cellIs\" priority=\"1\" operator=\"greaterThan\"><formula>1</formula></cfRule></conditionalFormatting><pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/></worksheet>";
            parts["xl/media/logo.png"] = "not a picture";
            byte[] file;
            using (var stream = new MemoryStream())
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true)) foreach (var p in parts) using (var w = new StreamWriter(zip.CreateEntry(p.Key).Open())) w.Write(p.Value);
                file = stream.ToArray();
            }
            var book = SheetFile.FromXlsx(file);
            book.Locale = It;
            Same(At(book, "B1") + At(book, "B2") + At(book, "C2") + Typed(book, "C2"), "1264=A2*2", "unknown formulas show Excel's result, shared ones are read");
            check(Refused(() => book.Insert(true, 1, 1)) != null && Refused(() => book.Sort(new SheetArea(1, 1, 2, 3), 1, true)) != null, "sheet: what cannot be moved safely is refused");
            book.Type(1, 1, "5");
            var after = Parts(SheetFile.ToXlsx(book));
            string xml = after["xl/worksheets/sheet1.xml"];
            check(xml.Contains("TEXTJOIN(\",\",TRUE,A1:A2)") && xml.Contains("t=\"array\"") && xml.Contains("conditionalFormatting") && xml.Contains("tabColor") && xml.Contains("customHeight") && xml.Contains("<v>5</v>") && after["xl/media/logo.png"] == "not a picture",
                  "sheet: what Lucy doesn't know stays in the file");
        }

        private static void Phrases()
        {
            Action<string, bool, string> says = (text, open, wanted) =>
            {
                var command = SheetTalk.Read(text, open);
                string got = command == null ? "-" : command.Action + String.Concat(command.Args.Select(a => " " + a.Key + "=" + (a.Value is List<object> ? "[" + String.Join("|", ((List<object>)a.Value)) + "]" : Convert.ToString(a.Value, CultureInfo.InvariantCulture))));
                Same(got, wanted, "«" + text + "»");
            };
            foreach (bool open in new[] { false, true })
            {
                says("Crea una tabella", open, "empty_table");
                says("Lucy, puoi creare una tabella con le colonne nome, prezzo e quantità?", open, "empty_table columns=[Nome|Prezzo|Quantità]");
                says("crea una tabella spese con le colonne voce e importo", open, "empty_table columns=[Voce|Importo] title=Spese");
                says("crea una tabella con le spese di casa", open, "new_table title=Spese di casa");
                says("fammi una tabella delle regioni italiane", open, "new_table title=Regioni italiane");
                says("create a table with columns item and price", open, "empty_table columns=[Item|Price]");
                says("nuovo foglio di calcolo", open, "empty_table");
                says("crea una tabella nel documento", open, "-");
                says("apri il foglio spese", open, "-");
            }
            foreach (var one in new[] {
                "aggiungi una riga|add_row", "Aggiungi un'altra riga.|add_row", "aggiungi una riga alla tabella con pane, 2,50, ieri|add_row values=[pane/2,50/ieri]", "add a row: milk; 1.20|add_row values=[milk/1.20]",
                "aggiungi una riga sopra la 3|add_row before=3", "togli la riga 4|delete_row row=4", "elimina l'ultima riga|delete_row row=last", "cancella la riga di Anna|delete_row row=Anna",
                "fai il totale|total operation=sum", "Lucy fai il totale per favore|total operation=sum", "fai il totale della colonna importo|total column=importo operation=sum", "somma gli importi|total column=importi operation=sum",
                "calcola la media dei prezzi|total column=prezzi operation=average", "add a total|total operation=sum", "sum the price column|total column=price column operation=sum",
                "qual è il totale del fatturato per regione?|aggregate operation=sum column=fatturato by=regione", "quanto fa la media di pezzi dove regione = Nord|aggregate operation=average column=pezzi condition=regione = Nord",
                "somma il fatturato per regione|aggregate operation=sum column=fatturato by=regione", "what is the average of price by category|aggregate operation=average column=price by=category", "quante righe ci sono con importo > 100|aggregate operation=count condition=importo > 100",
                "crea un riepilogo del fatturato per regione|summary_table column=fatturato by=regione",
                "ordina per prezzo|sort column=prezzo order=ascending", "ordina la tabella per prezzo decrescente|sort column=prezzo order=descending", "ordina per data dal più recente|sort column=data order=descending", "metti in ordine alfabetico|sort order=ascending", "sort by price descending|sort column=price order=descending", "ordina per nome dalla A alla Z|sort column=nome order=ascending", "ordina per nome dalla Z alla A|sort column=nome order=descending",
                "mostra solo le righe con importo maggiore di 100|filter condition=importo maggiore di 100", "show only rows where city = Rome|filter condition=city = Rome", "mostra tutto|show_all", "togli il filtro|show_all",
                "aggiungi una colonna note|add_column name=Note", "aggiungi la colonna totale = prezzo * quantità|add_column name=Totale formula=prezzo * quantità", "aggiungi una colonna totale come prezzo per quantità|add_column name=Totale formula=prezzo per quantità",
                "elimina la colonna note|delete_column column=note", "rinomina la colonna note in commenti|rename_column column=note name=commenti", "metti la colonna prezzo in euro|format column=prezzo look=euro",
                "scrivi 50 in B3|set_cell cell=B3 value=50", "cambia B3 in Mario Rossi|set_cell cell=B3 value=Mario Rossi", "svuota C2|set_cell cell=C2 value=", "cerca Anna nella tabella|find text=Anna",
                "esporta in Excel|export format=xlsx", "salva in csv sul desktop|export format=csv folder=desktop", "salva|save_file", "esporta in excel come spese 2026|export format=xlsx name=spese 2026", "annulla l'ultima modifica|undo", "redo|redo" })
            {
                int bar = one.LastIndexOf('|');
                says(one.Substring(0, bar), true, one.Substring(bar + 1).Replace('/', '|'));
            }
            foreach (string other in new[] { "somma 2 e 3", "cerca modelli AI", "mostra il calendario", "scrivi una mail a Mario", "aggiungi un promemoria", "come stai", "apri Chrome", "chiudi la finestra", "metti la musica", "quanto fa 12 per 3", "fai uno screenshot", "cancella tutto", "qual è la capitale della Francia" })
                says(other, true, "-");
            says("aggiungi una riga", false, "-");
        }
    }
}
