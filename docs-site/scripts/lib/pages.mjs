// The text of a page as lint-docs checks it: one block per paragraph, list item, table cell or heading. `skip` lists the
// ranges of a block that are in bold or in quotes. `leadIn` is set when a block opens with a bold phrase that ends in a
// full stop and a sentence follows it, which the style engine can't see because it reads text without markup.

export const LEAD_IN = {
  rule: 'lint-guide:docs-lint/lead-in',
  severity: 'warning',
  message: 'Write one sentence instead of a bold heading followed by a sentence.',
};

// Marks around bold and quoted text while a block is cleaned. Neither can be typed in a page.
const OPEN = '\u0001';
const CLOSE = '\u0002';
const QUOTED = /"[^"]{3,200}"|\u201c[^\u201d]{3,200}\u201d/g;

/** Collapses white space, then turns the marks into ranges of the text that is left. */
function finish(line, marked, extra, quoted = QUOTED) {
  const flat = marked.replace(/\s+/g, ' ').trim().replace(quoted, (q) => OPEN + q + CLOSE);
  let text = '';
  let depth = 0;
  let from = 0;
  const skip = [];
  for (const c of flat) {
    if (c === OPEN) {
      if (depth++ === 0) from = text.length;
    } else if (c === CLOSE) {
      if (--depth === 0) skip.push([from, text.length]);
    } else if (c !== ' ' || (text !== '' && !text.endsWith(' '))) text += c;
  }
  return { line, text: text.trimEnd(), skip, ...extra };
}

// The home site writes rule names and issue messages in single quotes.
const QUOTED_HTML = new RegExp(`${QUOTED.source}|(?<![\\w])'[^']{1,80}'(?![\\w])`, 'g');

const worthChecking = (b) => b.text.split(' ').length >= 3;

/** True when the finding at [start, start + length) is wholly inside bold or quoted text. */
export const inName = (block, start, length) => block.skip.some(([a, b]) => start >= a && start + length <= b);

function cleanMarkdown(s) {
  let out = s
    .replace(/`[^`]*`/g, '')
    .replace(/!\[[^\]]*\]\([^)]*\)/g, '')
    .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
    // An arrow ends in ">", which the tag stripping below would take.
    .replace(/(?<![-<!])->|=>/g, '\u2192');
  let prev;
  do {
    prev = out;
    out = out.replace(/<[^>]*>/g, '');
  } while (out !== prev);
  return out
    .replace(/[<>]/g, '')
    .replace(/\*\*(.+?)\*\*/g, OPEN + '$1' + CLOSE)
    .replace(/[*_]{1,3}([^*_]+)[*_]{1,3}/g, '$1');
}

const MARKDOWN_LEAD_IN = /^\*\*(?:[^*]+\.\*\*|[^*]+\*\*\.)\s+\S/;

export function markdownBlocks(source) {
  const lines = source.replace(/\r\n/g, '\n').split('\n');
  const out = [];
  let i = 0;
  if (lines[0] === '---') {
    const end = lines.indexOf('---', 1);
    // The front matter a reader sees.
    for (let n = 1; n < end; n++) {
      const m = /^\s*(?:title|description|tagline):\s*(.+)$/.exec(lines[n]);
      if (m) out.push({ line: n + 1, text: m[1].replace(/^(['"])(.*)\1$/, '$2') });
    }
    i = end + 1;
  }
  let fenced = false;
  let para = null;
  const flush = () => {
    if (para) out.push(para);
    para = null;
  };
  for (; i < lines.length; i++) {
    // The sentence of a next-release note is text a reader sees.
    const raw = lines[i].replace(/^::next-release(?:\[([^\]]*)\])?\{.*$/, '$1');
    if (/^\s*```/.test(raw)) { flush(); fenced = !fenced; continue; }
    if (fenced || /^import |^::|^\s*$|^\|[\s:|-]+\|$/.test(raw)) { flush(); continue; }
    // A line that is only a tag, such as <Card>, ends the paragraph.
    if (/^\s*<\/?[A-Za-z][^<>]*>\s*$/.test(raw)) { flush(); continue; }
    const h = /^(#{1,6})\s+(.*)$/.exec(raw);
    if (h) { flush(); out.push({ line: i + 1, text: h[2], heading: true }); continue; }
    if (raw.startsWith('|')) {
      flush();
      for (const c of raw.split('|').slice(1, -1)) out.push({ line: i + 1, text: c });
      continue;
    }
    const li = /^\s*(?:[-*]|\d+\.)\s+(.*)$/.exec(raw);
    if (li) { flush(); para = { line: i + 1, text: li[1] }; continue; }
    if (para) para.text += ' ' + raw.trim();
    else para = { line: i + 1, text: raw.trim() };
  }
  flush();
  return out
    .map((b) => finish(b.line, cleanMarkdown(b.text), { heading: b.heading, leadIn: MARKDOWN_LEAD_IN.test(b.text.trim()) }))
    .filter(worthChecking);
}

