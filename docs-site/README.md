# Documentation site

Astro Starlight, published at gethousestyle.com/docs/ by `.github/workflows/pages.yml`.

```
npm ci
npm run dev     # local preview
npm run build   # build, search index, link check
npm test        # tests of the scripts
npm run check   # names on user pages, and pages missing a next-release note
```

The rules for writing pages, the pull request checks, how to allow a name and the note for features that aren't released
yet are in the "Docs site" section of `../CLAUDE.md`.

The `docs-ok` label is read when the check runs, so after adding it, re-running the job is enough.

`npm run build` leaves the rule reference and release notes below the task pages in search (`src/search-weight.ts`).
