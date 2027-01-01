#!/usr/bin/env node
// Stops House Style's releases, and takes a bad one back. It needs gh signed in, and nothing else: no VM, no Flare, no signing.
//
//   releases.mjs hold --why "..."       nothing goes out until it is lifted
//   releases.mjs lift                   lifts every hold but a withdrawal's
//   releases.mjs withdraw 0.3.25 --to 0.3.24 --why "..."   makes 0.3.24 the latest again and holds releases
//
// A hold is an open issue with the label hold-releases, which only people with access to the repository can add.
// release.ps1 looks for one, and release.yml does before it signs and again before it publishes. A withdrawal opens one
// too, and the pull request that fixes the fault closes it ("Fixes #12"). A commit that is older than a withdrawal still
// has the fault, so release.yml never takes one, hold or no hold. Everything posted here is public.
import { execFileSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

export const HOLD = 'hold-releases';
const OWNER_HOLD = 'Releases are on hold';
const SLUG = process.env.HS_RELEASES_SLUG || 'abmorrill4/house-style';   // the tests and trials point it elsewhere
const VERSION = /^\d+\.\d+\.\d+$/;

const api = (path, fields = null, method = 'POST') => JSON.parse(execFileSync('gh',
  ['api', `repos/${SLUG}/${path}`, ...(fields ? ['-X', method, ...fields.flatMap((f) => ['-f', f])] : [])],
  { encoding: 'utf8', maxBuffer: 64e6, stdio: ['ignore', 'pipe', 'pipe'] }));

// Every page of a list. A hold must never fall off the end.
function all(path) {
  const found = [];
  for (let page = 1; ; page++) {
    const items = api(`${path}${path.includes('?') ? '&' : '?'}per_page=100&page=${page}`);
    if (!Array.isArray(items)) throw new Error(`unexpected answer for ${path}`);
    found.push(...items);
    if (items.length < 100) return found;
  }
}

const openHolds = () => all(`issues?state=open&labels=${HOLD}`);
function openHold(title, body) {
  const i = api('issues', [`title=${title}`, `body=${body}`, `labels[]=${HOLD}`]);
  if (!i.labels.some((l) => l.name === HOLD)) throw new Error(`issue #${i.number} is open but doesn't hold releases. Add the label ${HOLD} to it.`);
  return i;
}

function hold(why) {
  const i = openHold(OWNER_HOLD, `${why}\n\nNothing is released while an issue with the label ${HOLD} is open.`);
  console.log(`Releases are on hold. ${i.html_url}`);
}

function lift() {
  const holds = openHolds();
  for (const h of holds.filter((x) => x.title === OWNER_HOLD)) { api(`issues/${h.number}`, ['state=closed'], 'PATCH'); console.log(`Lifted #${h.number}.`); }
  const left = holds.filter((x) => x.title !== OWNER_HOLD);
  // Only the numbers, because anyone can write an issue's title.
  if (left.length) console.log(`Still on hold: ${left.map((h) => `#${h.number}`).join(', ')}. Close each once its fault is fixed.`);
  else console.log(holds.length ? 'Releases can go out again.' : 'Nothing was on hold.');
}

// The way back. The hold comes first, so nothing goes out on top of the bad version. A copy of House Style that already
// has the bad version keeps it until a higher one is out: it never goes back by itself.
async function withdraw(bad, good, why) {
  for (const v of [bad, good]) if (!VERSION.test(v)) throw new Error(`not a plain x.y.z version: ${v}`);
  const parts = (r) => r.tag_name.slice(1).split('.').map(Number);
  const releases = all('releases').filter((r) => !r.draft && !r.prerelease && r.tag_name[0] === 'v' && VERSION.test(r.tag_name.slice(1)))
    .sort((a, b) => { const [x, y] = [parts(a), parts(b)]; return y[0] - x[0] || y[1] - x[1] || y[2] - x[2]; });
  const find = (v) => releases.find((r) => r.tag_name === `v${v}`) || (() => { throw new Error(`there is no published release ${v}`); })();
  const [from, to] = [find(bad), find(good)];
  if (from !== releases[0]) throw new Error(`${bad} is not the newest release`);
  if (from === to) throw new Error('--to names the version that is withdrawn');
  const files = (to.assets || []).map((a) => a.name);
  const missing = [`HouseStyle-${good}.zip`, 'HouseStyle-Setup.exe', 'checksums.txt', 'checksums.txt.sig'].filter((n) => !files.includes(n));
  if (missing.length) throw new Error(`${good} can't be installed or updated to: it has no ${missing.join(', ')}`);

  const title = `House Style ${bad} is withdrawn`;   // release.yml and release.ps1 look for these last two words
  const held = openHolds().find((h) => h.title === title)
    || openHold(title, `${why}\n\nNew downloads and update checks get ${good}. A copy that already has ${bad} needs a fix with a higher number.\n\nNothing is released while this issue is open. Put "Fixes #" and its number in the pull request that fixes the fault.`);
  console.log(`Releases are on hold. ${held.html_url}`);
  try { api(`releases/${to.id}`, ['make_latest=true'], 'PATCH'); }
  catch (e) { throw new Error(`${bad} is STILL what writers get. This session can't change a release: ${String(e.stderr || e.message).trim()}\nRun this again where gh may, or open ${to.html_url}, select Edit, tick "Set as the latest release" and save.`); }
  for (let i = 0; i < 10; i++) {
    if (api('releases/latest').tag_name === to.tag_name) {
      console.log(`${good} is the latest again. Merge the fix with "Fixes #${held.number}" in its pull request, then release it. If main has the fix already, close the issue and merge anything first.`);
      return;
    }
    await new Promise((done) => setTimeout(done, 2000));   // pacing: between two questions to GitHub, which ends as soon as it says yes
  }
  throw new Error(`GitHub still gives ${api('releases/latest').tag_name} as the latest. Run this again, or set it on ${to.html_url}.`);
}

async function main([verb, ...rest]) {
  const opt = {};
  const plain = [];
  for (let i = 0; i < rest.length; i++) {
    if (['--why', '--to'].includes(rest[i]) && rest[i + 1]) opt[rest[i].slice(2)] = rest[++i];
    else if (rest[i].startsWith('-')) throw new Error(`unknown or empty option ${rest[i]}`);
    else plain.push(rest[i]);
  }
  if (verb === 'hold' && opt.why && !opt.to && !plain.length) return hold(opt.why);
  if (verb === 'lift' && !rest.length) return lift();
  if (verb === 'withdraw' && plain.length === 1 && opt.to && opt.why) return withdraw(plain[0].replace(/^v/, ''), opt.to.replace(/^v/, ''), opt.why);
  throw new Error('usage: releases.mjs hold --why "..." | lift | withdraw x.y.z --to x.y.z --why "..."');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main(process.argv.slice(2)).catch((e) => { console.error(`releases: ${String(e.stderr || e.message).trim()}`); process.exit(1); });
}
