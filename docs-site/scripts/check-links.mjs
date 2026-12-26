// Checks the links of the built site, the generated pages included (rule reference, release notes, contributor pages):
// every link and anchor into gethousestyle.com must exist in docs-site/dist or site/, every link to a file of this
// repository on GitHub must exist in the checkout, and no address may be malformed. It asks no web site anything.
//
//   npm run build; node scripts/check-links.mjs [dist folder]
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { checkLinks } from './lib/links.mjs';

const SITE = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const ROOT = path.resolve(SITE, '..');
const { problems, pages, links } = checkLinks({ dist: path.resolve(process.argv[2] || path.join(SITE, 'dist')), site: path.join(ROOT, 'site'), root: ROOT });
for (const p of problems) {
  console.log(`${p.page}: ${p.link} ${p.why}`);
  if (process.env.GITHUB_ACTIONS) console.log(`::error title=Broken link::${p.page}: ${p.link} ${p.why}`);
}
console.log(`links: ${links} links on ${pages} pages, ${problems.length} broken.`);
process.exit(problems.length ? 1 : 0);
