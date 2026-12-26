// custom.css stacks the rule tables on a phone with display:block, which makes browsers forget they are tables. Explicit
// ARIA roles keep rows, cells and column headings for screen readers. A Sätteri (hast) plugin for the rule pages.
const ROLES = { table: 'table', thead: 'rowgroup', tbody: 'rowgroup', tr: 'row', th: 'columnheader', td: 'cell' };

export function tableRolesPlugin({ fileURL } = {}) {
  if (!fileURL?.pathname.includes('/reference/rules/')) return;
  return {
    name: 'house-style-table-roles',
    element: {
      filter: Object.keys(ROLES),
      visit(node, ctx) {
        ctx.setProperty(node, 'role', ROLES[node.tagName]);
      },
    },
  };
}
