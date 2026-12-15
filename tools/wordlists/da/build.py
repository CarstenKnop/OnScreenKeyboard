#!/usr/bin/env python3
"""Build the Danish starter word list for the on-screen keyboard's word prediction.

Input: the fragment files next to this script, named ``<band>-<nn>-<theme>.txt``
(for example ``0-00-top.txt`` or ``3-21-nouns-people-health.txt``). A fragment
holds one entry per line; blank lines and lines starting with ``#`` are ignored.

Bands: 0 = the hand-ordered top of the list, 1 = the rest of the core
vocabulary, 2 = common words by theme, 3 = everyday words by theme, 4 = less
frequent words, mostly compounds.

Order of the output:
  * Bands are concatenated in ascending order (band 0 = most frequent words).
  * Inside a band the fragments are interleaved proportionally: every fragment
    keeps its own order and is spread evenly over the whole band, so that for
    example the names of band 2 do not all rank above or below the nouns of
    band 2. A band with a single fragment is therefore copied as it is.
  * Duplicates are removed, keeping the first occurrence. The comparison ignores
    letter case, so the output never holds two entries that differ only in
    case ("Hans" / "hans"). Such an entry keeps the rank of its first
    occurrence and is written in lower case when a lower-case variant exists,
    because a keyboard can capitalise a lower-case entry but not the reverse.

Rejected (reported on stderr and left out): entries containing spaces, digits or
any character other than the Danish letters, the accented letters e-acute,
e-grave, u-umlaut, a-umlaut and o-umlaut, apostrophe and hyphen; entries that do
not start and end with a letter.

Output: UTF-8 without BOM, LF line ends, a comment line followed by one
``word<TAB>count`` line per entry, most frequent first. The count is a
pseudo-frequency derived from the 1-based rank:
``count = round(20000000 / (rank + 2.7))``.

With ``--check`` nothing is written: the list is built in memory and compared
byte for byte with the output file. The exit code is 0 when they are identical
and 1 when the file is missing or differs (the first differing line is shown).

Usage:
    python tools/wordlists/da/build.py [--output PATH] [--strict] [--check]
"""

from __future__ import annotations

import argparse
import re
import sys
import unicodedata
from dataclasses import dataclass
from pathlib import Path

HEADER = (
    "# Danish starter word list (demo quality, generated). "
    "Replace with a corpus-based list for release."
)

FRAGMENT_DIR = Path(__file__).resolve().parent
DEFAULT_OUTPUT = (
    FRAGMENT_DIR.parents[2] / "src" / "OnScreenKeyboard.App" / "Dictionaries" / "da.txt"
)

FRAGMENT_NAME = re.compile(r"^(?P<band>\d)-(?P<seq>\d\d)-[a-z0-9-]+\.txt$")

LETTERS = "A-Za-zÆØÅæøåÉÈÜÄÖéèüäö"
VALID_ENTRY = re.compile(rf"^[{LETTERS}](?:[{LETTERS}'-]*[{LETTERS}])?$")


@dataclass(frozen=True)
class Entry:
    """One accepted fragment line and where it came from."""

    word: str
    source: str
    line: int


@dataclass(frozen=True)
class Rejection:
    """One fragment line that failed validation."""

    text: str
    source: str
    line: int
    reason: str


def describe_problem(text: str) -> str | None:
    """Return why ``text`` is not a valid entry, or None when it is valid."""
    if any(ch.isspace() for ch in text):
        return "contains whitespace"
    if any(ch.isdigit() for ch in text):
        return "contains a digit"
    if not VALID_ENTRY.match(text):
        bad = sorted({ch for ch in text if not re.match(rf"[{LETTERS}'-]", ch)})
        if bad:
            return "contains " + ", ".join(f"U+{ord(ch):04X}" for ch in bad)
        return "must start and end with a letter"
    return None


def read_fragment(path: Path) -> tuple[list[Entry], list[Rejection]]:
    """Read one fragment file into accepted entries and rejections."""
    entries: list[Entry] = []
    rejections: list[Rejection] = []
    text = path.read_text(encoding="utf-8-sig")
    for number, raw in enumerate(text.splitlines(), start=1):
        line = unicodedata.normalize("NFC", raw.strip())
        if not line or line.startswith("#"):
            continue
        problem = describe_problem(line)
        if problem is None:
            entries.append(Entry(line, path.name, number))
        else:
            rejections.append(Rejection(line, path.name, number, problem))
    return entries, rejections


def interleave(fragments: list[list[Entry]]) -> list[Entry]:
    """Merge the fragments of one band, spreading each evenly over the band.

    Entry ``i`` of a fragment with ``n`` entries gets the position ``(i + 0.5) / n``;
    the merged band is sorted by that position, earlier fragments first on a tie.
    """
    keyed: list[tuple[float, int, int, Entry]] = []
    for order, fragment in enumerate(fragments):
        size = len(fragment)
        for index, entry in enumerate(fragment):
            keyed.append(((index + 0.5) / size, order, index, entry))
    keyed.sort(key=lambda item: item[:3])
    return [item[3] for item in keyed]


def pseudo_count(rank: int) -> int:
    """Return round(20000000 / (rank + 2.7)) for a 1-based rank, in exact integer maths."""
    denominator = 10 * rank + 27
    return (2 * 200_000_000 + denominator) // (2 * denominator)


