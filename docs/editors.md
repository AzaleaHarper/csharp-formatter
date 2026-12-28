# csf in an editor

`csf --stdin <path>` formats one buffer, C#, a Razor view or a project file by the path's extension. The editor writes the buffer's text to
csf's standard input and names the file the buffer holds; csf writes the
formatted text to standard output. When it cannot format the text it exits with
2, writes nothing to standard output and says why on standard error, so the
editor keeps the buffer ([the contract](../README.md#editor-integration)).

Zed, and Visual Studio Code with an extension, can use a program as their
formatter, so they run that command. Rider and Visual Studio can only run a
program on a file; there the command is `csf <file>`, which rewrites the saved
file.

Each section has a set-up to copy, for a key and for every save. Which of the
two you use is your choice. Read
[Before you turn on format on save](#before-you-turn-on-format-on-save) first:
csf changes code, not only its layout.

The install scripts put csf at `~/.local/bin/csf` (Linux, macOS) and at
`%LOCALAPPDATA%\csf\bin\csf.exe` (Windows). Where a set-up says "the full path
of csf", that is the file meant.

## What was tried, and what was not

No editor was opened to write this page, so every section is marked **the
command tried, the editor not**:

- **Tried** (25 December 2026, csf built from `main`, on Linux): the command
  each set-up makes its editor run, started the way that editor starts it. The
  two tables below have the results.
- **Not tried:** the editor's side. It is taken from the editor's own
  documentation, and from its source where the documentation says nothing.
  Each section names the pages and the version they describe.
- **Windows and macOS:** nothing was tried by hand. The release workflow gives
  each of the three released binaries a buffer on standard input the way an
  editor does, before every release and every Monday
  (`scripts/test-stdin.ps1`: the bytes that go in and the bytes that come out,
  with text outside ASCII, a byte order mark, CRLF line endings, a path with a
  space and a refusal, and that the answer ends when csf exits; on Windows
  also without a console window and through `cmd`, on Linux and macOS also
  under a Latin-1 locale).

`csf --stdin <path>`, as Zed and Visual Studio Code run it:

| What the editor sends | What csf answers |
|---|---|
| a buffer that differs from the file on disk | the formatted buffer; the file is neither read nor written |
| a path with a space | the same. Through a shell the path needs quotes; without them csf exits with 3 (`--stdin takes exactly one path`) |
| a buffer with CRLF line endings | CRLF on every line |
| a buffer that starts with a byte order mark | the text without the mark |
| text outside ASCII (characters of two, three and four bytes in UTF-8) | the same bytes, also under a locale that is not UTF-8. **Not with v0.2.0 or earlier**: see below |
| a file outside any project | formatted without a project, as `--no-workspace` would |
| a file not yet on disk, an unsaved buffer (Zed names it `Untitled`) | formatted; no file is created |
| an already formatted buffer | exit 0 and the text as it came |
| a buffer with a syntax error | exit 2, nothing on standard output, `error: <path>: parse error: …` on standard error |
| a buffer that mixes CRLF and LF | exit 0, the text as it came, a warning on standard error |
| three buffers at the same moment | all three formatted; one that finds the background server busy formats in its own process and says so in one line on standard error |

**Text outside ASCII needs a version after v0.2.0.** csf reads the buffer as
UTF-8. Up to v0.2.0 it wrote the answer in the console's encoding: under a
Latin-1 locale on Linux the v0.2.0 binary answered `café → 日本` with the bytes
of `caf\xE9 ? ??`, one byte that is not UTF-8 and question marks for the rest,
with exit 0 (tried). On Windows the console's code page plays the locale's part
(not tried). An editor would refuse that answer or, worse, take the question
marks as the text. Later versions answer in UTF-8 without a byte order mark on
a pipe and into a file, whatever the console says. With v0.2.0, use these
set-ups only where the console's encoding is UTF-8: the usual case on Linux and
macOS, not the default on Windows.

**On Windows with v0.2.0, add `--no-daemon` too.** The first call starts the
background server. Up to v0.2.0 that server kept the caller's output open on
Windows, so an editor that reads the answer to its end waited for as long as
the server lived (found by the release test on a build from `main`; v0.2.0
starts its server the same way and was not tried). Later versions keep the
caller's streams from the server.

`csf <file>`, as Rider and Visual Studio run it:

| The file | What csf does |
|---|---|
| a path with a space, in quotes | rewrites the file and prints `formatted: <path>`; prints nothing when the file was already formatted |
| the full path, started from another folder | the same: the project is found from the file, not from the folder csf starts in |
| a CRLF file | stays CRLF |
| a file with a syntax error | exit 2, the file untouched |

**How long it takes** (a small project on a Linux machine busy with other
work; the lower figures are from a quieter hour):

| Call | Seconds |
|---|---|
| a buffer or a file through the running background server | 0.1 to 0.4 |
| the first call, which starts the server | 1.5 to 2.6 |
| in csf's own process (`--no-daemon`) | 1.2 to 2.2 |
| in csf's own process without projects (`--no-daemon --no-workspace`) | 0.6 to 1.1 |

The first call in a solution also loads its projects, which takes longer the
larger the solution is; `csf daemon --add-workspace <folder>` does that ahead
of the first save ([The background server](../README.md#the-background-server)).

## Before you turn on format on save

csf rewrites code as well as laying it out
([Rules and configuration](../README.md#rules-and-configuration)). Run on every
save, two of its rewrites can surprise you. Both were tried.

**A private member that nothing uses yet is removed.** In a project the rule
[`unused_private_member`](../README.md#unused_private_member) is on. Write a
private helper, save before anything calls it, and it is gone: an uncalled
private method and an unused private field were both removed from the buffer.
The editor's undo brings them back. To keep them, choose one:

- For the repository, in `.editorconfig`: `csf_rule_unused_private_member =
  false`. Every run then keeps them, the pre-commit hook's and CI's as well.
- For the editor alone: add `--no-workspace` to the command
  (`csf --no-workspace --stdin <path>`, or `csf --no-workspace <file>`). csf
  then formats without the project, so nothing is removed for being unused.
  The price: where the layout depends on a type, csf goes by the name instead,
  and a few files come out differently from a full run (18 of the 679 files of
  csf's own source). The pre-commit hook changes those back, and `csf --check`
  reports them.

**`csf <file>` can rewrite other files.** The parameter reorder sorts a
method's parameters and rewrites the calls to it wherever they are: formatting
one file rewrote the call in a second file, reported as `rewrote caller:
<path>`. A run from the command line does the same, but on save it changes
files you may have open. This concerns the set-ups for Rider and Visual Studio
only: `csf --stdin` writes no file and leaves that reorder to the next full
run. For those two, either accept it, or set `csf_reorder_parameters = false`
in the root `.editorconfig`
([Choosing rewrites per repository](../README.md#choosing-rewrites-per-repository)),
or add `--no-workspace` as above; each of the two left the second file alone.
The value `internal` is not enough here: it keeps the signatures other
repositories can call and still sorts the rest, with their callers.

Format on save and the [pre-commit hook](../README.md#the-pre-commit-hook) do
not replace each other: the hook formats what is committed, whatever the editor
did.

## Zed

*The command tried, the editor not.* From Zed's documentation
([all settings](https://zed.dev/docs/reference/all-settings),
[C#](https://zed.dev/docs/languages/csharp),
[remote development](https://zed.dev/docs/remote-development)) as read on 25
December 2026, and the source of Zed 1.33.0, the stable release that day.

In `settings.json` (your own, or the project's `.zed/settings.json`):

```json
{
  "languages": {
    "CSharp": {
      "formatter": {
        "external": {
          "command": "csf",
          "arguments": ["--stdin", "{buffer_path}"]
        }
      },
      "format_on_save": "on"
    }
  }
}
```

- **On a key:** leave `format_on_save` out (for C# Zed's default is `"off"`)
  and run the action `editor: format`. Its keys in Zed's default key bindings:
  `ctrl-shift-i` on Linux, `cmd-shift-i` on macOS, `shift-alt-f` on Windows.
- **On every save:** `"format_on_save": "on"`, as shown.
- If `csf` is not on the `PATH` Zed sees, give `command` the full path of csf.
- **Razor views (`.cshtml`):** they need an entry of their own beside
  `"CSharp"`, under the name of the language Zed shows for such a file, with the
  same `formatter`. Not tried.
- **A remote project (SSH):** the documentation puts "which formatter to use"
  among the project's settings, so the snippet belongs in the project's
  `.zed/settings.json`; Zed's source sends the format request to the remote
  machine, so `command` is csf's path there, and csf must be installed there.

What Zed does with the command, read in its source
(`crates/project/src/lsp_store.rs`, `format_via_external_command`): it starts
csf in the project's root folder, puts the buffer's full path in place of
`{buffer_path}` (`Untitled` for a buffer never saved) and writes the buffer to
standard input. A non-zero exit is reported as an error and the buffer stays as
it is; an empty answer also leaves the buffer as it is; the answer must be
valid UTF-8.

**A file with CRLF line endings becomes LF.** Read in the same source
(`crates/language/src/buffer.rs`), not tried: Zed hands a formatter the text
with LF line endings whatever the file has, and takes the buffer's line ending
from the answer. csf answers what it was given, LF. If your files are CRLF,
format them with `csf <file>` or the pre-commit hook instead, which keep CRLF.

## Visual Studio Code

*The command tried, the editor not.* From the documentation of Visual Studio
Code 1.151 (December 2026:
[formatting](https://code.visualstudio.com/docs/editing/codebasics#_formatting),
[key bindings](https://code.visualstudio.com/docs/configure/keybindings),
[settings](https://code.visualstudio.com/docs/configure/settings)). Visual
Studio Code takes a formatter only from an extension. The one used here,
[Custom Local Formatters](https://marketplace.visualstudio.com/items?itemName=jkillian.custom-local-formatters)
0.4.0, runs a command with the document on standard input; what it does is read
from its [source](https://github.com/JKillian/vscode-custom-local-formatters).

Install the extension, then in `settings.json` (your own, or the workspace's):

```json
{
  "customLocalFormatters.formatters": [
    {
      "command": "csf --stdin \"${file}\"",
      "languages": ["csharp"]
    }
  ],
  "[csharp]": {
    "editor.defaultFormatter": "jkillian.custom-local-formatters",
    "editor.formatOnSave": true
  }
}
```

- **On a key:** leave `editor.formatOnSave` out (it is off by default) and run
  **Format Document**: `Shift+Alt+F` on Windows, `⇧⌥F` on macOS,
  `Ctrl+Shift+I` on Linux.
- **On every save:** `"editor.formatOnSave": true`, as shown.
- `editor.defaultFormatter` picks this formatter when another extension
  formats C# too.
- The quotes around `${file}` are needed: the extension puts the path into the
  command as it is and runs the command through a shell.
- **Razor views (`.cshtml`):** add their language to `"languages"` and give it a
  block like `"[csharp]"`; the C# extension names it `aspnetcorerazor`. Not tried.
- Do not use **Format Selection**: the extension would send csf the selected
  text alone, and csf formats whole files.

What the extension does, read in its source (`extension.ts`): it starts the
command in the workspace folder with the document's text on standard input and
reads the answer as UTF-8. A non-zero exit shows "Formatter failed" with a
"Show output" button and changes nothing; an empty answer changes nothing;
what csf writes to standard error on success goes to the "Custom Local
Formatters" output. Its README says it stays disabled until the workspace is
trusted.

## Rider

*The command tried, the editor not.* From the JetBrains Rider 2026.3 help:
[External Tools](https://www.jetbrains.com/help/rider/Settings_Tools_External_Tools.html),
[External tools](https://www.jetbrains.com/help/rider/Configuring_Third-Party_Tools.html)
(the how-to),
[File Watchers](https://www.jetbrains.com/help/rider/Using_File_Watchers.html)
and
[Keyboard shortcuts](https://www.jetbrains.com/help/rider/Configuring_Keyboard_and_Mouse_Shortcuts.html).
Rider runs csf on the saved file; see
[`csf <file>` can rewrite other files](#before-you-turn-on-format-on-save).

**On a key: an external tool.** Settings (`Ctrl+Alt+S`) > Tools > External
Tools > Add:

| Field | Value |
|---|---|
| Name | `csf` |
| Program | the full path of csf |
| Arguments | `"$FilePath$"` |
| Working directory | `$FileDir$` |
| Synchronize files after execution | on, so Rider loads what csf wrote |

Then Settings > Keymap: find `csf` under the External Tools node and add a
keyboard shortcut. The tool formats the file on disk, so save before you press
the key; whether Rider saves by itself before it runs a tool is not in the
pages above and was not tried.

**On every save: a File Watcher.** It needs the File Watchers plugin (Settings
> Plugins). Settings > Tools > File Watchers > Add > Custom:

| Field | Value |
|---|---|
| Name | `csf` |
| File type | the C# file type |
| Scope | Open Files |
| Program | the full path of csf |
| Arguments | `"$FilePath$"` |
| Output paths to refresh | `$FilePath$` |
| Create output file from stdout | off: csf writes the file itself, and what it prints is a message, not the source |
| Working directory | `$FileDir$` (the default) |
| Auto-save edited files to trigger the watcher | off: the watcher then starts on save, or when Rider loses the focus, not on every change |
| Trigger the watcher on external changes | off: a change of branch does not format every file it touches |
| Trigger watcher regardless of syntax errors | off: a file Rider cannot parse is not sent to csf, which would refuse it |
| Show console | On error: the console opens when the exit code is not 0 |

For Razor views (`.cshtml`) add a second watcher, the same but for its file type.
Not tried.

The help also names Settings > Tools > Actions on Save > File Watcher, to run
the watchers when changes are saved.

What Rider does when csf exits with 2 (a file it refuses) was not tried. The
help says the console opens on a non-zero exit code with the setting above, and
also: "If an error occurs while a File Watcher is running, the File Watcher is
automatically disabled. To restore the status, enable the File Watcher
manually." csf itself leaves the file untouched in that case.

## Visual Studio

*The command tried, the editor not.* From Microsoft's pages for the current
Visual Studio (version 18):
[Manage external tools](https://learn.microsoft.com/en-us/visualstudio/ide/managing-external-tools)
(updated 30 October 2025),
[Output window](https://learn.microsoft.com/en-us/visualstudio/ide/output-window)
(11 June 2026),
[Identify and customize keyboard shortcuts](https://learn.microsoft.com/en-us/visualstudio/ide/identifying-and-customizing-keyboard-shortcuts-in-visual-studio)
(3 June 2026) and
[Code style preferences and code cleanup](https://learn.microsoft.com/en-us/visualstudio/ide/code-styles-and-code-cleanup)
(6 January 2026). Visual Studio runs csf on the saved file; see
[`csf <file>` can rewrite other files](#before-you-turn-on-format-on-save).

**On a key: an external tool.** Tools > External Tools > Add:

| Field | Value |
|---|---|
| Title | `csf` |
| Command | the full path of `csf.exe` |
| Arguments | `"$(ItemPath)"` |
| Use Output Window | on, so what csf says is shown in the Output window |

Then Tools > Options > Environment > Keyboard: type `Tools.ExternalCommand`
into "Show commands containing", choose the command that belongs to the tool
and assign a shortcut. Microsoft's pages describe the dialog but do not name
that command: the name, and that its number is the tool's place in the list of
external tools, are from an answer on Microsoft Q&A, and none of it was tried.

The tool formats the file on disk: save, then press the key. Visual Studio
then finds the file changed on disk; what it does about that is set under Tools
> Options > Environment > Documents ("Detect when file is changed outside the
environment"), described on Microsoft's page for Visual Studio 2019 and not
found for the current version.

**On every save:** the pages above describe no setting that runs an outside
program when a file is saved. The one thing they describe for a save, "Run
Code Cleanup profile on save", applies Visual Studio's own code style fixes,
not csf. Format on save in Visual Studio would need an extension; none was
tried for this page.
