#!/usr/bin/env node
// Second opinion on emoji.json, from the Unicode data built into the JavaScript engine.
//
// build.py validates the catalogue with its own embedded tables. This script asks ICU instead:
//   - every "e" and every category icon must be exactly one \p{RGI_Emoji}, which also proves
//     that U+FE0F sits exactly where the fully-qualified form needs it;
//   - every entry marked "tone" must still be an RGI emoji with each of the five skin tones,
//     applied the way the app applies them (see applyTone).
//
// Usage: node verify_rgi.mjs [path/to/emoji.json]        (Node 20 or newer)
// Exit code 0 when everything checks out, 1 otherwise. An emoji newer than the Unicode version
// of the Node in use is reported as "not an RGI emoji"; the version is printed for that reason.

import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const VS16 = '️';
const SKIN_TONES = [0x1F3FB, 0x1F3FC, 0x1F3FD, 0x1F3FE, 0x1F3FF];
const RGI_EMOJI = /^\p{RGI_Emoji}$/v;

/**
 * Applies a skin tone: the modifier goes right after the first code point and replaces a
 * U+FE0F that follows it (U+261D U+FE0F becomes U+261D U+1F3FD).
 */
function applyTone(emoji, modifier) {
  const [first, ...rest] = [...emoji];
  if (rest[0] === VS16) rest.shift();
  return first + String.fromCodePoint(modifier) + rest.join('');
}

const codePoints = (text) =>
  [...text].map((ch) => 'U+' + ch.codePointAt(0).toString(16).toUpperCase().padStart(4, '0')).join(' ');

const defaultPath = join(dirname(fileURLToPath(import.meta.url)), '..', '..', 'src', 'OnScreenKeyboard.App', 'Assets', 'emoji.json');
const path = process.argv[2] ?? defaultPath;
const catalogue = JSON.parse(readFileSync(path, 'utf8'));

const problems = [];
let entries = 0;
let toned = 0;
for (const category of catalogue.categories) {
  if (!RGI_EMOJI.test(category.icon)) {
    problems.push(`${category.id}: icon ${codePoints(category.icon)} is not an RGI emoji`);
  }
  for (const entry of category.emoji) {
    entries++;
    if (!RGI_EMOJI.test(entry.e)) {
      problems.push(`${category.id}: '${entry.n}' ${codePoints(entry.e)} is not an RGI emoji`);
      continue;
    }
    if (!entry.tone) continue;
    toned++;
    for (const modifier of SKIN_TONES) {
      const withTone = applyTone(entry.e, modifier);
      if (!RGI_EMOJI.test(withTone)) {
        problems.push(`${category.id}: '${entry.n}' with a skin tone, ${codePoints(withTone)}, is not an RGI emoji`);
      }
    }
  }
}

console.log(`Unicode ${process.versions.unicode} (Node ${process.versions.node}): ` +
  `${entries} emoji, ${toned} of them with ${SKIN_TONES.length} skin tones each.`);
for (const problem of problems) console.error(`error: ${problem}`);
console.log(problems.length === 0 ? 'ok: every emoji and every toned form is an RGI emoji.' : `${problems.length} problem(s).`);
process.exit(problems.length === 0 ? 0 : 1);
