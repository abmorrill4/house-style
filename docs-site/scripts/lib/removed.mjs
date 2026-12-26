// Which names that the user pages use did a change take out of the source? A name counts only when the source had it
// before and has it nowhere after, so a moved string, or two copies made into one, is not reported.
import { key, trim } from './labels.mjs';

/**
 * The labels among `labels` (a Set of keys with capitals kept) that are a whole string of `before` and of no string in
 * `after`. Capitals count, so that an internal word such as "file" is not taken for the File button.
 */
export function removedLabels(before, after, labels) {
  const keys = (literals) => new Set(literals.map((l) => key(trim(l), true)));
  const had = keys(before);
  const has = keys(after);
  return [...labels].filter((k) => had.has(k) && !has.has(k));
}
