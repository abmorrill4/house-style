import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { bullets, changeOf, drop, fillPage, finishedSection, judge, markedTexts, recentReleases, releasedSection, stale, unreleased } from '../lib/roadmap.mjs';

const release = (version, body) => ({ version, date: '2026-12-24T00:00:00Z', body });

test('bullets take their kind from a Kind line or a heading, and join wrapped lines', () => {
  assert.deepEqual(bullets('Kind: Fixed\n- One line\n  wrapped.\n<!-- roadmap: AI -->\n'), [{ kind: 'Fixed', text: 'One line wrapped.' }]);
  assert.deepEqual(bullets('#### New\n\n- A.\n\n#### Fixed\n\n- B.').map((b) => b.kind), ['New', 'Fixed']);
});

test('recently released is the last three releases, three items each, New then Improved then Fixed', () => {
  const body = '### Fixed\n\n- F.\n\n### Improved\n\n- I one.\n- I two.\n\n### New\n\n- N.';
  const releases = [release('0.3.22', '### Fixed\n\n- Only a fix.'), ...['0.3.21', '0.3.20', '0.3.19'].map((v) => release(v, body))];
  const recent = recentReleases(releases);
  assert.deepEqual(recent.map((r) => r.version), ['0.3.22', '0.3.21', '0.3.20']);
  assert.deepEqual(recent[0].notable.map((b) => b.text), ['Only a fix.']);
  assert.deepEqual(recent[1].notable.map((b) => b.text), ['N.', 'I one.', 'I two.']);
  assert.match(releasedSection(recent), /### Version 0\.3\.22\n\n\*24 December 2026\*\n\n- Only a fix\./);
});

test('after 0.3.22 a release shows only what a marked note says', () => {
  const marked = markedTexts(['Kind: New\n- Shown.\n<!-- roadmap: Lint -->', 'Kind: New\n- Not shown.']);
  const recent = recentReleases([release('0.3.23', '### New\n\n- Shown.\n- Not shown.')], marked);
  assert.deepEqual(recent[0].notable.map((b) => b.text), ['Shown.']);
});

const note = (...texts) => `Kind: New\n${texts.map((t) => `- ${t}`).join('\n')}\n<!-- roadmap: AI -->`;
const shown = (notes, body) => recentReleases([release('1.0.0', body)], markedTexts(notes))[0].notable.map((b) => b.text);

test('a release takes one bullet from each note before any second one, New first', () => {
  const notes = [note('A1.', 'A2.', 'A3.'), note('B1.', 'B2.'), note('C1.', 'C2.')];
  assert.deepEqual(shown(notes, '### New\n\n- A1.\n- A2.\n- A3.\n- B1.\n- B2.\n- C1.\n- C2.'), ['A1.', 'B1.', 'C1.']);
  assert.deepEqual(shown(notes, '### Fixed\n\n- C1.\n\n### New\n\n- A1.\n- A2.\n- B1.'), ['A1.', 'B1.', 'C1.']);
  assert.deepEqual(shown(notes.slice(0, 2), '### New\n\n- A1.\n- A2.\n- A3.\n- B1.'), ['A1.', 'A2.', 'B1.']);
});

test('one note, or fewer than three bullets, shows what there is', () => {
  assert.deepEqual(shown([note('A1.', 'A2.', 'A3.', 'A4.')], '### New\n\n- A1.\n- A2.\n- A3.\n- A4.'), ['A1.', 'A2.', 'A3.']);
  assert.deepEqual(shown([note('A1.'), note('B1.')], '### New\n\n- A1.\n- B1.'), ['A1.', 'B1.']);
});

test('0.3.24 shows a gateway line, New Topic and the description', () => {
  const notes = ['gateway-models', 'new-topic', 'write-description']
    .map((n) => fs.readFileSync(new URL(`../../../changes/${n}.md`, import.meta.url), 'utf8'));
  const body = `### New\n\n${notes.flatMap((n) => bullets(n).map((b) => `- ${b.text}`)).join('\n')}`;
  const recent = recentReleases([release('0.3.24', body)], markedTexts(notes))[0].notable.map((b) => b.text);
  assert.deepEqual(recent.map((t) => t.split(' ').slice(0, 2).join(' ')), ['With your', 'New Topic', 'Topic Metadata']);
});

test('finished lists only new features of marked notes, under their group', () => {
  const items = unreleased([
    'Kind: New\n- A provider.\n<!-- roadmap: AI -->',
    'Kind: New\n- A rule.\n<!-- roadmap: Team style guide -->',
    'Kind: New\n- No marker.',
    'Kind: Fixed\n- A fix.\n<!-- roadmap: Lint -->',
  ]);
  assert.deepEqual(items.map((i) => i.group), ['AI', 'Team style guide']);
  assert.match(finishedSection(items), /^## Finished, not yet released\n\n### Team style guide\n\n- A rule\./);
  assert.equal(finishedSection([]), '');
});

const page = '## Now\n\n### AI\n\n- Import rules. <!-- note: rules-file-import -->\n\n## Next\n\n- Fix the pane. ([#5](https://github.com/x/y/issues/5)) <!-- issue: 5 -->\n- No key here.\n\n## Later\n\n- Old thing.\n\n<!-- finished -->\n\n<!-- recently-released -->\n';
const done = () => stale(page, [release('1.0.0', '- Old thing.')], new Set(['rules-file-import']), new Set(['5']));
const change = (files, text = '') => changeOf(files, text);

test('a line is done when its note exists, its issue is closed or a release has its words', () => {
  assert.deepEqual(stale(page, []), []);
  assert.deepEqual(done().map((f) => f.text), ['Import rules.', 'Fix the pane.']);
  assert.deepEqual(stale(page, [release('1.0.0', '- No key here.')]).map((f) => f.text), ['No key here.']);
});

test('a pull request that edits the roadmap, adds the note or closes the issue fails', () => {
  assert.equal(judge(done(), change('M\tdocs-site/roadmap.md')).errors.length, 2);
  assert.deepEqual(judge(done(), change('A\tchanges/rules-file-import.md')).errors, ['Now: "Import rules." is in changes/rules-file-import.md.']);
  assert.deepEqual(judge(done(), change('M\tsrc/a.cs', 'Fixes #5')).errors, ['Next: "Fix the pane." is issue #5, which is done.']);
});

test('a deploy and an unrelated pull request only warn', () => {
  for (const c of [null, change('A\tchanges/other.md\nM\tchanges/rules-file-import.md', 'Fixes #6, see #5')]) {
    const { errors, warnings } = judge(done(), c);
    assert.deepEqual(errors, []);
    assert.equal(warnings.length, 2);
  }
});

test('done lines and the headings they leave empty are dropped from the page', () => {
  const out = drop(page, done());
  assert.doesNotMatch(out, /## Now|### AI|Import rules|Fix the pane/);
  assert.match(out, /## Next\n\n- No key here\./);
});

test('the page needs both marks, and hidden comments stay out of it', () => {
  const out = fillPage(page, 'R', 'F');
  assert.match(out, /F\n\nR\n/);
  assert.doesNotMatch(out, /<!--/);
  assert.throws(() => fillPage('no marks', '', ''), /recently-released/);
});
