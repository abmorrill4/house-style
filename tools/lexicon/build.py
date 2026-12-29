"""Builds src/FlareAI.Core/Nlp/lexicon.txt.gz, the word-form lexicon the grammar checks read. Not part of any build.

Sources, both from https://github.com/en-wl/wordlist (their notices are in src/FlareAI.Core/Nlp/lexicon-notice.txt):
  agid/infl.txt            inflections (Kevin Atkinson)
  pos/part-of-speech.txt   parts of speech (Moby Part-of-Speech II, public domain, and WordNet)

Run: python -I tools/lexicon/build.py infl.txt part-of-speech.txt src/FlareAI.Core/Nlp/lexicon.txt.gz

Lines of the output, tab separated:
  V  base  past  participle  -ing  -s      a verb's forms
  N  singular  plural                      a noun's forms
  W  word  classes                         n noun, v verb, a adjective, r adverb; the principal use first
"""
import gzip
import io
import re
import sys

PLAIN = re.compile(r"^[a-z]+$")


def first(group):
    """The preferred spelling of a form, leaving out the ones AGID marks as doubtful or archaic."""
    for entry in group.split(", "):
        parts = re.sub(r"\{.*?\}(:\d+)?", "", entry).split()
        if not parts or re.search(r"[~<!?]", parts[0]):
            continue
        if len(parts) > 1 and float(parts[1].split(".")[0]) >= 2:
            continue
        return parts[0]
    return None


def main(infl, pos, out):
    verbs, nouns = {}, {}
    for line in open(infl, encoding="latin-1"):
        match = re.match(r"^(\S+) ([VNA])(\??): (.*)$", line.rstrip("\r\n"))
        if not match or match.group(3) or not PLAIN.match(match.group(1)):
            continue
        word, kind, forms = match.group(1), match.group(2), match.group(4).split(" | ")
        if kind == "N":
            plural = first(forms[0])
            if plural and PLAIN.match(plural):
                nouns[word] = plural
        elif kind == "V":
            found = [first(f) for f in forms]
            if len(found) == 3:
                found = [found[0]] + found
            if len(found) == 4 and all(f and PLAIN.match(f) for f in found):
                verbs[word] = found

    classes = {}
    for line in open(pos, encoding="latin-1"):
        word, _, tags = line.rstrip("\r\n").partition("\t")
        if not PLAIN.match(word):
            continue
        uses = []
        for tag in tags.replace("|", ""):
            use = {"N": "n", "h": "n", "V": "v", "t": "v", "i": "v", "A": "a", "v": "r"}.get(tag)
            if use and use not in uses:
                uses.append(use)
        if uses:
            classes[word] = "".join(uses)

    for word in [w for w in nouns if "n" not in classes.get(w, "")]:
        del nouns[word]
    for word in [w for w in verbs if "v" not in classes.get(w, "")]:
        del verbs[word]
    lines = ["V\t%s\t%s" % (w, "\t".join(verbs[w])) for w in sorted(verbs)]
    lines += ["N\t%s\t%s" % (w, nouns[w]) for w in sorted(nouns)]
    lines += ["W\t%s\t%s" % (w, classes[w]) for w in sorted(classes)]
    buffer = io.BytesIO()
    with gzip.GzipFile(fileobj=buffer, mode="wb", mtime=0, filename="") as archive:
        archive.write(("\n".join(lines) + "\n").encode("ascii"))
    open(out, "wb").write(buffer.getvalue())
    print(len(verbs), "verbs,", len(nouns), "nouns,", len(classes), "words,", len(buffer.getvalue()), "bytes")


if __name__ == "__main__":
    main(*sys.argv[1:4])
