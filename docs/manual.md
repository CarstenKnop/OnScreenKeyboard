# On-Screen Keyboard: user manual

This manual explains how to install and use the keyboard. For building it from the source code, see the [README](../README.md#build-from-source).

![The keyboard with the Danish layout](screenshots/keyboard-danish-light.png)

## Contents

1. [Install](#1-install)
2. [Open and close the keyboard](#2-open-and-close-the-keyboard)
3. [Where the keyboard sits](#3-where-the-keyboard-sits)
4. [The toolbar](#4-the-toolbar)
5. [Typing](#5-typing)
6. [Word suggestions and dictionaries](#6-word-suggestions-and-dictionaries)
7. [Text editor](#7-text-editor)
8. [Emoji and clipboard](#8-emoji-and-clipboard)
9. [Mouse pad](#9-mouse-pad)
10. [Settings](#10-settings)
11. [Heatmap: where you hit the keys](#11-heatmap-where-you-hit-the-keys)
12. [Windows that run as administrator](#12-windows-that-run-as-administrator)
13. [Your data](#13-your-data)
14. [Update and remove](#14-update-and-remove)
15. [Troubleshooting](#15-troubleshooting)
16. [Command line](#16-command-line)

## 1. Install

The keyboard is made for Windows 11 on a 64-bit (x64) PC with a touch screen; it works with a mouse and pen too. Windows 10 should work but has not been tested. The PC does not need .NET: setup brings everything along.

1. Download `OnScreenKeyboard-Setup-<version>-x64.exe` from the [Releases page](https://github.com/CarstenKnop/OnScreenKeyboard/releases/latest).
2. Run it from your **Downloads** folder (or another folder on your own PC). Setup refuses to run from a network drive.
3. Windows SmartScreen may say "Windows protected your PC", because setup is not signed by a known publisher. Choose **More info**, then **Run anyway**.
4. In setup, choose whether the keyboard starts with Windows and whether you want a desktop shortcut, then choose **Install**.
5. Windows asks once for administrator approval ("Unknown publisher"). This is for the part of setup that writes to `C:\Program Files\OnScreenKeyboard`, adds the keyboard to the Start menu and to **Settings > Apps**, and trusts the keyboard's certificate (see [section 12](#12-windows-that-run-as-administrator)).

When setup has finished, the keyboard opens. Its icon is in the notification area (next to the clock).

**Turn off the Windows touch keyboard.** Otherwise both keyboards may pop up when you touch a text field. Open **Settings > Time & language > Typing > Touch keyboard** and set "Show the touch keyboard" to **Never**. The keyboard's settings page has a button, **Open typing settings**, that takes you there.

## 2. Open and close the keyboard

- **Tap a text field.** The keyboard opens by itself. By default it does so only when your finger or pen lands right on the field (see [Only when I tap right on the text field](#only-when-i-tap-right-on-the-text-field)).
- **Tray icon:** tap the keyboard icon in the notification area. Press and hold it (or right-click it) for **Stay in the tray**, **Settings** and **Exit**.
- **Hotkey:** press **Ctrl+Alt+K** on a hardware keyboard. You can choose another one on the settings page.
- **Start menu:** start **On-Screen Keyboard**.

To close it, tap **X** at the right end of the toolbar, or press Ctrl+Alt+K. When it opened by itself, it also closes by itself when you leave the text field.

**Stay in the tray.** The **Tray** button in the toolbar closes the keyboard and stops it from opening by itself. Then only the tray icon, Ctrl+Alt+K and the Start menu open it. The button is highlighted while this is on; tap it again to let the keyboard open by itself again.

### Only when I tap right on the text field

This setting is on by default. The keyboard opens by itself only when your tap lands on the text field itself or just beside it. A tap that only moves the cursor into a text field does not open it, for example:

- a tap on a taskbar button, a title bar or an empty part of a window, after which that window puts the cursor in its text field;
- a tap on a field's label;
- a tap on a button that puts the cursor in a text field, such as a browser's new-tab button, Reply, Rename or a search icon;
- a tap on a dialog's Cancel button, a menu item or the taskbar lying over a text field.

In these cases, tap the text field once more. If a text field appears right where you tapped (a search icon that turns into a search box), the keyboard does open.

A keyboard that is already open follows the text field you touch: it comes to the front, moves to that field's screen and, with **Push up**, moves the window up if the keyboard would cover the field. A floating keyboard stays where it is.

Switch the setting off to let any tap that moves the cursor into a text field open the keyboard. A mouse click never opens it by itself, only touch and pen do.

## 3. Where the keyboard sits

The keyboard has three placements. The placement button in the toolbar switches between them, and the settings page has one choice for "opened from the tray icon or the hotkey" (default **On top**) and one for "opened by itself" (default **Push up**).

- **On top:** across the bottom of the screen, over whatever is there.
- **Push up:** Windows makes room for the keyboard. Maximised windows get shorter. A window that is not maximised is moved up just enough to keep the field you touched visible, and moved back when the keyboard closes (unless you moved it yourself in the meantime). While a full-screen game or video runs, the keyboard steps back behind it.
- **Floating:** a window of its own. Drag it by its toolbar (or the move handle at the left end), and resize it with the corner at the bottom right. It can be made see-through on the settings page.

**Cover the taskbar** (on by default). In the On top and Push up placements the keyboard lies over the taskbar while it is open. The keys sit lower, you get more room above them, and the bottom row reaches the very edge of the screen: a tap just below the space bar is still a space. No Windows setting is changed: when the keyboard closes, the taskbar is back as before. While the keyboard is open, the taskbar, its tray icons and the clock are hidden behind it, so close the keyboard with **X** or Ctrl+Alt+K. A taskbar that hides by itself, or one that is not at the bottom of the screen, is not covered.

## 4. The toolbar

![The full keyboard in dark colours, with function keys, navigation keys and numeric keypad](screenshots/keyboard-full-dark.png)

From left to right:

| Button | What it does |
|---|---|
| Move handle | Drag it to move the floating keyboard. |
| **DA**, **UK**, **US** | Switch the layout: Danish, English (UK), English (US). |
| Book, then **DA**, **UK**, **US** | Switch the dictionary that the word suggestions come from, without changing the keys. |
| (suggestions) | On a wide keyboard the word suggestions are shown here; on a narrow one in a row of their own. |
| Pencil | Open the text editor (see [section 7](#7-text-editor)). Tap it again to close it. |
| **F1-12** | Show or hide the function keys. |
| **Nav** | Show or hide the navigation keys (Insert, Home, Page Up, the arrows ...). |
| **123** | Show or hide the numeric keypad. |
| Smiley | Open the emoji panel. Tap it again to return to the keys. |
| Clipboard | Open the texts you copied lately and the ones you keep, to paste one (see [Clipboard](#clipboard)). Tap it again to return to the keys. |
| Mouse | Show or hide the mouse pad. |
| Placement | Shows the current placement (On top, Push up, Floating); tap to switch to the next. |
| Sun | Switch between dark and light colours. |
| Gear | Open the settings page. |
| **Tray** | Close the keyboard and keep it in the tray (see [section 2](#2-open-and-close-the-keyboard)). |
| **X** | Close the keyboard. |

On a narrow (portrait) screen the toolbar makes room by hiding buttons: first the dictionary buttons, then colours, Tray, placement, Nav, F1-12, 123, then the mouse pad, clipboard and emoji buttons. Everything the others do is also on the settings page.

## 5. Typing

- **Several fingers at once.** You can hold Shift with one finger and type with another.
- **Sticky keys** (on by default). Tap Shift, Ctrl, Alt or Win once and it applies to the next key. Tap it twice and it stays locked; tap it again to unlock it.
- **AltGr** is the right Alt key, so @, £, €, { } and the other AltGr characters are where they are on a real keyboard of the layout. The small blue characters on the keys are the AltGr characters.
- **Accents** (Danish layout). ´ ¨ ^ ~ and ` wait for the next letter: ´ then e gives é, ¨ then u gives ü. The accent keys are marked in orange.
- **Repeat.** A held key starts repeating after 0.5 seconds, 30 times a second. Both can be changed on the settings page.
- **Layouts.** With **Keep the window I type in on the same keyboard layout** on (the default), switching between DA, UK and US also switches the Windows input language of the window you type in, so the characters you see on the keys are the characters you get.
- **Near misses.** A touch in the gap between two blocks of keys, such as just above the number row, goes to the nearest key.
- Nothing stays pressed when the keyboard closes, also not when you close it while holding a key.

![The English (US) layout](screenshots/keyboard-us-light.png)

## 6. Word suggestions and dictionaries

While you type, suggestions for the current word appear above the keys, or in the toolbar when the keyboard is wide. Tap one to finish or correct the word. It is followed by a space; a . , ! ? : ; or ) typed straight after it takes that space's place. Words you pick rank higher afterwards.

- There are no suggestions in password fields, and nothing typed in a password field is remembered.
- There are none while Ctrl, Alt or Win is held.
- The keyboard only knows what it typed itself. When you tap into the text, use the arrow keys, type on a hardware keyboard or move to another field, it starts afresh, and the word you are in the middle of gets no suggestions until the next word. Look at a suggestion before you tap it after you changed the text some other way: it replaces the letters the keyboard typed last.

**Dictionary.** The dictionary follows the keys: Danish words on the Danish layout. The buttons after the book in the toolbar choose another one, for example English words while you type on the Danish keys. Tap the one that matches the keys to let the dictionary follow the keys again.

The dictionaries hold about 371,000 Danish, 149,000 British English and 146,000 American English words, with the most common ones suggested first. They work without an internet connection.

**Your own words.** The keyboard learns a word that is not in the dictionary the second time you type it. With **Remember my words** on (the default) it still knows it after a restart. Words typed in password fields and in terminal windows are not learned, nor are words with digits or signs in them saved. **Forget them** on the settings page deletes everything it learned.

## 7. Text editor

![The text editor above the keyboard](screenshots/text-editor.png)

For anything longer than a few words, tap the **pencil** in the toolbar. A large text box opens above the keyboard. Write your text there, then tap **Send**: the editor closes and the text is typed into the field you came from. The line "Goes to" shows which window that is.

- **Auto-correct** changes a mistyped word when you type a space, a comma, or a `!`, `?`, `;` or `)` after it. Press Backspace straight away to take the correction back; the word is then left alone.
- **Capitals** starts each sentence with a capital letter.
- A wavy line marks a word the dictionary does not know.
- The word suggestions work in the whole text, also when you move the cursor into an older word.
- **Send** puts the text into the field. **Send + Enter** also presses Enter afterwards, for example to send a chat message. Line breaks go out as Shift+Enter, which most chat programs take as a new line.
- **Close** (or Esc) puts the editor away and keeps the text for next time. On a hardware keyboard, Ctrl+Enter sends.

If another window comes to the front while the text is being typed, the keyboard stops, and what was not sent yet stays in the editor.

On the settings page the editor can be set to open by itself when you touch a text field. It does not do so for password fields.

## 8. Emoji and clipboard

![The emoji panel](screenshots/emoji-panel.png)

Tap the smiley in the toolbar. The row at the top holds the categories (the clock is the emoji you used last) and the skin tones. Drag a finger to scroll the emoji; on a narrow keyboard the row at the top scrolls sideways too. Backspace, space and Enter are at the right and work like the normal keys, holding included.

Flag emoji appear as two letters, because the Windows emoji font has no flags.

### Clipboard

Tap the clipboard button in the toolbar to see the last 10 texts you copied, newest first. Tap a text to paste it into the window you type in: the keyboard puts it on the clipboard and presses Ctrl+V there, then shows the keys again.

- **Pin** a text to keep it: it moves to **Kept** at the top and stays there, also after a restart, until you tap the pin again. Up to 50 texts can be kept.
- **X** forgets a text. **Clear recent** forgets all texts that are not kept (tap twice).
- Only plain text is listed, not pictures or files. Nothing is noted while you are in a password field, nor what a password manager marks as not to be kept.
- The recent texts are kept in memory only and are gone when the keyboard closes. The kept texts are saved encrypted for your Windows account (see [Your data](#13-your-data)).
- Switch off **List the last 10 texts I copy** on the settings page (Clipboard) and nothing more is noted; the texts listed so far are forgotten, the kept ones stay.

## 9. Mouse pad

![The mouse pad next to the UK layout](screenshots/mouse-pad.png)

Tap the mouse button in the toolbar to show the pad next to the keys.

- Move one finger to move the pointer.
- Tap to click; tap with two fingers to right-click. The **Left** and **Right** buttons below the pad click too; hold one down and move a finger on the pad to drag.
- Move two fingers to scroll.
- To drag, tap, then touch again and move.

A slow finger moves the pointer precisely, a quick stroke takes it across the screen.

**It is a Windows touchpad.** By default the keyboard tells Windows where your fingers are on the pad, and Windows moves the pointer, clicks and scrolls, exactly as it does for its own on-screen touchpad. So the touchpad settings in Windows (Settings > Bluetooth & devices > Touchpad: cursor speed, taps, scroll direction) apply to the pad, together with the pad's own **Pointer speed** on the settings page.

With **Works like a Windows touchpad** switched off on the settings page, the keyboard works out the gestures and moves the pointer itself. It also does so on a PC where Windows does not accept the pad as a touchpad; the settings page says so then. In that case only the pad's own pointer speed applies, and what the fingertip does in the moment it leaves the glass does not move the pointer.

**The keyboard stays while you use the pad.** A keyboard that opened by itself normally closes when you leave the text field. When the click that took you out of the field was made with the pad, it stays open, so that the pad does not vanish under your finger. It closes when you next touch something else on the screen.

**If the pad misbehaves:** Settings > Mouse pad > **Save report** writes what the pad did in the last minute to `%APPDATA%\OnScreenKeyboard\mousepad-report.txt`: where fingers touched the pad, where the pointer was, what the pad did about it, and what kind of device a click on the keyboard came from (a finger, a mouse, a pen). It holds no keys, no text and no window names. Until you tap the button this is kept in memory only.

## 10. Settings

Tap the gear in the toolbar. On a wide keyboard the settings stand in two columns; drag a finger to scroll them. Changes take effect at once and are saved.

![The settings page](screenshots/settings.png)

| Setting | Choices (default in bold) |
|---|---|
| **Opening and closing** | |
| From the tray icon or the hotkey | **On top**, Push up, Floating |
| Open by itself when I touch a text field | **On**, Off |
| Only when I tap right on the text field | **On**, Off |
| When it opens by itself | On top, **Push up**, Floating |
| Cover the taskbar (more room above the keyboard) | **On**, Off |
| Close by itself when I leave the text field | **On**, Off |
| **Look** | |
| Colours | **Dark**, Light |
| Key height at the bottom of the screen | 60 % to 160 %, **100 %** |
| Key width at the bottom of the screen | 50 % to **100 %** (the whole width of the screen) |
| Keys narrower than the screen stand | Left, **Middle**, Right |
| Floating window | **Solid**, Slightly see-through, See-through |
| **Mouse pad** | |
| Pointer speed | Slow, **Normal**, Fast |
| Works like a Windows touchpad (taps and gestures as set in Windows) | **On**, Off |
| When the mouse pad misbehaves: a report of what it did in the last minute | Save report |
| **Keys** | |
| Function keys (F1 to F12) | **On**, Off |
| Navigation keys (Home, End, Page Up ...) | On, **Off** |
| Numeric keypad | On, **Off** |
| Sticky Shift, Ctrl, Alt and Win | **On**, Off |
| A held key starts repeating after | 0.25 s, **0.5 s**, 0.75 s, 1 s |
| Repeat speed | Slow, Medium, **Fast** |
| Keep the window I type in on the same keyboard layout | **On**, Off |
| **Words** | |
| Word suggestions | **On**, Off |
| Dictionary | **Same as the keys**, Dansk, English (UK), English (US) |
| Remember my words | **On**, Off (deletes the saved words) |
| Words the keyboard learned from me | Forget them |
| **Text editor** | |
| Open it by itself when I touch a text field | On, **Off** |
| Correct words while I write | **On**, Off |
| Start sentences with a capital letter | **On**, Off |
| **Where I hit the keys** | |
| Record where I touch the keys | On, **Off** |
| Heatmap | Show, Clear |
| **Program** | |
| Start with Windows | as chosen in setup |
| Hotkey to show or hide the keyboard | **Ctrl+Alt+K**, Ctrl+Alt+O, Ctrl+Shift+F12, None |

At the bottom of the page are **Exit the keyboard** (it closes completely, also from the tray) and the place of the keyboard's files. If another program already uses the hotkey, it says so there.

**The settings file.** Settings are stored in `%APPDATA%\OnScreenKeyboard\settings.json`. You can edit it by hand, also while the keyboard runs; the keyboard reads it when it starts next. A hotkey that is not among the choices can be set there: `"Hotkey": "Ctrl+Alt+K"` (an empty value turns it off). A damaged file is set aside as `settings.damaged-<date>.json` and the defaults are used.

## 11. Heatmap: where you hit the keys

![The heatmap, with made-up data](screenshots/heatmap.png)

If you often hit the wrong key, the heatmap helps to find out why. Switch on **Record where I touch the keys** on the settings page, use the keyboard as usual for some days, then tap **Show**.

- **Touches** shows where on the keys and on the toolbar your fingers land.
- **Aim** shows your average position on each key, compared with its middle.
- **Taken back** shows how often you deleted a character again right after typing it.
- Tap a key to see its numbers. The line below the keys sums it up, with the keys most often hit by mistake.
- **Save picture** saves it in your Pictures folder. **Clear** starts over.

If you hit the keys too low or beside them, try another key height or width on the settings page.

Only sums are stored: how many touches fell on which part of which key. What you typed cannot be read from them, and nothing is recorded in password fields.

## 12. Windows that run as administrator

Windows only lets a program type into windows that run as administrator (Task Manager, Registry Editor, an administrator PowerShell ...) when that program is signed with a certificate the PC trusts, lies in `C:\Program Files`, and was started normally (from the Start menu, a shortcut, the tray at sign-in). The installed keyboard meets all of this:

- Each release is signed with its own certificate, made when that release was built. Its private key was deleted right after signing, so it can sign nothing else.
- Setup adds exactly this certificate to the PC's trusted certificates. An update replaces it with the new release's certificate, and removing the keyboard removes it.

A copy you build yourself from the source code cannot type into such windows; it shows a warning in its toolbar when you try.

No program can type on the sign-in screen or in the "Do you want to allow this app ..." prompt: they run on a separate, secure screen. Use the Windows accessibility keyboard there. While the PC is locked the keyboard hides; it comes back when you unlock it.

More detail, including the remaining risks: [Typing into windows that run as administrator](admin-windows.md).

## 13. Your data

The keyboard makes no network connections. Everything stays on your PC, separately for each user, in `%APPDATA%\OnScreenKeyboard`:

- `settings.json`: your settings.
- `learned-<language>.txt`: the words you use and how often, so they rank higher. Not from password fields or terminal windows. Switch off **Remember my words** to delete them and save no more.
- `clipboard-kept.dat`: the clipboard texts you [keep](#clipboard), encrypted so that only your Windows account on this PC can read them. There is no file while you keep none. The texts copied lately are never written to disk.
- `heatmap.json`: the sums of the [heatmap](#11-heatmap-where-you-hit-the-keys), only if you switched the recording on.
- `mousepad-report.txt`: what the [mouse pad](#9-mouse-pad) did in the last minute, only if you tapped **Save report**: finger and pointer positions and the kind of device a click came from, never keys or text.
- `startup.log`: one line for each of the last 200 starts (time, version, the rights the keyboard ran with, your account's ID and the program's path). Never anything you typed.
- An error log, only if something went wrong.

## 14. Update and remove

**Update:** run the setup of the new version. It closes the running keyboard, replaces the program, keeps your settings and learned words, and starts the new keyboard.

**Remove:** **Settings > Apps > Installed apps > On-Screen Keyboard > Uninstall**. The uninstaller asks whether to delete your settings and learned words too, and removes the certificate setup added.

**Without windows** (for scripts): `OnScreenKeyboard-Setup-<version>-x64.exe /quiet` installs, and `"C:\Program Files\OnScreenKeyboard\Uninstall.exe" /quiet` removes. Windows still asks for administrator approval. Exit codes: 0 done, 1602 cancelled, 1603 failed (see `%TEMP%\OnScreenKeyboard-Setup.log`), 1618 setup is already running. Run setup as the user who will use the keyboard, on that user's desktop: it cannot be deployed as the SYSTEM account.

## 15. Troubleshooting

**Both this keyboard and the Windows touch keyboard pop up.** Set "Show the touch keyboard" to **Never** in **Settings > Time & language > Typing > Touch keyboard** (or use **Open typing settings** on the settings page).

**The keyboard does not open when I tap a text field.**
- Is **Stay in the tray** on? The Tray button is highlighted then; tap it to switch it off.
- Tap right on the text field, not on its label or a button next to it. Or switch off **Only when I tap right on the text field**.
- A mouse click never opens it by itself. Use the tray icon or Ctrl+Alt+K.
- Some programs do not tell Windows where their text field is. Open the keyboard with the tray icon or Ctrl+Alt+K.

**I cannot type into Task Manager or an administrator window.** Only the installed copy in `C:\Program Files\OnScreenKeyboard`, started from the Start menu, a shortcut or at sign-in, can. A copy started from another folder, or from a program that runs as administrator, cannot.

**The text editor says that the other window did not come forward.** Tap the text field you want to fill, then tap the editor and **Send** again. Your text is still there.

**I cannot reach the taskbar while the keyboard is open.** That is **Cover the taskbar**. Close the keyboard with X or Ctrl+Alt+K, or switch the setting off.

**Setup says it cannot run from a network drive.** Copy it to your Downloads folder and run it from there.

**Setup failed.** It writes what it did to `%TEMP%\OnScreenKeyboard-Setup.log`.

## 16. Command line

`OnScreenKeyboard.exe --hidden` starts the keyboard in the notification area without showing it (this is how it starts with Windows). The installed keyboard accepts no other options. A build from the source code accepts more, for testing: see the [README](../README.md#command-line-options).
