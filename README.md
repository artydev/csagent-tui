# csagent-tui

🌐 **English** · [Français](README.fr.md)

A full-screen terminal interface for [CSAgent](https://github.com/artydev/CSAgent), drawn with
[Termina](https://github.com/Aaronontheweb/termina). It is a separate program that drives `csagent --api`:
CSAgent itself gains no dependency and is not modified.

![csagent-tui: an agent has just edited a file](docs/screenshot.png)

## Features

- **Several agents at once**, each in its own [tab](#tabs) with its own session
- **[Sessions](#sessions)**: list, search, open, create and delete them without leaving the program
- **[Diffs before approval](#file-changes)**: see what a tool will change in a file, then allow or refuse it
- **[Images](#images)**: send a screenshot from the clipboard to the vision model
- **[MCP servers](#mcp-servers)**: the same for every tab, or different ones for each session
- **[Messages in advance](#messages-in-advance)**: write the next ones while the agent works
- **[Alerts](#alerts)**: a sound when an agent finishes or needs you while you are elsewhere
- **Message history**, kept from one run to the next, with search
- **Mouse**: scroll, select and copy, paste, switch tabs
- **Five [themes](#themes)**, Dracula by default
- **One native executable**: no .NET to install to run it

## Download

For Windows x64, take the `win-x64` zip of the
[latest release](https://github.com/artydev/csagent-tui/releases/latest) and extract it to a folder of your choice. There
is nothing to install. The program is not signed, so Windows may show a warning the first time.

For another system, or to change the code, see [Building](#building).

## Getting started

You need [CSAgent](https://github.com/artydev/CSAgent) and a key for its model. Put `CsAgent.exe` next to
`csagent-tui.exe`, or give its path as below, then start from the folder of your project:

```powershell
$env:ALBERT_API_KEY = "your-key"
$env:CSAGENT_EXE = "C:\path\to\CsAgent.exe"   # not needed if it is next to csagent-tui or in the PATH
csagent-tui --session my_project
```

`csagent-tui` starts CSAgent in the current folder (on a free port, with a key made for the occasion) and stops it
when you quit. CSAgent's options are passed on (`--session`, `--model`, `--endpoint`, `--mcp-config`, `--yes`...).
For a server that is already running: `csagent-tui --url http://localhost:5050`, with its key in `CSAGENT_API_KEY`.

`--dry-run` is refused: CSAgent 0.9.23 ignores it in `--api` mode.

The top bar shows the working folder, and the bottom line the session and the model that answers.

## Keys

| Key | Action |
|---|---|
| `Enter` | Send, or line up the message while the agent works |
| `Shift+Enter` | New line (`Ctrl+J` if the terminal does not tell `Shift+Enter` apart) |
| `↑` / `↓` | Earlier messages; type a few letters first to search |
| Wheel, `PgUp` / `PgDn` | Scroll |
| `Ctrl+S` | Sessions: open, search, create, delete |
| `Ctrl+T` / `Ctrl+W` | New tab / close the tab |
| `F1` to `F9` | Switch tabs |
| `Ctrl+O` | Full output of the last tool (`Esc` to close) |
| `Ctrl+Y` / `Ctrl+N` or `Esc` | Allow / refuse a tool |
| `Ctrl+P` | Attach the image in the clipboard (a right-click does it too, when there is no text) |
| `Ctrl+K` | Copy the whole last answer |
| `Ctrl+L` | Clear the screen (the agent still remembers the conversation) |
| `Esc` | Stop the current request, or clear the message and its image |
| `exit`, or `Ctrl+C` twice | Quit |

### Messages in advance

While the agent works, `Enter` lines the message up: it is sent by itself when the turn is over, and several go one after
the other. The message box shows the next one. If you stop the agent with `Esc`, or if it ends on an error, the waiting
messages are not sent: they come back to the message box.

### Alerts

When an agent finishes or waits for an approval and you seem to be elsewhere, the terminal makes its sound, and on
Windows its taskbar button flashes. `CSAGENT_TUI_ALERT=off` turns this off.

The title of the terminal's tab also tells the state: `● web` while the agent works, `! web` when it waits for an
approval, `✓ web` when it has finished. With several agents, the most pressing state is shown. The title there was before
comes back when you quit.

### History

The last 500 messages are kept from one run to the next, in plain text, in `%APPDATA%\csagent-tui\history.jsonl`
(`~/.config/csagent-tui` on Linux). A message that starts with a space is not kept;
`CSAGENT_TUI_HISTORY=off` turns the file off.

### Mouse

Drag to select, and the text is copied when you release (without the frames or the scroll bar).
A double-click takes a word, a right-click pastes the text or the image of the clipboard, and a click on a tab shows it. The selection covers what is
visible on the screen. If a terminal does not cope well with this, `CSAGENT_TUI_MOUSE=off` gives the mouse back to it:
the terminal selects by itself, the arrows scroll, and the history moves to `Ctrl+↑` / `Ctrl+↓`.

## Images

![An image attached to a message](docs/image.png)

Copy a picture (`Win+Shift+S`, a browser...), press `Ctrl+P`, then write your question. The image goes with that message
only, and `Esc` removes it; its size is shown on the message box until then. CSAgent then uses its vision model for that message (`gemma-4-31b-it`, or the one given with
`--vision-model`) and goes back to the usual one afterwards. 10 MB at most. On Linux, this needs `xclip` or
`wl-clipboard`.

## Sessions

A session is a folder inside the current folder (`agent_memory` by default), as in CSAgent. `Ctrl+S` lists them, most
recent first: `↑` `↓` then `Enter` to open, a few letters to search or to name a new session, `Ctrl+D` to delete
(after confirmation; only the session's own files are removed). When a session opens, its last messages are shown
again. With `--url`, the session belongs to the server and cannot
be changed from here.

To open a session directly, these three commands do the same thing:

```powershell
csagent-tui --session my_project
csagent-tui --mem my_project
csagent-tui my_project
```

A session holds the whole conversation in plain text. If the current folder is a Git repository, add its sessions to
`.gitignore` so as not to publish them.

## Tabs

`Ctrl+T` opens a tab with another agent, on the session of your choice. Each one has its own CSAgent, conversation and
unsent message, and they all work at the same time. `F1` to `F9` (or `Ctrl+PgUp` / `Ctrl+PgDn`) switch tabs and
`Ctrl+W` closes the current one. In the tab bar: an animation while the agent works, `!` when it waits for an approval,
`✓` when it has finished and you have not seen it yet. `Ctrl+Y` only answers the tab on screen.

The agents work in the same folder. If a file changes while an approval is waiting, the change is worked out and asked
again. Still, avoid giving them the same files.

## MCP servers

CSAgent's MCP options work here too, and apply to every tab:

```powershell
csagent-tui --mcp http://localhost:8000/mcp
csagent-tui --mcp-stdio "npx -y @modelcontextprotocol/server-filesystem ."
csagent-tui --mcp-config mcp.json
```

`--mcp-for session=file` gives a session its own file, so that the agents of two tabs have different servers:

```powershell
csagent-tui --session web --mcp-for web=web.json --mcp-for database=database.json
```

Here the first tab has the servers of `web.json`; `Ctrl+T` then `database` opens a second one with those of
`database.json`. For that session, the file takes the place of `--mcp-config`, while `--mcp` and `--mcp-stdio` still apply
everywhere. The files have the format of `--mcp-config`:

```json
{ "mcpServers": { "files": { "command": "npx", "args": ["-y", "@modelcontextprotocol/server-filesystem", "."] } } }
```

Each MCP call asks for an approval, except with `--yes`. Each tab starts its own copy of the stdio servers. With `--url`,
give these options to the server instead.

## File changes

![A change waiting for approval](docs/approval.png)

Before `write_file`, `edit_file`, `delete_file` or `move_file`, the change is shown as a diff, worked out the way
CSAgent will do it. The arrows, `PgUp` / `PgDn`, `Home` and `End` move through it. Invisible characters are written
out, and a path outside the working folder is pointed out. With `--url`, the raw call is shown instead: the server's
files are not necessarily the ones in this folder.

## Themes

`CSAGENT_TUI_THEME` picks the theme: `dracula` (default), `obsidian-code` (like the Notepad++ and Visual Studio
theme), `obsidian` (like the note-taking application), `vivid` or `calm`. The first three have their own background;
the other two keep the terminal's. The colours, and the names shown for the tools, are all in `Style/Theme.cs`.

## Environment variables

| Variable | Effect |
|---|---|
| `CSAGENT_EXE` | Path of CSAgent, when it is neither next to `csagent-tui` nor in the PATH |
| `CSAGENT_API_KEY` | Key of the server given with `--url` |
| `CSAGENT_TUI_THEME` | `dracula`, `obsidian-code`, `obsidian`, `vivid` or `calm` |
| `CSAGENT_TUI_MOUSE=off` | Leaves the mouse to the terminal |
| `CSAGENT_TUI_ALERT=off` | No sound or flashing when an agent finishes or waits for an answer |
| `CSAGENT_TUI_HISTORY=off` | Does not keep the messages from one run to the next |

## Building

With the .NET 10 SDK and, for the native executable, the C++ build tools of Visual Studio:

```powershell
dotnet publish -c Release -r win-x64 -o publish
```

- `Program.cs`: command-line options and start-up
- `Agent/`: starts `csagent --api`, talks to it, works out the file changes
- `Sessions/`: CSAgent's sessions and the history of sent messages
- `Views/`: what is on screen (page, tabs, title bar, lists, diffs)
- `Input/`: mouse, selection, clipboard, Shift+Enter, alerts
- `Style/`: themes and Markdown formatting

## License

MIT, see [LICENSE](LICENSE).
