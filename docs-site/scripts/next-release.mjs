// The "Coming in the next release" note. An author writes it on its own line, under the heading of what is not released:
//
//   ::next-release{version="0.3.23"}
//   ::next-release[Lint Project runs with no topic open.]{version="0.3.23"}
//
// The words in brackets are one short sentence for the reader. Write at most one note on a page.
//
// The build leaves the note out once that version, or a later one, is released. The text of the page stays.
import { compareVersions } from './lib/releases.mjs';

const MARK = /^::next-release(?:\[([^\]]*)\])?\{version="(\d+\.\d+\.\d+)"\}[ \t]*$/gm;

const TITLE = 'Coming in the next release';

const released = (version, latest) => latest !== '' && compareVersions(version, latest) <= 0;

/** The same note for the plain-text copies of the pages (llms-full.txt). */
export const plainNotes = (markdown, latest) =>
  markdown.replace(MARK, (m, sentence, version) => (released(version, latest) ? '' : `${TITLE}.${sentence ? ` ${sentence}` : ''}`));

const p = (className, children, properties = {}) => ({ type: 'paragraph', data: { hName: className[0], hProperties: { ...properties, class: className[1] } }, children });

/** The Sätteri plugin that renders the note as a Starlight note aside. */
export function nextReleasePlugin(latest) {
  return {
    name: 'house-style-next-release',
    leafDirective(node, ctx) {
      if (node.name !== 'next-release') return;
      const version = node.attributes?.version ?? '';
      if (!/^\d+\.\d+\.\d+$/.test(version)) throw new Error(`${ctx.fileURL?.pathname}: write ::next-release{version="x.y.z"}`);
      if (released(version, latest)) {
        ctx.removeNode(node);
        return;
      }
      const sentence = node.children?.length ? ctx.textContent(node) : '';
      const title = p(['p', 'starlight-aside__title'], [{ type: 'text', value: TITLE }], { 'aria-hidden': 'true' });
      const body = sentence ? [p(['div', 'starlight-aside__content'], [{ type: 'paragraph', children: [{ type: 'text', value: sentence }] }])] : [];
      return p(['aside', 'starlight-aside starlight-aside--note'], [title, ...body], { 'aria-label': TITLE });
    },
  };
}
