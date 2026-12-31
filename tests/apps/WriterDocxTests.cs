using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using LucyAI.Apps.Writer;

namespace LucyAI
{
    // The word processor without a window: the file, the words and the phrases.
    internal static class WriterDocxTests
    {
        private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        internal static void Run(Action<bool, string> check)
        {
            bool english = Lang.English;
            try { Lang.English = false; Files(check); Texts(check); Phrases(check); }
            finally { Lang.English = english; }
        }

        internal static byte[] With(byte[] docx, string name, string content)
        {
            using (var to = new MemoryStream())
            {
                to.Write(docx, 0, docx.Length);
                using (var zip = new ZipArchive(to, ZipArchiveMode.Update, true))
                {
                    var old = zip.GetEntry(name);
                    if (old != null) old.Delete();
                    using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) writer.Write(content);
                }
                return to.ToArray();
            }
        }

        internal static string Part(byte[] docx, string name)
        {
            using (var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read))
            {
                var entry = zip.GetEntry(name);
                if (entry == null) return null;
                using (var reader = new StreamReader(entry.Open())) return reader.ReadToEnd();
            }
        }

        // What a real document holds and this editor does not edit.
        internal const string Rich =
            "<w:p w:rsidR=\"00AA\"><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:bookmarkStart w:id=\"1\" w:name=\"inizio\"/><w:r><w:t>Contratto</w:t></w:r><w:bookmarkEnd w:id=\"1\"/></w:p>" +
            "<w:p><w:pPr><w:spacing w:after=\"40\"/></w:pPr><w:commentRangeStart w:id=\"7\"/><w:r><w:rPr><w:smallCaps/><w:b/></w:rPr><w:t xml:space=\"preserve\">Il signor </w:t></w:r><w:commentRangeEnd w:id=\"7\"/><w:r><w:commentReference w:id=\"7\"/></w:r>" +
            "<w:r><w:rPr><w:lang w:val=\"it-IT\"/></w:rPr><w:t>Rossi abita a Roma</w:t></w:r><w:r><w:footnoteReference w:id=\"2\"/></w:r><w:r><w:t>.</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t xml:space=\"preserve\">Data: </w:t></w:r><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText>DATE</w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>1/1/2027</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r><w:r><w:t xml:space=\"preserve\"> fine</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>Testo </w:t></w:r><w:ins w:id=\"3\" w:author=\"Anna\"><w:r><w:t>aggiunto</w:t></w:r></w:ins></w:p>" +
            "<w:tbl><w:tblPr><w:tblStyle w:val=\"Griglia\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"3000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:trPr><w:tblHeader/></w:trPr><w:tc><w:tcPr><w:shd w:val=\"clear\" w:fill=\"DDDDDD\"/></w:tcPr><w:p><w:r><w:t>Voce</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Euro</w:t></w:r></w:p></w:tc></w:tr></w:tbl>" +
            "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:vMerge w:val=\"restart\"/></w:tcPr><w:p><w:r><w:t>Unita</w:t></w:r></w:p></w:tc></w:tr></w:tbl>" +
            "<w:p><w:pPr><w:sectPr><w:pgSz w:w=\"16838\" w:h=\"11906\"/></w:sectPr></w:pPr><w:r><w:t>Fine sezione</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>Ultimo</w:t></w:r></w:p><w:sectPr><w:headerReference w:type=\"default\" r:id=\"rId9\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"/><w:pgSz w:w=\"11906\" w:h=\"16838\"/></w:sectPr>";

        internal static byte[] Make(string body)
        {
            return With(DocxBlank.Create(), "word/document.xml", "<w:document xmlns:w=\"" + W.NamespaceName + "\"><w:body>" + body + "</w:body></w:document>");
        }

        private static XElement Body(byte[] docx) { return XDocument.Parse(Part(docx, "word/document.xml"), LoadOptions.PreserveWhitespace).Root.Element(W + "body"); }
        private static bool Same(byte[] a, byte[] b) { return XNode.DeepEquals(Body(a), Body(b)); }

        private static void Files(Action<bool, string> check)
        {
            var original = Make(Rich);
            var doc = Docx.Open(original);
            check(Same(original, doc.Save(doc.Blocks)), "writer: a file nobody touched is written back the same");
            check(doc.Save(doc.Blocks).SequenceEqual(doc.Save(doc.Blocks)), "writer: saving twice gives the same file");
            check(doc.Blocks.Count(b => b is DocLocked) == 2 && doc.Blocks.Count(b => b is DocTable) == 1 && doc.Missing(doc.Blocks).Count == 0, "writer: tracked changes and merged cells are locked, a plain table is not");

            doc = Docx.Open(original);
            var para = (DocPara)doc.Blocks[1];
            check(WriterText.Replace(para, "Rossi", "Bianchi") == 1, "writer: a word is replaced");
            var saved = Body(doc.Save(doc.Blocks));
            var p = saved.Elements(W + "p").ElementAt(1);
            check(String.Concat(p.Descendants(W + "t").Select(t => t.Value)) == "Il signor Bianchi abita a Roma." && p.Descendants(W + "smallCaps").Count() == 1 && p.Descendants(W + "footnoteReference").Count() == 1 &&
                p.Elements(W + "commentRangeStart").Count() == 1 && p.Descendants(W + "commentReference").Count() == 1 && p.Descendants(W + "lang").Any(), "writer: a changed paragraph keeps its note, comment and special looks");
            var others = Body(original).Elements().Where((e, i) => i != 1);
            check(others.Zip(saved.Elements().Where((e, i) => i != 1), (a, b) => XNode.DeepEquals(a, b)).All(same => same), "writer: the rest of the file does not change");

            // Half of the paragraph with the section break, as Enter does.
            doc = Docx.Open(original);
            var section = (DocPara)doc.Blocks[6];
            var half = new DocPara { Id = section.Id, Style = section.Style };
            half.Add(" sezione", section.Pieces[0].Format);
            var start = new DocPara { Id = section.Id, Style = section.Style };
            start.Add("Fine", section.Pieces[0].Format);
            var split = doc.Blocks.ToList();
            split[6] = start;
            split.Insert(7, half);
            saved = Body(doc.Save(split));
            check(saved.Descendants(W + "sectPr").Count() == 2 && saved.Elements(W + "p").Single(x => x.Value == " sezione").Descendants(W + "sectPr").Any(), "writer: a split paragraph keeps one section break, at its end");

            var fewer = doc.Blocks.Where((b, i) => i != 1 && i != 5 && i != 6).ToList();
            var lost = doc.Missing(fewer);
            check(lost["note"] == 1 && lost["comment"] == 1 && lost["table"] == 1 && lost["section"] == 1, "writer: what a save would lose is known");

            // New looks, lists, links and styles in a file that has none of them.
            doc = Docx.Open(With(Make("<w:p><w:r><w:t>uno</w:t></w:r></w:p>"), "word/styles.xml", "<w:styles xmlns:w=\"" + W.NamespaceName + "\"/>"));
            var made = WriterText.Paragraphs("# Titolo\nTesto **forte** e *lieve*\n- a\n  - b\n- c\n1. x\n2. y\nfine", doc.StyleFor, doc.StyleLook);
            check(made.Select(m => m.List + m.Level).SequenceEqual(new[] { "0", "0", "bullet0", "bullet1", "bullet0", "number0", "number0", "0" }), "writer: light marks become headings and lists");
            var link = doc.StyleLook("");
            link.Link = "https://example.com/a?b=1&c=2";
            link.Color = "FF0000"; link.Size = 15.5; link.Underline = true; link.Raise = 1; link.Mark = "FFFF00";
            made.Add(new DocPara { Align = "justify" }.Add("sito\tqui\nsotto \U0001F600", link));
            var bytes = doc.Save(made.Cast<DocBlock>().ToList());
            var back = Docx.Open(bytes);
            check(back.Blocks.Cast<DocPara>().Select((b, i) => b.Same(made[i])).All(same => same), "writer: looks, lists and links come back the same");
            check(((DocPara)back.Blocks[6]).Start == 2 && back.StyleName(((DocPara)back.Blocks[0]).Style) == "title", "writer: numbers and styles come back");
            check(back.Save(back.Blocks).SequenceEqual(bytes), "writer: and a second save changes nothing");

            foreach (var bad in new[] { new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0 }, new byte[] { 1, 2, 3 }, With(DocxBlank.Create(), "word/document.xml", "<!DOCTYPE a [<!ENTITY b \"c\">]><a>&b;</a>") })
            {
                bool refused = false;
                try { Docx.Open(bad); } catch (DocxException) { refused = true; }
                check(refused, "writer: a file it cannot read is refused with a reason");
            }
        }

        private static void Texts(Action<bool, string> check)
        {
            var bold = new DocFormat { Font = "Calibri", Size = 11, Bold = true };
            var thin = new DocFormat { Font = "Calibri", Size = 11 };
            var para = new DocPara().Add("Ciao ", thin).Add("Marco", bold).Add(", vieni", thin);
            para.Pieces.Add(new DocPiece { Object = "o1", Format = thin });
            WriterText.Rewrite(para, "Buongiorno Marco, vieni domani.");
            check(para.Text.Replace("\uFFFC", "") == "Buongiorno Marco, vieni domani." && para.Pieces.Count(p => p.Object == "o1") == 1 && para.Pieces.Single(p => p.Format.Bold).Text == "Marco", "writer: rewriting keeps looks and pictures");
            check(WriterText.Find("casa casale Casa", "casa").SequenceEqual(new[] { 0, 12 }), "writer: whole words only");
            check(WriterText.Answer("<<<\n«Ciao»\n>>>", "Salve") == "Ciao" && WriterText.Answer("  ", "Salve") == null && WriterText.Answer(new string('a', 900), "Salve") == null, "writer: an answer that is not a paragraph is refused");
            check(WriterText.Answer(String.Concat(Enumerable.Repeat("una frase lunga ", 40)) + "a met", String.Concat(Enumerable.Repeat("una frase lunga ", 40)) + "fine.") == null, "writer: a text cut in half is refused");
        }

        private static string Show(string text, bool open)
        {
            var c = WriterWords.Parse(text, open);
            return c == null ? "-" : c.Action + String.Concat(c.Args.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => " " + a.Key + "=" + a.Value));
        }

        private static void Phrases(Action<bool, string> check)
        {
            var closed = new Dictionary<string, string> {
                { "crea un documento", "new_document" }, { "Lucy, apri un nuovo documento", "new_document" }, { "open a blank document", "new_document" },
                { "scrivi una lettera al condominio per il cancello rotto", "write" }, { "puoi scrivere un articolo sulle api?", "write" }, { "write a short report about bees", "write" },
                { "crea un documento con scritto: Ciao a tutti", "write text=Ciao a tutti" }, { "scrivi una lettera: Caro Marco, la mail non va", "write text=Caro Marco, la mail non va" },
                { "scrivi una mail a Mario", "-" }, { "scrivi un documento in Word", "-" }, { "crea una tabella", "-" }, { "metti in grassetto", "-" }, { "annulla", "-" }, { "salva", "-" }, { "apri il documento contratto", "-" },
                { "scrivi ciao", "-" }, { "crea una cartella documenti", "-" }, { "apri Documenti", "-" } };
            foreach (var pair in closed) check(Show(pair.Key, false) == pair.Value, "writer closed: «" + pair.Key + "» gives " + Show(pair.Key, false));
            var open = new Dictionary<string, string> {
                { "metti in grassetto il titolo", "style style=bold where=title" }, { "metti in corsivo", "style style=italic" }, { "metti in grassetto la parola urgente", "style style=bold where=urgente" },
                { "togli il grassetto", "style off=True style=bold" }, { "make the title bold", "style style=bold where=title" }, { "sottolinea il secondo paragrafo", "style style=underline where=2" },
                { "evidenzia «entro aprile» in verde", "look highlight=green where=entro aprile" }, { "centra il titolo", "align side=center where=title" }, { "allinea tutto a destra", "align side=right where=all" }, { "giustifica il testo", "align side=justify where=all" },
                { "fai un elenco puntato", "list kind=bullets" }, { "trasforma il paragrafo 3 in elenco numerato", "list kind=numbers where=3" }, { "togli l'elenco", "list kind=none" },
                { "trasforma il primo paragrafo in titolo", "heading level=heading1 where=1" }, { "metti il titolo «Relazione»", "set_title title=Relazione" }, { "metti come titolo Spese di casa", "set_title title=Spese di casa" },
                { "sostituisci Rossi con Bianchi", "replace_words find=Rossi with=Bianchi" }, { "replace \"red car\" with \"blue car\"", "replace_words find=red car with=blue car" },
                { "riscrivi il secondo paragrafo più formale", "rewrite how=più formale where=2" }, { "rendilo più breve", "rewrite how=più breve" }, { "traduci tutto in inglese", "rewrite how=in inglese where=all" }, { "correggi gli errori", "rewrite how=correggi gli errori di ortografia e grammatica, senza cambiare altro" },
                { "accorcia l'ultimo paragrafo", "rewrite how=più breve where=last" }, { "make it shorter", "rewrite how=shorter where=selection" },
                { "aggiungi alla fine: Distinti saluti", "add_text text=Distinti saluti where=end" }, { "scrivi: vediamoci alle 15", "add_text text=vediamoci alle 15 where=end" }, { "aggiungi un paragrafo sui costi", "add_text" },
                { "inserisci una tabella 3x4", "insert_table columns=4 rows=3" }, { "inserisci una tabella", "insert_table" }, { "inserisci la tabella spese", "insert_table table=spese" }, { "incolla la tabella delle spese dal foglio", "insert_table table=spese" }, { "inserisci la tabella", "insert_table table=" }, { "insert the expenses table", "insert_table table=expenses" }, { "aggiorna la tabella", "refresh_table" },
                { "cancella l'ultimo paragrafo", "remove_text where=last" }, { "annulla", "undo" }, { "ripristina", "redo" }, { "quante parole ci sono?", "count_words" }, { "stampa", "print" },
                { "salva", "save_file" }, { "salva come relazione giardino", "save_file name=relazione giardino" }, { "salvalo sul desktop", "save_file folder=desktop" }, { "salva il documento in Documenti come «Prova»", "save_file folder=documents name=Prova" }, { "esporta in word", "save_file" },
                { "carattere 14", "-" }, { "metti il carattere a 14", "look size=14" }, { "usa il carattere Georgia", "look font=Georgia" }, { "colora il titolo di rosso", "look color=red where=title" },
                { "scrivi una mail a Mario", "-" }, { "che ore sono", "-" }, { "apri Chrome", "-" }, { "ciao", "-" }, { "sì", "-" }, { "cancella tutto", "-" }, { "ricordami di salvare", "-" }, { "grazie", "-" } };
            foreach (var pair in open) check(Show(pair.Key, true) == pair.Value, "writer open: «" + pair.Key + "» gives " + Show(pair.Key, true));
        }
    }
}
