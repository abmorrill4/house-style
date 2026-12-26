// The names a user page uses for things in the product (bold labels and quoted messages), and the strings the plugin's
// source can show. Used by check-labels.mjs and check-label-changes.mjs.
import fs from 'node:fs';
import path from 'node:path';

/** Where writer-visible text comes from: the plugin, the updater, the installer and the Confluence publisher. */
export const SOURCES = ['src/FlareAI.Flare', 'src/FlareAI.Core', 'tools/FlareAI.Updater', 'scripts/release/Install.ps1', 'scripts/publish-guide-to-confluence.ps1', 'installer'];
// Data shipped with the product (JSON, and the practice project's topics) holds names writers see too.
/** The guide's topic titles are names writers see too. */
export const TITLE_DIR = 'styleguide/Content';
export const isSource = (file) => /\.(cs|ps1|iss|json|htm)$/.test(file) && SOURCES.some((s) => file === s || file.startsWith(s + '/')) && !SKIP_FILES.includes(path.posix.basename(file));
export const USER_PAGES = ['index.mdx', 'get-started', 'check-your-writing', 'ai-assists', 'team-style-guide', 'settings-and-privacy', 'troubleshooting'];
/** Files whose strings are not shown to writers. */
export const SKIP_FILES = ['E2EHook.cs'];

