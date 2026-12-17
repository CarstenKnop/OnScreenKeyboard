#!/usr/bin/env python3
"""Build the full word lists the keyboard ships: da.txt, en-GB.txt and en-US.txt.

Each list is made of three things:

  * which words exist: for Danish the inflected forms of Den Danske Ordbog, for
    English the large Hunspell dictionaries made from SCOWL;
  * how common they are: the number of times a word occurs in the 2018
    OpenSubtitles corpus, from Hermit Dave's FrequencyWords;
  * the hand-written core lists of this project (da/ and en/ next to this file),
    which add names, places, brands, contractions and the right capitals, and
    lift words that people write but do not say in films.

A word of the corpus that no dictionary knows is left out: subtitles are full of
misspellings. A word of a dictionary that the corpus does not have is kept with
the count 0: it is suggested last, but the editor knows that it is spelled right.

The source files are not part of the repository. Download them once into one
folder and unpack the zip files there:

  da_full.txt   https://raw.githubusercontent.com/hermitdave/FrequencyWords/master/content/2018/da/da_full.txt
  en_full.txt   https://raw.githubusercontent.com/hermitdave/FrequencyWords/master/content/2018/en/en_full.txt
  ddo/ddo-fullforms_*.csv      https://korpus.dsl.dk/download/ddo-fullform.zip
  us/en_US-large.dic and .aff  https://github.com/en-wl/wordlist/releases (hunspell-en_US-large-*.zip)
  gb/en_GB-large.dic and .aff  https://github.com/en-wl/wordlist/releases (hunspell-en_GB-large-*.zip)

Licences: src/OnScreenKeyboard.App/Dictionaries/LICENSE.txt.

Usage:
    python tools/wordlists/build_full.py SOURCE_FOLDER [--out-dir PATH]
"""

from __future__ import annotations

import argparse
import math
import re
import subprocess
import sys
import tempfile
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).resolve().parent
DEFAULT_OUT_DIR = HERE.parents[1] / "src" / "OnScreenKeyboard.App" / "Dictionaries"

WORD = re.compile(r"^[^\W\d_](?:[^\W\d_]|['-](?=[^\W\d_]))*$")

# Films talk about murder and hell more than people do when they write. The core lists are ordered for
# messages, e-mail and search: a core word gets the middle (geometric mean) of what the corpus and its place in
# the core list say, and a word outside the core lists, however often films say it, only this much of its count.
OUTSIDE_CORE = 0.4

# A name of the English dictionaries goes into the Danish list when the Danish corpus has it this often.
MIN_FOREIGN_NAME = 150


# "n't" words by what is left of them in the corpus, with the share of the count that is the plain word ("won").
NOT_STEMS = {
    "don": 0.002, "didn": 0, "doesn": 0, "isn": 0, "wasn": 0, "wouldn": 0, "couldn": 0, "shouldn": 0,
    "haven": 0.01, "hasn": 0, "hadn": 0, "aren": 0, "weren": 0, "won": 0.12, "ain": 0, "mustn": 0, "needn": 0,
}

# About how the other endings spread over the words they follow.
ENDING_SHARES = {
    "'m": {"i": 1.0},
    "'re": {"you": 0.56, "we": 0.23, "they": 0.19},
    "'ll": {"i": 0.5, "you": 0.14, "we": 0.13, "he": 0.06, "it": 0.05, "she": 0.04, "they": 0.04, "that": 0.02},
    "'ve": {"i": 0.52, "you": 0.24, "we": 0.15, "they": 0.06},
    "'d": {"i": 0.48, "you": 0.18, "he": 0.09, "we": 0.06, "she": 0.06, "they": 0.05},
    "'s": {
        "it": 0.24, "that": 0.18, "he": 0.11, "what": 0.08, "let": 0.07, "there": 0.055, "she": 0.055,
        "who": 0.02, "here": 0.02, "where": 0.015, "how": 0.01,
    },
}

VULGAR = re.compile(r"^(?:mother)?fuck", re.IGNORECASE)


def read_counts(path: Path) -> dict[str, int]:
    """Read ``word count`` lines."""
    counts: dict[str, int] = {}
    with path.open(encoding="utf-8") as lines:
        for line in lines:
            word, _, count = line.rstrip("\n").rpartition(" ")
            if word:
                counts[word.replace("’", "'")] = int(count)
    return counts


def join_contractions(corpus: dict[str, int]) -> None:
    """The English corpus has "don't" as "don" and "'t": give the whole words their counts back."""
    for stem, real_word_share in NOT_STEMS.items():
        count = corpus.get(stem, 0)
        corpus[f"{stem}'t"] = round(count * (1 - real_word_share))
        corpus[stem] = round(count * real_word_share)
    corpus["can't"] = max(0, corpus["'t"] - sum(corpus[f"{stem}'t"] for stem in NOT_STEMS))
    for ending, shares in ENDING_SHARES.items():
        for start, share in shares.items():
            corpus[start + ending] = round(corpus[ending] * share)


