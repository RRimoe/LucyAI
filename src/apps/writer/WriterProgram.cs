using System.Collections.Generic;
using Map = System.Collections.Generic.IDictionary<string, object>;

namespace LucyAI.Apps.Writer
{
    // 1.12: Lucy's word processor. Opens and saves .docx without losing what it cannot edit (Docx.cs).
    internal sealed class WriterProgram : MiniProgram
    {
        internal override string Id { get { return "writer"; } }
        internal override string Name { get { return Lang.T("Documento", "Document"); } }
        internal override string[] Words { get { return new[] { "documento", "testo", "lettera", "document", "letter" }; } }
        internal override string About { get { return "written documents: letters, notes, reports"; } }
        internal override string[] Extensions { get { return new[] { ".docx", ".txt" }; } }
        internal override bool Documents { get { return true; } }
        internal override string[] Examples
        {
            get
            {
                return Lang.English ? new[] { "write a letter to the landlord about the broken boiler", "make the title bold", "rewrite the second paragraph more formally" } :
                    new[] { "scrivi una lettera al condominio per il cancello rotto", "metti in grassetto il titolo", "riscrivi il secondo paragrafo più formale" };
            }
        }

        private static readonly MiniParam Where = new MiniParam { Name = "where", About = "Which part: selection, all, title, first, last, a paragraph number, or some words of the text. Empty: the selection" };

        private static MiniParam P(string name, string about, string kind = MiniKind.Text, bool required = false, params string[] choices)
        {
            return new MiniParam { Name = name, About = about, Kind = kind, Required = required, Choices = choices.Length > 0 ? choices : null };
        }

        private static MiniAction A(string id, string it, string en, params MiniParam[] values) { return new MiniAction { Id = id, It = it, En = en, Params = values }; }

        private static readonly MiniAction[] All = {
            new MiniAction { Id = "write", Opens = true, It = "Scrive un nuovo documento", En = "Write a new document: a letter, a report, an article",
                Params = new[] { P("text", "The whole text. Lines starting with # are headings, with - list items", MiniKind.Prose, true) } },
            new MiniAction { Id = "new_document", Opens = true, It = "Apre un documento vuoto", En = "Start an empty document" },
            new MiniAction { Id = MiniApps.OpenFile, Opens = true, Risk = MiniRisk.Read, It = "Apre un file Word o di testo", En = "Open a Word or text file", Params = new[] { P("path", "The file", required: true) } },
            A("add_text", "Aggiunge testo al documento", "Add new text or a new paragraph to the document", P("text", "The text to add", MiniKind.Prose, true),
                P("where", "end or start of the document, or here for the cursor", MiniKind.Text, false, "end", "start", "here")),
            A("rewrite", "Riscrive, corregge, accorcia o traduce il testo", "Rewrite, correct, shorten, translate or change the tone of the text",
                P("how", "What to change, such as: more formal, shorter, fix the mistakes, in English", required: true), Where),
            A("replace_words", "Sostituisce una parola o una frase", "Replace a word or phrase with another everywhere", P("find", "The words now in the text", required: true), P("with", "The new words", required: true)),
            A("set_title", "Mette o cambia il titolo", "Set the title of the document", P("title", "The title", required: true)),
            A("style", "Grassetto, corsivo, sottolineato, barrato", "Make text bold, italic, underlined or struck through",
                P("style", "The style", MiniKind.Text, true, "bold", "italic", "underline", "strike", "plain"), Where, P("off", "true to remove it", MiniKind.Flag)),
            A("heading", "Trasforma un paragrafo in titolo o in testo normale", "Turn a paragraph into a title, a heading or normal text",
                P("level", "The kind", MiniKind.Text, true, "title", "heading1", "heading2", "heading3", "quote", "normal"), Where),
            A("list", "Crea o toglie un elenco", "Turn paragraphs into a bulleted or numbered list, or remove the list", P("kind", "The list", MiniKind.Text, true, "bullets", "numbers", "none"), Where),
            A("align", "Allinea il testo", "Align text left, center, right or justified", P("side", "The side", MiniKind.Text, true, "left", "center", "right", "justify"), Where),
            A("look", "Cambia carattere, dimensione, colore o evidenziazione", "Change the font, size, colour or highlight of text", P("font", "Font name"), P("size", "Size in points", MiniKind.Number),
                P("color", "Text colour", MiniKind.Text, false, "black", "red", "blue", "green", "orange", "purple", "grey"), P("highlight", "Highlight colour", MiniKind.Text, false, "yellow", "green", "cyan", "none"), Where),
            A("insert_table", "Inserisce una tabella, vuota o già fatta nel foglio", "Insert a table in the document, one already made elsewhere or an empty one",
                new MiniParam { Name = "table", About = "Name of a table that already exists", Kind = MiniKind.Shared, Of = MiniKind.Rows }, P("rows", "Rows of an empty table", MiniKind.Integer), P("columns", "Columns of an empty table", MiniKind.Integer)),
            A("refresh_table", "Aggiorna le tabelle prese da un altro programma", "Update the tables that came from another program to their current values"),
            A("remove_text", "Toglie un paragrafo o la selezione", "Remove a paragraph or the selected text", new MiniParam { Name = "where", About = Where.About, Required = true }),
            A(MiniApps.Undo, "Annulla l’ultima modifica", "Undo the last change"),
            A("redo", "Ripete la modifica annullata", "Redo the change that was undone"),
            new MiniAction { Id = "count_words", Risk = MiniRisk.Read, It = "Conta le parole", En = "Count the words of the document" },
            new MiniAction { Id = "save_file", Risk = MiniRisk.Outside, It = "Salva il documento come file Word", En = "Save the document as a Word file",
                Params = new[] { P("name", "File name, if the user gave one"), P("folder", "desktop, documents or downloads", MiniKind.Text, false, "desktop", "documents", "downloads") } },
            new MiniAction { Id = "print", Risk = MiniRisk.Outside, It = "Apre la stampa", En = "Print the document" }
        };

        internal override MiniAction[] Actions { get { return All; } }
        internal override MiniCommand Read(string text, bool open) { return WriterWords.Parse(text, open); }

        // The view keeps the plain text beside the file, so nothing has to be opened to offer it.
        internal override IList<MiniShared> Share(Map saved)
        {
            var offered = new List<MiniShared>();
            string text = MiniJson.Str(saved, "text") ?? "", title = MiniJson.Str(saved, "title") ?? "", path = MiniJson.Str(saved, "path") ?? "";
            object changed;
            if (text.Trim().Length > 0) offered.Add(new MiniShared { Part = "text", Kind = MiniKind.Prose, Name = title, Value = text });
            if (path.Length > 0 && saved.TryGetValue("changed", out changed) && false.Equals(changed)) offered.Add(new MiniShared { Part = "file", Kind = MiniKind.File, Name = title, Value = path });
            return offered;
        }

        internal override MiniView Create(IMiniHost host) { return new WriterView(host); }
    }
}