const STRING = /@"(?:[^"]|"")*"|"(?:\\.|[^"\\\n])*"/g;
const SCRIPT_STRING = /"(?:`.|[^"`\n])*"|'(?:''|[^'\n])*'/g;

/** Lower case, "..." as one character, menu accelerators (&) removed, {0} as n. */
export function normalize(s, keepCase = false) {
  const out = s
    .replace(/\\u2026/g, '\u2026')
    .replace(/\.\.\./g, '\u2026')
    .replace(/&&/g, '\0')
    .replace(/&/g, '')
    .replace(/\0/g, '&')
    .replace(/\\"/g, '"')
    .replace(/\\\\/g, '\\')
    .replace(/\{\d+[^}]*\}/g, 'n')
    .replace(/\s+/g, ' ')
    .trim();
  return keepCase ? out : out.toLowerCase();
}

export const trim = (s) => s.replace(/[ .:\u2026?!,]+$/, '');

/** The string literals on one line of C# (or PowerShell, which also has single quotes). Comment lines have none. */
export function literalsOnLine(line, file = '', keepCase = false) {
  const script = file.endsWith('.ps1');
  const t = line.trim();
  if (t.startsWith('//') || (script && t.startsWith('#'))) return [];
  return (line.match(script ? SCRIPT_STRING : STRING) || [])
    .map((m) => (m.startsWith('@') ? m.slice(2, -1).replace(/""/g, '"') : m.startsWith("'") ? m.slice(1, -1).replace(/''/g, "'") : m.slice(1, -1)))
    .filter(Boolean)
    .map((v) => normalize(script ? v.replace(/\$\([^)]*\)|\$\w+/g, 'n') : v, keepCase));
}

/** The names in a data file: every string value of a JSON file, and the title of a topic. */
export function literalsInData(file, text, keepCase = false) {
  const values = [];
  if (file.endsWith('.json')) {
    const visit = (v) => {
      if (typeof v === 'string') values.push(v);
      else if (v && typeof v === 'object') Object.values(v).forEach(visit);
    };
    visit(JSON.parse(text.replace(/^\uFEFF/, '')));
  } else {
    values.push(...[...text.matchAll(/<h1[^>]*>([^<]*)<\/h1>/g)].map((m) => m[1]));
  }
  return values.filter(Boolean).map((v) => normalize(v, keepCase));
}

const isData = (file) => /\.(json|htm)$/.test(file);

/** The same strings as sourceLiterals, read from a commit. `git` runs git in the repository and returns its output. */
export function literalsAt(git, rev, keepCase = false) {
  const code = git('grep', '--no-color', '-e', '"', '-e', "'", rev, '--', ...SOURCES)
    .split(/\r?\n/)
    .flatMap((l) => {
      const m = /^[^:]+:([^:]+):(.*)$/.exec(l);
      return m && isSource(m[1]) && !isData(m[1]) ? literalsOnLine(m[2], m[1], keepCase) : [];
    });
  const data = git('ls-tree', '-r', '--name-only', rev, '--', ...SOURCES)
    .split(/\r?\n/)
    .filter((f) => isData(f) && isSource(f))
    .flatMap((f) => literalsInData(f, git('show', `${rev}:${f}`), keepCase));
  return [...code, ...data];
}

const walk = (p) =>
  fs.statSync(p).isDirectory()
    ? fs.readdirSync(p).filter((n) => n !== 'bin' && n !== 'obj').flatMap((n) => walk(path.join(p, n)))
    : [p];

export function sourceLiterals(root) {
  const read = (f) => fs.readFileSync(f, 'utf8').replace(/^\uFEFF/, '');
  const code = SOURCES.map((s) => path.join(root, s))
    .filter((p) => fs.existsSync(p))
    .flatMap(walk)
    .filter((f) => isSource(path.relative(root, f).replace(/\\/g, '/')))
    .flatMap((f) => isData(f) ? literalsInData(f, read(f)) : read(f).split(/\r?\n/).flatMap((line) => {
      // A message built from parts ("The guide " + name + " has changed") is also kept whole, with "n" for each gap.
      const parts = literalsOnLine(line, f);
      return parts.length > 1 ? [...parts, parts.join(' n ')] : parts;
    }));
  const titles = walk(path.join(root, TITLE_DIR))
    .filter((f) => f.endsWith('.htm'))
    .flatMap((f) => [...read(f).matchAll(/<h1[^>]*>([^<]*)<\/h1>/g)].map((m) => normalize(m[1])));
  return [...code, ...titles];
}

export function userPages(docs) {
  return USER_PAGES.map((p) => path.join(docs, p))
    .filter((p) => fs.existsSync(p))
    .flatMap(walk)
    .filter((f) => /\.mdx?$/.test(f));
}

/** A bold or quoted name as the source would write it: no "House Style: " prefix and no "(n)" counter. */
export function key(label, keepCase = false) {
  return trim(trim(normalize(label, keepCase).replace(/^house style: /i, '')).replace(/\s*\(n\)$/, ''));
}

/**
 * Every bold label and quoted message of a page, as { key, label, line }. "A > B" is two labels. Front matter and code
 * blocks are skipped. Quotes are not read on import and HTML lines, where they hold attribute values.
 */
export function pageLabels(markdown) {
  const keepLines = (m) => m.replace(/[^\n]/g, '');
  const text = markdown.replace(/\r\n/g, '\n').replace(/^---\n[\s\S]*?\n---/, keepLines).replace(/```[\s\S]*?```/g, keepLines);
  const out = [];
  text.split('\n').forEach((line, i) => {
    const bare = line.replace(/`[^`]*`/g, '');
    const found = [...bare.matchAll(/\*\*(.+?)\*\*/g)].map((m) => m[1]);
    if (!/^\s*(<|import |::)|^!/.test(bare)) found.push(...[...bare.replace(/\*\*.+?\*\*/g, '').matchAll(/[\u201c"]([^"\u201d]{3,200})["\u201d]/g)].map((m) => m[1]));
    for (const whole of found) {
      const plain = whole.replace(/\[([^\]]*)\]\([^)]*\)/g, '$1').replace(/^["\u201c]+|["\u201d]+$/g, '');
      for (const part of plain.split(/\s+>\s+/)) {
        const k = key(part);
        if (k) out.push({ key: k, label: part, line: i + 1 });
      }
    }
  });
  return out;
}

const escapeRe = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/**
 * A matcher over the source strings: a label is found when a string is exactly it, or contains it as whole words. A
 * label with "..." in the middle matches a string that has its parts in that order.
 */
export function matcher(literals) {
  const exact = new Set(literals.map(trim));
  const blob = literals.join('\n');
  return (k) => {
    if (exact.has(k)) return true;
    const parts = k.split('\u2026').map((p) => p.trim()).filter(Boolean);
    if (!parts.length) return false;
    return new RegExp(`(?<![a-z0-9])${parts.map(escapeRe).join('[^\\n]*?')}(?![a-z0-9])`).test(blob);
  };
}

/** The allowlist: "label | reason" lines. A line starting with # is a comment. Returns Map key -> reason. */
export function readAllowlist(file) {
  const map = new Map();
  if (!fs.existsSync(file)) return map;
  fs.readFileSync(file, 'utf8').split(/\r?\n/).forEach((line, i) => {
    if (!line.trim() || line.startsWith('#')) return;
    const [label, ...rest] = line.split(' | ');
    const reason = rest.join(' | ').trim();
    if (!reason) throw new Error(`${file}:${i + 1}: write it as "label | reason". The reason is missing.`);
    map.set(key(label), reason);
  });
  return map;
}
