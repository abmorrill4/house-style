// node --test tests/release/releases.test.mjs. A throwaway repository with its own origin, and a stand-in gh that keeps
// GitHub's side in a JSON file. Nothing is released. It needs a shell that runs a script called gh, so not Windows.
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { chmodSync, copyFileSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { after, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { HOLD } from '../../scripts/release/releases.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const GH = `#!/usr/bin/env node
const fs = require('fs'), file = process.env.FAKE_GITHUB, g = JSON.parse(fs.readFileSync(file)), a = process.argv.slice(2);
if (g.down) { console.error('gh: unreachable'); process.exit(1); }
if (a[0] === 'release') { g.calls.push(a.slice(0, 3).join(' ')); fs.writeFileSync(file, JSON.stringify(g)); process.exit(0); }
const path = a[1].replace(/^repos\\/test\\/repo\\//, ''), method = a.includes('-X') ? a[a.indexOf('-X') + 1] : 'GET', f = {};
a.forEach((x, i) => { if (x === '-f') { const [k, ...v] = a[i + 1].split('='); f[k] = v.join('='); } });
const jq = a.includes('--jq') && a[a.indexOf('--jq') + 1];
const done = (x) => {
  fs.writeFileSync(file, JSON.stringify(g));
  // gh prints null as an empty line, and jq -r as null.
  console.log(jq ? require('child_process').execFileSync('jq', ['-r', jq], { input: JSON.stringify(x), encoding: 'utf8' }).trim().replace(/^null$/, '') : JSON.stringify(x));
  process.exit(0);
};
const q = new URL('http://x/' + path), p = q.pathname.slice(1), page = Number(q.searchParams.get('page') || 1);
g.calls.push(method + ' ' + p);
if (p === 'issues' && method === 'POST') { const i = { number: g.issues.length + 1, title: f.title, body: f.body, state: 'open', labels: g.noLabels ? [] : [{ name: f['labels[]'] }], created_at: new Date().toISOString(), html_url: 'https://x/i' }; g.issues.push(i); done(i); }
if (p === 'issues') done(page > 1 ? [] : g.issues.filter((i) => (q.searchParams.get('state') === 'all' || i.state === 'open') && i.labels.some((l) => l.name === q.searchParams.get('labels'))));
if (p.startsWith('issues/')) { const i = g.issues[p.split('/')[1] - 1]; i.state = f.state; i.closed_at = new Date().toISOString(); done(i); }
if (p === 'releases') done(page > 1 ? [] : g.releases);
if (p === 'releases/latest') done(g.releases.find((r) => r.tag_name === g.latest));
if (p.startsWith('releases/') && method === 'PATCH') { if (g.refuse) { console.error('HTTP 403: not permitted'); process.exit(1); } const r = g.releases.find((x) => x.id === Number(p.split('/')[1])); if (f.make_latest === 'true') g.latest = r.tag_name; done(r); }
if (p.startsWith('actions/workflows/build.yml')) { const runs = g.ci.filter((r) => r.sha === q.searchParams.get('head_sha')); done({ total_count: runs.length, workflow_runs: runs }); }
if (p.startsWith('commits/')) done((g.statuses[p.split('/')[1]] || []));
console.error('the stand-in gh knows no ' + method + ' ' + p); process.exit(1);
`;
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
  const commit = (file, text) => { if (file) writeFileSync(join(repo, file), text); git('add', '-A'); git('commit', '-q', '--allow-empty', '-m', 'x'); git('push', '-q', 'origin', 'main', '--tags'); return git('rev-parse', 'HEAD'); };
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
  for (const [bad, good, why] of [['0.3.25', '0.3.24', /it has no checksums\.txt\.sig/], ['0.3.24', '0.3.25', /not the newest/], ['0.3.25', '0.3.25', /names the version that is withdrawn/], ['0.3.25', '0.3.2', /no published release/], ['0.3.25', '0.3', /not a plain/]]) {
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
});

test('no answer from GitHub is never a success', () => {
  const w = world();
  w.github((g) => { g.down = true; });
  for (const args of [['hold', '--why', 'x'], ['lift'], ['withdraw', '0.3.25', '--to', '0.3.24', '--why', 'x']]) assert.equal(w.run(...args).code, 1, args[0]);
});

// The checks release.yml makes on the commit before anything is built, run as they stand in the file.
const workflow = join(here, '../../.github/workflows/release.yml');
function step(name, start = '        run: |') {
  const text = readFileSync(workflow, 'utf8').split(/\r?\n/);
  const at = text.findIndex((l, i) => i > text.indexOf(`      - name: ${name}`) && l === start);
  const end = text.findIndex((l, i) => i > at && l.trim() && !l.startsWith('          '));
  return text.slice(at + 1, end).map((l) => l.slice(10)).join('\n');
}

test('release.yml takes only a tested commit of main that nothing holds', () => {
  const w = world();
  const env = { GITHUB_REPOSITORY: 'test/repo', RUNNER_TEMP: w.root, GITHUB_OUTPUT: join(w.root, 'output'), DRY_RUN: 'false', GITHUB_SHA: '' };
  const bash = (script, more) => spawnSync('bash', ['--noprofile', '--norc', '-eo', 'pipefail', '-c', script], { cwd: w.repo, encoding: 'utf8', env: { ...process.env, PATH: `${join(w.root, 'bin')}:${process.env.PATH}`, FAKE_GITHUB: join(w.root, 'github.json'), ...env, ...more } });
  const tagged = w.git('rev-parse', 'v0.3.25');
  const older = w.git('rev-parse', 'v0.3.24');
  const tested = w.commit('changes/new.md', '- New.');
  w.git('checkout', '-q', '-b', 'topic'); w.git('commit', '-q', '--allow-empty', '-m', 'on a branch');
  const branch = w.git('rev-parse', 'HEAD');
  w.git('checkout', '-q', 'main'); w.git('merge', '-q', '--no-ff', 'topic', '-m', 'merge'); w.git('push', '-q', 'origin', 'main');
  env.GITHUB_SHA = w.git('rev-parse', 'HEAD');
  const check = (commit, more) => { w.git('checkout', '-q', 'main'); const r = bash(step('Commit'), { COMMIT: commit, ...more }); return r.status === 0 ? 'ok' : r.stdout + r.stderr; };
  const live = (state) => w.github((g) => { g.statuses[tested] = [{ context: 'live-tests', state }, { context: 'live-tests', state: 'success' }]; });

  assert.match(check(tested), /build\.yml has not passed/);
  for (const c of [tested, tagged, older, branch, env.GITHUB_SHA]) w.green(c);
  assert.match(check(tested), /live tests have not passed.*no result/);
  assert.equal(check(tested, { DRY_RUN: 'true' }), 'ok', 'a dry run publishes nothing');
  live('error');
  assert.match(check(tested), /live tests have not passed.*error/);
  live('success');
  assert.equal(check(tested), 'ok');
  assert.equal(w.git('rev-parse', 'HEAD'), tested, 'the tested commit is built, not main as it is now');
  assert.match(readFileSync(env.GITHUB_OUTPUT, 'utf8'), new RegExp(`commit=${tested}`));

  for (const c of ['', 'main', tested.slice(0, 12), `${tested} `, `${tested}\n${tested}`, tested.toUpperCase()]) assert.match(check(c), /full commit id/, JSON.stringify(c));
  assert.match(check(branch), /not a commit of main/);
  assert.match(check('0'.repeat(40)), /not a commit of main/);
  assert.match(check(tagged), /nothing newer than v0\.3\.25/);
  assert.match(check(older), /nothing newer than v0\.3\.25/);
  const holding = (more) => w.github((g) => { g.issues = [{ number: 1, title: 'x', state: 'closed', labels: [{ name: HOLD }], created_at: '2030-01-01T00:00:00Z', ...more }]; });
  holding({ state: 'open' });
  assert.match(check(tested), /on hold/);
  holding({ title: 'House Style 0.3.25 is withdrawn' });
  assert.match(check(tested), /older than a withdrawal/, 'its fix closed the hold, and this commit is not the fix');
  holding({ title: 'House Style 0.3.25 is withdrawn', created_at: '2020-01-01T00:00:00Z' });
  assert.equal(check(tested), 'ok');
  holding({});
  assert.equal(check(tested), 'ok', 'a hold that was lifted');
  w.github((g) => { g.issues = []; g.down = true; });
  assert.notEqual(check(tested), 'ok', 'no answer from GitHub is a no');
  w.github((g) => { g.down = false; });

  mkdirSync(join(w.repo, '.github/workflows'), { recursive: true });
  w.git('checkout', '-q', 'main');
  env.GITHUB_SHA = w.commit('.github/workflows/build.yml', 'x');
  assert.match(check(tested), /workflows changed after/);
});

test('every later job of release.yml works on the commit that was checked, and publishing asks for a hold last', () => {
  const text = readFileSync(workflow, 'utf8');
  assert.equal(text.match(/inputs\.commit/g).length, 2, 'the run name and the check');
  const [first, ...jobs] = text.split(/\n {2}(?:sign|package|sign-exe|rsa|publish):\n/);
  assert.match(first, /ref: \$\{\{ github\.sha \}\}/);
  for (const ref of jobs.join('').match(/ref: .*/g)) assert.equal(ref, 'ref: ${{ needs.build.outputs.commit }}');
  const publish = jobs.at(-1);
  assert.match(publish, /--target \$env:COMMIT/);
  const [asked, out] = [publish.indexOf('labels=hold-releases'), publish.indexOf('--draft=false')];
  assert.ok(asked > publish.indexOf('gh release create') && asked < out);
  assert.match(publish.slice(asked, out), /-ne "0"\) \{ throw/);
});

test('a hold or a withdrawal that comes while a release is made stops it right before it is published', () => {
  const w = world();
  const tested = w.commit('changes/new.md', '- New.');
  const publish = (version) => {
    w.github((g) => { g.calls = []; });
    const r = spawnSync('pwsh', ['-NoProfile', '-Command', `$ErrorActionPreference = 'stop'\n${step('Draft, publish')}`], { cwd: w.repo, encoding: 'utf8', env: { ...process.env, PATH: `${join(w.root, 'bin')}:${process.env.PATH}`, FAKE_GITHUB: join(w.root, 'github.json'), GITHUB_REPOSITORY: 'test/repo', VERSION: version, COMMIT: tested, DRY_RUN: 'false' } });
    assert.ok(!r.error, 'this test needs PowerShell 7 (pwsh)');
    return [r.status === 0, w.github().calls.includes('release edit v0.3.26')];
  };
  const holding = (more) => w.github((g) => { g.down = false; g.issues = more ? [{ number: 1, title: 'x', state: 'closed', labels: [{ name: HOLD }], created_at: '2030-01-01T00:00:00Z', ...more }] : []; });
  assert.deepEqual(publish('0.3.26'), [true, true]);
  for (const more of [{ state: 'open' }, { title: 'House Style 0.3.25 is withdrawn' }]) { holding(more); assert.deepEqual(publish('0.3.26'), [false, false], JSON.stringify(more)); }
  holding();
  w.git('tag', 'v0.3.26');
  assert.deepEqual(publish('0.3.26'), [false, false], 'run again after a newer version is out');
});

test('release.yml counts versions from the newest tag, whichever release is the latest', () => {
  const root = mkdtempSync(join(tmpdir(), 'version-'));
  roots.push(root);
  const version = (tags, input) => {
    writeFileSync(join(root, 'tags'), `${tags.join('\n')}\n`); writeFileSync(join(root, 'out'), '');
    const r = spawnSync('bash', ['--noprofile', '--norc', '-eo', 'pipefail', '-c', step('Version')], { encoding: 'utf8', env: { ...process.env, RUNNER_TEMP: root, GITHUB_OUTPUT: join(root, 'out'), INPUT_VERSION: input } });
    return r.status ? 'no' : readFileSync(join(root, 'out'), 'utf8').trim();
  };
  const tags = ['v0.4.0-rc.1', 'v0.3.25', 'v0.3.24'];
  assert.equal(version(tags, ''), 'version=0.3.26');
  assert.equal(version(tags, '0.4.0'), 'version=0.4.0');
  for (const v of ['0.3.25', '0.3.24', '0.3.9', 'v0.4.0', '0.4.0-rc', '0.4']) assert.equal(version(tags, v), 'no', v);
});

test('a wrong option does nothing', () => {
  const w = world();
  for (const args of [[], ['hold', 'now'], ['hold', '--why'], ['withdraw', '0.3.25'], ['withdraw', '0.3.25', '--to', '0.3.24'], ['lift', '--all'], ['lift', '--why', 'x']]) assert.equal(w.run(...args).code, 1, args.join(' '));
  assert.equal(w.github().calls.length, 0);
});
