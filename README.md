# On-Screen Keyboard

A touch keyboard and mouse pad for Windows 11 touch screens, made as a replacement for the built-in touch keyboard. Danish, English (UK) and English (US) layouts, full offline dictionaries, a text editor with correction, colour emoji and a mouse pad. It needs no driver and makes no network connections.

![The keyboard with the Danish layout](docs/screenshots/keyboard-danish-light.png)

**[Download the latest release](https://github.com/CarstenKnop/OnScreenKeyboard/releases/latest)** · **[User manual](docs/manual.md)** · [Changelog](CHANGELOG.md)

## Features

- **Three layouts:** Danish (the default), English (UK) and English (US), with AltGr characters where a real keyboard of the layout has them, and Danish accent keys (´ ¨ ^ ~ `).
- **Optional sections:** function keys (F1 to F12), navigation keys and a numeric keypad, each switched on and off with one tap.
- **Word suggestions** from full offline dictionaries: about 371,000 Danish and 149,000 English words. The dictionary has its own buttons, so you can write English on Danish keys. Words you use rank higher afterwards. None in password fields.
- **Text editor:** write in a large text box with correction, automatic capitals and undo, then send the text to the field you came from.
- **Emoji panel** in colour, with categories, skin tones and the emoji you used last.
- **Clipboard panel:** the last 10 texts you copied, to paste again with one tap, and texts you pin to keep (saved encrypted for your Windows account). Nothing from password fields or password managers.
- **Mouse pad:** move the pointer, tap to click, two-finger tap to right-click, two-finger scroll, tap-and-move to drag. Windows sees it as a touchpad, so it behaves like Windows' own on-screen touchpad and follows the touchpad settings in Windows.
- **Three placements:** on top of the screen, pushing the screen up (like the Windows touch keyboard), or a floating window you can move, resize and make see-through.
- **Opens by itself when you tap a text field**, and only when you tap right on it, so it does not pop up just because a window put the cursor in a text box. Closes again when you leave the field.
- **Covers the taskbar** while it is open: the keys sit lower, there is more room above them, and the space bar reaches the edge of the screen. No Windows setting is changed.
- **Made to fit your hands:** key height and width in percent, and a heatmap that shows where you really hit the keys.
- **Types into windows that run as administrator** (Task Manager, an administrator PowerShell ...), through a signed install in Program Files.
- Real multi-touch: hold Shift with one finger and type with another. Sticky Shift, Ctrl, Alt and Win. Held keys repeat.
- Dark and light colours, three key sizes, a tray icon and the **Ctrl+Alt+K** hotkey.
- **Offline and private:** no network connections, no telemetry. Settings and learned words stay on your PC.

## Screenshots

| | |
|---|---|
| ![Full keyboard, dark](docs/screenshots/keyboard-full-dark.png) | ![Emoji panel](docs/screenshots/emoji-panel.png) |
| Function keys, navigation keys and numeric keypad (dark) | Emoji panel with categories and skin tones |
| ![Mouse pad](docs/screenshots/mouse-pad.png) | ![Settings](docs/screenshots/settings.png) |
| Mouse pad next to the UK layout | Settings page |
| ![Text editor](docs/screenshots/text-editor.png) | ![Heatmap](docs/screenshots/heatmap.png) |
| Text editor with correction | Heatmap of the touches (made-up data) |

## Install

1. Download `OnScreenKeyboard-Setup-<version>-x64.exe` from the [latest release](https://github.com/CarstenKnop/OnScreenKeyboard/releases/latest).
2. Run it from your Downloads folder. Windows SmartScreen may warn about an unknown publisher: choose **More info**, then **Run anyway**.
3. Approve the administrator prompt. Setup installs the keyboard for everyone on the PC into `C:\Program Files\OnScreenKeyboard`.
4. Turn off the Windows touch keyboard, so that only one keyboard pops up: **Settings > Time & language > Typing > Touch keyboard**, set "Show the touch keyboard" to **Never**.

Remove it again in **Settings > Apps > Installed apps**. The [manual](docs/manual.md#1-install) has the details.

**About the certificate.** Windows lets a program type into windows that run as administrator only when it is signed with a certificate the PC trusts. Each release is signed with its own one-time certificate, whose private key was deleted right after signing, so it can sign nothing else. Setup adds exactly that certificate to the PC's trusted certificates and the uninstaller removes it. Only install a setup you downloaded from this page or built yourself. How it works and what risks remain: [docs/admin-windows.md](docs/admin-windows.md).

## Using it

The [user manual](docs/manual.md) explains everything. In short:

- Tap a text field and the keyboard opens. Or tap the tray icon, or press Ctrl+Alt+K.
- The toolbar switches layouts, dictionaries, sections, the text editor, the emoji panel, the clipboard panel, the mouse pad, the placement and the colours. The gear opens the settings.
- **Tray** keeps the keyboard in the tray, so that it no longer opens by itself until you tap Tray again.
- While it covers the taskbar, close it with **X** or Ctrl+Alt+K.

## Limitations

- No program can type on the sign-in screen or in the Windows administrator prompt (they run on a separate, secure screen). Use the Windows accessibility keyboard there.
- Only the installed copy can type into windows that run as administrator. A copy built from the source code cannot.
- Flag emoji appear as two letters, because the Windows emoji font has no flags.
- Outside the text editor, word suggestions know only what the keyboard typed itself.
- Not tested yet: Windows 10, Remote Desktop, several monitors with different scaling, and ARM PCs.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). `global.json` keeps the build on that SDK when a newer one is installed as well. The .NET SDK sends usage data to Microsoft unless you turn it off first:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
```

Build and run the tests:

```powershell
dotnet build OnScreenKeyboard.slnx -c Release
dotnet test OnScreenKeyboard.slnx -c Release
```

The keyboard is then `src\OnScreenKeyboard.App\bin\Release\net10.0-windows\OnScreenKeyboard.exe`. This development build cannot type into windows that run as administrator; only the signed copy that setup installs can. Do not build the app with `-p:UiAccess=true` yourself: such a copy starts only when it is signed with a trusted certificate and lies in Program Files.

### Build the installer

```powershell
dotnet build installer\Setup -c Release
```

The result is `artifacts\installer\OnScreenKeyboard-Setup-<version>-x64.exe`. Add `-p:PayloadRuntime=win-arm64` for ARM PCs (build x64 and arm64 one after the other, not at the same time).

The build publishes the keyboard with UI access, signs it and the uninstaller with a new one-time certificate (`tools/ReleaseSigner`) and puts the public certificate into setup. Signing needs `signtool.exe` from the [Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/); the newest one under `C:\Program Files (x86)\Windows Kits\10\bin` is used, or the one you name with `-p:SignToolPath=<path>`. The certificate and its private key exist in your own certificate store for a few seconds only: the build deletes them again before it ends, also when a step fails, and the next signed build removes any left behind by a build that was killed. The build needs no administrator rights. Build releases on a PC you trust.

For tests, build without signing: `dotnet build installer\Setup -c Release -p:UnsignedPayload=true` (the file name then ends in `-unsigned`, and the keyboard it installs cannot type into windows that run as administrator). Setup's `/test-root <folder>` option installs everything below that folder instead of on the PC, without administrator rights.

Setup itself is a small .NET Framework 4.8 program, so it runs on any Windows 10 or 11 PC. The version number is in `Directory.Build.props`.

### Command-line options

The installed keyboard accepts only `--hidden` (start in the tray without showing the keyboard). A build from the source code also accepts these, for testing:

| Option | Meaning |
|---|---|
| `--layout da-DK\|en-GB\|en-US` | Start with this layout. |
| `--placement overlay\|push\|floating` | Start with this placement. |
| `--theme dark\|light` | Start with these colours. |
| `--show function,nav,numpad,touchpad,suggestions,emoji,clipboard,settings,editor,heatmap` | Show these sections, or open the emoji page, clipboard page, settings page, text editor or heatmap, at start. `heatmap-aim` and `heatmap-back` open its other two views. |
| `--hide function,nav,numpad,touchpad,suggestions` | Hide these sections at start. |
| `--bounds x,y,width,height` | Position of the floating window, in screen pixels. |
| `--test-mode` | No tray icon; settings are neither read nor saved; other windows are not moved. |
| `--data <folder>` | In test mode, keep learned words and the heatmap in this folder, and record touches. |
| `--heatmap <file>` | In test mode, show the heatmap in this file. |
| `--editor-text <text>` | With `--show editor`, the text in it. |
| `--clip <text>` | In test mode, a text for the clipboard page, as if copied (once per text). A test never reads the real clipboard. |
| `--auto-show` | In test mode, still open when a text field is touched. |
| `--pad-engine windows\|own` | Who moves the pointer for the mouse pad: Windows' touchpad engine or the keyboard's own. |
| `--dump-state <file>` | Write the keyboard's state as JSON after every change. |
| `--screenshot <file.png>` | Save a picture of the keyboard and exit (the screenshots above were made this way). |

### Tools

| Tool | Purpose |
|---|---|
| `tools/IconGen` | Draws the app icon (`dotnet run --project tools/IconGen`). |
| `tools/LayoutGen` | Builds the layout files in `src/OnScreenKeyboard.App/Layouts` from the Windows keyboard layouts and checks every key label against what Windows types. Format: [docs/layout-format.md](docs/layout-format.md). |
| `tools/wordlists/build_full.py` | Builds the word lists in `src/OnScreenKeyboard.App/Dictionaries` (Python) from the sources it names and the hand-written lists next to it. |
| `tools/emoji-data/build.py` | Builds `Assets/emoji.json` (Python). |
| `tools/ReleaseSigner` | Signs the keyboard and the uninstaller with a one-time certificate while setup is built. |
| `tools/TouchTest`, `tools/FocusProbe`, `tools/DockProbe`, `tools/EmojiProbe` | Test and diagnostic programs. TouchTest can also check an installation's typing into administrator windows: see [docs/admin-windows.md](docs/admin-windows.md#how-to-check-an-installation). |

### Project layout

| Folder | Contents |
|---|---|
| `src/OnScreenKeyboard.App` | The WPF app: window, keys, panels, tray icon, settings. |
| `src/OnScreenKeyboard.Core` | Layouts, the key engine (pressing, releasing, sticky modifiers and key repeat) and the heatmap's counts. |
| `src/OnScreenKeyboard.Prediction` | Word suggestions, corrections and the text rules of the editor. |
| `src/OnScreenKeyboard.Touchpad` | Mouse pad gestures. |
| `src/OnScreenKeyboard.EmojiRendering` | Colour emoji through DirectWrite. |
| `src/OnScreenKeyboard.Docking` | Reserving the bottom of the screen ("push the screen up") and covering the taskbar. |
| `src/OnScreenKeyboard.FocusTracking` | Noticing when a text field is touched. |
| `installer` | Setup and the uninstaller. |
| `tests` | Unit tests. |
| `docs` | The [user manual](docs/manual.md), the [layout file format](docs/layout-format.md) and [how the keyboard types into windows that run as administrator](docs/admin-windows.md). |

## Licence

[MIT](LICENSE) © 2026 Carsten Knop, except the word lists: [CC BY-SA 4.0 and their sources' terms](src/OnScreenKeyboard.App/Dictionaries/LICENSE.txt). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
