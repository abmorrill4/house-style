import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { key, literalsInData, literalsOnLine, matcher, pageLabels, readAllowlist } from '../lib/labels.mjs';
import { removedLabels } from '../lib/removed.mjs';

const keys = (md) => pageLabels(md).map((l) => l.key);

test('bold and quoted names are read, with their line', () => {
  const page = '---\ntitle: "Not me"\n---\nSelect **House Style > Lint Project**.\nIt says "Saved anyway."\n```\n**code**\n```\n**Change All (n)**';
  assert.deepEqual(pageLabels(page).map((l) => [l.key, l.line]), [['house style', 4], ['lint project', 4], ['saved anyway', 5], ['change all', 9]]);
});

test('a link or quotes inside bold are not part of the name', () => {
  assert.deepEqual(keys('**[Send Diagnostics…](/docs/x/)** and **"Flare is running"**'), ['send diagnostics', 'flare is running']);
});

test('attributes, imports and directives are not quoted messages', () => {
  assert.deepEqual(keys('<Video slug="lint-topic-1" />\nimport V from "../V.astro";\n::next-release{version="0.3.23"}'), []);
});

test('source strings: accelerators, dots and placeholders', () => {
  assert.deepEqual(literalsOnLine('Menu("&Lint Topic...", "{0} files");'), ['lint topic…', 'n files']);
  assert.deepEqual(literalsOnLine('  // "a comment"'), []);
  assert.deepEqual(literalsOnLine('Fail "No Flare found under $root."', 'Install.ps1'), ['no flare found under n.']);
});

test('a name matches a whole string or whole words in one, and "..." skips the middle', () => {
  const found = matcher(['exclude folder n from lint project', 'lint topic…']);
  assert.ok(found(key('Lint Topic')));
  assert.ok(found(key('from Lint Project')));
  assert.ok(found(key('Exclude Folder … from Lint Project')));
  assert.ok(!found(key('Lint Top')));
  assert.ok(!found(key('No AI (style rules only)')));
});

test('an allowlist line needs a reason', () => {
  const file = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'allow-')), 'allow.txt');
  fs.writeFileSync(file, '# note\nUnblock | Windows\n');
  assert.deepEqual([...readAllowlist(file)], [['unblock', 'Windows']]);
  fs.writeFileSync(file, 'Unblock\n');
  assert.throws(() => readAllowlist(file), /reason is missing/);
});

test('a string is reported only when the source has it nowhere any more', () => {
  const labels = new Set(['Edit Rule', 'File']);
  assert.deepEqual(removedLabels(['Edit Rule…'], ['Change Rule…'], labels), ['Edit Rule']);
  assert.deepEqual(removedLabels(['Edit Rule', 'Edit Rule'], ['Edit Rule'], labels), []);
  assert.deepEqual(removedLabels(['file'], [], labels), []);
});

test('names in shipped data files count as product text', () => {
  const json = '\uFEFF{"providers":[{"name":"Azure OpenAI","port":1},{"name":"Custom (OpenAI-compatible)"}]}';
  const found = matcher(literalsInData('src/FlareAI.Core/providers.json', json));
  assert.ok(found(key('Azure OpenAI')));
  assert.ok(found(key('Custom (OpenAI-compatible)')));
  assert.deepEqual(literalsInData('a.htm', '<h1>Send money</h1>', true), ['Send money']);
});
