// The two sections of the roadmap page that nobody edits, "Finished, not yet released" and "Recently released", and
// the check that Now and Next don't list finished work. Everything else on the page is in docs-site/roadmap.md.
// sync.mjs puts them together.
import { compareVersions } from './releases.mjs';

export const GROUPS = ['Team style guide', 'Lint', 'AI', 'Flare'];
// A note shows on the roadmap only when it has this line.
const MARK = /^<!--\s*roadmap:\s*(Team style guide|Lint|AI|Flare)\s*-->\s*$/im;
// Releases up to this one were written before the line existed, so all their New bullets can show.
const UNMARKED_UNTIL = '0.3.22';
const KINDS = ['New', 'Improved', 'Fixed'];
const RELEASES = 3;
const NOTABLE = 3;

const clean = (s) =>
  s.replace(/\[([^\]]*)\]\([^)]*\)/g, '$1').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim();

/** The "- " bullets of Markdown, wrapped lines joined, each with the New, Improved or Fixed heading or line above it. */
export function bullets(md) {
  const out = [];
  let kind = 'Improved';
  let open = null;
  for (const line of md.replace(/^\uFEFF/, '').replace(/\r\n/g, '\n').split('\n')) {
    const k = /^(?:Kind:|#{1,6})\s*(New|Improved|Fixed)\s*$/.exec(line);
    const b = /^\s*- (.*)$/.exec(line);
    if (k) { kind = k[1]; open = null; }
    else if (b) { open = { kind, text: b[1].trim() }; out.push(open); }
    else if (open && /^ {2}\S/.test(line)) open.text += ` ${line.trim()}`;
    else { open = null; if (/^#{1,6} /.test(line)) kind = 'Improved'; }
  }
  return out;
}

const groupOfNote = (note) => {
  const pick = MARK.exec(note)?.[1].toLowerCase();
  return GROUPS.find((g) => g.toLowerCase() === pick);
};
const newOnly = (md) => bullets(md).filter((b) => b.kind === 'New');

/** Every bullet in a marked note, which is what a later release may show, each with the note it is in. */
export const markedTexts = (notes) =>
  new Map(notes.filter(groupOfNote).flatMap((n, i) => bullets(n).map((b) => [clean(b.text), i])));

const byKind = (a, b) => KINDS.indexOf(a.kind) - KINDS.indexOf(b.kind);

// One bullet from each note before any note's second, so one change can't fill a release. The order stays as it was.
function notableOf(sorted, marked) {
  const taken = new Map();
  const ranked = sorted.map((bullet, at) => {
    const note = marked.get(clean(bullet.text));
    const rank = note === undefined ? 0 : taken.get(note) ?? 0;
    if (note !== undefined) taken.set(note, rank + 1);
    return { bullet, at, rank };
  });
  return ranked.sort((a, b) => a.rank - b.rank || a.at - b.at).slice(0, NOTABLE).sort((a, b) => a.at - b.at).map((r) => r.bullet);
}

/**
 * The last three releases, each with at most three items: New, then Improved, then Fixed, in the notes' order, taking
 * from as many notes as it can.
 * releases: [{ version, date, body }], newest first.
 */
export function recentReleases(releases, marked = new Map()) {
  return releases.slice(0, RELEASES).map((r) => ({
    version: r.version,
    date: r.date,
    notable: notableOf(
      bullets(r.body)
        .filter((b) => compareVersions(r.version, UNMARKED_UNTIL) <= 0 || marked.has(clean(b.text)))
        .sort(byKind),
      marked,
    ),
  }));
}

/** The new features in marked notes. notes: the text of each unreleased note, oldest first. */
export function unreleased(notes) {
  return notes.flatMap((note) => {
    const group = groupOfNote(note);
    return group ? newOnly(note).map((b) => ({ ...b, group })) : [];
  });
}

const safe = (s) => s.replace(/<(?!https?:\/\/)/g, '&lt;');
const date = (iso) => new Date(iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });

export function releasedSection(recent) {
  if (!recent.length) return '';
  const out = ['## Recently released', ''];
  for (const r of recent) {
    out.push(`### Version ${r.version}`, '');
    if (r.date) out.push(`*${date(r.date)}*`, '');
    out.push(...r.notable.map((b) => `- ${safe(b.text)}`), '');
  }
  out.push('[See the release notes for every change.](/docs/release-notes/)', '');
  return out.join('\n').trim();
}

export function finishedSection(items) {
  if (!items.length) return '';
  const out = ['## Finished, not yet released', ''];
  for (const g of GROUPS) {
    const mine = items.filter((i) => i.group === g);
    if (mine.length) out.push(`### ${g}`, '', ...mine.map((i) => `- ${safe(i.text)}`), '');
  }
  return out.join('\n').trim();
}

export function fillPage(template, released, finished) {
  for (const mark of ['<!-- recently-released -->', '<!-- finished -->']) {
    if (!template.includes(mark)) throw new Error(`docs-site/roadmap.md has no "${mark}" line.`);
  }
  return template
    .replace('<!-- recently-released -->', () => released)
    .replace('<!-- finished -->', () => finished)
    .replace(KEY, '')
    .replace(/\n{3,}/g, '\n\n');
}

const KEY = /[ \t]*<!--\s*(note|issue):\s*([\w.-]+)\s*-->/g;

/**
 * The bullets under "## Now" and "## Next". A line may end with a hidden key, <!-- note: name --> for changes/name.md or
 * <!-- issue: 12 -->, that says which work it stands for.
 */
export function planned(template) {
  return [...template.replace(/\r\n/g, '\n').matchAll(/^## (Now|Next)\n([\s\S]*?)(?=^## |(?![\s\S]))/gm)].flatMap((m) =>
    bullets(m[2]).map((b) => ({
      section: m[1],
      raw: b.text,
      text: b.text.replace(KEY, '').replace(/\s*\(\[#\d+\]\([^)]*\)\)/g, '').trim(),
      keys: [...b.text.matchAll(KEY)].map((k) => ({ type: k[1], id: k[2].replace(/\.md$/, '') })),
    })));
}

/**
 * The Now and Next lines that are done, each with why. A line is done when one of the last releases has the same words,
 * when the changes/ note it names exists, or when the issue it names is closed or being closed.
 * releases: newest first. notes: names in changes/ without ".md". closed: issue numbers as text.
 */
export function stale(template, releases, notes = new Set(), closed = new Set()) {
  const released = releases.slice(0, RELEASES).flatMap((r) => bullets(r.body).map((b) => ({ text: b.text, version: r.version })));
  return planned(template).flatMap((p) => {
    const same = released.find((d) => clean(d.text) === clean(p.text));
    const why = [
      ...(same ? [{ type: 'release', says: `is in version ${same.version}` }] : []),
      ...p.keys.filter((k) => k.type === 'note' && notes.has(k.id)).map((k) => ({ ...k, says: `is in changes/${k.id}.md` })),
      ...p.keys.filter((k) => k.type === 'issue' && closed.has(k.id)).map((k) => ({ ...k, says: `is issue #${k.id}, which is done` })),
    ];
    return why.length ? [{ ...p, why }] : [];
  });
}

/**
 * What a pull request changes. nameStatus: the output of "git diff --name-status". text: its title, description and
 * commit messages, for the issues it closes.
 */
export function changeOf(nameStatus, text) {
  const files = nameStatus.split('\n').filter(Boolean).map((l) => l.split('\t'));
  const closes = /\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?):?\s+(?:(?:https:\/\/github\.com\/)?abmorrill4\/house-style(?:\/issues\/|#)|#)(\d+)/gi;
  return {
    roadmap: files.some((f) => f.at(-1) === 'docs-site/roadmap.md'),
    added: new Set(files.filter((f) => f[0] !== 'M' && f[0] !== 'D').map((f) => /^changes\/(.+)\.md$/.exec(f.at(-1))?.[1]).filter(Boolean)),
    closes: new Set([...text.matchAll(closes)].map((m) => m[1])),
  };
}

/**
 * Only the pull request that can fix a done line fails on it: one that edits roadmap.md, adds the line's note or closes
 * its issue. Anywhere else (change is null on a deploy) it is a warning. Done lines that don't fail are left off the page.
 */
export function judge(findings, change = null) {
  const fails = (f) =>
    change !== null &&
    (change.roadmap || f.why.some((w) => (w.type === 'note' && change.added.has(w.id)) || (w.type === 'issue' && change.closes.has(w.id))));
  const say = (f) => f.why.map((w) => `${f.section}: "${f.text}" ${w.says}.`);
  return { errors: findings.filter(fails).flatMap(say), warnings: findings.filter((f) => !fails(f)).flatMap(say) };
}

/** The template without those lines, and without the headings that are then empty. */
export function drop(template, findings) {
  const gone = new Set(findings.map((f) => `- ${f.raw}`));
  let out = template.replace(/\r\n/g, '\n').split('\n').filter((l) => !gone.has(l.trim())).join('\n');
  for (const empty of [/^### [^\n]*\n\s*(?=^##|(?![\s\S]))/gm, /^## (?:Now|Next)\n\s*(?=^## |^<!--|(?![\s\S]))/gm]) {
    out = out.replace(empty, '');
  }
  return out;
}
