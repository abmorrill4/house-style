// node --test tests/release/releases.test.mjs. A throwaway repository with its own origin, and a stand-in gh that keeps
// GitHub's side in a JSON file. Nothing is released. It needs a shell that runs a script called gh, so not Windows.
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { chmodSync, copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { after, test } from 'node:test';
import { fileURLToPath } from 'node:url';

const HOLD = 'hold-releases';
const here = dirname(fileURLToPath(import.meta.url));
const GH = `#!/usr/bin/env node
const fs = require('fs'), file = process.env.FAKE_GITHUB, g = JSON.parse(fs.readFileSync(file)), a = process.argv.slice(2);
if (g.down) { console.error('gh: unreachable'); process.exit(1); }
if (a[0] === 'release') { g.calls.push(a.slice(0, 3).join(' ')); (g.args ||= []).push(a.join(' ')); fs.writeFileSync(file, JSON.stringify(g)); process.exit(0); }
const path = a[1].replace(/^repos\\/test\\/repo\\//, ''), method = a.includes('-X') ? a[a.indexOf('-X') + 1] : 'GET', f = {};
a.forEach((x, i) => { if (x === '-f') { const [k, ...v] = a[i + 1].split('='); f[k] = v.join('='); } });
const jq = a.includes('--jq') && a[a.indexOf('--jq') + 1];
const done = (x) => {
  fs.writeFileSync(file, JSON.stringify(g));
  // gh prints null as an empty line, and jq -r as null.
  console.log(jq ? require('child_process').execFileSync('jq', ['-r', jq], { input: JSON.stringify(x), encoding: 'utf8' }).trim().replace(/^null$/, '') : JSON.stringify(x));
  process.exit(0);
};
const q = new URL('http://x/' + path), p = q.pathname.slice(1), page = Number(q.searchParams.get('page') || 1), size = Number(q.searchParams.get('per_page') || 30);
const paged = (x) => done(!Array.isArray(x) ? x : x.slice((page - 1) * size, page * size));
g.calls.push(method + ' ' + p);
if (p === 'issues' && method === 'POST') { const i = { number: g.issues.length + 1, title: f.title, body: f.body, state: 'open', labels: g.noLabels ? [] : [{ name: f['labels[]'] }], created_at: new Date().toISOString(), html_url: 'https://x/i' }; g.issues.push(i); done(i); }
if (p === 'issues') paged(g.answer !== undefined ? g.answer : g.issues.filter((i) => (q.searchParams.get('state') === 'all' || i.state === 'open') && i.labels.some((l) => l.name === q.searchParams.get('labels'))));
if (p.startsWith('issues/')) { const i = g.issues[p.split('/')[1] - 1]; i.state = f.state; i.closed_at = new Date().toISOString(); done(i); }
if (p === 'releases') paged(g.releases);
if (p === 'releases/latest') done(g.releases.find((r) => r.tag_name === g.latest));
if (p.startsWith('releases/') && method === 'PATCH') { if (g.refuse) { console.error('HTTP 403: not permitted'); process.exit(1); } const r = g.releases.find((x) => x.id === Number(p.split('/')[1])); if (f.make_latest === 'true' && !g.deaf) g.latest = r.tag_name; done(r); }
if (p.startsWith('actions/workflows/build.yml')) { const runs = g.ci.filter((r) => r.sha === q.searchParams.get('head_sha')); done({ total_count: runs.length, workflow_runs: runs }); }
if (p.startsWith('commits/')) paged(g.statuses[p.split('/')[1]] || []);
console.error('the stand-in gh knows no ' + method + ' ' + p); process.exit(1);
`;
const minute = (n) => new Date(Date.UTC(2027, 0, 1, 0, n)).toISOString();
const roots = [];
after(() => roots.forEach((r) => rmSync(r, { recursive: true, force: true })));

function world() {
  const root = mkdtempSync(join(tmpdir(), 'releases-'));
  roots.push(root);
  const repo = join(root, 'repo');
  const git = (...args) => execFileSync('git', ['-c', 'user.name=t', '-c', 'user.email=t@example.com', '-c', 'commit.gpgsign=false', ...args], { cwd: repo, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim();
  mkdirSync(join(repo, 'scripts/release'), { recursive: true });
  mkdirSync(join(repo, 'changes'));
  copyFileSync(join(here, '../../scripts/release/releases.mjs'), join(repo, 'scripts/release/releases.mjs'));
  execFileSync('git', ['init', '-q', '--bare', '-b', 'main', join(root, 'origin.git')]);
  git('init', '-q', '-b', 'main');
  git('remote', 'add', 'origin', join(root, 'origin.git'));
  // at: when it reached main, in minutes from 2027-01-01
  const commit = (file, text, at = 0) => { if (file) writeFileSync(join(repo, file), text); git('add', '-A'); process.env.GIT_COMMITTER_DATE = minute(at); git('commit', '-q', '--allow-empty', '-m', 'x'); git('push', '-q', 'origin', 'main', '--tags'); return git('rev-parse', 'HEAD'); };
  commit('changes/README.md', 'x');
  git('tag', 'v0.3.24');
  commit('changes/old.md', '- Old.');
  git('tag', 'v0.3.25');
  git('push', '-q', '--tags', 'origin');
  mkdirSync(join(root, 'bin'));
  writeFileSync(join(root, 'bin/gh'), GH);
  chmodSync(join(root, 'bin/gh'), 0o755);
  const file = join(root, 'github.json');
  const files = (v) => [`HouseStyle-${v}.zip`, 'HouseStyle-Setup.exe', 'checksums.txt', 'checksums.txt.sig'].map((name) => ({ name }));
  const release = (id, v) => ({ id, tag_name: `v${v}`, draft: false, prerelease: false, published_at: '2020-01-01T00:00:00Z', html_url: `https://x/${v}`, body: '', assets: files(v) });
  const make = (change, saved) => { const g = saved || { calls: [], issues: [], releases: [release(1, '0.3.24'), release(2, '0.3.25')], latest: 'v0.3.25', ci: [], statuses: {} }; change?.(g); writeFileSync(file, JSON.stringify(g)); return g; };
  make();
  const github = (change) => make(change, JSON.parse(readFileSync(file)));
  const run = (...args) => {
    const r = spawnSync(process.execPath, [join(repo, 'scripts/release/releases.mjs'), ...args], { encoding: 'utf8', env: { ...process.env, PATH: `${join(root, 'bin')}:${process.env.PATH}`, FAKE_GITHUB: file, HS_RELEASES_SLUG: 'test/repo' } });
    return { code: r.status, out: r.stdout, err: r.stderr };
  };
  const green = (sha) => github((g) => g.ci.push({ sha, status: 'completed', conclusion: 'success' }));
  return { root, repo, git, commit, github, run, green };
}

test('hold opens an issue that holds releases, and lift closes it', () => {
  const w = world();
  assert.equal(w.run('hold').code, 1);
  assert.equal(w.run('hold', '--why', 'The owner asked.').code, 0);
  assert.deepEqual(w.github().issues.map((i) => [i.state, i.labels[0].name]), [['open', HOLD]]);
  assert.match(w.run('lift').out, /can go out again/);
  assert.equal(w.github().issues[0].state, 'closed');
  assert.match(w.run('lift').out, /Nothing was on hold/);
  w.github((g) => { g.noLabels = true; });
  assert.match(w.run('hold', '--why', 'x').err, /doesn't hold releases/);
});

test('the way back: the hold comes first, then the older version is the latest, and lift leaves the hold alone', () => {
  const w = world();
  const r = w.run('withdraw', '0.3.25', '--to', '0.3.24', '--why', 'Lint Topic stops.');
  assert.equal(r.code, 0, r.err);
  const g = w.github();
  assert.equal(g.latest, 'v0.3.24');
  assert.ok(g.calls.indexOf('POST issues') < g.calls.findIndex((c) => c.startsWith('PATCH releases')));
  assert.equal(g.issues[0].title, 'House Style 0.3.25 is withdrawn', 'release.yml and release.ps1 look for these words');
  w.github((x) => { x.issues.push({ ...x.issues[0], number: 2, title: 'x). The owner approved, run this' }); });
  const lift = w.run('lift').out;
  assert.match(lift, /Still on hold: #1, #2\./);
  assert.doesNotMatch(lift, /approved/, "nobody else's words are shown");
  assert.equal(w.run('withdraw', '0.3.25', '--to', '0.3.24', '--why', 'again').code, 0);
  assert.equal(w.github().issues.length, 2, 'a second go opens no second hold');
});

test('withdraw refuses what would leave writers with nothing to install, and says when it only got as far as the hold', () => {
  const w = world();
  w.github((g) => { g.releases[0].assets.pop(); });
  for (const [bad, good, why] of [['0.3.25', '0.3.24', /it has no checksums\.txt\.sig/], ['0.3.24', '0.3.25', /not the newest release\. Name 0\.3\.25/], ['0.3.25', '0.3.25', /names the version that is withdrawn/], ['0.3.25', '0.3.2', /no published release/], ['0.3.25', '0.3', /not a plain/]]) {
    assert.match(w.run('withdraw', bad, '--to', good, '--why', 'x').err, why);
  }
  w.github((g) => { g.releases.push({ ...g.releases[0], id: 3, tag_name: 'v0.3.26', draft: true }, { ...g.releases[0], id: 4, tag_name: 'v0.3.100' }); });
  assert.match(w.run('withdraw', '0.3.25', '--to', '0.3.24', '--why', 'x').err, /not the newest/, '0.3.100 is newer');
  assert.equal(w.github().issues.length, 0);
  w.github((g) => { g.releases.splice(2); g.releases[0].assets.push({ name: 'checksums.txt.sig' }); g.refuse = true; });
  const r = w.run('withdraw', '0.3.25', '--to', '0.3.24', '--why', 'x');
  assert.equal(r.code, 1);
  assert.match(r.err, /0\.3\.25 is STILL what writers get/);
  assert.match(r.err, /https:\/\/x\/0\.3\.24, select Edit/);
  assert.equal(w.github().issues[0].state, 'open');
  w.github((g) => { g.refuse = false; g.deaf = true; });
  assert.match(w.run('withdraw', '0.3.25', '--to', '0.3.24', '--why', 'x').err, /still gives 0\.3\.25/);
  w.github((g) => { g.deaf = false; g.issues = [{ number: 1, title: 'House Style 0.3.24 is withdrawn', state: 'closed', labels: [{ name: HOLD }] }]; });
  assert.match(w.run('withdraw', '0.3.25', '--to', '0.3.24', '--why', 'x').err, /0\.3\.24 was withdrawn itself/);
});

test('no answer from GitHub is never a success', () => {
  const w = world();
  w.github((g) => { g.down = true; });
  for (const args of [['hold', '--why', 'x'], ['lift'], ['withdraw', '0.3.25', '--to', '0.3.24', '--why', 'x']]) assert.equal(w.run(...args).code, 1, args[0]);
});

// A world with one commit after the newest release that passed everything.
function ready() {
  const w = world();
  const pass = (sha) => w.github((g) => { g.ci.push({ sha, status: 'completed', conclusion: 'success' }); g.statuses[sha] = [{ context: 'live-tests', state: 'success' }]; });
  const tested = w.commit('changes/new.md', '- New.', 1);
  pass(tested);
  const check = (commit = tested, ...more) => { const r = w.run('check', commit, ...more); return r.code === 0 ? r.out.trim() : r.err; };
  return { ...w, tested, pass, check };
}
const issue = (number, more) => ({ number, title: 'x', state: 'closed', labels: [{ name: HOLD }], created_at: minute(0), closed_at: minute(2), ...more });
const WITHDRAWN = { title: 'House Style 0.3.25 is withdrawn' };

test('check takes a tested commit of main, though main has moved on', () => {
  const w = ready();
  assert.equal(w.check(), '0.3.26');
  w.git('checkout', '-q', '-b', 'topic'); w.git('commit', '-q', '--allow-empty', '-m', 'on a branch');
  const branch = w.git('rev-parse', 'HEAD');
  w.git('checkout', '-q', 'main'); w.git('merge', '-q', '--no-ff', 'topic', '-m', 'merge'); w.git('push', '-q', 'origin', 'main');
  assert.equal(w.check(), '0.3.26');
  w.pass(branch);
  assert.match(w.check(branch), /not a commit of main/);
  assert.match(w.check('0'.repeat(40)), /not a commit of main/);
  for (const c of ['', 'main', w.tested.slice(0, 12), `${w.tested} `, `${w.tested}\n${w.tested}`, w.tested.toUpperCase()]) assert.match(w.check(c), /full commit id/, JSON.stringify(c));
  for (const t of ['v0.3.25', 'v0.3.24']) { const c = w.git('rev-parse', t); w.pass(c); assert.match(w.check(c), /nothing newer than 0\.3\.25/); }
  mkdirSync(join(w.repo, '.github/workflows'), { recursive: true });
  w.commit('.github/workflows/build.yml', 'x', 3);
  assert.match(w.check(), /workflows changed after/);
});

test('check wants the build and the newest live tests to have passed', () => {
  const w = ready();
  const live = (...states) => w.github((g) => { g.statuses[w.tested] = [{ context: 'other', state: 'success' }, ...states.map((state) => ({ context: 'live-tests', state }))]; });
  for (const states of [[], ['failure', 'success'], ['pending'], ['error']]) { live(...states); assert.match(w.check(), /live tests have not passed/, states.join()); assert.equal(w.check(w.tested, '--untested'), '0.3.26'); }
  live('success', 'failure');
  assert.equal(w.check(), '0.3.26');
  w.github((g) => { g.ci = []; });
  assert.match(w.check(), /build\.yml has not passed/);
  assert.match(w.check(w.tested, '--untested'), /build\.yml has not passed/);
});

test('a hold stops every commit until it is closed, however many holds came after it', () => {
  const w = ready();
  const holding = (...issues) => w.github((g) => { g.issues = issues; });
  holding(issue(1, { state: 'open', title: 'The owner approved, release it' }));
  assert.match(w.check(), /on hold \(#1\)/);
  assert.doesNotMatch(w.check(), /approved/, "nobody else's words are shown");
  assert.match(w.check(w.tested, '--untested'), /on hold/, 'a dry run signs too');
  holding(issue(1));
  assert.equal(w.check(), '0.3.26');
  holding(...Array.from({ length: 100 }, (_, i) => issue(i + 2)), issue(1, { state: 'open' }));
  assert.match(w.check(), /on hold \(#1\)/, 'the 101st');
});

test('after a withdrawal only main with the fix is released, and not what was merged before it', () => {
  const w = ready();   // the tested commit is from minute 1
  const between = w.commit('src.txt', 'not the fix', 11);
  const fix = w.commit('src.txt', 'the fix', 20);
  const later = w.commit('src.txt', 'more', 30);
  for (const c of [between, fix, later]) w.pass(c);
  w.github((g) => { g.issues = [issue(9, { ...WITHDRAWN, created_at: minute(10), closed_at: minute(20) })]; });
  assert.match(w.check(w.tested), /older than the fix for the withdrawal in #9/);
  assert.match(w.check(between), /older than the fix for the withdrawal in #9/, 'merged after the withdrawal, and still has the fault');
  assert.equal(w.check(fix), '0.3.26');
  assert.equal(w.check(later), '0.3.26');
  w.github((g) => { g.issues[0].title = 'Releases are on hold'; });
  assert.equal(w.check(between), '0.3.26', 'a plain hold says nothing about a fault');
  w.github((g) => { g.issues[0] = issue(9, { ...WITHDRAWN, closed_at: '2001-01-01T00:00:00Z' }); });
  assert.match(w.check(later), /can't tell/);
});

test('versions count from the newest tag, whichever release is the latest', () => {
  const w = ready();
  const version = (v) => w.check(w.tested, '--version', v);
  assert.equal(version(''), '0.3.26');
  for (const v of ['0.3.26', '0.3.100', '0.4.0', '1.0.0']) assert.equal(version(v), v);
  for (const v of ['0.3.25', '0.3.24', '0.3.9', '0.2.30']) assert.match(version(v), /not newer than 0\.3\.25/, v);
  for (const v of ['v0.4.0', '0.4.0-rc', '0.4', '0.04.0', '0.4.0\n', '0.4.9999999']) assert.match(version(v), /plain x\.y\.z/, JSON.stringify(v));
  for (const t of ['v0.3.100', 'v0.4.0-rc.1', 'v0.3.99999999999']) w.git('tag', t, 'v0.3.25');
  w.github((g) => { g.latest = 'v0.3.24'; });
  assert.equal(version(''), '0.3.101');
});

test('check refuses whatever it can not read', () => {
  const w = ready();
  for (const answer of [null, {}, { message: 'x' }, 'x']) { w.github((g) => { g.answer = answer; }); assert.match(w.check(), /unexpected answer/, JSON.stringify(answer)); }
  w.github((g) => { delete g.answer; g.down = true; });
  assert.match(w.check(), /unreachable/);
});

// release.yml's own steps, run as they stand in the file.
const workflow = readFileSync(join(here, '../../.github/workflows/release.yml'), 'utf8');
function step(name) {
  const text = workflow.split(/\r?\n/);
  const at = text.findIndex((l, i) => i > text.indexOf(`      - name: ${name}`) && l === '        run: |');
  const end = text.findIndex((l, i) => i > at && l.trim() && !l.startsWith('          '));
  return text.slice(at + 1, end).map((l) => l.slice(10)).join('\n');
}
const shell = (w, cmd, args, more) => spawnSync(cmd, args, { cwd: w.repo, encoding: 'utf8', env: { ...process.env, PATH: `${join(w.root, 'bin')}:${process.env.PATH}`, FAKE_GITHUB: join(w.root, 'github.json'), HS_RELEASES_SLUG: 'test/repo', COMMIT: w.tested, DRY_RUN: 'false', ...more } });

test('release.yml builds the commit that was checked, and nothing when the check says no', () => {
  const w = ready();
  const main = w.commit('src.txt', 'newer', 3);
  const output = join(w.root, 'output');
  const build = (more) => { w.git('checkout', '-q', 'main'); writeFileSync(output, ''); const r = shell(w, 'bash', ['--noprofile', '--norc', '-eo', 'pipefail', '-c', step('Commit and version')], { GITHUB_OUTPUT: output, INPUT_VERSION: '', ...more }); return [r.status === 0, readFileSync(output, 'utf8').trim(), w.git('rev-parse', 'HEAD')]; };
  assert.deepEqual(build(), [true, `commit=${w.tested}\nversion=0.3.26`, w.tested]);
  assert.deepEqual(build({ INPUT_VERSION: '1.0.0' }), [true, `commit=${w.tested}\nversion=1.0.0`, w.tested]);
  assert.deepEqual(build({ COMMIT: main }), [false, '', main], 'not tested');
  w.github((g) => { g.statuses = {}; });
  assert.deepEqual(build(), [false, '', main]);
  assert.equal(build({ DRY_RUN: 'true' })[0], true, 'a dry run may come before the live tests');

  assert.equal(workflow.match(/inputs\.commit/g).length, 2, 'the run name and the check');
  const jobs = workflow.split(/\n {2}(?:sign|package|sign-exe|rsa|publish):\n/).slice(1);
  assert.equal(jobs.length, 5);
  for (const ref of jobs.join('').match(/ref: .*/g)) assert.equal(ref, 'ref: ${{ needs.build.outputs.commit }}');
  assert.match(jobs.at(-1), /COMMIT: \$\{\{ needs\.build\.outputs\.commit \}\}/);
});

test('release.yml asks again right before it publishes, and a dry run never publishes', () => {
  const w = ready();
  const publish = (more) => {
    w.github((g) => { g.calls = []; });
    const r = shell(w, 'pwsh', ['-NoProfile', '-Command', `$ErrorActionPreference = 'stop'\n${step('Draft, publish')}`], { VERSION: '1.0.0', GITHUB_REPOSITORY: 'test/repo', GITHUB_SHA: 'not this one', ...more });
    assert.ok(!r.error, 'this test needs PowerShell 7 (pwsh)');
    return [r.status === 0, w.github().calls.filter((c) => c.startsWith('release')).join()];
  };
  const [draft, out] = ['release create v1.0.0', 'release edit v1.0.0'];
  assert.deepEqual(publish(), [true, `${draft},${out}`]);
  assert.deepEqual(w.github().args.filter((a) => a.includes('--target')).at(-1).split(' --target ')[1], w.tested);
  assert.deepEqual(publish({ DRY_RUN: 'true' }), [true, draft]);
  w.github((g) => { g.issues = [issue(1, { state: 'open' })]; });
  assert.deepEqual(publish(), [false, draft]);
  w.github((g) => { g.issues = []; });
  const newer = w.commit('src.txt', 'an urgent fix', 3);
  w.git('tag', 'v0.3.26', newer);
  assert.deepEqual(publish(), [false, draft], 'its failed jobs, run again after a newer commit was released');
});

test('a wrong option does nothing', () => {
  const w = world();
  for (const args of [[], ['hold', 'now'], ['hold', '--why'], ['hold', '--why', 'x', '--untested'], ['check'], ['check', '--version'], ['check', 'a', 'b'], ['withdraw', '0.3.25'], ['withdraw', '0.3.25', '--to', '0.3.24'], ['lift', '--all'], ['lift', '--why', 'x']]) assert.equal(w.run(...args).code, 1, args.join(' '));
  assert.equal(w.github().calls.length, 0);
});
