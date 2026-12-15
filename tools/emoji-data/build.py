#!/usr/bin/env python3
"""Builds and validates the emoji catalogue used by the on-screen keyboard's picker.

Source:  the per-category fragment files next to this script (smileys.txt, people.txt, ...).
Output:  src/OnScreenKeyboard.App/Assets/emoji.json (UTF-8 without BOM, LF line endings).

Usage:
    python build.py            merge the fragments, validate, write emoji.json
    python build.py --check    merge and validate, then fail if emoji.json on disk is out of date
    python build.py --out X    write to X instead of the default location

The script prints the number of emoji per category and exits non-zero on any violation.
Nothing is written when a violation is found.

Fragment format (one file per category, UTF-8):

    @id smileys
    @icon <emoji>
    @en Smileys & emotion
    @da Smileys og følelser
    # a comment: a line that is exactly "#" or starts with "# "
    <emoji> | <name> | <keyword>, <keyword>, ... [| tone]

The emoji is written literally, or as space separated U+XXXX tokens when the sequence contains
characters an editor does not show (the tag characters of subdivision flags).

The Unicode property data embedded below (Emoji_Presentation, Emoji_Modifier_Base, the text
presentation emoji and the flag regions) is that of Unicode 17.0 emoji-data.txt and
emoji-sequences.txt. It only has to be touched when a fragment starts using a newer emoji.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

# absolute() rather than resolve(): resolve() turns a mapped drive letter into its UNC path.
SCRIPT_DIR = Path(__file__).absolute().parent
DEFAULT_OUTPUT = SCRIPT_DIR.parents[1] / "src" / "OnScreenKeyboard.App" / "Assets" / "emoji.json"

FORMAT_VERSION = 1
CATEGORY_IDS = ["smileys", "people", "animals", "food", "travel", "activities", "objects", "symbols", "flags"]
MINIMUM_TOTAL = 900
MIN_KEYWORDS, MAX_KEYWORDS = 2, 6

ZWJ = 0x200D
VS16 = 0xFE0F
KEYCAP = 0x20E3
TAG_BASE = 0x1F3F4          # black flag, the base of subdivision flags and of the pirate flag
WHITE_FLAG = 0x1F3F3
TAG_END = 0xE007F
KEYCAP_BASES = frozenset(b"0123456789#*")
GENDER_SIGNS = frozenset({0x2640, 0x2642})


def _expand(ranges: str) -> frozenset[int]:
    """Expands 'XXXX YYYY-ZZZZ ...' (hex code points and inclusive ranges) into a set."""
    result: set[int] = set()
    for token in ranges.split():
        first, _, last = token.partition("-")
        result.update(range(int(first, 16), int(last or first, 16) + 1))
    return frozenset(result)


REGIONAL_INDICATORS = _expand("1F1E6-1F1FF")
SKIN_TONE_MODIFIERS = _expand("1F3FB-1F3FF")
TAG_CHARACTERS = _expand("E0020-E007E")

# Emoji=Yes, Emoji_Presentation=No: shown as text unless followed by U+FE0F, so the catalogue
# must always write them with U+FE0F. (ASCII digits, # and * are handled as keycap bases.)
TEXT_PRESENTATION = _expand(
    "A9 AE 203C 2049 2122 2139 2194-2199 21A9-21AA 2328 23CF 23ED-23EF 23F1-23F2 23F8-23FA 24C2 "
    "25AA-25AB 25B6 25C0 25FB-25FC 2600-2604 260E 2611 2618 261D 2620 2622-2623 2626 262A "
    "262E-262F 2638-263A 2640 2642 265F-2660 2663 2665-2666 2668 267B 267E 2692 2694-2697 2699 "
    "269B-269C 26A0 26A7 26B0-26B1 26C8 26CF 26D1 26D3 26E9 26F0-26F1 26F4 26F7-26F9 2702 "
    "2708-2709 270C-270D 270F 2712 2714 2716 271D 2721 2733-2734 2744 2747 2763-2764 27A1 "
    "2934-2935 2B05-2B07 3030 303D 3297 3299 1F170-1F171 1F17E-1F17F 1F202 1F237 1F321 "
    "1F324-1F32C 1F336 1F37D 1F396-1F397 1F399-1F39B 1F39E-1F39F 1F3CB-1F3CE 1F3D4-1F3DF 1F3F3 "
    "1F3F5 1F3F7 1F43F 1F441 1F4FD 1F549-1F54A 1F56F-1F570 1F573-1F579 1F587 1F58A-1F58D 1F590 "
    "1F5A5 1F5A8 1F5B1-1F5B2 1F5BC 1F5C2-1F5C4 1F5D1-1F5D3 1F5DC-1F5DE 1F5E1 1F5E3 1F5E8 1F5EF "
    "1F5F3 1F5FA 1F6CB 1F6CD-1F6CF 1F6E0-1F6E5 1F6E9 1F6F0 1F6F3"
)

# Emoji_Presentation=Yes, without the regional indicators and the skin-tone modifiers:
# these must never be followed by U+FE0F.
EMOJI_PRESENTATION = _expand(
    "231A-231B 23E9-23EC 23F0 23F3 25FD-25FE 2614-2615 2648-2653 267F 2693 26A1 26AA-26AB "
    "26BD-26BE 26C4-26C5 26CE 26D4 26EA 26F2-26F3 26F5 26FA 26FD 2705 270A-270B 2728 274C 274E "
    "2753-2755 2757 2795-2797 27B0 27BF 2B1B-2B1C 2B50 2B55 1F004 1F0CF 1F18E 1F191-1F19A 1F201 "
    "1F21A 1F22F 1F232-1F236 1F238-1F23A 1F250-1F251 1F300-1F320 1F32D-1F335 1F337-1F37C "
    "1F37E-1F393 1F3A0-1F3CA 1F3CF-1F3D3 1F3E0-1F3F0 1F3F4 1F3F8-1F43E 1F440 1F442-1F4FC "
    "1F4FF-1F53D 1F54B-1F54E 1F550-1F567 1F57A 1F595-1F596 1F5A4 1F5FB-1F64F 1F680-1F6C5 1F6CC "
    "1F6D0-1F6D2 1F6D5-1F6D8 1F6DC-1F6DF 1F6EB-1F6EC 1F6F4-1F6FC 1F7E0-1F7EB 1F7F0 1F90C-1F93A "
    "1F93C-1F945 1F947-1F9FF 1FA70-1FA7C 1FA80-1FA8A 1FA8E-1FAC6 1FAC8 1FACD-1FADC 1FADF-1FAEA "
    "1FAEF-1FAF8"
) - SKIN_TONE_MODIFIERS

# Emoji_Modifier_Base=Yes: the code points that accept a Fitzpatrick skin-tone modifier.
EMOJI_MODIFIER_BASE = _expand(
    "261D 26F9 270A-270D 1F385 1F3C2-1F3C4 1F3C7 1F3CA-1F3CC 1F442-1F443 1F446-1F450 1F466-1F478 "
    "1F47C 1F481-1F483 1F485-1F487 1F48F 1F491 1F4AA 1F574-1F575 1F57A 1F590 1F595-1F596 "
    "1F645-1F647 1F64B-1F64F 1F6A3 1F6B4-1F6B6 1F6C0 1F6CC 1F90C 1F90F 1F918-1F91F 1F926 "
    "1F930-1F939 1F93C-1F93E 1F977 1F9B5-1F9B6 1F9B8-1F9B9 1F9BB 1F9CD-1F9CF 1F9D1-1F9DD "
    "1FAC3-1FAC5 1FAF0-1FAF8"
)

# Modifier bases the catalogue must not mark with "tone": U+1F46A family has no RGI modifier
# sequence at all, U+1F46F people with bunny ears and U+1F93C people wrestling only got theirs
# in Emoji 17.0, which the emoji fonts in use do not draw yet.
TONE_EXCLUDED = _expand("1F46A 1F46F 1F93C")
TONE_BASES = EMOJI_MODIFIER_BASE - TONE_EXCLUDED

# Flag emoji that are a single code point (plus U+FE0F for the white flag). They live in the
# flags category next to the regional-indicator, subdivision and ZWJ flags.
STANDALONE_FLAGS = frozenset({(0x1F3C1,), (0x1F6A9,), (0x1F38C,), (0x1F3F4,), (0x1F3F3, VS16)})

# Subdivision flags that are RGI (recommended for general interchange).
SUBDIVISION_FLAGS = {"gbeng": "england", "gbsct": "scotland", "gbwls": "wales"}

# Every region with an RGI flag sequence, with its CLDR English name. An entry's name must be
# "flag: <name in lower case>" and its first keyword the region code in lower case, which ties
# the two regional indicators to the text a person reads.
FLAG_REGIONS = {
    "AC": "Ascension Island", "AD": "Andorra", "AE": "United Arab Emirates", "AF": "Afghanistan",
    "AG": "Antigua & Barbuda", "AI": "Anguilla", "AL": "Albania", "AM": "Armenia", "AO": "Angola",
    "AQ": "Antarctica", "AR": "Argentina", "AS": "American Samoa", "AT": "Austria", "AU": "Australia",
    "AW": "Aruba", "AX": "Åland Islands", "AZ": "Azerbaijan", "BA": "Bosnia & Herzegovina",
    "BB": "Barbados", "BD": "Bangladesh", "BE": "Belgium", "BF": "Burkina Faso", "BG": "Bulgaria",
    "BH": "Bahrain", "BI": "Burundi", "BJ": "Benin", "BL": "St. Barthélemy", "BM": "Bermuda",
    "BN": "Brunei", "BO": "Bolivia", "BQ": "Caribbean Netherlands", "BR": "Brazil", "BS": "Bahamas",
    "BT": "Bhutan", "BV": "Bouvet Island", "BW": "Botswana", "BY": "Belarus", "BZ": "Belize",
    "CA": "Canada", "CC": "Cocos (Keeling) Islands", "CD": "Congo - Kinshasa",
    "CF": "Central African Republic", "CG": "Congo - Brazzaville", "CH": "Switzerland",
    "CI": "Côte d’Ivoire", "CK": "Cook Islands", "CL": "Chile", "CM": "Cameroon", "CN": "China",
    "CO": "Colombia", "CP": "Clipperton Island", "CQ": "Sark", "CR": "Costa Rica", "CU": "Cuba",
    "CV": "Cape Verde", "CW": "Curaçao", "CX": "Christmas Island", "CY": "Cyprus", "CZ": "Czechia",
    "DE": "Germany", "DG": "Diego Garcia", "DJ": "Djibouti", "DK": "Denmark", "DM": "Dominica",
    "DO": "Dominican Republic", "DZ": "Algeria", "EA": "Ceuta & Melilla", "EC": "Ecuador",
    "EE": "Estonia", "EG": "Egypt", "EH": "Western Sahara", "ER": "Eritrea", "ES": "Spain",
    "ET": "Ethiopia", "EU": "European Union", "FI": "Finland", "FJ": "Fiji", "FK": "Falkland Islands",
    "FM": "Micronesia", "FO": "Faroe Islands", "FR": "France", "GA": "Gabon", "GB": "United Kingdom",
    "GD": "Grenada", "GE": "Georgia", "GF": "French Guiana", "GG": "Guernsey", "GH": "Ghana",
    "GI": "Gibraltar", "GL": "Greenland", "GM": "Gambia", "GN": "Guinea", "GP": "Guadeloupe",
    "GQ": "Equatorial Guinea", "GR": "Greece", "GS": "South Georgia & South Sandwich Islands",
    "GT": "Guatemala", "GU": "Guam", "GW": "Guinea-Bissau", "GY": "Guyana", "HK": "Hong Kong SAR China",
    "HM": "Heard & McDonald Islands", "HN": "Honduras", "HR": "Croatia", "HT": "Haiti", "HU": "Hungary",
    "IC": "Canary Islands", "ID": "Indonesia", "IE": "Ireland", "IL": "Israel", "IM": "Isle of Man",
    "IN": "India", "IO": "British Indian Ocean Territory", "IQ": "Iraq", "IR": "Iran", "IS": "Iceland",
    "IT": "Italy", "JE": "Jersey", "JM": "Jamaica", "JO": "Jordan", "JP": "Japan", "KE": "Kenya",
    "KG": "Kyrgyzstan", "KH": "Cambodia", "KI": "Kiribati", "KM": "Comoros", "KN": "St. Kitts & Nevis",
    "KP": "North Korea", "KR": "South Korea", "KW": "Kuwait", "KY": "Cayman Islands", "KZ": "Kazakhstan",
    "LA": "Laos", "LB": "Lebanon", "LC": "St. Lucia", "LI": "Liechtenstein", "LK": "Sri Lanka",
    "LR": "Liberia", "LS": "Lesotho", "LT": "Lithuania", "LU": "Luxembourg", "LV": "Latvia",
    "LY": "Libya", "MA": "Morocco", "MC": "Monaco", "MD": "Moldova", "ME": "Montenegro",
    "MF": "St. Martin", "MG": "Madagascar", "MH": "Marshall Islands", "MK": "North Macedonia",
    "ML": "Mali", "MM": "Myanmar (Burma)", "MN": "Mongolia", "MO": "Macao SAR China",
    "MP": "Northern Mariana Islands", "MQ": "Martinique", "MR": "Mauritania", "MS": "Montserrat",
    "MT": "Malta", "MU": "Mauritius", "MV": "Maldives", "MW": "Malawi", "MX": "Mexico", "MY": "Malaysia",
    "MZ": "Mozambique", "NA": "Namibia", "NC": "New Caledonia", "NE": "Niger", "NF": "Norfolk Island",
    "NG": "Nigeria", "NI": "Nicaragua", "NL": "Netherlands", "NO": "Norway", "NP": "Nepal",
    "NR": "Nauru", "NU": "Niue", "NZ": "New Zealand", "OM": "Oman", "PA": "Panama", "PE": "Peru",
    "PF": "French Polynesia", "PG": "Papua New Guinea", "PH": "Philippines", "PK": "Pakistan",
    "PL": "Poland", "PM": "St. Pierre & Miquelon", "PN": "Pitcairn Islands", "PR": "Puerto Rico",
    "PS": "Palestinian Territories", "PT": "Portugal", "PW": "Palau", "PY": "Paraguay", "QA": "Qatar",
    "RE": "Réunion", "RO": "Romania", "RS": "Serbia", "RU": "Russia", "RW": "Rwanda",
    "SA": "Saudi Arabia", "SB": "Solomon Islands", "SC": "Seychelles", "SD": "Sudan", "SE": "Sweden",
    "SG": "Singapore", "SH": "St. Helena", "SI": "Slovenia", "SJ": "Svalbard & Jan Mayen",
    "SK": "Slovakia", "SL": "Sierra Leone", "SM": "San Marino", "SN": "Senegal", "SO": "Somalia",
    "SR": "Suriname", "SS": "South Sudan", "ST": "São Tomé & Príncipe", "SV": "El Salvador",
    "SX": "Sint Maarten", "SY": "Syria", "SZ": "Eswatini", "TA": "Tristan da Cunha",
    "TC": "Turks & Caicos Islands", "TD": "Chad", "TF": "French Southern Territories", "TG": "Togo",
    "TH": "Thailand", "TJ": "Tajikistan", "TK": "Tokelau", "TL": "Timor-Leste", "TM": "Turkmenistan",
    "TN": "Tunisia", "TO": "Tonga", "TR": "Türkiye", "TT": "Trinidad & Tobago", "TV": "Tuvalu",
    "TW": "Taiwan", "TZ": "Tanzania", "UA": "Ukraine", "UG": "Uganda", "UM": "U.S. Outlying Islands",
    "UN": "United Nations", "US": "United States", "UY": "Uruguay", "UZ": "Uzbekistan",
    "VA": "Vatican City", "VC": "St. Vincent & Grenadines", "VE": "Venezuela",
    "VG": "British Virgin Islands", "VI": "U.S. Virgin Islands", "VN": "Vietnam", "VU": "Vanuatu",
    "WF": "Wallis & Futuna", "WS": "Samoa", "XK": "Kosovo", "YE": "Yemen", "YT": "Mayotte",
    "ZA": "South Africa", "ZM": "Zambia", "ZW": "Zimbabwe",
}

NAME_WORD = re.compile(r"[^\W_]+")
CODE_POINT_TOKEN = re.compile(r"U\+([0-9A-Fa-f]{4,6})")


class FragmentError(Exception):
    """A fragment file that cannot be parsed."""


# --------------------------------------------------------------------------------------------
# Reading the fragments
# --------------------------------------------------------------------------------------------

def parse_emoji_field(text: str) -> str:
    """Returns the emoji string of a fragment line: literal text or U+XXXX tokens."""
    if not text.startswith("U+"):
        return text
    code_points = []
    for token in text.split():
        match = CODE_POINT_TOKEN.fullmatch(token)
        if not match:
            raise FragmentError(f"'{token}' is not a U+XXXX code point")
        code_points.append(int(match.group(1), 16))
    return "".join(map(chr, code_points))


def read_fragment(path: Path) -> dict:
    """Parses one category fragment into the category object of the output format."""
    directives: dict[str, str] = {}
    emoji: list[dict] = []
    try:
        lines = path.read_text(encoding="utf-8").splitlines()
    except (OSError, UnicodeDecodeError) as error:
        raise FragmentError(f"{path.name}: {error}") from error

    for number, raw in enumerate(lines, start=1):
        line = raw.strip()
        if not line or line == "#" or line.startswith("# "):
            continue
        where = f"{path.name}:{number}"
        if line.startswith("@"):
            key, _, value = line[1:].partition(" ")
            if key not in ("id", "icon", "en", "da") or not value.strip():
                raise FragmentError(f"{where}: unknown or empty directive '@{key}'")
            if key in directives:
                raise FragmentError(f"{where}: directive '@{key}' given twice")
            directives[key] = value.strip()
            continue

        fields = [field.strip() for field in line.split("|")]
        if len(fields) not in (3, 4) or (len(fields) == 4 and fields[3] != "tone"):
            raise FragmentError(f"{where}: expected 'emoji | name | keywords [| tone]'")
        try:
            entry: dict = {"e": parse_emoji_field(fields[0]), "n": fields[1]}
        except FragmentError as error:
            raise FragmentError(f"{where}: {error}") from error
        entry["k"] = [keyword.strip() for keyword in fields[2].split(",")]
        if len(fields) == 4:
            entry["tone"] = True
        emoji.append(entry)

    missing = [key for key in ("id", "icon", "en", "da") if key not in directives]
    if missing:
        raise FragmentError(f"{path.name}: missing directive(s) {', '.join('@' + key for key in missing)}")
    return {
        "id": directives["id"],
        "icon": directives["icon"],
        "name": {"en": directives["en"], "da": directives["da"]},
        "emoji": emoji,
    }


def read_catalogue() -> dict:
    """Merges the fragments, in the fixed category order, into the output document."""
    categories = []
    for category_id in CATEGORY_IDS:
        category = read_fragment(SCRIPT_DIR / f"{category_id}.txt")
        if category["id"] != category_id:
            raise FragmentError(f"{category_id}.txt: '@id {category['id']}' does not match the file name")
        categories.append(category)
    return {"version": FORMAT_VERSION, "categories": categories}


# --------------------------------------------------------------------------------------------
# Writing the JSON
# --------------------------------------------------------------------------------------------

def _json(value) -> str:
    return json.dumps(value, ensure_ascii=False)


def render(catalogue: dict) -> str:
    """Serialises the catalogue with one emoji per line, so that changes diff cleanly."""
    out = ["{", f'  "version": {_json(catalogue["version"])},', '  "categories": [']
    categories = catalogue["categories"]
    for category_index, category in enumerate(categories):
        out.append("    {")
        out.append(f'      "id": {_json(category["id"])},')
        out.append(f'      "icon": {_json(category["icon"])},')
        name = category["name"]
        out.append(f'      "name": {{ "en": {_json(name["en"])}, "da": {_json(name["da"])} }},')
        out.append('      "emoji": [')
        entries = category["emoji"]
        for entry_index, entry in enumerate(entries):
            parts = [f'"e": {_json(entry["e"])}', f'"n": {_json(entry["n"])}']
            parts.append('"k": [' + ", ".join(_json(keyword) for keyword in entry["k"]) + "]")
            if entry.get("tone"):
                parts.append('"tone": true')
            comma = "," if entry_index < len(entries) - 1 else ""
            out.append("        { " + ", ".join(parts) + " }" + comma)
        out.append("      ]")
        out.append("    }" + ("," if category_index < len(categories) - 1 else ""))
    out += ["  ]", "}"]
    return "\n".join(out) + "\n"


# --------------------------------------------------------------------------------------------
# Validation
# --------------------------------------------------------------------------------------------

def describe(text: str) -> str:
    """Formats a string as its code points, for messages that must not depend on a font."""
    return " ".join(f"U+{ord(ch):04X}" for ch in text)


def region_of(code_points: tuple[int, ...]) -> str:
    """Returns the two-letter region code spelled by a pair of regional indicators."""
    return "".join(chr(cp - 0x1F1E6 + ord("A")) for cp in code_points)


def subdivision_of(code_points: tuple[int, ...]) -> str:
    """Returns the subdivision id spelled by the tag characters of a tag sequence."""
    return "".join(chr(cp - 0xE0000) for cp in code_points[1:-1])


def classify(code_points: tuple[int, ...]) -> tuple[str, str | None]:
    """Classifies an emoji string.

    Returns (kind, error). kind is 'keycap', 'region', 'subdivision', 'zwj' or 'single';
    error is None when the string is a well-formed, fully-qualified emoji without skin tone.
    """
    if not code_points:
        return "single", "is empty"

    if any(cp in SKIN_TONE_MODIFIERS for cp in code_points):
        return "single", "contains a skin-tone modifier (the app adds tones itself)"

    if code_points[0] in KEYCAP_BASES or KEYCAP in code_points:
        ok = len(code_points) == 3 and code_points[0] in KEYCAP_BASES and code_points[1:] == (VS16, KEYCAP)
        return "keycap", None if ok else "is not a keycap sequence: expected [0-9#*] U+FE0F U+20E3"

    if any(cp in REGIONAL_INDICATORS for cp in code_points):
        if len(code_points) != 2 or not all(cp in REGIONAL_INDICATORS for cp in code_points):
            return "region", "must be exactly two regional indicators"
        region = region_of(code_points)
        return "region", None if region in FLAG_REGIONS else f"'{region}' is not a region with a flag"

    if any(cp in TAG_CHARACTERS or cp == TAG_END for cp in code_points):
        ok = (len(code_points) >= 3 and code_points[0] == TAG_BASE and code_points[-1] == TAG_END
              and all(cp in TAG_CHARACTERS for cp in code_points[1:-1]))
        if not ok:
            return "subdivision", "is not a tag sequence: expected U+1F3F4, tag characters, U+E007F"
        subdivision = subdivision_of(code_points)
        known = subdivision in SUBDIVISION_FLAGS
        return "subdivision", None if known else f"'{subdivision}' is not an RGI subdivision flag"

    # One element, or several joined by ZWJ. Every element is a base, followed by U+FE0F
    # exactly when the base has text presentation by default.
    elements: list[list[int]] = [[]]
    for cp in code_points:
        if cp == ZWJ:
            elements.append([])
        else:
            elements[-1].append(cp)
    kind = "zwj" if len(elements) > 1 else "single"
    for element in elements:
        if not element:
            return kind, "has a zero width joiner with nothing on one side"
        base, rest = element[0], element[1:]
        if base in TEXT_PRESENTATION:
            if rest != [VS16]:
                return kind, f"U+{base:04X} has text presentation and must be followed by U+FE0F"
        elif base in EMOJI_PRESENTATION:
            if rest:
                return kind, f"U+{base:04X} has emoji presentation and must stand alone (no U+FE0F)"
        else:
            return kind, f"U+{base:04X} is not an emoji code point"
    if kind == "zwj" and any(element[0] in GENDER_SIGNS for element in elements[1:]):
        return kind, "is a gendered variant (only person / man / woman code points are listed)"
    return kind, None


def takes_tone(code_points: tuple[int, ...]) -> bool:
    """True when the emoji must be marked "tone".

    The contract of the "tone" flag: one modifier (U+1F3FB to U+1F3FF) goes right after the
    first code point, in place of a U+FE0F that follows it. That gives a valid emoji when the
    first code point is a tone base and the sequence has no second person: 'people holding
    hands' would need a modifier on each of its two people.
    """
    return (bool(code_points) and code_points[0] in TONE_BASES
            and sum(cp in EMOJI_MODIFIER_BASE for cp in code_points) == 1)


def is_zwj_flag(code_points: tuple[int, ...]) -> bool:
    """True for flags built as a ZWJ sequence on the white or the black flag."""
    return ZWJ in code_points and code_points[0] in (WHITE_FLAG, TAG_BASE)


def validate(catalogue) -> list[str]:
    """Returns every violation found in a parsed emoji.json document."""
    errors: list[str] = []
    if not isinstance(catalogue, dict) or set(catalogue) != {"version", "categories"}:
        return ["the document must be an object with exactly 'version' and 'categories'"]
    if catalogue["version"] != FORMAT_VERSION:
        errors.append(f"version must be {FORMAT_VERSION}")
    categories = catalogue["categories"]
    ids = [category.get("id") for category in categories]
    if ids != CATEGORY_IDS:
        errors.append(f"category ids must be {CATEGORY_IDS} in that order, found {ids}")

    seen_emoji: dict[str, str] = {}
    seen_names: dict[str, str] = {}
    total = 0

    for category in categories:
        category_id = category.get("id")
        if set(category) != {"id", "icon", "name", "emoji"}:
            errors.append(f"{category_id}: a category needs exactly id, icon, name and emoji")
            continue

        icon = category["icon"]
        _, problem = classify(tuple(map(ord, icon))) if isinstance(icon, str) else ("single", "is not a string")
        if problem:
            errors.append(f"{category_id}: icon {describe(str(icon))} {problem}")
        name = category["name"]
        if (not isinstance(name, dict) or set(name) != {"en", "da"}
                or not all(isinstance(value, str) and value.strip() for value in name.values())):
            errors.append(f"{category_id}: name needs a non-empty 'en' and 'da'")
        if not category["emoji"]:
            errors.append(f"{category_id}: the category is empty")

        for entry in category["emoji"]:
            total += 1
            emoji, entry_name, keywords = entry.get("e"), entry.get("n"), entry.get("k")
            label = f"{category_id}: '{entry_name}' ({describe(emoji) if isinstance(emoji, str) else emoji})"

            if not set(entry) <= {"e", "n", "k", "tone"} or not {"e", "n", "k"} <= set(entry):
                errors.append(f"{label}: an entry has e, n, k and optionally tone, found {sorted(entry)}")
                continue
            if not isinstance(emoji, str) or not isinstance(entry_name, str) or not isinstance(keywords, list):
                errors.append(f"{label}: e and n must be strings and k a list")
                continue

            code_points = tuple(map(ord, emoji))
            kind, problem = classify(code_points)
            if problem:
                errors.append(f"{label}: emoji {problem}")

            # The same emoji twice, also when one of them is missing its U+FE0F.
            key = emoji.replace(chr(VS16), "")
            if key in seen_emoji:
                errors.append(f"{label}: emoji already listed as '{seen_emoji[key]}'")
            seen_emoji[key] = f"{category_id}/{entry_name}"

            if not entry_name or entry_name != entry_name.strip() or entry_name != entry_name.lower():
                errors.append(f"{label}: name must be non-empty, trimmed and lower case")
            if entry_name in seen_names:
                errors.append(f"{label}: name already used in {seen_names[entry_name]}")
            seen_names[entry_name] = category_id

            if not MIN_KEYWORDS <= len(keywords) <= MAX_KEYWORDS:
                errors.append(f"{label}: has {len(keywords)} keywords, expected {MIN_KEYWORDS} to {MAX_KEYWORDS}")
            if len(set(keywords)) != len(keywords):
                errors.append(f"{label}: has a keyword twice")
            name_words = set(NAME_WORD.findall(entry_name))
            for keyword in keywords:
                if (not isinstance(keyword, str) or not keyword or keyword != keyword.lower()
                        or re.search(r"[\s,|]", keyword)):
                    errors.append(f"{label}: keyword {keyword!r} must be one lower-case word")
                elif keyword in name_words:
                    errors.append(f"{label}: keyword '{keyword}' repeats a word of the name")

            if "tone" in entry and entry["tone"] is not True:
                errors.append(f"{label}: tone is either true or left out")
            elif "tone" in entry and not takes_tone(code_points):
                errors.append(f"{label}: tone is set, but the emoji does not start with a code point "
                              "that takes a skin-tone modifier (or it shows more than one person)")
            elif "tone" not in entry and takes_tone(code_points):
                errors.append(f"{label}: the emoji takes a skin tone, so it must be marked tone")

            if problem:
                continue
            if category_id == "flags":
                if kind == "region":
                    region = region_of(code_points)
                    expected = "flag: " + FLAG_REGIONS[region].lower()
                    if entry_name != expected:
                        errors.append(f"{label}: the regional indicators spell {region}, so the name must be '{expected}'")
                    if not keywords or keywords[0] != region.lower():
                        errors.append(f"{label}: the first keyword must be the region code '{region.lower()}'")
                elif kind == "subdivision":
                    expected = "flag: " + SUBDIVISION_FLAGS[subdivision_of(code_points)]
                    if entry_name != expected:
                        errors.append(f"{label}: the tag characters spell another flag, the name must be '{expected}'")
                elif not is_zwj_flag(code_points) and code_points not in STANDALONE_FLAGS:
                    errors.append(f"{label}: is not a flag (two regional indicators, a subdivision tag "
                                  "sequence, a ZWJ flag or one of the single flag emoji)")
            elif kind in ("region", "subdivision") or is_zwj_flag(code_points) or code_points in STANDALONE_FLAGS:
                errors.append(f"{label}: flags belong in the flags category")

    if total < MINIMUM_TOTAL:
        errors.append(f"the catalogue has {total} emoji, at least {MINIMUM_TOTAL} are required")
    return errors


# --------------------------------------------------------------------------------------------
# Entry point
# --------------------------------------------------------------------------------------------

def main() -> int:
    """Builds, validates and writes (or checks) emoji.json. Returns the process exit code."""
    parser = argparse.ArgumentParser(description="Build and validate the emoji catalogue (emoji.json).")
    parser.add_argument("--out", type=Path, default=DEFAULT_OUTPUT, help="output file (default: %(default)s)")
    parser.add_argument("--check", action="store_true",
                        help="write nothing; fail when the output file differs from what the fragments produce")
    arguments = parser.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")

    try:
        text = render(read_catalogue())
    except FragmentError as error:
        print(f"error: {error}", file=sys.stderr)
        return 1

    # Validate what a consumer will read: the serialised text, parsed back.
    try:
        document = json.loads(text)
    except json.JSONDecodeError as error:
        print(f"error: the generated text is not valid JSON: {error}", file=sys.stderr)
        return 1
    errors = validate(document)

    total = 0
    for category in document["categories"]:
        entries = category["emoji"]
        toned = sum(1 for entry in entries if entry.get("tone"))
        total += len(entries)
        print(f"{category['id']:<11}{len(entries):>5}   (skin tone: {toned})")
    print(f"{'total':<11}{total:>5}")

    if errors:
        for message in errors:
            print(f"error: {message}", file=sys.stderr)
        print(f"{len(errors)} violation(s); nothing written.", file=sys.stderr)
        return 1

    encoded = text.encode("utf-8")
    if arguments.check:
        try:
            current = arguments.out.read_bytes()
        except OSError as error:
            print(f"error: cannot read {arguments.out}: {error}", file=sys.stderr)
            return 1
        if current != encoded:
            print(f"error: {arguments.out} is out of date; run build.py without --check.", file=sys.stderr)
            return 1
        print(f"ok: {arguments.out} is valid and up to date.")
        return 0

    arguments.out.parent.mkdir(parents=True, exist_ok=True)
    arguments.out.write_bytes(encoded)
    print(f"ok: wrote {arguments.out} ({len(encoded)} bytes).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
