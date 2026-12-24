# business-app-help: sources

Help for Microsoft Dynamics 365 Business Central. It tests the linter on writing it has not seen, so the text is the source's own wording.

## Source

| | |
|---|---|
| Project | Dynamics 365 Business Central documentation, folder `business-central` |
| URL | https://github.com/MicrosoftDocs/dynamics365smb-docs |
| Commit | `50626bf4dafa98f63fb17372524a9b9fea7cadb9`, committed 2026-12-18T19:04:13Z (retrieved 2026-12-24) |
| Licence | Creative Commons Attribution 4.0 International for the documentation (`LICENSE`), MIT for code in it (`LICENSE-CODE`). Both files are copied from the repository root |
| Attribution | Microsoft Corporation and the contributors to the repository |
| Files used | 75 pages and the include files they use |
| Not used | Screenshots, icons and videos, and the other repository folders |

## Selection rule

Top-level pages of `business-central/` with a title and an `ms.topic`, 2,000 to 16,000 characters of Markdown, at most 35% table rows and 40% code lines, without TOC, release-wave or what's-new pages. They are grouped by `ms.topic` and taken in the order of the FNV-1a hash of the file name: 40 procedures (of 400 eligible), 20 concepts (of 298), all 5 reference pages, and 10 FAQ or troubleshooting pages (of 25).

## What we changed (CC BY asks for this)

- Converted from Markdown to Flare XHTML topics.
- `[!INCLUDE]` files expanded in place as plain text. That includes `prod_short`, the include the source uses for the product name, so every topic reads "Business Central" whether the source typed it or included it.
- `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!CAUTION]` and `[!WARNING]` became paragraphs of the matching class. Lists and code inside an alert follow those paragraphs without the class.
- `:::image` became an image with the source's alt text. Every image is one generated grey placeholder.
- Dropped: front matter, HTML comments, videos, `:::row` and `:::column` markers, `[!div]` wrappers, and two include files that live in another repository (`~/../shared-content`, the preview notices).
- Links between selected pages are cross-references. Other links point to learn.microsoft.com.
- Repeated blocks became snippets.
- Pages were selected, not written or reworded.

## Project layer

None. The product name include is expanded to plain text rather than made a variable, because a variable would report every hand-typed use of the name and swamp the other findings. There are no variables, glossary or StyleGuide folder, so the bundled Google and Company rules apply.

## Rebuild

```powershell
.\scripts\corpus-sources\build.ps1 -Name business-app-help -Upstream <checkout of the repository at the commit above>
```

The same checkout gives the same topics. `source-prep/stage.py` holds the selection rule and the conversion, `scripts/corpus-sources/` holds the shared steps, and `tools/FlareAI.CorpusKit` (`import`, `scaffold`, `check`, not changed) writes the Flare project. The scripts are part of this repository and are under its MIT licence.

## Labels

There are no hand labels and no planted defects. `labels.jsonl` starts empty and holds judged labels once the findings are judged (`docs/testing/CORPUS.md`). The dev/test split is by file, about half each (`project.json`).
