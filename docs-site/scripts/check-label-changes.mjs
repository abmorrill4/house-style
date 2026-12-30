// On a pull request: when the change takes a string that a user page names out of the source, that page has to change
// too, or the pull request needs the docs-ok label.
//
// Limits: it sees whole strings. A name built from parts, a name still used somewhere else in the source, a changed
// behavior behind an unchanged name, and a new feature are not seen.
//
// With DOCS_CHECKS=warn (set in build.yml) the findings are warnings and the run passes.
//
//   BASE=<commit> [PR_LABELS=a,b] node scripts/check-label-changes.mjs
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { key, literalsAt, pageLabels, userPages } from './lib/labels.mjs';
import { removedLabels } from './lib/removed.mjs';

const SITE = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const ROOT = path.resolve(SITE, '..');
const DOCS = path.join(SITE, 'src', 'content', 'docs');
if (!process.env.BASE) throw new Error('Set BASE to the commit the pull request starts from.');
const git = (...args) => execFileSync('git', ['-C', ROOT, ...args], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
const base = git('merge-base', process.env.BASE, 'HEAD').trim();

const pages = new Map(); // key -> Map(page -> "page:line")
for (const file of userPages(DOCS)) {
  const rel = path.relative(ROOT, file).replace(/\\/g, '/');
  for (const l of pageLabels(fs.readFileSync(file, 'utf8'))) {
    const k = key(l.label, true);
    if (!pages.has(k)) pages.set(k, new Map());
    if (!pages.get(k).has(rel)) pages.get(k).set(rel, { at: `${rel}:${l.line}`, file: rel, line: l.line, label: l.label });
  }
}
const gone = removedLabels(literalsAt(git, base, true), literalsAt(git, 'HEAD', true), new Set(pages.keys()));
const changed = new Set(git('diff', '--name-only', base, 'HEAD').split('\n'));
const stale = [];
for (const k of gone) for (const [page, where] of pages.get(k)) if (!changed.has(page)) stale.push(where);
const list = stale.map((s) => `  ${s.at}: "${s.label}"`).join('\n');

if (!stale.length) {
  console.log('label changes: no user page names something this change took out.');
} else if ((process.env.PR_LABELS || '').split(',').includes('docs-ok')) {
  console.log(`label changes: skipped by the docs-ok label. Pages that would have been listed:\n${list}`);
} else {
  console.log(`This change takes these strings out of the product, and the pages that name them did not change:\n${list}`);
  console.log('\nRead each place. Update the page, or add the docs-ok label to the pull request if it is still right.');
  if (process.env.DOCS_CHECKS !== 'warn') process.exit(1);
  for (const s of stale) console.log(`::warning file=${s.file},line=${s.line},title=Page names a changed string::"${s.label}" was taken out of the product, and this page did not change.`);
  console.log('DOCS_CHECKS is warn, so this does not fail.');
}
