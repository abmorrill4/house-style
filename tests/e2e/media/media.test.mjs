// node --test tests/e2e/media/media.test.mjs. No VM. The capture tests need ffmpeg and are skipped without it.
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { REPO, accept, acceptable, cropRect, cues, findClip, finishClip, finishShots, fingerprint, loadMedia, plan, readManifest, selectShots, selectStale, staleOutput, staleReasons, staleReport, uiStrings, validate, vtt } from './media.mjs';

const media = loadMedia();
const has = (tool, args) => { try { execFileSync(tool, args, { stdio: 'ignore' }); return true; } catch { return false; } };
const noFfmpeg = has('ffmpeg', ['-version']) ? false : 'ffmpeg is not installed';

test('the shot list and clip scripts are good', () => assert.deepEqual(validate(media), []));

test('validate catches a wrong label, a missing file and a key box on camera', () => {
  const bad = structuredClone(media);
  bad.shots = [{ name: 'x', setup: 'nope', asset: 'x.png', steps: [{ do: 'click', on: { ribbon: 'Lint Topics Now' } }], crop: { window: true }, depends: ['src/Gone.cs'] }];
  bad.clips = [{ ...findClip(bad, 'add-rule'), steps: [{ do: 'command', id: 'settings', caption: 'Open this: now' }] }];
  const all = validate(bad).join('\n');
  for (const expected of ['unknown setup', 'asset is a .png', 'no file src/Gone.cs', 'Lint Topics Now', 'never recorded', 'colon']) assert.match(all, new RegExp(expected));
});

test('narration is checked, and changing it leaves the take current', () => {
  const clip = findClip(media, 'add-rule');
  const bad = { ...media, shots: [], clips: [{ ...clip, narration: [{ cue: 99, after: 0, text: 'Now: this' }] }] };
  const all = validate(bad).join('\n');
  for (const expected of ['captioned step', 'without a colon']) assert.match(all, new RegExp(expected));
  assert.deepEqual(fingerprint(clip, REPO, media), fingerprint({ ...clip, narration: [] }, REPO, media));
});

test('a selected shot brings the one it continues, in list order', () => {
  assert.deepEqual(selectShots(media, ['use-variable-after', 'ribbon']).map((s) => s.name), ['ribbon', 'use-variable-before', 'use-variable-after']);
  assert.throws(() => selectShots(media, ['nope']), /no such shot/);
});

test('the plan writes the setups out', () => {
  const p = plan(media, selectShots(media, ['settings-style-guide']));
  assert.equal(p.items[0].setup.name, 'settings');
  assert.equal(p.items[1].setup, null);
});

test('crop takes the union, adds the margin and stays on the screen', () => {
  assert.deepEqual(cropRect([[100, 100, 50, 20], [200, 90, 10, 100]], 8, [1366, 768]), [92, 82, 126, 116]);
  assert.deepEqual(cropRect([[0, 0, 1366, 768]], 8, [1366, 768]), [0, 0, 1366, 768]);
  assert.throws(() => cropRect([], 8, [1366, 768]));
  assert.throws(() => cropRect([[10, 10, 0, 5]], 8, [1366, 768]), /no size/);
  assert.throws(() => cropRect([[2000, 10, 50, 5]], 8, [1366, 768]), /off the screen/);
});

test('UI strings are the literals, not the comments', () => {
  assert.deepEqual(uiStrings('// "no"\n/* "no" */ var c = \'"\'; X("Add\\u2026", @"a ""b""");'), ['Add…', 'a "b"']);
});

test('captions run from their step to the next', () => {
  const list = cues([{ t: 1, type: 'caption', text: 'A' }, { t: 3.5, type: 'poster' }, { t: 4.25, type: 'caption', text: 'B' }, { t: 3661.5, type: 'end' }]);
  assert.equal(vtt(list), 'WEBVTT\n\n1\n00:00:01.000 --> 00:00:04.250\nA\n\n2\n00:00:04.250 --> 01:01:01.500\nB\n');
});

// A small repo of its own, so files can be changed.
function scratch() {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hs-media-'));
  const put = (f, text) => { fs.mkdirSync(path.dirname(path.join(dir, f)), { recursive: true }); fs.writeFileSync(path.join(dir, f), text); };
  put('src/A.cs', 'class A { string T = "Lint Topic"; }\n');
  put('src/FlareAI.Flare/whats-new.md', '## 1.2.3\n');
  execFileSync('git', ['init', '-q', dir]);
  execFileSync('git', ['-C', dir, '-c', 'user.name=t', '-c', 'user.email=t@example.com', 'commit', '-q', '--allow-empty', '-m', 'x']);
  execFileSync('git', ['-C', dir, 'tag', 'v1.2.3']);
  return { dir, put };
}

