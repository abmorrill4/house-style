# dev-tools-docs: sources

Developer documentation for Flutter's tools and installation. It tests the linter on writing it has not seen, so the text is the source's own wording.

## Source

| | |
|---|---|
| Project | Flutter documentation, `sites/docs/src/content` |
| URL | https://github.com/flutter/website |
| Commit | `a7db6b49218adcf06407fa7bee85d85a8551d1ae`, committed 2026-12-23T18:07:49-08:00 (retrieved 2026-12-24) |
| Licence | The repository's `LICENSE` at this commit (copied here) says: "Except as otherwise noted, the content of this repository is licensed under the Creative Commons Attribution 3.0 License [1], and code samples are licensed under the BSD License". `[1]` is http://creativecommons.org/licenses/by/3.0/ |
| Licence, second statement | The site's page footer, in the same commit (`sites/docs/lib/src/components/layout/footer.dart`), says "Creative Commons Attribution 4.0 International License". This project follows the `LICENSE` file |
| Attribution | "Copyright 2012, the project authors" (the line in `LICENSE`), the Flutter authors |
| Files used | 67 pages from `tools`, `install`, `testing`, `deployment`, `packages-and-plugins` and `platform-integration/*/setup.md`, the include files they use, and the link addresses in `data/site.yml` |
| Not used | Screenshots and other images, videos, the DevTools release notes, the rest of the site |

## Selection rule

Every `.md` page under `tools/`, `install/`, `testing/`, `deployment/`, `packages-and-plugins/` and every `platform-integration/*/setup.md`, without the DevTools release notes, with at least 600 characters of converted text, at most 40% table rows and at most 55% code lines. Left out by the rule: section landing pages with no text, `testing/code-debugging.md` and `testing/integration-tests/index.md` (mostly code).

## What we changed

- Converted from Markdown to Flare XHTML topics.
- Liquid resolved: `{% render %}` includes expanded, `{{site.*}}` replaced by the address, `{% raw %}` content kept as typed, comments removed, and one `{% if %}` block that no page turns on removed.
- Site components: tab names became bold paragraphs, cards became their title, link and text, `DashImage` became an image with its alt text, or its caption as the alt text when it has none (as the site does), and its caption became a caption paragraph under it. Components that only the site's scripts draw (download buttons, the archive table, the operating system picker, icons, video players, anchors) were dropped, with their generated content.
- Code block titles (the `title="..."` on a code fence, which the site shows as a header over the block) are dropped.
- `:::note`, `:::tip`, `:::warning` and `:::important` became paragraphs of the matching class (`:::secondary` and `:::version-note` became notes). A title became a bold first paragraph.
- Kramdown attribute lists and the `[!...!]` highlight marks in code removed. CSS classes, so "Windows only" styling is lost and every operating system's text is in the topic.
- Images are one generated grey placeholder with the alt text the site gives them.
- Links between selected pages are cross-references. Other links point to docs.flutter.dev or where the source points.
- Repeated blocks became snippets. Pages were selected, not written or reworded.

## Project layer

None. The source has no product variable, so there are no variables, glossary or StyleGuide folder. The bundled Google and Company rules apply.

## Rebuild

```powershell
.\scripts\corpus-sources\build.ps1 -Name dev-tools-docs -Upstream <checkout of the repository at the commit above>
```

The same checkout gives the same topics. `source-prep/stage.py` holds the selection rule and the conversion, `scripts/corpus-sources/` holds the shared steps, and `tools/FlareAI.CorpusKit` (`import`, `scaffold`, `check`, not changed) writes the Flare project. The scripts are part of this repository and are under its MIT licence.

## Labels

There are no hand labels and no planted defects. `labels.jsonl` starts empty and holds judged labels once the findings are judged (`docs/testing/CORPUS.md`). The dev/test split is by file, about half each (`project.json`).
