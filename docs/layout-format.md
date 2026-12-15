# Keyboard layout files (schema 1)

One file per layout in `src/OnScreenKeyboard.App/Layouts/<id>.json`. The app sends hardware scan
codes, so Windows decides which character a key types. A layout file only says where each key is
drawn, which scan code it sends and what is printed on it. The printed characters must match the
Windows keyboard layout (`klid`) the file mirrors, which is why the files are generated.
File rules: UTF-8 without BOM, LF line ends, 2-space indent, one key object per line.

## Top level

| Field | Meaning |
|---|---|
| `schema` | Always `1`. |
| `id` | Language tag, same as the file name: `da-DK`. |
| `name`, `shortName` | Native name (`Dansk`) and toolbar badge (`DA`). |
| `klid` | Windows keyboard layout id, eight hex digits: `00000406`. |
| `geometry` | `iso` (two-row Enter, extra key beside left Shift) or `ansi`. |
| `hasAltGr` | `true` when any key has an `altgr` level; right Alt is then the AltGr modifier. |
| `keys` | The key objects, see below. |

## Keys

| Field | Meaning |
|---|---|
| `id` | Physical key, named as W3C `KeyboardEvent.code`: `KeyQ`, `Digit2`, `IntlBackslash`, `NumpadEnter`. Unique. |
| `scan`, `ext` | Set 1 make code as `"0x1E"`, and whether it is sent as an extended key. |
| `vk` | Only on `Pause` (`"0x13"`): sent as a virtual key because its scan code is NumLock's. |
| `block` | `main`, `nav` or `numpad`. |
| `row` | `-1` function row, `0` number row, `1` to `3` letter rows, `4` space row. |
| `x`, `w` | Left edge and width in key units from the left edge of the block. A letter key is 1 wide. |
| `h` | Rows spanned downward. Written only when not 1 (ISO Enter, numpad `+` and Enter). |
| `type` | `char`, `key`, `modifier` or `toggle`. |
| `repeat` | Written only as `false`: the key does not auto-repeat when held. |

Fields by type:

- `char`, a text key: `label` (unshifted), `shift`, and `altgr` when Windows has one. `dead` lists the
  levels that are dead keys, for example `["label", "shift"]`; the legend is then the spacing accent.
- `key`, everything else that is pressed once: `label` (empty on Space). Numpad digits and the decimal
  key also have `sub`, the legend that applies while NumLock is off.
- `modifier`: `modifier` is `shift`, `ctrl`, `alt`, `altgr` or `win`, plus `label`. The Win keys have
  `"lockable": false`. `AltRight` is `altgr` when `hasAltGr` is true and `alt` otherwise.
- `toggle`: `toggle` is `caps`, `num` or `scroll`, plus `label`.

Blocks are 16 (`main`), 3 (`nav`) and 4 (`numpad`) units wide and each starts at x 0. Rows 0 to 4 of
the main block must be covered from x 0 to x 16 with no gap and no overlap; the ISO Enter counts in
rows 1 and 2. Esc sits in row 0 so it stays reachable when the function row is hidden.

## Regenerate and verify

Run from the repository root, on Windows:

```
dotnet run --project tools/LayoutGen -- generate-all --out-dir src/OnScreenKeyboard.App/Layouts
dotnet run --project tools/LayoutGen -- verify --dir src/OnScreenKeyboard.App/Layouts
```

`generate-all` rewrites `da-DK.json`, `en-US.json` and `en-GB.json`. `verify` checks every `*.json` in
the folder against the rules above and against what Windows produces for every text key and the numpad
decimal key; it lists each difference and exits with code 1. Layouts are loaded without being activated.

## Editing by hand

- Positions, sizes and the legends of non-text keys (`Esc`, `PgUp`, `Menu`) may be changed. Run
  `verify` afterwards. Regenerating rewrites the whole file, so a change that must survive belongs
  in `tools/LayoutGen/PhysicalKeyboard.cs`.
- Do not edit `label`, `shift`, `altgr` or `dead` of a text key. They mirror Windows; `verify` rejects
  a file that disagrees. `id`, `scan`, `ext`, `vk`, `type`, `modifier` and `toggle` are fixed as well.

## Adding a language

Find the layout id under `HKLM\SYSTEM\CurrentControlSet\Control\Keyboard Layouts` (German is
`00000407`), pick the geometry of the physical keyboard, then generate and verify:

```
dotnet run --project tools/LayoutGen -- generate --klid 00000407 --id de-DE --name Deutsch --short DE --geometry iso --out src/OnScreenKeyboard.App/Layouts/de-DE.json
```

The file must be named `<id>.json`. A text key without a character in Windows gets an empty legend.