test('stale says why', () => {
  const { dir, put } = scratch();
  const item = { name: 'a', depends: ['src/A.cs'] };
  const taken = fingerprint(item, dir);
  assert.deepEqual(staleReasons(undefined, taken, item), ['never taken']);
  put('src/A.cs', 'class A { string T = "Lint Topic"; }\r\n');
  assert.deepEqual(staleReasons(taken, fingerprint(item, dir), item), [], 'line endings are not a change');
  put('src/A.cs', '// note\nclass A { string T = "Lint Topic"; }\n');
  assert.deepEqual(staleReasons(taken, fingerprint(item, dir), item), ['src/A.cs changed']);
  put('src/A.cs', 'class A { string T = "Check Topic"; }\n');
  assert.deepEqual(staleReasons(taken, fingerprint(item, dir), item), ['the text on screen changed in src/A.cs']);
  assert.deepEqual(staleReasons(taken, fingerprint({ ...item, margin: 2 }, dir), item)[0], 'its script changed');
  fs.rmSync(path.join(dir, 'src/A.cs'));
  assert.deepEqual(staleReasons(taken, fingerprint(item, dir), item), ['src/A.cs is gone']);
});

function taken() {
  const { dir, put } = scratch();
  const item = { name: 'a', depends: ['src/A.cs'] };
  const small = { shots: [item], clips: [{ ...item, name: 'b' }], setups: {} };
  const record = (i) => ({ date: '2000-01-02', ...fingerprint(i, dir, small) });
  put('docs-site/src/data/media.json', JSON.stringify({ shots: { a: record(item) }, clips: { b: record(small.clips[0]) } }));
  const stale = (only, media = small) => selectStale(media, readManifest(dir), only, dir);
  return { dir, put, item, small, stale };
}

test('accept keeps a take after a plain file change, and -Only takes real names', () => {
  const { dir, put, item, small, stale } = taken();
  put('src/A.cs', '// note\nclass A { string T = "Lint Topic"; }\n');
  assert.deepEqual(stale().map((s) => s.name), ['a', 'b']);
  assert.deepEqual(stale(['b']).map((s) => s.name), ['b']);
  assert.throws(() => stale(['nope']), /no such shot or clip/);
  assert.deepEqual(acceptable(small, stale()), ['a', 'b']);
  assert.deepEqual(accept(small, ['a'], dir), ['shot a (src/A.cs changed)']);
  assert.deepEqual(stale().map((s) => s.name), ['b']);
  assert.equal(readManifest(dir).shots.a.date, '2000-01-02', 'the record of the take is kept');
  assert.throws(() => accept(small, ['nope'], dir), /no such shot or clip/);
  assert.throws(() => accept({ ...small, shots: [{ ...item, name: 'c' }] }, ['c'], dir), /never been taken/);
});

test('accept refuses a changed script or changed text on screen', () => {
  const { dir, put, item, small, stale } = taken();
  const edited = { ...small, shots: [{ ...item, margin: 2 }] };
  assert.deepEqual(acceptable(edited, stale(null, edited)), []);
  assert.throws(() => accept(edited, ['a'], dir), /has to be retaken, because its script changed/);
  put('src/A.cs', 'class A { string T = "Check Topic"; }\n');
  assert.deepEqual(acceptable(small, stale()), []);
  assert.throws(() => accept(small, ['b'], dir), /has to be retaken, because the text on screen changed/);
  assert.deepEqual(stale().map((s) => s.name), ['a', 'b'], 'nothing was recorded');
});