const VOID = new Set(['area', 'base', 'br', 'col', 'embed', 'hr', 'img', 'input', 'link', 'meta', 'source', 'track', 'wbr', 'use', 'path', 'circle']);
const INLINE = new Set(['a', 'abbr', 'b', 'br', 'code', 'em', 'i', 'kbd', 'small', 'span', 'strong', 'sub', 'sup', 'u', 'wbr']);
// Not copy, or (data-ui) a picture of Flare with sample topic text that breaks rules on purpose.
const HIDDEN = new Set(['script', 'style', 'svg', 'code']);
const ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' ', mdash: '\u2014', ndash: '\u2013', rarr: '\u2192', hellip: '\u2026', times: '\u00d7', copy: '\u00a9', rsquo: '\u2019', lsquo: '\u2018', rdquo: '\u201d', ldquo: '\u201c' };
const decode = (s) =>
  s.replace(/&(#x[0-9a-f]+|#\d+|[a-z]+);/gi, (all, e) => {
    if (e[0] !== '#') return ENTITIES[e] ?? all;
    return String.fromCodePoint(e[1] === 'x' || e[1] === 'X' ? parseInt(e.slice(2), 16) : parseInt(e.slice(1), 10));
  });

/** The copy of a hand-written HTML page: its text, its descriptions, and the labels read aloud or shown for images. */
export function htmlBlocks(source) {
  const tokens = /<!--[\s\S]*?-->|<(\/?)([a-zA-Z][\w-]*)((?:"[^"]*"|'[^']*'|[^'">])*)>|<![^>]*>|[^<]+|</g;
  const out = [];
  const open = []; // { name, hidden }
  let hidden = 0;
  let block = null;
  let line = 1;
  const attr = (attrs, name) => new RegExp(`\\s${name}\\s*=\\s*"([^"]*)"`, 'i').exec(attrs)?.[1];
  const add = (text) => {
    block ??= { line, text: '', heading: false, leadIn: false };
    block.text += text;
  };
  const flush = () => {
    if (block) {
      const lead = new RegExp(`^\\s*${OPEN}([^${CLOSE}]*)${CLOSE}(\\.?)\\s+\\S`).exec(block.text);
      out.push(finish(block.line, block.text, { heading: block.heading, leadIn: !!lead && (lead[2] === '.' || lead[1].trim().endsWith('.')) }, QUOTED_HTML));
    }
    block = null;
  };
  const extra = (value) => { if (value) out.push(finish(line, decode(value), { heading: false, leadIn: false }, QUOTED_HTML)); };
  for (const m of source.replace(/\r\n/g, '\n').matchAll(tokens)) {
    const [all, closing, tag, attrs] = m;
    if (tag) {
      const name = tag.toLowerCase();
      if (closing) {
        const at = open.map((e) => e.name).lastIndexOf(name);
        if (at >= 0) {
          for (const e of open.splice(at)) if (e.hidden) hidden--;
        }
        if (!hidden) {
          if (name === 'b' || name === 'strong') add(CLOSE);
          else if (!INLINE.has(name)) flush();
        }
      } else {
        const hide = HIDDEN.has(name) || /(^|\s)data-ui(\s|=|$)/.test(attrs);
        if (!hidden && name === 'meta' && /^(description|og:description|og:title)$/.test(attr(attrs, 'name') ?? attr(attrs, 'property') ?? '')) extra(attr(attrs, 'content'));
        if (!hidden && !hide) {
          if (!INLINE.has(name)) flush();
          extra(attr(attrs, 'aria-label'));
          extra(attr(attrs, 'alt'));
          if (name === 'b' || name === 'strong') add(OPEN);
          if (block && /^h[1-6]$/.test(name)) block.heading = true;
          else if (/^h[1-6]$/.test(name)) { add(''); block.heading = true; }
          if (name === 'br') add(' ');
        }
        if (!VOID.has(name) && !attrs.trimEnd().endsWith('/')) {
          if (hide) hidden++;
          open.push({ name, hidden: hide });
        }
      }
    } else if (!all.startsWith('<!') && !hidden) {
      // A block starts on the line of its first word.
      if (all.trim()) {
        if (!block || !block.text.replace(/[\u0001\u0002\s]/g, '')) {
          block ??= { line, text: '', heading: false, leadIn: false };
          block.line = line + (all.match(/^\s*/)[0].match(/\n/g)?.length ?? 0);
        }
        add(decode(all));
      } else if (block) add(' ');
    }
    line += all.match(/\n/g)?.length ?? 0;
  }
  flush();
  return out.filter(worthChecking);
}
