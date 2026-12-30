// DOCS_CHECKS=warn turns the findings of the label checks into warnings. A crash of a check still fails.
// Each check runs as the workflow runs it, in a small repository of its own.
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const SCRIPTS = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const PAGE = 'docs-site/src/content/docs/get-started/a.md';

function scratch(label) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hs-checks-'));
  const put = (f, text) => { fs.mkdirSync(path.dirname(path.join(dir, f)), { recursive: true }); fs.writeFileSync(path.join(dir, f), text); };
  for (const f of ['check-labels.mjs', 'check-label-changes.mjs', 'lib/labels.mjs', 'lib/removed.mjs']) {
    put(`docs-site/scripts/${f}`, fs.readFileSync(path.join(SCRIPTS, f), 'utf8'));
  }
  put('src/FlareAI.Flare/A.cs', 'class A { string T = "Edit Rule"; }\n');
  put('styleguide/Content/a.htm', '<h1>Words</h1>\n');
  put('docs-site/roadmap.md', 'Nothing planned.\n');
  put(PAGE, `Intro.\nSelect **${label}**.\n`);
  // Only what the script needs to run, so that the outer run's own settings (DOCS_CHECKS in CI) don't reach it.
  const run = (script, settings) => {
    const env = { PATH: process.env.PATH, SystemRoot: process.env.SystemRoot, GITHUB_ACTIONS: 'true', ...settings };
    const r = spawnSync(process.execPath, [path.join(dir, 'docs-site/scripts', script)], { env, encoding: 'utf8' });
    return { code: r.status, out: r.stdout + r.stderr };
  };
  const git = (...args) => execFileSync('git', ['-C', dir, '-c', 'user.name=t', '-c', 'user.email=t@example.com', '-c', 'core.autocrlf=false', ...args], { encoding: 'utf8' });
  const commit = () => { git('add', '-A'); git('commit', '-q', '-m', 'x'); return git('rev-parse', 'HEAD').trim(); };
  return { dir, put, run, git, commit };
}

test('unknown UI label: warns in warn mode, fails otherwise', () => {
  const { run } = scratch('Missing Button');
  const warn = run('check-labels.mjs', { DOCS_CHECKS: 'warn' });
  assert.equal(warn.code, 0, warn.out);
  assert.match(warn.out, new RegExp(`^::warning file=${PAGE},line=2,title=Unknown UI label::"Missing Button"`, 'm'));
  assert.doesNotMatch(warn.out, /^::error/m);
  assert.doesNotMatch(warn.out, /are all known/);
  for (const settings of [{}, { DOCS_CHECKS: 'fail' }]) {
    const fail = run('check-labels.mjs', settings);
    assert.equal(fail.code, 1, fail.out);
    assert.match(fail.out, new RegExp(`^::error file=${PAGE},line=2,`, 'm'));
  }
});

test('unknown UI label: a crash fails in warn mode', () => {
  const { put, run } = scratch('Edit Rule');
  put('docs-site/ui-labels-allow.txt', 'No reason here\n');
  const r = run('check-labels.mjs', { DOCS_CHECKS: 'warn' });
  assert.notEqual(r.code, 0, r.out);
  assert.match(r.out, /reason is missing/);
});

test('changed string: warns in warn mode, fails otherwise', () => {
  const { put, run, git, commit } = scratch('Edit Rule');
  git('init', '-q');
  const BASE = commit();
  put('src/FlareAI.Flare/A.cs', 'class A { string T = "Change Rule"; }\n');
  commit();
  const warn = run('check-label-changes.mjs', { BASE, DOCS_CHECKS: 'warn' });
  assert.equal(warn.code, 0, warn.out);
  assert.match(warn.out, new RegExp(`^::warning file=${PAGE},line=2,title=Page names a changed string::"Edit Rule"`, 'm'));
  for (const settings of [{ BASE }, { BASE, DOCS_CHECKS: 'fail' }]) {
    const fail = run('check-label-changes.mjs', settings);
    assert.equal(fail.code, 1, fail.out);
    assert.match(fail.out, new RegExp(`${PAGE}:2: "Edit Rule"`));
    assert.doesNotMatch(fail.out, /^::/m);
  }
});

test('changed string: a crash fails in warn mode', () => {
  const { run, git, commit } = scratch('Edit Rule');
  git('init', '-q');
  commit();
  const r = run('check-label-changes.mjs', { BASE: 'no-such-commit', DOCS_CHECKS: 'warn' });
  assert.notEqual(r.code, 0, r.out);
});