def read_core(path: Path) -> list[tuple[str, int]]:
    """Read a list built from the hand-written fragments."""
    core = []
    for line in path.read_text(encoding="utf-8").splitlines():
        if line and not line.startswith("#"):
            word, count = line.split("\t")
            core.append((word, int(count)))
    return core


def read_danish_forms(folder: Path) -> set[str]:
    """Read the inflected forms of Den Danske Ordbog, without phrases, prefixes and symbols."""
    forms = set()
    for path in folder.glob("ddo-fullforms_*.csv"):
        with path.open(encoding="utf-8") as lines:
            for line in lines:
                form, _, _, word_class, _ = line.rstrip("\n").split("\t")
                if word_class in ("præfiks", "førsteled", "symbol") or not WORD.match(form):
                    continue
                forms.add(form)
    if not forms:
        sys.exit(f"no ddo-fullforms_*.csv in {folder}")
    return forms


def read_hunspell(stem: Path) -> tuple[set[str], set[str]]:
    """Expand a Hunspell dictionary with single prefixes and suffixes; also return the words it would not suggest."""
    rules: dict[str, list[tuple[str, str, str, re.Pattern[str]]]] = defaultdict(list)
    cross: dict[str, bool] = {}
    no_suggest = ""
    for line in stem.with_suffix(".aff").read_text(encoding="utf-8").splitlines():
        parts = line.split()
        if not parts:
            continue
        if parts[0] == "NOSUGGEST":
            no_suggest = parts[1]
        elif parts[0] in ("PFX", "SFX"):
            if len(parts) == 4 and parts[3].isdigit():
                cross[parts[1]] = parts[2] == "Y"
            elif len(parts) >= 5:
                kind, flag, strip, add, condition = parts[:5]
                strip = "" if strip == "0" else strip
                add = "" if add == "0" else add
                pattern = re.compile(f"^{condition}" if kind == "PFX" else f"{condition}$")
                rules[flag].append((kind, strip, add, pattern))

    words: set[str] = set()
    hidden: set[str] = set()
    for line in stem.with_suffix(".dic").read_text(encoding="utf-8").splitlines()[1:]:
        word, _, flags = line.strip().partition("/")
        if not WORD.match(word) or (len(word) == 1 and word not in "aI"):
            continue
        made = {word}
        stems = [word]
        for flag in flags:
            for kind, strip, add, pattern in rules.get(flag, []):
                if kind == "PFX" and pattern.search(word):
                    made.add(add + word)
                    stems.append(add + word)
        for flag in flags:
            # The possessive ('s) goes on nearly every noun: the corpus and the core list have the common ones.
            if flag == "M":
                continue
            for kind, strip, add, pattern in rules.get(flag, []):
                if kind != "SFX":
                    continue
                for base in stems if cross.get(flag) else [word]:
                    if pattern.search(base) and (not strip or base.endswith(strip)):
                        made.add((base[: -len(strip)] if strip else base) + add)
        words |= made
        if no_suggest and no_suggest in flags:
            hidden |= made
    return words, hidden


