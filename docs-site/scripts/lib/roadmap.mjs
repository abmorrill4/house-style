// The two sections of the roadmap page that nobody edits: "Recently released" (from the release notes) and
// "Finished, not yet released" (from the notes in changes/ added since the newest release). Everything else on the page
// is in docs-site/roadmap.md. sync.mjs puts them together.

/** A note with this line never shows on the roadmap, released or not. */
export const HIDE = /^<!--\s*roadmap:\s*hide\s*-->\s*$/im;
const PICK = /^<!--\s*roadmap:\s*(Team style guide|Lint|AI|Flare)\s*-->\s*$/im;
// A backstop for a security note nobody marked.
const SECURITY = /\b(security|vulnerabilit|exploit|CVE-\d)/i;

export const GROUPS = ['Team style guide', 'Lint', 'AI', 'Flare'];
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

export function groupOf(text) {
  if (/^Lint(ing)?\b/.test(text)) return 'Lint';
  if (/\bAI\b|API key|\bprovider|OpenAI|\bRewrite\b/.test(text)) return 'AI';
  if (/style guide|\badd a rule\b|\bAdd Rule\b|Rules window/i.test(text)) return 'Team style guide';
  if (/\bFlare\b|XML Editor|Text Editor|paragraph marker/i.test(text)) return 'Flare';
  return 'Lint';
}

const order = (a, b) => KINDS.indexOf(a.kind) - KINDS.indexOf(b.kind);

/** The text of every bullet in a hidden note, to leave the same bullet out of a release's notes. */
export const hiddenTexts = (notes) =>
  new Set(notes.filter((n) => HIDE.test(n)).flatMap((n) => bullets(n).map((b) => clean(b.text))));

const shown = (b, hidden) => !SECURITY.test(b.text) && !hidden.has(clean(b.text));

/** The newest releases that have something to show. releases: [{ version, date, body }], newest first. */
export function recentReleases(releases, hidden = new Set()) {
  return releases
    .map((r) => ({ ...r, all: bullets(r.body).filter((b) => shown(b, hidden)).sort(order) }))
    .filter((r) => r.all.length)
    .slice(0, RELEASES)
    .map((r) => ({ version: r.version, date: r.date, all: r.all, notable: r.all.slice(0, NOTABLE) }));
}

/** notes: the text of each unreleased note, oldest first. */
export function unreleased(notes) {
  return notes.flatMap((note) => {
    if (HIDE.test(note)) return [];
    const pick = PICK.exec(note)?.[1];
    return bullets(note)
      .filter((b) => b.kind === 'New' && shown(b, new Set()))
      .map((b) => ({ ...b, group: GROUPS.find((g) => g.toLowerCase() === pick?.toLowerCase()) ?? groupOf(b.text) }));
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
  const out = ['## Finished, not yet released', '', 'These changes are finished.', ''];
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
      text: b.text.replace(KEY, '').replace(/\s*\(\[#\d+\]\([^)]*\)\)/g, '').trim(),
      keys: [...b.text.matchAll(KEY)].map((k) => ({ type: k[1], id: k[2].replace(/\.md$/, '') })),
    })));
}

/**
 * Why Now and Next lines are done. A line is done when a release has the same words, when the changes/ note it names
 * exists, or when the issue it names is closed. notes: names in changes/ without ".md". closed: issue numbers as text.
 */
export function stale(template, recent, notes = new Set(), closed = new Set()) {
  const released = recent.flatMap((r) => r.all.map((b) => ({ text: b.text, version: r.version })));
  return planned(template).flatMap((p) => {
    const same = released.find((d) => clean(d.text) === clean(p.text));
    const why = [
      ...(same ? [`is in version ${same.version}`] : []),
      ...p.keys.filter((k) => k.type === 'note' && notes.has(k.id)).map((k) => `is in changes/${k.id}.md`),
      ...p.keys.filter((k) => k.type === 'issue' && closed.has(k.id)).map((k) => `is issue #${k.id}, which is closed`),
    ];
    return why.map((w) => `${p.section}: "${p.text}" ${w}.`);
  });
}
