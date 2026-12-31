using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LucyAI.Apps.Pdf
{
    // A small document, written by hand, for pictures and tests.
    internal static class PdfSample
    {
        internal static byte[] Make()
        {
            return Make(Lang.English ? new[] {
                new[] { "Rental agreement", "1. The flat is in Via Verdi 12, second floor.", "2. The rent is 650 euros a month, due by the 5th.", "3. The deposit is two months of rent.", "4. The contract lasts four years and then renews.", "", "Date and signatures" },
                new[] { "Notes", "The tenant pays water and electricity.", "The rent changes once a year with inflation." }
            } : new[] {
                new[] { "Contratto di affitto", "1. L'appartamento è in via Verdi 12, al secondo piano.", "2. Il canone è di 650 euro al mese, da pagare entro il giorno 5.", "3. Il deposito è pari a due mesi di canone.", "4. Il contratto dura quattro anni e poi si rinnova.", "", "Data e firme" },
                new[] { "Note", "L'inquilino paga acqua e luce.", "Il canone cambia una volta l'anno con l'inflazione." }
            });
        }

        // The first line of each page is its title.
        internal static byte[] Make(IList<string[]> pages)
        {
            var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Count " + pages.Count + " /Kids [" + String.Join(" ", Enumerable.Range(0, pages.Count).Select(i => 4 + 2 * i + " 0 R")) + "] >>",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>" };
            foreach (var lines in pages)
            {
                var text = new StringBuilder("BT 72 760 Td 24 TL /F 22 Tf\n");
                for (int i = 0; i < lines.Length; i++)
                    text.Append(i == 1 ? "0 -20 Td /F 12 Tf\n" : "").Append("(").Append(lines[i].Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*\n");
                text.Append("ET");
                objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F 3 0 R >> >> /Contents " + (objects.Count + 2) + " 0 R >>");
                objects.Add("<< /Length " + text.Length + " >>\nstream\n" + text + "\nendstream");
            }
            var pdf = new StringBuilder("%PDF-1.4\n");
            var places = new List<int>();
            for (int i = 0; i < objects.Count; i++) { places.Add(pdf.Length); pdf.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n"); }
            int table = pdf.Length;
            pdf.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
            foreach (int place in places) pdf.Append(place.ToString("0000000000")).Append(" 00000 n \n");
            pdf.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(table).Append("\n%%EOF\n");
            return Encoding.GetEncoding(28591).GetBytes(pdf.ToString()); // One byte for each character: the places above hold.
        }
    }
}
