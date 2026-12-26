import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { checkLinks } from '../lib/links.mjs';

test('broken pages, anchors, repository files and addresses are found, and other sites are left alone', () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'links-'));
  const dist = path.join(root, 'dist');
  const site = path.join(root, 'site');
  fs.mkdirSync(path.join(dist, 'a'), { recursive: true });
  fs.mkdirSync(site);
  fs.writeFileSync(path.join(site, 'privacy.html'), '<h2 id="updates">x</h2>');
  fs.writeFileSync(path.join(root, 'README.md'), 'x');
  const gh = 'https://github.com/abmorrill4/house-style/blob/main/';
  const link = (h) => `<a href="${h}">x</a>`;
  fs.writeFileSync(path.join(dist, 'a', 'index.html'), [
    '<h2 id="here">x</h2>',
    ...['#here', '/privacy.html#updates', `${gh}README.md`, 'https://example.com/nope'].map(link),
    ...['#gone', '../testing/ai-cost.md', `${gh}nope.md`, 'https://en.wikipedia.org/wiki/A%5C_b', 'https://abmorrill4.github.io/x/'].map(link),
  ].join(''));
  const { problems } = checkLinks({ dist, site, root });
  assert.deepEqual(problems.map((p) => p.link), ['#gone', '../testing/ai-cost.md', `${gh}nope.md`, 'https://en.wikipedia.org/wiki/A%5C_b', 'https://abmorrill4.github.io/x/']);
});
