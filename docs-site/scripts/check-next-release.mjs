// Warns, and never fails: for each note in changes/ that is not released yet, the user pages that describe what it adds
// and have no "Coming in the next release" note (::next-release, see next-release.mjs).
//
// Limits: a page is matched to a note by a new name the note and the page both use, or because the change that added the
// note also edited the page. A changed behavior described in other words is not found, and an edit that only corrects
// a page is listed too.
//
//   node scripts/check-next-release.mjs
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { literalsOnLine, matcher, pageLabels, SOURCES, userPages } from './lib/labels.mjs';
import { newestTag } from './lib/releases.mjs';

const SITE = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const ROOT = path.resolve(SITE, '..');
const git = (...args) => execFileSync('git', ['-C', ROOT, ...args], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });

const version = newestTag(ROOT);
if (!version) {
  console.log('next release: this checkout has no release tags, so there is nothing to compare with.');
  process.exit(0);
}
const tag = `v${version}`;
const notes = git('diff', '--name-only', '--diff-filter=A', tag, 'HEAD', '--', 'changes')
  .split('\n')
  .filter((f) => f.endsWith('.md') && f !== 'changes/README.md');

// The names on user pages that the released source does not have.
const before = git('grep', '--no-color', '-e', '"', '-e', "'", tag, '--', ...SOURCES)
  .split('\n')
  .flatMap((l) => {
    const m = /^[^:]+:([^:]+):(.*)$/.exec(l);
    return m ? literalsOnLine(m[2], m[1]) : [];
  });
const existed = matcher(before);

const pages = userPages(path.join(SITE, 'src', 'content', 'docs')).map((file) => {
  const text = fs.readFileSync(file, 'utf8');
  return {
    file: path.relative(ROOT, file).replace(/\\/g, '/'),
    marked: /^::next-release/m.test(text),
    added: new Map(pageLabels(text).filter((l) => !existed(l.key)).map((l) => [l.key, l.label])),
  };
});

const out = [];
for (const note of notes) {
  const words = fs.readFileSync(path.join(ROOT, note), 'utf8').toLowerCase();
  const merge = git('log', '--first-parent', '--diff-merges=first-parent', '--diff-filter=A', '--format=@%H', '--name-only', `${tag}..HEAD`, '--', note)
    .split('\n')
    .find((l) => l.startsWith('@'));
  const edited = new Set(merge ? git('diff', '--name-only', `${merge.slice(1)}^1`, merge.slice(1), '--', 'docs-site/src/content').split('\n') : []);
  for (const page of pages) {
    if (page.marked) continue;
    const shared = [...page.added].filter(([k]) => new RegExp(`(?<![a-z])${k.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}(?![a-z])`).test(words)).map(([, label]) => label);
    if (shared.length) out.push({ note, page: page.file, why: `both name ${shared.join(', ')}` });
    else if (edited.has(page.file)) out.push({ note, page: page.file, why: 'edited together with the note' });
  }
}

for (const w of out) {
  console.log(`${w.note}: ${w.page} has no ::next-release note (${w.why}).`);
  if (process.env.GITHUB_ACTIONS) console.log(`::warning file=${w.page},title=Not released yet::${w.note} is not released, and this page has no next-release note (${w.why}).`);
}
console.log(`next release: ${notes.length} notes since ${tag}, ${out.length} pages to look at.`);
if (out.length && process.env.GITHUB_STEP_SUMMARY) {
  fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Pages that may need a "Coming in the next release" note\n\n${out.map((w) => `- \`${w.page}\` for \`${w.note}\` (${w.why})`).join('\n')}\n`);
}
