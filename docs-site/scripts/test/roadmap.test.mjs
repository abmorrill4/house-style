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

test('finished changes are grouped, and a note can choose its group', () => {
  const items = unreleased([
    '- Use your own API key from OpenAI.',
    '- New Style Guide creates a style guide.',
    '- Linting, with or without AI, skips quotes.',
    '- Paragraph markers come back.',
    '- Something else.\n<!-- roadmap: AI -->',
  ]);
  assert.deepEqual(items.map((i) => i.group), ['AI', 'Team style guide', 'Lint', 'Flare', 'AI']);
  assert.equal(groupOf('Disable Rule offers more rules.'), 'Lint');
  assert.match(finishedSection(items), /^## Finished, not yet released\n\nThese changes are finished\.\n\n### Team style guide/);
  assert.equal(finishedSection([]), '');
});

const page = '<!-- recently-released -->\n\n<!-- finished -->\n\n## Now\n\n- Create a style guide and share it with your team.\n\n## Next\n\n- Fix the pane. ([#5](https://github.com/x/y/issues/5))\n\n## Later\n\n- Old thing.\n';

test('a Now or Next item with the words of a released change fails', () => {
  const { errors, warnings } = stale(page, recentReleases([release('1.0.0', '- Fix the pane.\n- Old thing.')]));
  assert.equal(errors.length, 1);
  assert.match(errors[0], /^Next: "Fix the pane\." is in version 1\.0\.0/);
  assert.deepEqual(warnings, []);
});

test('a near match only warns', () => {
  const { errors, warnings } = stale(page, [], unreleased(['- You can create your style guide and share it with a team.']));
  assert.deepEqual(errors, []);
  assert.equal(warnings.length, 1);
});

test('the page needs both marks', () => {
  assert.match(fillPage(page, 'R', 'F'), /^R\n\nF\n/);
  assert.throws(() => fillPage('no marks', '', ''), /recently-released/);
});
