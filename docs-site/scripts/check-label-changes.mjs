// On a pull request: when the change removes or rewords a string that a user page names, that page has to change too, or
// the pull request needs the docs-ok label.
//
// Limits: it sees whole strings in quotes. A name built from parts, a changed behavior behind an unchanged name, and a
// new feature are not seen. A name that is also used elsewhere in the source can be listed although its screen did not
// change; that is what docs-ok is for.
//
//   BASE=<commit> [PR_LABELS=a,b] node scripts/check-label-changes.mjs
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { key, pageLabels, SOURCES, userPages } from './lib/labels.mjs';
import { removedLabels } from './lib/removed.mjs';

const SITE = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const ROOT = path.resolve(SITE, '..');
const DOCS = path.join(SITE, 'src', 'content', 'docs');
const base = process.env.BASE;
if (!base) throw new Error('Set BASE to the commit the pull request starts from.');
const git = (...args) => execFileSync('git', ['-C', ROOT, ...args], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });

const pages = new Map(); // key -> Map(page -> "page:line")
for (const file of userPages(DOCS)) {
  const rel = path.relative(ROOT, file).replace(/\\/g, '/');
  for (const l of pageLabels(fs.readFileSync(file, 'utf8'))) {
    const k = key(l.label, true);
    if (!pages.has(k)) pages.set(k, new Map());
    if (!pages.get(k).has(rel)) pages.get(k).set(rel, { at: `${rel}:${l.line}`, label: l.label });
  }
}
const gone = removedLabels(git('diff', '-U0', '--no-renames', `${base}...HEAD`, '--', ...SOURCES), new Set(pages.keys()));
const changed = new Set(git('diff', '--name-only', `${base}...HEAD`).split('\n'));
const stale = [];
for (const k of gone) for (const [page, where] of pages.get(k)) if (!changed.has(page)) stale.push(where);

if (!stale.length) {
  console.log('label changes: no user page names something this change removed or reworded.');
} else if ((process.env.PR_LABELS || '').split(',').includes('docs-ok')) {
  console.log(`label changes: skipped by the docs-ok label. Pages that would have been listed:\n${stale.map((s) => `  ${s.at}: "${s.label}"`).join('\n')}`);
} else {
  console.log('This change removes or rewords these strings, and the pages that name them did not change:');
  for (const s of stale) console.log(`  ${s.at}: "${s.label}"`);
  console.log('\nRead each place. Update the page, or add the docs-ok label to the pull request if it is still right.');
  process.exit(1);
}
