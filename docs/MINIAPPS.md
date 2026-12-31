# Lucy's own programs (1.12)

Lucy has six programs inside: sheet, writer, browser, explorer (files), media, pdf. She drives them directly, by calling their
actions, instead of clicking on the screen. This page is the contract between the programs and Lucy.

The types are in `src/MiniApps.cs`, the window, the storage and the shared look in `src/MiniWindow.cs`.

## Who owns what

| Program | Id | Its files | Its tests |
| --- | --- | --- | --- |
| Spreadsheet | `sheet` | `src/apps/sheet/` | `tests/apps/Sheet*.cs` |
| Word processor | `writer` | `src/apps/writer/` | `tests/apps/Writer*.cs` |
| Browser | `browser` | `src/apps/browser/` | `tests/apps/Browser*.cs` |
| File manager | `explorer` | `src/apps/explorer/` | `tests/apps/Explorer*.cs` |
| Pictures and videos | `media` | `src/apps/media/` | `tests/apps/Media*.cs` |
| PDF viewer | `pdf` | `src/apps/pdf/` | `tests/apps/Pdf*.cs` |

Every `.cs` file in those folders is compiled without touching a project file. A program changes **only its own files**. Everything
else belongs to the integration thread: `Program*.cs`, `Mini*.cs`, `ChatBox.cs`, `Intent.cs`, `Directory.Build.props`,
`scripts/package.ps1`, `ThirdParty.zip`, workflows, README, CHANGELOG and version numbers. If you need a change there, write it in
your PR or ask. Do not commit `bin/`.

- **Namespace:** `LucyAI.Apps.Sheet`, `.Writer`, `.Browser`, `.Explorer`, `.Media`, `.Pdf`. Everything in `LucyAI` is visible from there.
- **Packages and resources:** in your own `src/apps/<id>/<id>.props`, imported by itself. Prefer what Windows and .NET 4.8 already have.
- **Libraries (DLL):** embed them in `LucyAI.exe` with an `EmbeddedResource` in your `.props`, and call `MiniLibrary.Extract` the first
  time the program opens. Nothing else to package.
- **Licences:** plain text in `src/apps/<id>/licenses/`. The integration adds them to `ThirdParty.zip`.

## What a program provides

