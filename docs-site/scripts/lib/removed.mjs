// Which names that the user pages use did a change take out of the source? A moved or re-indented line cancels itself
// out, because a string counts only when the change has fewer of it than before.
import { isSource, key, literalsOnLine, trim } from './labels.mjs';

// Capitals count here, so that an internal word such as "file" is not taken for the File button.

/** The labels among `labels` (a Set of keys with capitals kept) that a unified diff (git diff -U0) removes more often than it adds. */
export function removedLabels(diff, labels) {
  const counts = new Map();
  let file = '';
  for (const line of diff.split(/\r?\n/)) {
    const head = /^(?:---|\+\+\+) (?:[ab]\/(.+)|\/dev\/null)$/.exec(line);
    if (head) { if (head[1]) file = head[1]; continue; }
    if (!/^[+-]/.test(line) || !isSource(file)) continue;
    for (const literal of literalsOnLine(line.slice(1), file, true)) {
      const k = key(trim(literal), true);
      if (labels.has(k)) counts.set(k, (counts.get(k) || 0) + (line[0] === '-' ? 1 : -1));
    }
  }
  return [...counts].filter(([, n]) => n > 0).map(([k]) => k);
}
