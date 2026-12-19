# SN-48GX for Windows

A Windows emulator of the Hewlett-Packard HP 48GX graphing calculator, written in C# and
WPF. It is a port of [SN-48GX for macOS](https://github.com/GigaRip/SN48GX).

![The SN-48GX showing the MTH menu with three numbers on the stack](Screenshots/front.png)

It emulates the calculator's Saturn processor and the hardware around it, and runs HP's own
ROM, which is built in. SN-48GX is not a product of, or affiliated with, Hewlett-Packard.

## Using it

Click the keys as you would press them. The window has no title bar: drag anywhere on the
case to move it, and right-click the case for the menu.

The calculator's memory is saved every 30 seconds and on quitting, in `%APPDATA%\SN48GX`.

Click "128K RAM" under the emblem to double the memory, as a 128K memory card merged with it
did on the real one. What is stored and the stack are kept. Going back to 128K works if
everything fits.

The same menu puts a 4 MB card in port 2. Like the real one it doesn't add to the main
memory, but holds ports 2 to 32, each of 128K: `:2:NAME STO` stores there and `:2:NAME RCL`
brings it back. Port 33 gives "Invalid Card Data", which is a fault in HP's ROM. The card
keeps what is on it while it is out.

Right-click the case to choose another ROM, change the memory, reset the calculator, turn on
the key click, minimize, or quit (Ctrl+W).

The built-in ROM is version R. To match a calculator with a different one, choose a 512K
image of it, or a zip archive of one. Versions K, L, M and P also work. Changing to a
different version starts with empty memory.

| PC key | Calculator key |
|---|---|
| `0`–`9`, `.`, `+` `-` `*` `/`, `'`, Space, arrows | the same |
| Enter | ENTER |
| Backspace | ⬅ |
| Delete | DEL |
| Escape | ON |

For the commands that need ON held down, hold Escape and click the other key:

| Keys | What it does |
|---|---|
| ON and C | Stops whatever is running and clears the stack |
| ON and D | HP's menu of hardware tests |
| ON and E | HP's self-test, over and over, showing `OK-48` after each pass |

ON and C ends either of the tests.

## Letting an AI use it

An AI app that speaks the Model Context Protocol can explore and work the calculator on your
screen while you talk to it. Right-click the case and choose AI Control.

- **Claude's desktop app:** choose Connect to Claude, and confirm in Claude when it asks to
  install SN-48GX.
- **Claude Code, ChatGPT's desktop app, Codex and others:** Other AI Apps copies the command
  or settings each one needs. Copy them again if you move the app.

Then ask for what you want: "give me a tour of my 48GX", "what's stored on it?", "show me how
to solve an equation", "plot a polar rose".

| Tool | What it does |
|---|---|
| `run` | Types RPL, runs it, and returns the stack and any message. It won't abandon what you are in the middle of |
| `read_stack` | Returns the stack in full, up to 20 levels, with binary integers in decimal too |
| `read_modes` | Returns the angle mode, base and word size, number format and other modes, and whether you are in the middle of something |
| `list_variables` | Lists what is stored in a directory, with the free memory |
| `read_variable` | Returns what is stored in a variable, such as a program's listing |
| `read_screen` | Returns a picture of the display |
| `press_keys` | Presses keys and returns a picture of the display, slowly if it is showing you how |
| `undo` | Puts back what the AI last changed, unless you have pressed keys since |
| `reset` | Holds ON and presses C, which clears the stack |

The ones that read work on a copy, so they leave the calculator exactly as it was. There are
also ready-made ways to start, which AI apps that show prompts will offer: a tour, a lesson
in RPN, a look at what is stored, a plot, and writing a program.

The AI works your own calculator alongside you: you can do part of something and ask it for
help with the rest. If you are typing, or in a form or a plot, it leaves that alone unless
you tell it to go ahead. Undo the AI's Last Change, in the same menu, puts the whole
calculator back as it was before the AI's last step, which undoes anything you did since as
well. It goes back up to 20 steps.

It can change or delete what is stored. The first time each AI session changes anything, a
copy of the memory is kept, and Go Back to Before an AI's Changes in the same menu puts one
back. The last ten are kept.

Whatever the AI reads from the calculator, such as the stack and what is stored, goes to the
AI app you are using and its provider, and nowhere else.

It is off until you turn it on, or choose Connect to Claude. The AI app starts the
calculator's own program as a helper, and the two talk through a named pipe that only your
Windows account can open. Nothing listens on the network.

## Updates

An installed copy looks for a newer version a few seconds after it starts and once a day
after that. It downloads what it finds and installs it when the calculator is next closed.
**Check for Updates** in the menu looks at once and offers to restart. A copy run from a
build folder has no updater, and its menu has no such command.

The calculator's memory and settings are kept in `%APPDATA%\SN48GX`, apart from the
installed app, so they survive updates and reinstalling.

## Requirements

- Windows 10 or later
- The .NET 10 SDK to build

## Building

```powershell
dotnet build
```

```powershell
dotnet test -c Release
```

```powershell
dotnet run --project SN48GX.App
```

The tests run optimised because the whole-machine ones execute hundreds of millions of
instructions. The tests of the other ROM versions are skipped unless the archives
`gxrom-k.zip` to `gxrom-p.zip` are in `..\sn-48gx-documentation`.

The screenshot above is drawn by the app itself:

```powershell
dotnet run --project SN48GX.App -- --render Screenshots
```

## Not emulated

- The beeper, the serial port, infrared, and cards other than those two memory cards.
- Exact instruction timings. The speed is close to the original's, but not measured against
  one.

## Differences from the Mac version

- Arial stands in for the Mac version's Helvetica Neue, so the lettering is close to the
  Mac's but not identical.
- The memory file is not interchangeable with the Mac's.
- No screen-reader support.

## Project layout

| Path | Contents |
|---|---|
| `SN48GX.Engine/Saturn.cs` | The processor |
| `SN48GX.Engine/Hardware.cs` | Memory, timers, keyboard and display registers |
| `SN48GX.Engine/HP48GX-R.rom` | HP's ROM, version R |
| `SN48GX.Engine/MemoryExpansion.cs` | Fitting and removing the memory cards |
| `SN48GX.Engine/Rom.cs`, `Storage.cs` | Reading a ROM, and what is kept between launches |
| `SN48GX.Engine/ScreenReader.cs`, `StackContents.cs`, `Typing.cs` | Reading the display and the stack as text, and typing text on the keys |
| `SN48GX.Engine.Tests/` | Every processor instruction checked against a model, whole-machine tests that include HP's own self-test, a tour of the features, the memory cards, and rough treatment |
| `SN48GX.App/CalculatorModel.cs` | Runs the machine in real time and joins it to the face |
| `SN48GX.App/KeyLayout.cs` | The keys, their legends and every position, measured on a photograph |
| `SN48GX.App/Faceplate.cs` | The case, panel, display surround, nameplate and printed legends |
| `SN48GX.App/KeyCaps.cs` | Key caps and how they look held down |
| `SN48GX.App/LegendArt.cs` | Lettering and symbols as outlines |
| `SN48GX.App/LcdView.cs` | The display and its pixels |
| `SN48GX.App/Layer.cs`, `Grain.cs`, `Theme.cs` | Soft edges and the case texture, which WPF can't draw directly, and the colours |
| `SN48GX.App/FrontView.cs`, `MainWindow.cs` | Puts the front together; menu, dragging and PC keyboard |
| `SN48GX.App/McpHelper.cs`, `ControlPipe.cs`, `AIControl.cs` | What an AI talks to, its connection to the calculator, and the tools |
| `SN48GX.App/ClaudeConnection.cs` | The file that Claude's desktop app installs to find the calculator |
| `SN48GX.App/Updater.cs` | Updates, through Velopack |
| `SN48GX.App.Tests/` | The window, the keys, AI Control and the updater |
| `release.ps1` | Builds, signs and publishes a release |
| `build-release.ps1` | Builds a signed installer for testing without publishing |
| `ReleaseNotes/` | One file of release notes per version |

## Release builds

Releases are packaged with [Velopack](https://velopack.io) and signed with Azure Artifact
Signing. Each script lists its one-time prerequisites at the top.

`build-release.ps1` runs the tests and builds a signed installer into `artifacts\releases`
without publishing anything. The installed app carries its own .NET.

```powershell
.\build-release.ps1
```

```powershell
.\build-release.ps1 -NoSign
```

`release.ps1` publishes a release: it needs a clean, pushed checkout and release notes in
`ReleaseNotes\<version>.md`, builds as above, uploads the installer, the update packages
and the feed to Cloudflare R2, tags the commit and creates the GitHub release. With no
version it takes the next patch after the published one.

```powershell
.\release.ps1 0.2.1
```

To try an update before publishing it, point an installed copy at a folder of packages
with the `SN48GX_UPDATE_FEED` environment variable.

## License

Licensed under either of:

- Apache License, Version 2.0 ([LICENSE-APACHE](LICENSE-APACHE) or
  <http://www.apache.org/licenses/LICENSE-2.0>)
- MIT license ([LICENSE-MIT](LICENSE-MIT) or
  <http://opensource.org/licenses/MIT>)

at your option.

These licenses do not cover `SN48GX.Engine/HP48GX-R.rom`, which is copyright Hewlett-Packard.
[hpcalc.org](https://www.hpcalc.org/details/4368) reports that HP began allowing it to be
downloaded in 2000.