test('frame staleness warns, depends staleness fails, and strict fails on both', () => {
  const { dir, put } = scratch();
  put('src/Ribbon.cs', 'class R { string T = "Settings"; }\n');
  const item = { name: 'a', depends: ['src/A.cs'], frame: ['src/Ribbon.cs'] };
  const media = { shots: [item], clips: [], setups: {} };
  put('docs-site/src/data/media.json', JSON.stringify({ shots: { a: fingerprint(item, dir, media) }, clips: {} }));
  const run = (options) => staleOutput(media, staleReport(media, readManifest(dir), dir), { ci: true, ...options });
  const same = 'class A { string T = "Lint Topic"; }\n';

  put('src/Ribbon.cs', 'class R { string T = "Settings", N = "New Topic"; }\n');
  let out = run();
  assert.equal(out.code, 0, 'frame only passes');
  assert.match(out.lines.join('\n'), /::warning title=Stale shot::Retake on main after merge: shot a\./);
  assert.doesNotMatch(out.lines.join('\n'), /::error/);
  assert.match(out.summary, /- shot a: the text on screen changed in src\/Ribbon\.cs/);
  assert.equal(run({ strict: true, warnOnly: true }).code, 1, 'DOCS_CHECKS=warn never lets a release through');
  assert.equal(run({ strict: true }).code, 1, 'strict fails on frame only');

  put('src/Ribbon.cs', 'class R { string T = "Settings"; }\n');
  put('src/A.cs', 'class A { string T = "Check Topic"; }\n');
  out = run();
  assert.equal(out.code, 1, 'depends fails');
  assert.match(out.lines.join('\n'), /::error title=Stale shot::Retake shot a\./);
  assert.equal(out.summary, '');

  put('src/Ribbon.cs', 'class R { string T = "Gone"; }\n');
  assert.equal(run().code, 1, 'both fail');
  assert.equal(staleReport(media, readManifest(dir), dir)[0].frameOnly, false);

  put('src/A.cs', same);
  assert.equal(run().code, 1, 'a renamed label in a frame file fails');
  put('src/Ribbon.cs', 'class R { string N = "New Topic", T = "Settings"; }\n');
  assert.equal(run().code, 0, 'added and reordered text waits for main');

  put('src/A.cs', same);
  put('src/Ribbon.cs', 'class R { string T = "Settings"; }\n');
  assert.deepEqual(staleReport(media, readManifest(dir), dir), []);
});

test('a capture is cropped, filed and recorded, and then not stale', { skip: noFfmpeg }, () => {
  const { dir } = scratch();
  const capture = path.join(dir, 'capture');
  fs.mkdirSync(capture);
  execFileSync('ffmpeg', ['-loglevel', 'error', '-f', 'lavfi', '-i', 'testsrc=size=1366x768', '-frames:v', '1', path.join(capture, 'one.png')]);
  fs.writeFileSync(path.join(capture, 'one.json'), '﻿' + JSON.stringify({ rects: [[100, 100, 200, 50]], screen: [1366, 768] }));
  const item = { name: 'one', asset: 'docs-site/src/assets/screenshots/one.png', setup: 's', crop: { ribbon: [] }, depends: ['src/A.cs'] };
  const small = { margin: 8, shots: [item], clips: [], setups: { s: {} } };
  assert.deepEqual(finishShots(small, capture, dir), ['one']);
  const png = fs.readFileSync(path.join(dir, item.asset));
  assert.deepEqual([png.readUInt32BE(16), png.readUInt32BE(20)], [216, 66]);
  assert.deepEqual(readManifest(dir).shots.one.size, [216, 66]);
  assert.deepEqual(staleReport(small, readManifest(dir), dir), []);
});

test('a take becomes a video, a poster and captions', { skip: noFfmpeg }, () => {
  const { dir } = scratch();
  const capture = path.join(dir, 'capture');
  fs.mkdirSync(capture);
  execFileSync('ffmpeg', ['-loglevel', 'error', '-f', 'lavfi', '-i', 'testsrc=size=1366x768:rate=30', '-t', '3', '-c:v', 'libx264', '-preset', 'ultrafast', path.join(capture, 'take.mkv')]);
  fs.writeFileSync(path.join(capture, 'events.jsonl'), [{ t: 0.5, type: 'caption', text: 'Select Lint Topic.' }, { t: 1, type: 'poster' }, { t: 3, type: 'end' }].map((e) => JSON.stringify(e)).join('\n'));
  const clip = { name: 'c', title: 'T', summary: 'S.', docs: 'https://example.com', setup: 's', depends: ['src/A.cs'] };
  const out = finishClip({ shots: [], clips: [clip], setups: { s: {} } }, 'c', capture, dir, dir);
  for (const f of ['video.mp4', 'captions.vtt', 'thumbnail.png', 'c.webp']) assert.ok(fs.statSync(path.join(out, f)).size > 0, f);
  const { seconds, version } = readManifest(dir).clips.c;
  assert.deepEqual([seconds, version], [3, '1.2.3']);
});

