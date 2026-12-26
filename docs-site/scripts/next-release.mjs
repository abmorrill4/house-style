// The "Coming in the next release" note. An author writes it on its own line, under the heading of what is not released:
//
//   ::next-release{version="0.3.23"}
//   ::next-release[Add Rule and Request a Rule]{version="0.3.23"}
//
// The build leaves the note out once that version, or a later one, is released. The text of the page stays.
import { compareVersions } from './lib/releases.mjs';

const MARK = /^::next-release(?:\[([^\]]*)\])?\{version="(\d+\.\d+\.\d+)"\}[ \t]*$/gm;

export const noteText = (what, version) =>
  `House Style ${version} adds ${what || 'what this describes'}. It isn't in the version you can download today.`;

const released = (version, latest) => latest !== '' && compareVersions(version, latest) <= 0;

/** The same note for the plain-text copies of the pages (llms-full.txt). */
export const plainNotes = (markdown, latest) =>
  markdown.replace(MARK, (m, what, version) => (released(version, latest) ? '' : `Coming in the next release: ${noteText(what, version)}`));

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
      const what = node.children?.length ? ctx.textContent(node) : '';
      const title = 'Coming in the next release';
      return p(
        ['aside', 'starlight-aside starlight-aside--note'],
        [
          p(['p', 'starlight-aside__title'], [{ type: 'text', value: title }], { 'aria-hidden': 'true' }),
          p(['div', 'starlight-aside__content'], [{ type: 'paragraph', children: [{ type: 'text', value: noteText(what, version) }] }]),
        ],
        { 'aria-label': title },
      );
    },
  };
}
