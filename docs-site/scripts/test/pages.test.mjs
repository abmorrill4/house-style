import assert from 'node:assert/strict';
import fs from 'node:fs';
import { test } from 'node:test';
import { htmlBlocks, inName, markdownBlocks } from '../lib/pages.mjs';

const texts = (bs) => bs.map((b) => b.text);

test('markdown blocks mark bold and quoted text', () => {
  const [b] = markdownBlocks('Select **Change All** to fix "the same words" now.');
  assert.equal(b.text, 'Select Change All to fix "the same words" now.');
  assert.deepEqual(b.skip.map(([x, y]) => b.text.slice(x, y)), ['Change All', '"the same words"']);
  assert.ok(inName(b, b.text.indexOf('All'), 3));
  assert.ok(!inName(b, b.text.indexOf('now'), 3));
  const [label] = markdownBlocks('**Free**: no AI is used.');
  assert.ok(!inName(label, 0, 'Free:'.length));
});

test('a bold phrase with a full stop before a sentence is a lead-in', () => {
  const lead = (s) => markdownBlocks(s)[0].leadIn;
  assert.ok(lead('- **A simpler install.** Run one setup file.'));
  assert.ok(lead('**A simpler install**. Run one setup file.'));
  assert.ok(!lead('Select **Save.** The window then closes.'));
  assert.ok(!lead('**Change All** makes the fix in every file.'));
  assert.ok(htmlBlocks('<ul><li><b>Version check.</b> Clear the box.</li></ul>')[0].leadIn);
  assert.ok(!htmlBlocks('<ul><li><b>Change All</b> fixes every file.</li></ul>')[0].leadIn);
});

test('arrows survive cleaning, and a tag or the front matter is not part of a paragraph', () => {
  assert.deepEqual(texts(markdownBlocks('Open Settings -> Advanced now.')), ['Open Settings \u2192 Advanced now.']);
  const bs = markdownBlocks('---\ndescription: Lint a whole topic.\n---\n<Card title="x">\nRewrite your own text.\n</Card>');
  assert.deepEqual(texts(bs), ['Lint a whole topic.', 'Rewrite your own text.']);
  assert.equal(bs[1].line, 5);
});

test('html blocks take the copy and leave out code, scripts and pictures of Flare', () => {
  const bs = htmlBlocks(`<head><meta name="description" content="Lint your Flare topics.">
<script>var a = 'not copy at all';</script></head>
<main><p>Run <code>Install.ps1 -Silent</code> to install it.</p>
<div data-ui><div class="ui-doc"><p>Please simply click on it.</p></div></div>
<div role="img" aria-label="Three layers of rules."></div>
<p>Delete 'Simply' from the topic &rarr; now.</p></main>`);
  assert.deepEqual(texts(bs), ['Lint your Flare topics.', 'Run to install it.', 'Three layers of rules.', "Delete 'Simply' from the topic \u2192 now."]);
  assert.equal(bs[1].line, 3);
  const last = bs.at(-1);
  assert.ok(inName(last, last.text.indexOf('Simply'), 6));
});

// The rules of the documentation check, run here as JavaScript expressions. Each row's example is one it has to flag.
const guide = fs.readFileSync(new URL('../../lint-guide/Docs-lint.htm', import.meta.url), 'utf8');
const unescape = (s) => s.replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&amp;', '&');
const rules = [...guide.matchAll(/<tr id="rule-([\w-]+)"><td>(.*?)<\/td><td><\/td><td>\w+<\/td><td>(.*?)<\/td><td>(.*?)<\/td><\/tr>/g)].map(([, id, pattern, why, example]) => {
  const insensitive = pattern.startsWith('(?i)');
  return { id, regex: new RegExp(unescape(insensitive ? pattern.slice(4) : pattern), insensitive ? 'i' : ''), why: unescape(why), example: unescape(example) };
});
const flagged = (s) => rules.filter((r) => r.regex.test(s)).map((r) => r.id);

test('each copy rule flags its example, and its own message passes every rule', () => {
  assert.equal(rules.length, 11);
  for (const r of rules) {
    assert.ok(flagged(r.example).includes(r.id), `${r.id} misses its example`);
    assert.deepEqual(flagged(r.why.replace(/'[^']*'/g, '')), [], `${r.id} message`);
  }
});

test('the copy rules leave good sentences alone', () => {
  for (const s of [
    'The meeting is at 10:30 on the server.',
    'Choose one of these:',
    'Filter by source: Google, Starter rules or the project.',
    'The bar is colored: red for errors, amber for warnings, and blue for suggestions.',
    'Rewrite just the selected text.',
    'This page lists what is being built for House Style.',
    'Accept or reject those tracked changes first.',
    'To turn off AI, choose No AI in Settings.',
    'Select Report a Problem to send it.',
    'Pages 3\u20135 cover setup.',
    'Run it with the --no-ai option.',
    'Optional: Type a name.',
  ]) assert.deepEqual(flagged(s), [], s);
});
