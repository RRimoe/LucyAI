using System;
using System.Collections.Generic;
using System.IO;

namespace LucyAI.Apps.Pdf
{
    // 1.12: reads PDF files. It never changes them.
    internal sealed class PdfProgram : MiniProgram
    {
        internal override string Id { get { return "pdf"; } }
        internal override string Name { get { return "PDF"; } }
        internal override string[] Words { get { return new[] { "pdf", "lettore pdf", "visualizzatore pdf", "pdf viewer", "pdf reader" }; } }
        internal override string About { get { return "PDF files: open, read, search the text, print"; } }
        internal override string[] Extensions { get { return new[] { ".pdf" }; } }
        internal override MiniAction[] Actions { get { return All; } }
        internal override string[] Examples
        {
            get
            {
                return new[] { Lang.T("Apri il PDF contratto", "Open the PDF contract"), Lang.T("Vai a pagina 3", "Go to page 3"),
                    Lang.T("Quanto è il canone nel documento?", "How much is the rent in the document?") };
            }
        }

        private static readonly MiniAction[] All = {
            new MiniAction { Id = MiniApps.OpenFile, It = "Apre un PDF", En = "Open a PDF file by its name", Risk = MiniRisk.Read, Opens = true, Params = new[] {
                new MiniParam { Name = "path", About = "the full path, or the name of the file as the user said it", Required = true } } },
            new MiniAction { Id = "choose_file", It = "Fa scegliere un PDF", En = "Let the user pick a PDF file from a list", Risk = MiniRisk.Read, Opens = true },
            new MiniAction { Id = "go_to_page", It = "Va a una pagina", En = "Go to a page by its number", Risk = MiniRisk.Read, Params = new[] {
                new MiniParam { Name = "page", About = "page number, from 1", Kind = MiniKind.Integer, Required = true } } },
            new MiniAction { Id = "turn_page", It = "Gira pagina", En = "Go to the next, previous, first or last page", Risk = MiniRisk.Read, Params = new[] {
                new MiniParam { Name = "where", About = "which page", Choices = new[] { "next", "previous", "first", "last" }, Required = true } } },
            new MiniAction { Id = "find_text", It = "Cerca una parola", En = "Find a word or phrase in the PDF and highlight it", Risk = MiniRisk.Read, Params = new[] {
                new MiniParam { Name = "text", About = "the words to find, as written in the document", Required = true } } },
            new MiniAction { Id = "next_result", It = "Va al prossimo risultato", En = "Go to the next result of the search", Risk = MiniRisk.Read, Params = new[] {
                new MiniParam { Name = "back", About = "true for the previous result", Kind = MiniKind.Flag } } },
            new MiniAction { Id = "ask_document", It = "Risponde sul documento", En = "Answer a question about what the PDF says", Risk = MiniRisk.Read, Params = new[] {
                new MiniParam { Name = "question", About = "the user's question", Required = true } } },
            new MiniAction { Id = "read_page", It = "Legge una pagina", En = "Read the text of a page aloud", Risk = MiniRisk.Read, Params = new[] {
                new MiniParam { Name = "page", About = "page number; leave out for the page on screen", Kind = MiniKind.Integer } } },
            new MiniAction { Id = "zoom", It = "Cambia lo zoom", En = "Make the page bigger or smaller", Risk = MiniRisk.Read, Params = new[] {
                new MiniParam { Name = "how", About = "bigger, smaller, as wide as the window, or the whole page", Choices = new[] { "in", "out", "width", "page" } },
                new MiniParam { Name = "percent", About = "or an exact zoom, such as 150", Kind = MiniKind.Integer } } },
            // The clipboard is the user's: not in Observe.
            new MiniAction { Id = "copy_text", It = "Copia il testo", En = "Copy text of the PDF to the clipboard", Params = new[] {
                new MiniParam { Name = "what", About = "the selected text, the page on screen or the whole document", Choices = new[] { "selection", "page", "document" }, Required = true } } },
            // Only opens the Windows print window: the user presses Print there, so no other yes is needed.
            new MiniAction { Id = "print", It = "Apre la stampa", En = "Open the print window for the PDF" },
        };

        // The file on screen, for the other programs. Only from the saved map: nothing is opened.
        internal override IList<MiniShared> Share(IDictionary<string, object> saved)
        {
            string path = MiniJson.Str(saved, "path");
            try { if (!String.IsNullOrEmpty(path)) return new[] { new MiniShared { Part = "main", Kind = MiniKind.File, Name = Path.GetFileName(path), Value = path } }; }
            catch (ArgumentException) { }
            return new MiniShared[0];
        }

        internal override MiniCommand Read(string text, bool open) { return PdfWords.Read(text, open); }
        internal override MiniView Create(IMiniHost host) { return new PdfView(host); }
    }
}