@dataclass
class Assembly:
    """The merged word list and what happened while it was assembled."""

    words: list[str]
    fragment_count: int
    lines_read: int
    rejections: list[Rejection]
    duplicates: int
    case_variants: list[str]


def assemble(paths: list[Path]) -> Assembly:
    """Read the fragments, merge them band by band and remove duplicates."""
    bands: dict[int, list[list[Entry]]] = {}
    rejections: list[Rejection] = []
    raw_total = 0
    for path in paths:
        entries, rejected = read_fragment(path)
        rejections.extend(rejected)
        raw_total += len(entries)
        band = int(FRAGMENT_NAME.match(path.name)["band"])
        bands.setdefault(band, []).append(entries)
        print(f"  {path.name:<34} {len(entries):>5} entries")

    words: list[str] = []
    position: dict[str, int] = {}
    duplicates = 0
    case_variants: list[str] = []
    for band in sorted(bands):
        for entry in interleave(bands[band]):
            key = entry.word.lower()
            index = position.get(key)
            if index is None:
                position[key] = len(words)
                words.append(entry.word)
                continue
            duplicates += 1
            kept = words[index]
            if kept == entry.word:
                continue
            if entry.word == key:
                words[index] = entry.word
                case_variants.append(f"{kept} (kept {entry.word})")
            else:
                case_variants.append(f"{entry.word} (kept {kept})")

    return Assembly(
        words=words,
        fragment_count=len(paths),
        lines_read=raw_total + len(rejections),
        rejections=rejections,
        duplicates=duplicates,
        case_variants=case_variants,
    )


def render(words: list[str]) -> bytes:
    """Return the bytes of the output file for the given words, most frequent first."""
    lines = [HEADER]
    lines.extend(f"{word}\t{pseudo_count(rank)}" for rank, word in enumerate(words, start=1))
    return ("\n".join(lines) + "\n").encode("utf-8")


def first_difference(expected: bytes, actual: bytes) -> str:
    """Describe the first line where two renderings of the word list differ."""
    expected_lines = expected.decode("utf-8", errors="replace").splitlines()
    actual_lines = actual.decode("utf-8", errors="replace").splitlines()
    for number, (wanted, found) in enumerate(zip(expected_lines, actual_lines), start=1):
        if wanted != found:
            return f"line {number}: file has {found!r}, fragments give {wanted!r}"
    if len(expected_lines) != len(actual_lines):
        return f"the file has {len(actual_lines)} lines, the fragments give {len(expected_lines)}"
    return "same lines, but the line ends, the final newline or the encoding differ"


def build(output: Path, strict: bool, check: bool) -> int:
    """Build the word list, or with ``check`` compare it with ``output``; return the exit code."""
    paths = sorted(p for p in FRAGMENT_DIR.glob("*.txt") if FRAGMENT_NAME.match(p.name))
    ignored = sorted(
        p.name for p in FRAGMENT_DIR.glob("*.txt") if not FRAGMENT_NAME.match(p.name)
    )
    if not paths:
        print(f"error: no fragment files found in {FRAGMENT_DIR}", file=sys.stderr)
        return 2

    assembly = assemble(paths)
    for name in ignored:
        print(f"warning: {name} does not match <band>-<nn>-<theme>.txt, ignored", file=sys.stderr)
    for rejection in assembly.rejections:
        print(
            f"rejected: {rejection.source}:{rejection.line}: "
            f"{rejection.text!r} ({rejection.reason})",
            file=sys.stderr,
        )
    if strict and assembly.rejections:
        print(
            f"error: {len(assembly.rejections)} rejected entries, nothing written",
            file=sys.stderr,
        )
        return 1

    print(f"fragments: {assembly.fragment_count}, lines read: {assembly.lines_read}")
    print(f"rejected: {len(assembly.rejections)}, duplicates removed: {assembly.duplicates}")
    if assembly.case_variants:
        print(
            f"dropped as case variants ({len(assembly.case_variants)}): "
            + ", ".join(assembly.case_variants)
        )

    content = render(assembly.words)
    if check:
        if not output.is_file():
            print(f"check failed: {output} does not exist", file=sys.stderr)
            return 1
        current = output.read_bytes()
        if current != content:
            print(
                f"check failed: {output} differs from the fragments "
                f"({first_difference(content, current)})",
                file=sys.stderr,
            )
            return 1
        print(
            f"check passed: {output} matches the fragments byte for byte "
            f"({len(assembly.words)} entries)"
        )
        return 0

    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(content)
    print(f"total: {len(assembly.words)} entries written to {output}")
    return 0


def main() -> int:
    """Parse the command line and run the build."""
    parser = argparse.ArgumentParser(description="Build the Danish starter word list (da.txt).")
    parser.add_argument(
        "--output",
        type=Path,
        default=DEFAULT_OUTPUT,
        help=f"file to write or, with --check, to compare (default: {DEFAULT_OUTPUT})",
    )
    parser.add_argument(
        "--strict",
        action="store_true",
        help="fail without writing when any entry is rejected",
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="write nothing; exit 0 when the output file matches the fragments byte for byte, "
        "1 when it is missing or differs",
    )
    arguments = parser.parse_args()
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(errors="backslashreplace")
    return build(arguments.output, arguments.strict, arguments.check)


if __name__ == "__main__":
    sys.exit(main())