// The command as the workflow runs it, in a repo of its own with one shot and one clip that were never taken.
function neverTaken(shots) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hs-media-cli-'));
  const put = (f, text) => { fs.mkdirSync(path.dirname(path.join(dir, f)), { recursive: true }); fs.writeFileSync(path.join(dir, f), text); };
  put('tests/e2e/media/media.mjs', fs.readFileSync(path.join(REPO, 'tests/e2e/media/media.mjs'), 'utf8'));
  put('tests/e2e/media/shots.json', shots ?? JSON.stringify({ shots: [{ name: 'a', asset: 'docs-site/src/assets/screenshots/a.png', depends: [] }] }));
  put('tests/e2e/media/setups.json', '{}');
  put('tests/e2e/media/clips/b.json', JSON.stringify({ depends: [] }));
  // Only what the script needs to run, so that the outer run's own settings (DOCS_CHECKS in CI) don't reach it.
  return (settings) => {
    const env = { PATH: process.env.PATH, SystemRoot: process.env.SystemRoot, GITHUB_ACTIONS: 'true', ...settings };
    const r = spawnSync(process.execPath, [path.join(dir, 'tests/e2e/media/media.mjs'), 'stale'], { env, encoding: 'utf8' });
    return { code: r.status, out: r.stdout + r.stderr };
  };
}

test('stale media: warns in warn mode, fails otherwise', () => {
  const stale = neverTaken();
  const warn = stale({ DOCS_CHECKS: 'warn' });
  assert.equal(warn.code, 0, warn.out);
  assert.match(warn.out, /^::warning file=docs-site\/src\/assets\/screenshots\/a\.png,title=Stale shot::Retake shot a\. never taken\./m);
  assert.match(warn.out, /^::warning file=tests\/e2e\/media\/clips\/b\.json,title=Stale clip::Retake clip b\. never taken\./m);
  assert.doesNotMatch(warn.out, /^::error/m);
  for (const settings of [{}, { DOCS_CHECKS: 'fail' }]) {
    const fail = stale(settings);
    assert.equal(fail.code, 1, fail.out);
    assert.match(fail.out, /^::error title=Stale shot::Retake shot a\. never taken\./m);
    assert.match(fail.out, /^::error title=Stale docs media::/m);
  }
});

test('stale media: a crash fails in warn mode', () => {
  const r = neverTaken('{ not json')({ DOCS_CHECKS: 'warn' });
  assert.notEqual(r.code, 0, r.out);
});

test('the seed PDF and request are there', () => {
  assert.match(fs.readFileSync(path.join(REPO, 'tests/e2e/media/seed/Old style guide.pdf'), 'latin1'), /^%PDF-/);
  const request = JSON.parse(fs.readFileSync(path.join(REPO, 'tests/e2e/media/seed/request.json'), 'utf8'));
  assert.match(request.Id, /^r-\d{8}-\d{6}-[0-9a-f]{6}$/);
});

// The saved AI answers are public. ReplayGateway.cs keeps only what a replay needs.
test('no saved AI answer holds account ids, request ids or response headers', () => {
  const tests = path.join(REPO, 'tests', 'e2e', 'tests');
  const dirs = [path.join(REPO, 'tests', 'e2e', 'media', 'ai-recordings'), ...fs.readdirSync(tests).filter((d) => d.endsWith('.recording')).map((d) => path.join(tests, d))];
  const account = /extra_fields|response_headers|anthropic-[a-z]|organization.?id|workspace.?id|request.?id|x-ratelimit|retry-after|\b(req|msg|wrkspc|org)_[A-Za-z0-9]{6,}|\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/i;
  for (const dir of dirs) {
    const bodies = fs.readdirSync(dir).filter((n) => n.endsWith('.body'));
    assert.ok(bodies.length > 0, `there are saved answers to check in ${dir}`);
    for (const f of bodies) {
    const body = fs.readFileSync(path.join(dir, f), 'utf8');
    assert.equal(body.match(account)?.[0], undefined, f);
    const answer = JSON.parse(body);
    assert.deepEqual(Object.keys(answer).filter((k) => !['object', 'model', 'usage', 'choices'].includes(k)), [], f);
    assert.ok(fs.readFileSync(path.join(dir, f.replace('.body', '.meta')), 'utf8').startsWith('200 '), f);
  }
  }
});
