# Prepared files to Flare topics, one project each, under the half it belongs to.  sh import.sh <work folder>
# Run from the repository root, after prep.py, with split.json in the work folder.
KIT=$PWD/tools/FlareAI.CorpusKit/bin/Release/net48/FlareAI.CorpusKit.exe
cd "$1" || exit 1
rm -rf sets; mkdir -p sets/open/corpus sets/sealed/corpus
for half in open sealed; do
  for p in $(python -I -c "import json;print(' '.join(json.load(open('split.json'))['$half']))"); do
    p=$(printf %s "$p" | tr -d '\r')
    [ -d work/prepared/$p ] || { echo "none $p"; continue; }
    "$KIT" import --src work/prepared/$p --out sets/$half/corpus/$p --name $p --snippet-min 1 2>&1 | grep -v "warning:" | head -3
    [ -d sets/$half/corpus/$p ] && printf '<?xml version="1.0" encoding="utf-8"?>\n<CatapultProject Version="1" />\n' > sets/$half/corpus/$p/$p.flprj
  done
done
