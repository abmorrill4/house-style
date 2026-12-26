import test from 'node:test';
import assert from 'node:assert/strict';
import { markdownToHtml } from 'satteri';
import { compareVersions } from '../lib/releases.mjs';
import { nextReleasePlugin, plainNotes } from '../next-release.mjs';
import { tableRolesPlugin } from '../table-roles.mjs';
import { pullRequestLabels } from '../lib/pr-labels.mjs';

const page = '## New thing\n\n::next-release[You can add a rule.]{version="0.3.23"}\n\nThe text stays.\n';
const html = async (latest) => (await markdownToHtml(page, { features: { directive: true }, mdastPlugins: [nextReleasePlugin(latest)] })).html;

test('versions compare by number', () => {
  assert.ok(compareVersions('0.3.9', '0.3.10') < 0);
  assert.equal(compareVersions('1.0.0', '1.0.0'), 0);
});

test('the note shows before its release and goes once it is out, leaving the text', async () => {
  assert.match(await html('0.3.22'), /starlight-aside--note[\s\S]*Coming in the next release[\s\S]*<p>You can add a rule\.<\/p>/);
  for (const latest of ['0.3.23', '0.4.0']) {
    const out = await html(latest);
    assert.doesNotMatch(out, /Coming in the next release/);
    assert.match(out, /The text stays/);
  }
  assert.match(await html(''), /Coming in the next release/);
});

test('the plain-text copy follows the same rule', () => {
  assert.match(plainNotes(page, '0.3.22'), /^Coming in the next release\. You can add a rule\.$/m);
  assert.doesNotMatch(plainNotes(page, '0.3.23'), /next-release|Coming/);
});

test('rule tables keep their roles, and other pages are left alone', async () => {
  const table = '| A | B |\n|---|---|\n| 1 | 2 |\n';
  const render = async (page) =>
    (await markdownToHtml(table, { features: { gfm: true }, hastPlugins: [tableRolesPlugin], fileURL: new URL(`file:///docs/${page}`) })).html;
  const out = await render('reference/rules/google/a.md');
  for (const role of ['table', 'rowgroup', 'row', 'columnheader', 'cell']) assert.match(out, new RegExp(`role="${role}"`));
  assert.doesNotMatch(await render('get-started/install.md'), /role=/);
});

test('pull request labels are asked of GitHub, with the run\'s own as the fallback', async () => {
  const env = { PR_NUMBER: '5', PR_LABELS: 'no-notes' };
  assert.deepEqual(await pullRequestLabels(env, async () => ({ ok: true, json: async () => ({ labels: [{ name: 'docs-ok' }] }) })), ['docs-ok']);
  assert.deepEqual(await pullRequestLabels(env, async () => ({ ok: false, status: 403 })), ['no-notes']);
});
