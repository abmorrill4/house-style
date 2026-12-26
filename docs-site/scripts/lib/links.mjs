import fs from 'node:fs';
import path from 'node:path';

const ORIGIN = 'https://gethousestyle.com';
const REPO = /^https:\/\/github\.com\/abmorrill4\/house-style\/(?:blob|tree|edit)\/main\/([^?#]*)/;
/** Addresses this project has left. */
const DEAD = /^https?:\/\/abmorrill4\.github\.io\//;

const walk = (dir) => fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? walk(path.join(dir, e.name)) : [path.join(dir, e.name)]));
const ENTITIES = { '&amp;': '&', '&#38;': '&', '&#x26;': '&', '&#39;': "'", '&#x27;': "'", '&quot;': '"' };
/** One pass, so that "&amp;quot;" stays "&quot;". */
const unescape = (s) => s.replace(/&(?:amp|quot|#38|#x26|#39|#x27);/g, (e) => ENTITIES[e]);

/** Scripts and styles hold text that only looks like links. Repeated until none is left. */
function withoutCode(html) {
  let previous;
  do {
    previous = html;
    html = html.replace(/<(script|style)\b[\s\S]*?<\/\1[^>]*>/gi, '');
  } while (html !== previous);
  return html;
}

/** dist is the built docs (served at /docs/), site the rest of gethousestyle.com. */
export function checkLinks({ dist, site, root }) {
  const html = walk(dist).filter((f) => f.endsWith('.html'));
  const ids = new Map();
  const idsOf = (file) => {
    if (!ids.has(file)) ids.set(file, new Set([...fs.readFileSync(file, 'utf8').matchAll(/\s(?:id|name)="([^"]*)"/g)].map((m) => unescape(m[1]))));
    return ids.get(file);
  };
  /** The file a gethousestyle.com path is served from. */
  const target = (pathname) => {
    let p = decodeURIComponent(pathname);
    if (p.startsWith('/guide/')) return ''; // redirect pages, written and checked by guide-redirects.mjs
    if (p === '/docs/404/') return path.join(dist, '404.html'); // the error page names itself this way
    const docs = p.startsWith('/docs/');
    const file = path.join(docs ? dist : site, docs ? p.slice('/docs/'.length) : p.slice(1));
    if (p.endsWith('/')) return path.join(file, 'index.html');
    return file;
  };
  const problems = [];
  let links = 0;
  for (const file of html) {
    const rel = path.relative(dist, file).replace(/\\/g, '/');
    const url = new URL(`/docs/${rel.replace(/index\.html$/, '')}`, ORIGIN);
    const body = withoutCode(fs.readFileSync(file, 'utf8'));
    for (const m of body.matchAll(/\s(?:href|src)="([^"]*)"/g)) {
      const link = unescape(m[1]);
      if (/^(mailto:|data:|tel:)/i.test(link)) continue;
      links++;
      const bad = (why) => problems.push({ page: `/docs/${rel}`, link, why });
      let to;
      try {
        to = new URL(link, url);
      } catch {
        bad('is not a valid address');
        continue;
      }
      if (/\\|%5C/i.test(link)) { bad('has a backslash in it'); continue; }
      if (DEAD.test(to.href)) { bad('is an address the project no longer uses'); continue; }
      const repo = REPO.exec(to.href);
      if (repo) {
        if (!fs.existsSync(path.join(root, decodeURIComponent(repo[1])))) bad('names a file that is not in the repository');
        continue;
      }
      if (to.origin !== ORIGIN) continue;
      const dest = target(to.pathname);
      if (!dest) continue;
      if (!fs.existsSync(dest) || fs.statSync(dest).isDirectory()) { bad('points at a page or file that does not exist'); continue; }
      const anchor = decodeURIComponent(to.hash.slice(1));
      if (anchor && anchor !== '_top' && dest.endsWith('.html') && !idsOf(dest).has(anchor)) bad('points at a heading that does not exist');
    }
  }
  return { problems, pages: html.length, links };
}
