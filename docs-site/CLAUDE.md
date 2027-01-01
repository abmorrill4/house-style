# Docs site notes

Moved from the root CLAUDE.md, word for word. While 1.0.0 is being built, the user guide, pictures and clips wait until its end.

## Docs site (`docs-site/`)
The writers' user guide is Markdown in `docs-site/src/content/docs/<section>/` (Get started, Check your writing, AI assists,
Team style guide, Settings and privacy, Troubleshoot). `pages.yml` builds it into `site/docs/` and writes a redirect for
each old `/guide/` page (`docs-site/scripts/guide-redirects.mjs`).
- **Run it.** `cd docs-site; npm ci; npm run dev`. `npm run build` also fails on a broken link or anchor, generated pages
  included (`scripts/check-links.mjs`, no requests to other sites). `npm test` tests the scripts. Node is pinned in the workflows.
- **Add a page.** Add a `.md` file in a section folder with `title`, `description` and `sidebar.order`. User pages follow
  "Writing copy" in the root `CLAUDE.md` and contain no repo paths, test talk or developer terms. Check a feature page against the source before you write it.
- **Generated, never edit.** `docs-site/scripts/sync.mjs` builds `reference/` (every rule, from `styleguide/`), `release-notes.md`
  (GitHub releases, `docs/release-notes`, `whats-new.md`) and `dev/quality` and `dev/developers` (copied from `docs/testing`,
  `PLAN.md`, `docs/flare-api-notes.md`, `docs/dev` and `CLAUDE.md`). Change the source file. The contributor area `/docs/dev/`
  is kept out of the navigation, the search and llms.txt, and is linked only from the footer.
- **Pull request checks** (`build.yml` jobs `docs` and `docs-copy`, both part of the required `build` check):
  - While docs work is paused, `check-labels.mjs`, `check-label-changes.mjs` and `media.mjs stale` only warn. Their
    findings show as warnings on the pull request and the check passes. To make them fail again, set `DOCS_CHECKS` to
    `fail` at the top of `build.yml`.
  - `check-labels.mjs`: every bold or quoted name on a user page is in the product's source. Fix the page. For a name
    that belongs to Flare, Windows or another product, add `name | reason` to `docs-site/ui-labels-allow.txt`.
  - `check-label-changes.mjs`: a change that removes or rewords a string a user page names also edits that page, or the
    pull request gets the `docs-ok` label.
  - `lint-docs.mjs`: House Style's own checker finds nothing on the user pages, the roadmap or the home site. Names in bold or
    quotes are skipped. `docs-site/lint-guide` adds rules for these pages only, such as no colon joining clauses.
  - `check-next-release.mjs` only warns.
  - `tests/e2e/media/media.mjs stale` lists the screenshots and clips that are out of date. Run `vm.ps1 docs-update`. When
    only a source file changed and you compared the take with the product, `media.mjs accept <name>` keeps it
    (`tests/e2e/media/README.md`). A failed build on `main` blocks a release, so once `DOCS_CHECKS` is `fail`, stale
    media on `main` does too.
    Frame-only staleness (a file in an item's `frame`, not its `depends`) only warns, here and on `main`, where the build's
    summary lists it. `release.ps1` blocks on all stale media once `DOCS_CHECKS` is `fail`, and only lists it before then. After merging a change that leaves it, the next VM slot
    runs `vm.ps1 docs-update` on main's state in a small pull request, at most once per batch of merges.
- **Features not released yet.** On the page, under the heading, add
  `::next-release[Lint Project runs with no topic open.]{version="0.3.23"}` (one short sentence, at most one note on a
  page, and the next version after the latest tag). It says "Coming in the next release" and disappears from the first build after that version is out. The page deploys from
  `main`, so write it in the same pull request as the feature.
- **If a deploy of `main` fails,** nothing tells anyone but GitHub's own email. See `gh run list -w pages`.