def merge(
    valid: set[str],
    corpus: dict[str, int],
    core: list[tuple[str, int]],
    hidden: set[str] = frozenset(),
) -> dict[str, int]:
    """Give every valid and every core word its count."""
    by_key: dict[str, list[str]] = defaultdict(list)
    for word in valid:
        by_key[word.lower()].append(word)

    result: dict[str, int] = {}
    for key, spellings in by_key.items():
        count = corpus.get(key, 0)
        spellings.sort(key=lambda w: (w != key, w))
        for position, word in enumerate(spellings):
            # The corpus is in lower case. Of "polish" and "Polish" the plain one gets the count and the
            # other a share of it: the keyboard offers it, but not first.
            # Of "in" and "IN" (Indiana), or "he" and "He" (helium), only the plain one is worth suggesting.
            code = position > 0 and (word.isupper() or len(word) <= 2)
            result[word] = 0 if word in hidden or code else count if position == 0 else min(count // 20, 2000)

    corpus_total = sum(corpus.get(key, 0) for key in by_key)
    core_total = sum(count for _, count in core)
    scale = corpus_total / core_total
    core_words = {word for word, _ in core}
    core_keys = {word.lower() for word in core_words}
    for word in result:
        if word.lower() not in core_keys:
            result[word] = math.ceil(result[word] * OUTSIDE_CORE)

    def blend(core_count: int, corpus_count: int) -> int:
        # A core word the corpus hardly has (a brand, a place) still keeps a tenth of its place.
        wanted = core_count * scale
        return round(math.sqrt(wanted * max(corpus_count, wanted / 100)))
    for word, count in core:
        # The hand-written list knows the capitals: its spelling replaces one that differs only in case.
        twins = [w for w in by_key.get(word.lower(), []) if w != word and w in result]
        best = max([corpus.get(word.lower(), 0)] + [result[w] for w in twins])
        if word.islower():
            result[word] = blend(count, best)
        else:
            lower = word.lower()
            if lower in result and (len(lower) == 1 or "'" in lower):
                result[word] = blend(count, best)
                del result[lower]
            elif lower in result and lower in core_words:
                # A name that is also a common word ("Mark", "mark"): both stay, the word first.
                result[word] = min(blend(count, result.get(word, 0)), result[lower] // 2)
            elif lower in result and word.isupper():
                # "US" beside "us": the corpus cannot tell them apart.
                result[word] = min(blend(count, 0), result[lower] // 4)
            elif lower in result:
                # A name that is also a rare word ("Jack", "jack"): what the corpus counted is the name.
                result[word] = blend(count, best)
                result[lower] = corpus.get(lower, 0) // 20
            else:
                result[word] = blend(count, best)
                for twin in twins:
                    result.pop(twin, None)
    return result


def build_danish(source: Path, english_names: set[str], core: list[tuple[str, int]]) -> dict[str, int]:
    corpus = read_counts(source / "da_full.txt")
    forms = read_danish_forms(source / "ddo")
    known = {form.lower() for form in forms}

    # Genitives that nobody used: the editor accepts an s after any known word, so they need no line.
    forms = {
        form
        for form in forms
        if form.lower() in corpus or not (form.endswith("s") and form[:-1].lower() in known and len(form) > 4)
    }

    result = merge(forms, corpus, core, {form for form in forms if VULGAR.match(form)})
    have = {word.lower() for word in result}
    for name in english_names:
        count = corpus.get(name.lower(), 0)
        if count >= MIN_FOREIGN_NAME and name.lower() not in have:
            # Films are full of John and Jack; Danish text less so.
            result[name] = count // 10
    return result


def build_english(source: Path, stem: str, core: list[tuple[str, int]]) -> tuple[dict[str, int], set[str]]:
    corpus = read_counts(source / "en_full.txt")
    join_contractions(corpus)
    words, hidden = read_hunspell(source / stem)
    lower = {word for word in words if word.islower()}
    names = {word for word in words if word.istitle() and word.lower() not in lower}
    return merge(words, corpus, core, hidden), names


def write(path: Path, language: str, words: dict[str, int], sources: str) -> None:
    ordered = sorted(words.items(), key=lambda item: (-item[1], item[0].lower(), item[0]))
    lines = [
        f"# {language} word list of the on-screen keyboard: word, TAB, count; most common first.",
        f"# Made by tools/wordlists/build_full.py from {sources}.",
        "# Licence: Creative Commons Attribution-ShareAlike 4.0; see LICENSE.txt in this folder.",
    ]
    lines += [f"{word}\t{count}" for word, count in ordered]
    path.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    used = sum(1 for count in words.values() if count)
    print(f"{path.name}: {len(words)} words, {used} with a count, {path.stat().st_size / 1e6:.1f} MB")


def main() -> int:
    parser = argparse.ArgumentParser(description="Build the full Danish and English word lists.")
    parser.add_argument("source", type=Path, help="folder with the downloaded source files")
    parser.add_argument("--out-dir", type=Path, default=DEFAULT_OUT_DIR, help=f"output folder (default: {DEFAULT_OUT_DIR})")
    args = parser.parse_args()

    with tempfile.TemporaryDirectory() as temp:
        folder = Path(temp)
        subprocess.run([sys.executable, str(HERE / "da" / "build.py"), "--output", str(folder / "da.txt")], check=True, stdout=subprocess.DEVNULL)
        subprocess.run([sys.executable, str(HERE / "en" / "build.py"), "--out-dir", str(folder)], check=True, stdout=subprocess.DEVNULL)
        core = {name: read_core(folder / f"{name}.txt") for name in ("da", "en-GB", "en-US")}

    us, names = build_english(args.source, "us/en_US-large", core["en-US"])
    gb, _ = build_english(args.source, "gb/en_GB-large", core["en-GB"])
    da = build_danish(args.source, names, core["da"])

    frequency = "FrequencyWords (OpenSubtitles 2018)"
    write(args.out_dir / "en-US.txt", "English (US)", us, f"SCOWL, {frequency} and this project's own lists")
    write(args.out_dir / "en-GB.txt", "English (UK)", gb, f"SCOWL, {frequency} and this project's own lists")
    write(args.out_dir / "da.txt", "Danish", da, f"Den Danske Ordbog's word forms (DSL), {frequency} and this project's own lists")
    return 0


if __name__ == "__main__":
    sys.exit(main())
