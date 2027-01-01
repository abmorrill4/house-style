#!/usr/bin/env node
// Says whether a commit may be released, stops releases, and takes a bad one back. It needs gh signed in, and check needs
// a checkout that has just fetched main and the tags.
//
//   releases.mjs check COMMIT [--version x.y.z] [--untested]   exits 1 and says why not, or prints the version
//                                       --untested leaves out the live tests, for before they ran and for a dry run
//   releases.mjs hold --why "..."       nothing goes out until it is lifted
//   releases.mjs lift                   lifts every hold but a withdrawal's
//   releases.mjs withdraw 0.3.25 --to 0.3.24 --why "..."   makes 0.3.24 the latest again and holds releases
//
// A hold is an open issue with the label hold-releases, which only people with access to the repository can add.
// A withdrawal opens one too, and the pull request that fixes the fault closes it ("Fixes #12"). From then on only main as
// it was when the issue closed, or newer, may be released, because anything older still has the fault.
// release.ps1 asks check before and after the live tests, and release.yml before it signs and again right before it
// publishes. Everything posted here is public.
import { execFileSync } from 'node:child_process';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const HOLD = 'hold-releases';
const OWNER_HOLD = 'Releases are on hold';
const WITHDRAWN = (version) => `House Style ${version} is withdrawn`;
const SLUG = process.env.HS_RELEASES_SLUG || 'abmorrill4/house-style';   // the tests and trials point it elsewhere
const VERSION = /^(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})$/;
const newer = (a, b) => { const [x, y] = [a, b].map((v) => v.split('.').map(Number)); return x[0] - y[0] || x[1] - y[1] || x[2] - y[2]; };

const api = (path, fields = null, method = 'POST') => JSON.parse(execFileSync('gh',
  ['api', `repos/${SLUG}/${path}`, ...(fields ? ['-X', method, ...fields.flatMap((f) => ['-f', f])] : [])],
  { encoding: 'utf8', maxBuffer: 64e6, stdio: ['ignore', 'pipe', 'pipe'] }));

