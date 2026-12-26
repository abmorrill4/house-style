// The generated pages, which search ranks below the task pages: 2,000 rules and every release note otherwise come first.
// The number is Pagefind's weight, where 1 is normal.
export const searchWeight = (id: string) => (/^(reference\/rules|release-notes)/.test(id) ? '0.2' : undefined);
