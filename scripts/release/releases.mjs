#!/usr/bin/env node
// Where House Style's releases stand, and the few things anyone does to them by hand. It needs a checkout with its
// origin, and gh signed in. No VM, no Flare, no signing.
//
//   releases.mjs status [--json]        what waits, whether the next release may start, and why not
//   releases.mjs hold --why "..."       nothing goes out until it is lifted
//   releases.mjs lift                   lifts every hold but a withdrawal's
//   releases.mjs withdraw 0.3.25 --to 0.3.24 --why "..."   makes 0.3.24 the latest again and holds releases
//   releases.mjs tell --file told.json [--ack]             what is new for the owner since the last time (see tell)
//
// A hold is an open issue with the label hold-releases, which only people with access to the repository can add.
// release.yml looks for one before it signs and again before it publishes. A withdrawal opens one too, and the pull
// request that fixes the fault closes it ("Fixes #12"), so the fix goes out by itself. A commit that is older than a
// withdrawal still has the fault, so release.yml never takes one, hold or no hold.
// scripts/release/auto.ps1 asks `status` whether to start a release. Everything printed or posted here is public.
import { execFileSync } from 'node:child_process';
import { readFileSync, renameSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const HOLD = 'hold-releases';
export const GAP_HOURS = 4;
export const STUCK_HOURS = 24;
const OWNER_HOLD = 'Releases are on hold';
const WITHDRAWN = /^House Style v?(\d+\.\d+\.\d+) is withdrawn$/;
const HOUR = 3600e3;
const REPO = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const SLUG = process.env.HS_RELEASES_SLUG || 'abmorrill4/house-style';   // the tests and trials point it elsewhere

const run = (cmd, args) => execFileSync(cmd, args, { cwd: REPO, encoding: 'utf8', maxBuffer: 64e6, stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const git = (...args) => run('git', args);
const lines = (text) => text.split('\n').map((l) => l.trim()).filter(Boolean);
const api = (path, fields = null, method = 'POST') =>
  JSON.parse(run('gh', ['api', `repos/${SLUG}/${path}`, ...(fields ? ['-X', method, ...fields.flatMap((f) => ['-f', f])] : [])]) || 'null');

const VERSION = /^v\d+\.\d+\.\d+$/;
const newerFirst = (a, b) => {
  const [x, y] = [a, b].map((t) => t.replace(/^v/, '').split('.').map(Number));
  return y[0] - x[0] || y[1] - x[1] || y[2] - x[2];
};

// ---- what GitHub and the history say

// Every page of a list. One page of anything here is far more than there is, but a hold must never fall off the end.
function all(path) {
  const found = [];
  for (let page = 1; ; page++) {
    const items = api(`${path}${path.includes('?') ? '&' : '?'}per_page=100&page=${page}`);
    if (!Array.isArray(items)) throw new Error(`unexpected answer for ${path}`);
    found.push(...items);
    if (items.length < 100) return found;
  }
}

// Every hold there has been, the closed ones too.
const everyHold = () => all(`issues?state=all&labels=${HOLD}`).map((i) => ({ number: i.number, title: i.title, open: i.state === 'open', since: i.created_at, until: i.closed_at || null, url: i.html_url }));
export const openHolds = () => everyHold().filter((h) => h.open);

// The published releases, newest version first. Drafts and pre-releases are none.
function published() {
  return all('releases')
    .filter((r) => !r.draft && !r.prerelease && VERSION.test(r.tag_name))
    .map((r) => ({ tag: r.tag_name, id: r.id, at: r.published_at, url: r.html_url, body: r.body || '', files: (r.assets || []).map((a) => a.name) }))
    .sort((a, b) => newerFirst(a.tag, b.tag));
}

export function readFacts(now = new Date()) {
  if (git('rev-parse', '--is-shallow-repository') === 'true') git('fetch', '--quiet', '--unshallow', '--tags', 'origin', 'main');
  else git('fetch', '--quiet', '--tags', 'origin', 'main');
  const tag = lines(git('tag', '-l', 'v*')).filter((t) => VERSION.test(t)).sort(newerFirst)[0];
  if (!tag) throw new Error('no release tag in this checkout');
  const tip = git('rev-parse', 'origin/main');
  const range = `${tag}..${tip}`;

  // The changes writers would notice are the notes added since the last release, each from when it reached main.
  const waiting = [];
  let since = null;
  for (const line of lines(git('log', '--first-parent', '-m', '--reverse', '--diff-filter=A', '--name-only', '--format=@%cI', range, '--', 'changes/'))) {
    if (line.startsWith('@')) since = line.slice(1);
    else if (/^changes\/[^/]+\.md$/.test(line) && line !== 'changes/README.md') waiting.push({ note: line, since });
  }
  const there = new Set(lines(git('ls-tree', '--name-only', tip, 'changes/')));
  const commits = lines(git('log', '--first-parent', '--format=%H %cI', range)).map((l) => { const [sha, at] = l.split(' '); return { sha, at }; });

  const runs = (file, query) => api(`actions/workflows/${file}/runs?${query}`).workflow_runs;
  const ci = runs('build.yml', `head_sha=${tip}&branch=main&event=push&per_page=20`);
  const release = runs('release.yml', 'per_page=20').map((r) => ({ commit: (/^Release ([0-9a-f]{40})$/.exec(r.display_title) || [])[1], status: r.status, conclusion: r.conclusion, url: r.html_url, from: r.created_at, to: r.updated_at }));
  let live = null;
  for (const c of commits.slice(0, 40)) {
    const s = api(`commits/${c.sha}/statuses?per_page=100`).find((x) => x.context === 'live-tests');   // newest first
    if (s) { live = { commit: c.sha, state: s.state, text: s.description || '', at: s.created_at }; break; }
  }
  return {
    now: now.toISOString(), tag, tip, commits, live, holds: everyHold(), releases: published(), latest: api('releases/latest').tag_name,
    waiting: waiting.filter((w, i) => there.has(w.note) && waiting.findIndex((x) => x.note === w.note) === i),
    ci: ci.some((r) => r.conclusion === 'success') ? 'passed' : !ci.length || ci.some((r) => r.status !== 'completed') ? 'running' : 'failed',
    running: release.find((r) => r.status !== 'completed') || null,
    lastRun: release.find((r) => r.commit) || null,
  };
}

// ---- what follows from it

const short = (sha) => sha.slice(0, 7);
const count = (n, one, many = `${one}s`) => `${n} ${n === 1 ? one : many}`;
export const age = (hours) => (hours < 48 ? count(Math.floor(hours), 'hour') : count(Math.floor(hours / 24), 'day'));

// A hold's title goes into messages only when it is one of the two this script writes. Anyone can write an issue's title.
const name = (h) => `#${h.number}${h.title === OWNER_HOLD || WITHDRAWN.test(h.title) ? ` ${h.title}` : ''}`;

// Whether a release may start now (due), and if not, why. Stuck means it has waited a day with nobody holding it.
export function decide(f) {
  const newest = f.releases[0];
  const holds = f.holds.filter((h) => h.open);
  // Writers get an older version than the newest tag: the newest was withdrawn, so its fix waits for nothing but tests.
  const withdrawn = f.latest !== f.tag;
  const pending = f.waiting.length > 0 || (withdrawn && f.commits.length > 0);
  const since = pending ? (f.waiting.map((w) => w.since).concat(f.waiting.length ? [] : f.commits.map((c) => c.at)).sort((a, b) => new Date(a) - new Date(b))[0]) : null;
  const hours = pending ? (new Date(f.now) - new Date(since)) / HOUR : 0;
  const quiet = newest ? (new Date(f.now) - new Date(newest.at)) / HOUR : Infinity;
  const held = holds.length > 0;
  // Time on hold isn't time stuck.
  const lifted = f.holds.map((h) => h.until).filter(Boolean).sort((a, b) => new Date(b) - new Date(a))[0];
  const idle = pending ? Math.min(hours, lifted ? (new Date(f.now) - new Date(lifted)) / HOUR : Infinity) : 0;
  // A release run that a hold stopped is no fault, and its tests stand.
  const failed = f.lastRun && f.lastRun.commit === f.tip && f.lastRun.conclusion && f.lastRun.conclusion !== 'success'
    && !f.holds.some((h) => new Date(h.since) <= new Date(f.lastRun.to) && (!h.until || new Date(h.until) >= new Date(f.lastRun.from)));
  let due = false;
  let why;
  if (!pending) why = 'Nothing that writers would notice is waiting.';
  else if (held) why = `Releases are on hold (${holds.map(name).join(', ')}).`;
  else if (f.running) why = 'GitHub is making a release now.';
  else if (failed) why = `GitHub couldn't finish the release of ${short(f.tip)}.`;
  else if (!withdrawn && quiet < GAP_HOURS) why = `The last release was less than ${GAP_HOURS} hours ago.`;
  else if (f.commits.length && f.holds.some((h) => WITHDRAWN.test(h.title) && new Date(h.since) > new Date(f.commits[0].at))) why = 'Nothing was merged since the last withdrawal. Once the fault is fixed on main, the next merge lets releases go again.';
  else if (f.ci === 'running') why = `The checks on ${short(f.tip)} haven't finished.`;
  else if (f.ci === 'failed') why = `The checks on ${short(f.tip)} failed.`;
  else if (f.live && f.live.commit === f.tip && f.live.state === 'failure') why = `The live tests failed on ${short(f.tip)}. ${f.live.text}`;
  else {
    due = true;
    why = f.live && f.live.state !== 'success' ? `The last release check stopped. ${f.live.text}`
      : f.live && f.live.commit === f.tip ? `The live tests passed on ${short(f.tip)}, and the release hasn't started.`
        : 'The live tests haven\'t started.';
  }
  return { due, why: why.trim(), pending, since, hours, idle, held, withdrawn, failed: Boolean(failed), stuck: pending && !held && idle >= STUCK_HOURS };
}

// The bullets of a release's notes, without its closing part on installing.
export function bullets(body) {
  const found = [];
  for (const line of body.split(/\r?\n/)) {
    if (/^##\s+(Install|Update)/.test(line)) break;
    if (/^\s*- /.test(line)) found.push(line.trim());
    else if (/^ {2}\S/.test(line) && found.length) found[found.length - 1] += ` ${line.trim()}`;
  }
  return found;
}

// What to say to the owner (say) and what is Claude's to do (act), given what was told before. A release is told once,
// a stuck one once a day, a hold with changes behind it after a day and then once a week.
export function news(f, told) {
  const d = decide(f);
  const say = [];
  const act = [];
  const next = { ...told, errors: 0 };
  const newest = f.releases[0];
  const ago = (at) => (at ? (new Date(f.now) - new Date(at)) / HOUR : Infinity);
  const wait = `${count(Math.max(f.waiting.length, 1), 'change')} ${f.waiting.length > 1 ? 'wait' : 'waits'}`;
  if (!told.release) {
    say.push(`I'm watching House Style's releases from now on. ${newest.tag.slice(1)} is the newest, and ${d.pending ? `${wait} for the next one` : 'nothing waits for the next one'}.`);
    told = { stuckAt: f.now };   // that says what waits, so it isn't also stuck
    next.stuckAt = f.now;
  } else {
    for (const r of f.releases.filter((x) => newerFirst(x.tag, told.release) < 0).reverse()) {
      if (d.withdrawn && r.tag === f.tag) { say.push(`House Style ${r.tag.slice(1)} came out and was withdrawn. Writers get ${f.latest.slice(1)}.`); continue; }
      act.push(`House Style ${r.tag.slice(1)} is out. Publish the draft security advisories it fixes and close the tester reports it fixes, if there are any.`);
      const b = bullets(r.body);
      say.push([`House Style ${r.tag.slice(1)} is out.`, ...b.slice(0, 6), ...(b.length > 6 ? [`- And ${b.length - 6} more.`] : []), r.url].join('\n'));
    }
  }
  next.release = newest.tag;
  // A withdrawal that got only as far as the hold: the bad version is still spreading.
  const half = f.holds.find((h) => h.open && (WITHDRAWN.exec(h.title) || [])[1] === f.latest.slice(1));
  if (half && ago(told.halfAt) >= STUCK_HOURS - 0.5) {
    const v = f.latest.slice(1);
    const older = f.releases.find((r) => newerFirst(f.latest, r.tag) < 0);
    say.push(`House Style ${v} is meant to be withdrawn, but it is still what writers get.${older ? ` On the page of ${older.tag.slice(1)}, select Edit, tick "Set as the latest release" and save.\n${older.url}` : ''}`);
    act.push(`Finish the withdrawal of ${v} from a session that may change releases: releases.mjs withdraw ${v} --to <the last good version> --why "...". See issue #${half.number}.`);
    next.halfAt = f.now;
  }
  if (!half) next.halfAt = null;
  if (d.stuck && ago(told.stuckAt) >= STUCK_HOURS - 0.5) {
    say.push(`A House Style release has been stuck for ${age(d.idle)}, and ${wait} for it. ${d.why}`);
    next.stuckAt = f.now;
  }
  if (!d.stuck) next.stuckAt = null;
  if (d.held && d.hours >= STUCK_HOURS && ago(told.heldAt) >= 7 * 24 - 0.5) {
    say.push(`${wait[0].toUpperCase()}${wait.slice(1)} for a House Style release, the oldest for ${age(d.hours)}. ${d.why}`);
    next.heldAt = f.now;
  }
  if (!d.held) next.heldAt = null;

  const failed = !d.pending || d.held ? null
    : d.failed ? `The release run of ${short(f.tip)} failed: ${f.lastRun.url} Find out why, then run its failed jobs again or fix the cause.`
      : f.ci === 'failed' ? `The checks on main failed on ${short(f.tip)}, and no release can start until they pass. Find out why and fix it.`
        : f.live && f.live.state === 'failure' ? `The live tests failed on ${short(f.live.commit)}. ${f.live.text} Fix the change that broke them, or take it out.`
          : f.live && f.live.state === 'error' ? `The release check of ${short(f.live.commit)} stopped. ${f.live.text} The job tries again by itself. Find out why if it stops there again.`
            : null;
  if (failed && told.acted !== failed) act.push(failed);
  if (failed) next.acted = failed;
  return { say, act, next };
}

// ---- the verbs

function status(json) {
  const f = readFacts();
  const d = decide(f);
  if (json) { console.log(JSON.stringify({ ...d, tip: f.tip, newest: f.tag, latest: f.latest, waiting: f.waiting, holds: f.holds.filter((h) => h.open), live: f.live })); return; }
  console.log(`Newest release ${f.releases[0] ? f.releases[0].tag : 'none'}${d.withdrawn ? `, withdrawn: writers get ${f.latest}` : ''}.`);
  console.log(`${count(f.waiting.length, 'change')} that writers would notice ${f.waiting.length === 1 ? 'waits' : 'wait'}${d.pending ? `, the oldest for ${age(d.hours)}` : ''}.`);
  for (const w of f.waiting) console.log(`  ${w.note}`);
  console.log(d.due ? `A release may start. ${d.why}` : d.why);
  if (!d.pending) for (const h of f.holds.filter((x) => x.open)) console.log(`On hold: ${name(h)}`);
}

const openHold = (title, body) => api('issues', [`title=${title}`, `body=${body}`, `labels[]=${HOLD}`]);

function hold(why) {
  const i = openHold(OWNER_HOLD, `${why}\n\nNothing is released while an issue with the label ${HOLD} is open.`);
  if (!openHolds().some((h) => h.number === i.number)) throw new Error(`issue #${i.number} is open but doesn't hold releases. Add the label ${HOLD} to it.`);
  console.log(`Releases are on hold. ${i.html_url}`);
}

function lift() {
  const holds = openHolds();
  for (const h of holds.filter((x) => x.title === OWNER_HOLD)) { api(`issues/${h.number}`, ['state=closed'], 'PATCH'); console.log(`Lifted #${h.number}.`); }
  const left = holds.filter((x) => x.title !== OWNER_HOLD);
  if (left.length) console.log(`Still on hold: ${left.map(name).join(', ')}.`);
  else console.log(holds.length ? 'Releases go out again.' : 'Nothing was on hold.');
}

// The way back. The hold comes first, so nothing goes out on top of the bad version. A copy of House Style that already
// has the bad version keeps it until a higher one is out: it never goes back by itself.
async function withdraw(bad, good, why) {
  const releases = published();
  const find = (v) => releases.find((r) => r.tag === `v${v}`) || (() => { throw new Error(`there is no published release ${v}`); })();
  const [from, to] = [find(bad), find(good)];
  if (from !== releases[0]) throw new Error(`${bad} is not the newest release`);
  if (from === to) throw new Error('--to names the version that is withdrawn');
  const need = [`HouseStyle-${good}.zip`, 'HouseStyle-Setup.exe', 'checksums.txt', 'checksums.txt.sig'];
  const missing = need.filter((n) => !to.files.includes(n));
  if (missing.length) throw new Error(`${good} can't be installed or updated to: it has no ${missing.join(', ')}`);
  const title = `House Style ${bad} is withdrawn`;
  const held = openHolds().find((h) => h.title === title)
    || openHold(title, `${why}\n\nNew downloads and update checks get ${good}. A copy that already has ${bad} needs a fix with a higher number.\n\nNothing is released while this issue is open. Put "Fixes #" and its number in the pull request that fixes the fault, and the fix goes out by itself.`);
  console.log(`Releases are on hold. ${held.html_url || held.url}`);
  try { api(`releases/${to.id}`, ['make_latest=true'], 'PATCH'); }
  catch (e) { throw new Error(`${bad} is STILL what writers get. This session can't change a release: ${String(e.stderr || e.message).trim()}\nRun this again where gh may, or open ${to.url}, select Edit, tick "Set as the latest release" and save.`); }
  for (let i = 0; i < 10; i++) {
    if (api('releases/latest').tag_name === to.tag) {
      console.log(`${good} is the latest again. The fix goes out once the pull request that says "Fixes #${held.number}" is merged and tested. If main has the fix already, close the issue and merge anything.`);
      return;
    }
    await new Promise((r) => setTimeout(r, 2000));
  }
  throw new Error(`GitHub still gives ${api('releases/latest').tag_name} as the latest. Run this again, or set it on the page of ${to.tag}.`);
}

// Prints { say, act } as JSON. With anything in either, what was told goes to <file>.next first and counts only after
// `--ack`, so a message that never got posted is given again. GitHub being out of reach is news on the second run in a row.
function tell(file, ack) {
  const pending = `${file}.next`;
  if (ack) { try { renameSync(pending, file); } catch (e) { if (e.code !== 'ENOENT') throw e; } return; }
  let told = {};   // a file that is missing or can't be read starts over, which says so
  try { told = JSON.parse(readFileSync(file, 'utf8')) || {}; } catch { /* starts over */ }
  let out;
  try { out = news(readFacts(), told); }
  catch (e) {
    const now = new Date();
    const errors = (told.errors || 0) + 1;
    const first = errors >= 2 && (!told.errorAt || errors === 2 || now - new Date(told.errorAt) >= (STUCK_HOURS - 0.5) * HOUR);
    out = { say: first ? ['I can\'t read House Style\'s releases on GitHub, so I can\'t tell whether one is stuck.'] : [], act: [], next: { ...told, errors, errorAt: first ? now.toISOString() : told.errorAt } };
    console.error(String(e.stderr || e.message).trim());
  }
  const nothing = !out.say.length && !out.act.length;
  writeFileSync(pending, `${JSON.stringify(out.next, null, 1)}\n`);
  if (nothing) renameSync(pending, file);
  console.log(JSON.stringify({ say: out.say, act: out.act }, null, 1));
}

async function main([verb, ...rest]) {
  const opt = {};
  const plain = [];
  for (let i = 0; i < rest.length; i++) {
    if (['--json', '--ack'].includes(rest[i])) opt[rest[i].slice(2)] = true;
    else if (['--why', '--to', '--file'].includes(rest[i]) && rest[i + 1]) opt[rest[i].slice(2)] = rest[++i];
    else if (rest[i].startsWith('-')) throw new Error(`unknown or empty option ${rest[i]}`);
    else plain.push(rest[i]);
  }
  if (verb === 'status' && !plain.length) return status(opt.json);
  if (verb === 'hold' && opt.why && !plain.length) return hold(opt.why);
  if (verb === 'lift' && !plain.length) return lift();
  if (verb === 'withdraw' && plain.length === 1 && opt.to && opt.why) return withdraw(plain[0].replace(/^v/, ''), opt.to.replace(/^v/, ''), opt.why);
  if (verb === 'tell' && opt.file && !plain.length) return tell(resolve(opt.file), opt.ack);
  throw new Error('usage: releases.mjs status [--json] | hold --why "..." | lift | withdraw x.y.z --to x.y.z --why "..." | tell --file told.json [--ack]');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main(process.argv.slice(2)).catch((e) => { console.error(`releases: ${String(e.stderr || e.message).trim()}`); process.exit(1); });
}
