import test from 'node:test';
import assert from 'node:assert/strict';
import { markdownToHtml } from 'satteri';
import { compareVersions } from '../lib/releases.mjs';
import { nextReleasePlugin, plainNotes } from '../next-release.mjs';

const page = '## New thing\n\n::next-release[Add Rule]{version="0.3.23"}\n\nThe text stays.\n';
const html = async (latest) => (await markdownToHtml(page, { features: { directive: true }, mdastPlugins: [nextReleasePlugin(latest)] })).html;

test('versions compare by number', () => {
  assert.ok(compareVersions('0.3.9', '0.3.10') < 0);
  assert.equal(compareVersions('1.0.0', '1.0.0'), 0);
});

test('the note shows before its release and goes once it is out, leaving the text', async () => {
  assert.match(await html('0.3.22'), /starlight-aside--note[\s\S]*House Style 0\.3\.23 adds Add Rule/);
  for (const latest of ['0.3.23', '0.4.0']) {
    const out = await html(latest);
    assert.doesNotMatch(out, /Coming in the next release/);
    assert.match(out, /The text stays/);
  }
  assert.match(await html(''), /Coming in the next release/);
});

test('the plain-text copy follows the same rule', () => {
  assert.match(plainNotes(page, '0.3.22'), /Coming in the next release: House Style 0\.3\.23 adds Add Rule/);
  assert.doesNotMatch(plainNotes(page, '0.3.23'), /next-release|Coming/);
});
