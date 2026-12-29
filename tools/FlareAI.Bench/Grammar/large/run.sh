# Our checks and then the full pipeline, one half at a time so that the model is asked at one rate.
# Run from the repository root, after a Release build of the bench:  sh run.sh <work folder>
D=$1
BENCH=tools/FlareAI.Bench/bin/Release/net48/FlareAI.Bench.exe
export HS_BENCH_PER_MINUTE=${HS_BENCH_PER_MINUTE:-300}
for h in open sealed; do
  "$BENCH" grammar-blocks "$D/sets/$h/corpus" "$D/sets/$h/passages.jsonl" "$D/sets/$h/inputs.jsonl" || exit 1
  mkdir -p "$D/runs/$h"
  "$BENCH" grammar-propose "$D/sets/$h/passages.jsonl" "$D/sets/$h/corpus" checks "$D/runs/$h/checks.jsonl" --spelling "$D/runs/$h/spelling-checks.json"
  "$BENCH" grammar-propose "$D/sets/$h/passages.jsonl" "$D/sets/$h/corpus" full "$D/runs/$h/full.jsonl" --replies "$D/runs/$h/replies.jsonl" --spelling "$D/runs/$h/spelling-full.json" --live
  echo "exit $? $h $(date +%T)"
done
