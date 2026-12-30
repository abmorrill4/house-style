# Shallow, sparse clones of public documentation repositories. Nothing from a clone is run.  sh clone.sh <work folder>
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$1/clones" && cd "$1/clones" || exit 1
export GIT_LFS_SKIP_SMUDGE=1 GIT_TERMINAL_PROMPT=0
while read -r name url dirs; do
  [ -z "$name" ] && continue
  if [ -d "$name/.git" ]; then echo "have $name"; continue; fi
  if git -c core.symlinks=false -c core.hooksPath=/dev/null -c core.longpaths=true clone -q --depth 1 --filter=blob:none --sparse "$url" "$name" 2>"$name.err"; then
    git -C "$name" -c core.longpaths=true sparse-checkout set $dirs 2>>"$name.err" || echo "sparse failed $name"
    echo "ok $name $(git -C "$name" rev-parse HEAD)"
  else
    echo "FAILED $name $(tail -1 "$name.err")"
  fi
done < "$here/projects.txt"
