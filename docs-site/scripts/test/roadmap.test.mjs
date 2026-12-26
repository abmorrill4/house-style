import test from 'node:test';
import assert from 'node:assert/strict';
import { bullets, fillPage, finishedSection, groupOf, hiddenTexts, recentReleases, releasedSection, stale, unreleased } from '../lib/roadmap.mjs';

const release = (version, body) => ({ version, date: '2026-12-24T00:00:00Z', body });

test('bullets take their kind from a Kind line or a heading, and join wrapped lines', () => {
  assert.deepEqual(bullets('Kind: Fixed\n- One line\n  wrapped.\n<!-- roadmap: AI -->\n'), [{ kind: 'Fixed', text: 'One line wrapped.' }]);
  assert.deepEqual(bullets('#### New\n\n- A.\n\n#### Fixed\n\n- B.').map((b) => b.kind), ['New', 'Fixed']);
});

test('recently released is the last three releases, New first, three bullets each', () => {
  const body = '### Fixed\n\n- F.\n\n### New\n\n- N.\n\n### Improved\n\n- I one.\n- I two.';
  const recent = recentReleases(['0.4.0', '0.3.9', '0.3.8', '0.3.7'].map((v) => release(v, body)));
  assert.deepEqual(recent.map((r) => r.version), ['0.4.0', '0.3.9', '0.3.8']);
  assert.deepEqual(recent[0].notable.map((b) => b.text), ['N.', 'I one.', 'I two.']);
  assert.match(releasedSection(recent), /### Version 0\.4\.0\n\n\*24 December 2026\*\n\n- N\./);
});

test('a hidden note and a security bullet are left out of both sections', () => {
  const secret = '- Refuses a bad file.\n<!-- roadmap: hide -->';
  assert.deepEqual(unreleased([secret, '- Security fixes.']), []);
  const recent = recentReleases([release('1.0.0', '- Refuses a bad file.\n- Security fixes.'), release('0.9.0', '- Kept.')], hiddenTexts([secret]));
  assert.deepEqual(recent.map((r) => r.version), ['0.9.0']);
});

test('finished lists only new features, grouped, and a note can choose its group', () => {
  const items = unreleased([
    'Kind: New\n- Use your own API key from OpenAI.',
    'Kind: New\n- New Style Guide creates a style guide.',
    'Kind: New\n- Lint Folders lints folders.',
    'Kind: New\n- Paragraph markers come back.',
    'Kind: New\n- Something else.\n<!-- roadmap: AI -->',
    'Kind: Fixed\n- A fix.',
    '- An improvement.',
  ]);
  assert.deepEqual(items.map((i) => i.group), ['AI', 'Team style guide', 'Lint', 'Flare', 'AI']);
  assert.equal(groupOf('Disable Rule offers more rules.'), 'Lint');
  assert.match(finishedSection(items), /^## Finished, not yet released\n\nThese changes are finished\.\n\n### Team style guide/);
  assert.equal(finishedSection([]), '');
});

const page = '<!-- finished -->\n\n<!-- recently-released -->\n\n## Now\n\n- Import rules. <!-- note: rules-file-import -->\n\n## Next\n\n- Fix the pane. ([#5](https://github.com/x/y/issues/5)) <!-- issue: 5 -->\n- No key here.\n\n## Later\n\n- Old thing.\n';

test('a line with the words of a released change fails', () => {
  const errors = stale(page, recentReleases([release('1.0.0', '- No key here.\n- Old thing.')]));
  assert.deepEqual(errors, ['Next: "No key here." is in version 1.0.0.']);
});

test('a line fails when its note exists or its issue is closed, whatever the words', () => {
  assert.deepEqual(stale(page, []), []);
  assert.deepEqual(stale(page, [], new Set(['rules-file-import']), new Set(['5'])), [
    'Now: "Import rules." is in changes/rules-file-import.md.',
    'Next: "Fix the pane." is issue #5, which is closed.',
  ]);
});

test('the page needs both marks', () => {
  const out = fillPage(page, 'R', 'F');
  assert.match(out, /^F\n\nR\n/);
  assert.doesNotMatch(out, /<!--/);
  assert.throws(() => fillPage('no marks', '', ''), /recently-released/);
});
