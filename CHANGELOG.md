# Changelog

## 0.4.1

Fixed:

- The keyboard closed at the first touch on some laptops with a pen (seen on one with an AMD Ryzen AI Max+ 395). The pen reports its serial number with a range that is too large for WPF, the part of .NET that handles touch, and WPF then failed for the touch screen as well.

## 0.4.0

- **Clipboard panel** (new button in the toolbar): the last 10 texts you copied, newest first. Tap one to paste it into the window you type in. Pin a text to keep it, also after a restart; kept texts are saved encrypted for your Windows account. Nothing is noted from password fields or what a password manager marks as private, and the setting **List the last 10 texts I copy** switches the listing off.

## 0.3.2

Mouse pad:

- **Works like a Windows touchpad** (new, on by default). The keyboard now hands the fingers on the pad to Windows as a touchpad, the same way Windows' own on-screen touchpad does, and Windows moves the pointer, clicks and scrolls. The keyboard sends no mouse movement of its own any more, so nothing competes with Windows for the pointer. The touchpad settings in Windows apply. With the setting off, or where Windows does not accept the touchpad, the keyboard moves the pointer itself as before.
- A keyboard that opened by itself no longer closes under your finger when a click made with the pad leaves the text field. It stays while you use the pad, and closes when you next touch something else on the screen.
- Hold **Left** or **Right** below the pad and move a finger on the pad to drag.
- **Save report** on the settings page writes what the pad did in the last minute (finger and pointer positions, never keys or text) to a file, to find a fault that only shows in daily use.

Fixed:

- A tap could count twice, so that a button in the toolbar switched on and off again at once, or a key was typed twice. It happened with a touch screen that Windows had numbered late: one plugged in, or switched on again, after the PC had been running for a long time. The keyboard now asks Windows what a mouse click was made from, instead of going by a device number that has room for 127 devices only.
- A tap made just after the mouse pad closed could be lost. The pad's touchpad now stays in Windows until the keyboard closes, instead of being taken away and added again each time the pad closes and opens, and the pad is ready at once when it opens again.
- The pointer flickered while a finger moved on the mouse pad, and vanished while the finger rested on it. Windows hides the pointer at every touch on the screen; while the pad is open the keyboard now tells Windows to leave it showing, as Windows' own on-screen touchpad does.

## 0.3.1

Mouse pad, tested with a real finger on a 13 inch touch screen:

- The pointer no longer leaps away when the finger lifts: a fingertip rolls off the glass as it lifts, and that roll no longer counts as a movement.
- The pointer moves as far as the pad means it to. Before, Windows' own mouse speed and "Enhance pointer precision" sped every movement up a second time, which made the pointer jumpy.
- Distances are measured in real millimetres, from the size of the screen. On a small, sharp screen a tap that wobbled a little over a millimetre counted as a movement and did not click.
- A short tap that slipped a few millimetres still clicks.

## 0.3.0

New:

- **Text editor:** the pencil in the toolbar opens a text box above the keyboard with correction while you write, automatic capitals, undo, cut, copy and paste, and marks under unknown words. **Send** types the finished text into the field you came from.
- **Dictionary buttons** next to the layout buttons: write English on the Danish keys, or the other way round.
- **Full dictionaries:** about 371,000 Danish, 149,000 British English and 146,000 American English words (before: 13,000 and 10,500). Danish compound words are recognised too.
- **Heatmap** of where you hit the keys, with your average aim and the keys you most often take back. Off until you switch it on; it only counts, and never in password fields.
- **Key height and key width in percent**, and keys narrower than the screen can stand left, in the middle or right.
- The **bottom row reaches the edge of the screen**, so a tap just below the space bar is a space.
- A touch in the gap between two blocks of keys goes to the nearest key.
- The hotkey can be chosen on the settings page.

Fixed:

- Mouse pad: the pointer no longer jumps to the finger, flickers, disappears or shows twice.
- The words you pick are now really remembered after a restart.
- Emoji and other special characters could come out wrong as the first thing typed into a program.
- A quick swipe on the emoji page right after opening it was ignored.

## 0.2.0

The first public release.

- Danish (default), English (UK) and English (US) layouts, with AltGr characters and Danish dead keys for accents.
- Optional function keys, navigation keys and numeric keypad.
- Offline word suggestions for all three layouts, learning the words you pick.
- Colour emoji panel with categories, skin tones and recently used emoji.
- Mouse pad with tap to click, two-finger right-click and scrolling, and tap-and-move to drag.
- Three placements: on top of the screen, pushing the screen up, or floating (movable, resizable and see-through).
- Opens by itself when you tap a text field, and only when you tap right on it (can be switched off).
- Covers the taskbar while it is open, so the keys sit lower and the taskbar is not hit by accident (can be switched off).
- Types into windows that run as administrator, through a signed install in Program Files.
- Dark and light colours, three key sizes, tray icon and the Ctrl+Alt+K hotkey.
- Installer for everyone on the PC, with update and removal.