const git = (...args) => execFileSync('git', args, { cwd: resolve(dirname(fileURLToPath(import.meta.url)), '../..'), encoding: 'utf8', maxBuffer: 64e6, stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const inside = (old, commit) => { try { git('merge-base', '--is-ancestor', old, commit); return true; } catch (e) { if (e.status === 1) return false; throw e; } };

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

// Everything a release asks of its commit. Anything that can't be read throws, which is a no.
function check(commit, version, untested) {
  const no = (why) => { throw new Error(why); };
  if (!/^[0-9a-f]{40}$/.test(commit)) no('the commit has to be a full commit id.');
  // On main itself: not a commit of a branch that was merged, and not one GitHub only knows from a fork.
  if (!git('rev-list', '--first-parent', 'origin/main').split('\n').includes(commit)) no(`${commit} is not a commit of main.`);
  // The newest tag, not the latest release: after a withdrawal the latest is an older one.
  const last = git('tag', '-l', 'v*').split('\n').map((t) => t.slice(1)).filter((v) => VERSION.test(v)).sort(newer).pop() || no('there is no release tag.');
  if (git('rev-parse', `v${last}^{commit}`) === commit || !inside(`v${last}`, commit)) no(`${commit} has nothing newer than ${last}.`);
  const [a, b, c] = last.split('.');
  const next = version || `${a}.${b}.${Number(c) + 1}`;
  if (!VERSION.test(next)) no('the version has to be a plain x.y.z.');
  if (newer(next, last) <= 0) no(`${next} is not newer than ${last}.`);
  // GitHub refuses release.yml a tag on a commit whose workflow files differ from main's.
  if (git('diff', '--name-only', commit, 'origin/main', '--', '.github/workflows')) no(`main's workflows changed after ${commit}. Test the newest commit.`);
  // build.yml ran the whole test suite on this commit when it reached main, so release.yml doesn't.
  if (!(api(`actions/workflows/build.yml/runs?head_sha=${commit}&branch=main&event=push&status=success`).total_count >= 1)) no(`build.yml has not passed on ${commit}.`);
  // The newest live-tests status, which release.ps1 sets.
  const live = untested ? null : all(`commits/${commit}/statuses`).find((s) => s.context === 'live-tests');
  if (!untested && live?.state !== 'success') no(`the live tests have not passed on ${commit}${live ? '' : ', or have not run'}.`);
  for (const h of all(`issues?state=all&labels=${HOLD}`)) {   // only the numbers are said, because anyone can write an issue's title
    if (h.state !== 'closed') no(`releases are on hold (#${h.number}).`);
    if (!/ is withdrawn\s*$/i.test(h.title)) continue;
    const fixed = git('rev-list', '--first-parent', '-1', `--before=${h.closed_at}`, 'origin/main') || no(`can't tell what main was when #${h.number} closed.`);
    if (!inside(fixed, commit)) no(`${commit} is older than the fix for the withdrawal in #${h.number}.`);
  }
  console.log(next);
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
function withdraw(bad, good, why) {
  for (const v of [bad, good]) if (!VERSION.test(v)) throw new Error(`not a plain x.y.z version: ${v}`);
  const releases = all('releases').filter((r) => !r.draft && !r.prerelease && r.tag_name[0] === 'v' && VERSION.test(r.tag_name.slice(1)))
    .sort((a, b) => newer(b.tag_name.slice(1), a.tag_name.slice(1)));
  const find = (v) => releases.find((r) => r.tag_name === `v${v}`) || (() => { throw new Error(`there is no published release ${v}`); })();
  const [from, to] = [find(bad), find(good)];
  if (from !== releases[0]) throw new Error(`${bad} is not the newest release. Name ${releases[0].tag_name.slice(1)}, even when writers get an older one now`);
  if (from === to) throw new Error('--to names the version that is withdrawn');
  if (all(`issues?state=all&labels=${HOLD}`).some((h) => h.title === WITHDRAWN(good))) throw new Error(`${good} was withdrawn itself`);
  const files = (to.assets || []).map((a) => a.name);
  const missing = [`HouseStyle-${good}.zip`, 'HouseStyle-Setup.exe', 'checksums.txt', 'checksums.txt.sig'].filter((n) => !files.includes(n));
  if (missing.length) throw new Error(`${good} can't be installed or updated to: it has no ${missing.join(', ')}`);

  const title = WITHDRAWN(bad);
  const held = openHolds().find((h) => h.title === title)
    || openHold(title, `${why}\n\nNew downloads and update checks get ${good}. A copy that already has ${bad} needs a fix with a higher number.\n\nNothing is released while this issue is open. Put "Fixes #" and its number in the pull request that fixes the fault.`);
  console.log(`Releases are on hold. ${held.html_url}`);
  try { api(`releases/${to.id}`, ['make_latest=true'], 'PATCH'); }
  catch (e) { throw new Error(`${bad} is STILL what writers get. This session can't change a release: ${String(e.stderr || e.message).trim()}\nRun this again where gh may, or open ${to.html_url}, select Edit, tick "Set as the latest release" and save.`); }
  const now = api('releases/latest').tag_name;
  if (now !== to.tag_name) throw new Error(`GitHub still gives ${now.slice(1)} as the latest. Run this again, which changes nothing twice. If it stays so, set it on ${to.html_url}.`);
  console.log(`${good} is the latest again. Merge the fix with "Fixes #${held.number}" in its pull request, then release it. If main has the fix already, close the issue.`);
}

function main([verb, ...rest]) {
  const opt = {};
  const plain = [];
  for (let i = 0; i < rest.length; i++) {
    if (rest[i] === '--untested') opt.untested = true;
    else if (rest[i] === '--version' && i + 1 < rest.length) opt.version = rest[++i];   // empty: the next patch
    else if (['--why', '--to'].includes(rest[i]) && rest[i + 1]) opt[rest[i].slice(2)] = rest[++i];
    else if (rest[i].startsWith('-')) throw new Error(`unknown or empty option ${rest[i]}`);
    else plain.push(rest[i]);
  }
  const only = (...names) => Object.keys(opt).every((k) => names.includes(k));
  if (verb === 'check' && plain.length === 1 && only('version', 'untested')) return check(plain[0], opt.version, opt.untested);
  if (SLUG !== 'abmorrill4/house-style') console.error(`releases: working on ${SLUG}, because HS_RELEASES_SLUG is set.`);
  if (verb === 'hold' && opt.why && only('why') && !plain.length) return hold(opt.why);
  if (verb === 'lift' && !rest.length) return lift();
  if (verb === 'withdraw' && plain.length === 1 && opt.to && opt.why && only('to', 'why')) return withdraw(plain[0].replace(/^v/, ''), opt.to.replace(/^v/, ''), opt.why);
  throw new Error('usage: releases.mjs check COMMIT [--version x.y.z] [--untested] | hold --why "..." | lift | withdraw x.y.z --to x.y.z --why "..."');
}

try { main(process.argv.slice(2)); } catch (e) { console.error(`releases: ${String(e.stderr || e.message).trim()}`); process.exit(1); }