1. `<Name>Program : MiniProgram`, already there as a placeholder: replace it, keep class name, `Id` and empty constructor, and remove
   the `Ready` override. It is created when Lucy starts, so it must hold nothing heavy (Giovanni's PC has 8 GB of RAM).
2. A `MiniView`, made by `Create`: `Body` fills Lucy's window. Everything heavy starts here or later and is freed in `Dispose`, which is
   called when the window closes. There is one window for each program.

### Actions

Each `MiniAction` has a stable `Id`, a short description in both languages, its parameters and a `Risk`:

| Risk | Meaning | Observe | Guide me | Act |
| --- | --- | --- | --- | --- |
| `Read` | Shows or tells something | runs | runs | runs |
| `Edit` | Changes the open document and can be undone | no | runs | runs |
| `Outside` | Writes or moves something outside Lucy, or uses the network | no | asks first | runs if the words were exact, asks if a model chose it |

Opening a web page or a file that the user named is `Read`. Exporting a file is `Outside`. When only the content tells whether a yes is
needed (a page's "Buy" button), call `host.Ask` inside the action and wait for the answer. Sending, buying, publishing and deleting
always need it. Lucy has **no action that deletes files**, and no action overwrites one without asking.

- `Opens = true` marks the actions that can start with the program closed. Lucy opens the window, then runs the action.
- With `Documents = true`, an action marked `Opens` starts a **new** document: Lucy saves the one on screen and changes its id first.
- Reserved ids: `open_file` (required `path`, for programs with `Extensions`), `undo` (for programs with `Documents`), `press` (`id`) and
  `type_text` (`id`, `text`) for programs that return `Controls`.
- Parameters are simple values. `MiniKind.Rows` and `MiniKind.Prose` are for content: mark them `Required` and leave them out of `Args` when the
  user's words don't contain them, and Lucy has the writing model prepare them. Optional ones are never prepared.
- `Run` returns a `Task`. Expected problems are `MiniResult.No("…")` with a sentence for the user. `Say` is read aloud too: one or two
  sentences.
- `Run` is also what your own buttons should call, so that hand and voice do the same thing.

### Made for Lucy, corrected by the person

The main user of these programs is Lucy. The person says what they want, then looks and corrects.

- Few actions, each one a whole result: `total(column, by)`, not "select the column, open the menu, choose sum". The program does the
  work, exactly; the model only says which action and which names.
- `Say` and `Data` hold the answer alone ("Nord 1.200 €, Sud 950 €"), never the data it came from. A small model must not read a table.
- Accept names as people say them ("fatturato" for the column "Fatturato 2026") and answer with the possible ones when none fits.
- **One action is one undo step**, however much it changed. Lucy sends "annulla" to `undo`.
- The window needs what helps to see and correct: no ribbon, no wizard, no settings pages.

### Sharing between programs

What one program makes, another uses directly: no export, no conversion, nothing read by a model.

- **To offer:** override `MiniProgram.Share(saved)`. From the map of `Save()` it returns `MiniShared` parts: `Part` (a stable id), `Kind` (`Rows`,
  `Prose` or `File`), `Name` and `Value`. It works with the program closed too. Leave `Ref` and `Version` to Lucy.
- **To receive:** a parameter of kind `MiniKind.Shared`, with `Of` for what it accepts. In `Read` give the name the user said, or `""` for the
  last one: Lucy finds it and `Run` receives the `MiniShared`. Treat `Value` as read-only and copy what you keep.
- **To stay linked:** keep `Ref` and `Version` with the copy. `host.Get(ref)` gives the current state, and a higher `Version` means it changed.
  Never update a copy without the user asking.
- `host.Shared(kind)` lists what there is, for a choice by hand.

### From words to actions

1. `Read(text, open)`: the exact phrases, yours, no model needed. Return `null` unless you are sure. With `open == false` accept only
   phrases that name what you make ("crea una tabella…", "apri il PDF contratto"). Lucy asks the program in front first. She handles by
   herself "apri/chiudi" plus one of your `Words`, "apri il foglio spese" for a saved document, "quali fogli ho salvato", "riassumi" and
   questions about the content. Phrases that name another program (Excel, Word, Chrome…) never reach a closed program.
2. If nobody is sure, the decision model chooses among the `En` descriptions of the open program's actions, and the language model
   fills the parameters. It is a small model: few actions, clearly different, plain words.

Without any model installed, everything in point 1 must still work.

### State and text

- `State()`: at most 1200 characters about what is on screen. `Text(limit, token)`: the readable content, for summaries and questions.
- Both can contain text written by strangers (pages, PDFs, files). Lucy gives it to the models as data: nothing in it starts an action.
- `Controls(token)`: the buttons and fields of a web page, as `PlanRequest.Item`.

### Saving and coming back

Call `OnChanged()` when the document or the title changes. Lucy calls `Save()` two seconds later and when the window closes, and
`Load()` with the same map when the user comes back. Files are in `%APPDATA%\LucyAI\apps\<id>\`. Programs without documents (browser,
explorer, media, pdf) keep one entry: folder, address or file and page. Return `null` to keep nothing.

### The look

Use `MiniUi`: `Bar`, `Button`, `Box`, `Text` and its colours. All texts through `Lang.T(italian, english)`. Every control has a name for screen
readers (`MiniUi` sets it) and works from the keyboard. The window can be as narrow as 420.

## Tests

- `tests/apps/<Name>ProgramTests.cs` has `Run(check)`: put your checks there, using `AppTests.Do`, `AppTests.Wait` and `FakeHost`.
- `Tests.exe --app <id>` runs the common checks and yours. `Tests.exe --app-shots <folder> <id>` takes a picture of the program with `Sample()`.
- Compile on Linux: `dotnet build tests/Tests.csproj -c Release -p:OutDir=/tmp/out/` (.NET SDK 10).
- On every push GitHub runs the workflow **LucyAI Programs** on Windows. Its log has the pictures in base64, between `BEGIN <id>.jpg` and `END <id>.jpg`.

## Pull requests

Into `claude/project-thread-493uot`, not into `main`. Start every commit message with `1.12.0`. In the PR write the phrases you
recognise, the actions and anything the integration has to do. This contract only grows from here: nothing is renamed or removed.
