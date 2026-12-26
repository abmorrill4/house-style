// The newest released version, for the "Coming in the next release" notes. Asked of GitHub without needing a token; when
// that fails, the newest v* tag in the checkout. This never fails the build.
import { execFileSync } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const LATEST = 'https://api.github.com/repos/abmorrill4/house-style/releases/latest';
const VERSION = /^v?(\d+\.\d+\.\d+)$/;

/** Negative when a is older than b. */
export function compareVersions(a, b) {
  const x = a.split('.').map(Number);
  const y = b.split('.').map(Number);
  for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return x[i] - y[i];
  return 0;
}

export function newestTag(root = ROOT) {
  try {
    return execFileSync('git', ['-C', root, 'tag', '--list', 'v*'], { encoding: 'utf8' })
      .split('\n')
      .map((t) => VERSION.exec(t.trim())?.[1])
      .filter(Boolean)
      .sort(compareVersions)
      .at(-1) ?? '';
  } catch {
    return '';
  }
}

/** "" when neither GitHub nor the tags can say, and every note then stays. */
export async function latestRelease() {
  try {
    const headers = { Accept: 'application/vnd.github+json', 'User-Agent': 'house-style-docs' };
    if (process.env.GITHUB_TOKEN) headers.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`;
    const res = await fetch(LATEST, { headers, signal: AbortSignal.timeout(10000) });
    if (res.ok) {
      const v = VERSION.exec((await res.json()).tag_name)?.[1];
      if (v) return v;
    }
  } catch {
    // Fall back to the tags.
  }
  return newestTag();
}
