// Fails when a user page names a button, command, menu item or message (bold or in quotes) that the plugin's source
// does not have. Names that belong to Flare, Windows or another product go in docs-site/ui-labels-allow.txt.
//
// Limits: it checks that the words exist somewhere in the plugin, not that they are on the screen the page says. A name
// that is not bold or quoted is not checked.
//
// With DOCS_CHECKS=warn (set in build.yml) the findings are warnings and the run passes.
//
//   node scripts/check-labels.mjs
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { matcher, pageLabels, readAllowlist, sourceLiterals, userPages } from './lib/labels.mjs';

const SITE = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const ROOT = path.resolve(SITE, '..');
const DOCS = path.join(SITE, 'src', 'content', 'docs');

const warnOnly = process.env.DOCS_CHECKS === 'warn';
const found = matcher(sourceLiterals(ROOT));
const allow = readAllowlist(path.join(SITE, 'ui-labels-allow.txt'));
const used = new Set();
let checked = 0;
let bad = 0;
for (const file of [path.join(SITE, 'roadmap.md'), ...userPages(DOCS)]) {
  const rel = path.relative(ROOT, file).replace(/\\/g, '/');
  for (const l of pageLabels(fs.readFileSync(file, 'utf8'))) {
    checked++;
    if (found(l.key)) continue;
    if (allow.has(l.key)) { used.add(l.key); continue; }
    bad++;
    console.log(`${rel}:${l.line}: "${l.label}" is not in the product's source.`);
    if (process.env.GITHUB_ACTIONS) console.log(`::${warnOnly ? 'warning' : 'error'} file=${rel},line=${l.line},title=Unknown UI label::"${l.label}" is not in the product's source.`);
  }
}
for (const k of allow.keys()) if (!used.has(k)) console.log(`note: docs-site/ui-labels-allow.txt has "${k}", which nothing needs any more. Remove the line.`);
if (bad) {
  console.log(`\n${bad} unknown names. Fix the page to use the words on screen. For a name that belongs to Flare, Windows or another product, add "name | reason" to docs-site/ui-labels-allow.txt.`);
  if (!warnOnly) process.exit(1);
  console.log('DOCS_CHECKS is warn, so this does not fail.');
} else console.log(`labels: ${checked} bold and quoted names on the user pages are all known.`);
