# cms-admin-guide: sources

The classic Admin Panel guide of the Grav content management system, with related chapters. It tests the linter on writing it has not seen, so the text is the source's own wording.

## Source

| | |
|---|---|
| Project | Grav documentation, `pages/17` (the Grav 1.7 documentation) |
| URL | https://github.com/getgrav/grav-learn |
| Commit | `171dfaad7ca3299812c0330a47243e3fedd38350`, committed 2026-12-21T16:45:32-07:00 (retrieved 2026-12-24) |
| Licence | MIT (`LICENSE`, copied from the repository root: "Copyright (c) 2014 Grav") |
| Files used | 58 pages from `05.admin-panel`, `01.basics`, `02.content`, `11.troubleshooting` and `13.security`, chosen by the rule below |
| Not used | Screenshots and other images, `pages/2`, the other chapters |

`pages/17` documents Grav 1.7 and its classic Admin Panel. At this commit the repository also has `pages/2` for Grav 2.0, whose admin guide is a single overview page saying the full documentation is still being written. The classic guide is the complete one, so it is used here.

## Selection rule

Every `doc.md` and `chapter.md` in those five chapters with at least 500 characters of converted text, at most 60% code lines and at most 40% table rows (80% in `05.admin-panel`). Left out: chapter pages with little or no text, and pages that are mostly code.

## What we changed (the MIT licence asks only for the notice)

- Converted from Markdown to Flare XHTML topics.
- Shortcodes resolved: `[codesh]` became code blocks, `[div]`, `[codesh-group]`, `[raw]`, `[size]` and `[version]` wrappers removed, video and icon shortcodes dropped.
- `> [!NOTE]` and the other alerts became paragraphs of the matching class.
- Front matter and HTML comments removed. A level 1 heading with the page title added where the page has none.
- Images are one generated grey placeholder with the source's alt text.
- Links between selected pages are cross-references. Other links point to learn.getgrav.org or where the source points.
- Repeated blocks became snippets. Pages were selected, not reworded.

## Project layer

None. The source has no product variable, so there are no variables, glossary or StyleGuide folder. The bundled Google and Company rules apply.

## Rebuild

```powershell
.\scripts\corpus-sources\build.ps1 -Name cms-admin-guide -Upstream <checkout of the repository at the commit above>
```

The same checkout gives the same topics. `source-prep/stage.py` holds the selection rule and the conversion, `scripts/corpus-sources/` holds the shared steps, and `tools/FlareAI.CorpusKit` (`import`, `scaffold`, `check`, not changed) writes the Flare project. The scripts are part of this repository and are under its MIT licence.

## Labels

There are no hand labels and no planted defects. `labels.jsonl` starts empty and holds judged labels once the findings are judged (`docs/testing/CORPUS.md`). The dev/test split is by file, about half each (`project.json`).
