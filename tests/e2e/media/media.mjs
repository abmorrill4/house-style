// The parts of the docs screenshot and video tooling that need no VM: reading and checking the shot list and clip
// scripts, cropping and optimizing captures, captions, and the manifest that says which shots and clips are stale.
//   node tests/e2e/media/media.mjs validate
//   node tests/e2e/media/media.mjs plan shots [--only a,b]          (JSON the VM runner gets)
//   node tests/e2e/media/media.mjs plan clip --name <clip>
//   node tests/e2e/media/media.mjs finish-shots <capture folder>
//   node tests/e2e/media/media.mjs finish-clip <capture folder> --name <clip> --out <folder>
//   node tests/e2e/media/media.mjs stale [--json] [--only a,b]   (exit 1 when something is stale, 0 with --json)
//     With DOCS_CHECKS=warn (set in build.yml) stale items are warnings and it exits 0.
//   node tests/e2e/media/media.mjs accept <name>...             (keep the current take of a shot or clip)
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const MEDIA = path.dirname(fileURLToPath(import.meta.url));
export const REPO = path.resolve(MEDIA, '..', '..', '..');
export const MANIFEST = 'docs-site/src/data/media.json';
const SHOT_DIR = 'docs-site/src/assets/screenshots/';

const readJson = (file) => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^﻿/, ''));
const sha = (data) => createHash('sha256').update(data).digest('hex').slice(0, 16);

export function loadMedia(dir = MEDIA) {
  const list = readJson(path.join(dir, 'shots.json'));
  const setups = readJson(path.join(dir, 'setups.json'));
  const clipDir = path.join(dir, 'clips');
  const clips = fs.readdirSync(clipDir).filter((f) => f.endsWith('.json')).sort()
    .map((f) => ({ name: f.slice(0, -5), ...readJson(path.join(clipDir, f)) }));
  return { ...list, setups, clips };
}

// ---- the plugin's source

function walk(dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== 'bin' && e.name !== 'obj') walk(p, out); }
    else if (e.name.endsWith('.cs')) out.push(p);
  }
  return out;
}

/** The string literals of C# source, comments left out: what a writer can read on screen is among them. */
export function uiStrings(source) {
  const found = [];
  const token = /\/\/[^\n]*|\/\*[\s\S]*?\*\/|'(?:\\.|[^'\\\n])+'|@"((?:""|[^"])*)"|"((?:\\.|[^"\\\n])*)"/g;
  for (const m of source.matchAll(token)) {
    if (m[1] !== undefined) found.push(m[1].replaceAll('""', '"'));
    else if (m[2] !== undefined) found.push(m[2].replace(/\\u([0-9a-fA-F]{4})/g, (_, h) => String.fromCharCode(parseInt(h, 16))).replace(/\\(.)/g, '$1'));
  }
  return found;
}

function pluginText(repo) {
  const files = ['src/FlareAI.Flare', 'src/FlareAI.Core'].flatMap((d) => walk(path.join(repo, d)));
  return files.flatMap((f) => uiStrings(fs.readFileSync(f, 'utf8'))).map((s) => `"${s.replaceAll('&', '')}"`).join('\n');
}

// ---- checking the lists

const STEPS = ['open', 'click', 'hover', 'type', 'keys', 'select', 'command', 'hook', 'waitPane', 'waitDialog', 'waitBox', 'close', 'pause', 'sizeDialog', 'widenPane', 'trackChanges'];
const TARGETS = ['tab', 'ribbon', 'ribbonArrow', 'pane', 'dialog', 'menu', 'uia'];
const PANE_KINDS = ['button', 'row', 'box', 'menuItem', 'group'];
const CROPS = ['window', 'dialog', 'pane', 'ribbon', 'ribbonStrip', 'menus', 'region'];

// The labels a step or a crop names that must exist in the plugin's source.
function labelsOf(step) {
  const out = [];
  const on = step.on || {};
  if (on.ribbon) out.push(on.ribbon);
  if (on.ribbonArrow) out.push(on.ribbonArrow);
  if (on.pane?.kind === 'button') out.push(on.pane.text);
  if (on.dialog) out.push(on.dialog.title, on.dialog.name);
  if (step.do === 'waitDialog' || step.do === 'sizeDialog') out.push(step.title);
  if (step.do === 'waitBox') out.push(step.title, step.box);
  if (step.do === 'command') out.push(`"${step.id}"`);
  return out.filter(Boolean);
}

function checkSteps(where, steps, problems, text) {
  for (const [i, step] of (steps || []).entries()) {
    const at = `${where} step ${i + 1}`;
    if (!STEPS.includes(step.do)) { problems.push(`${at}: unknown step "${step.do}"`); continue; }
    if (step.do === 'click' || step.do === 'hover') {
      const keys = Object.keys(step.on || {});
      if (keys.length !== 1 || !TARGETS.includes(keys[0])) problems.push(`${at}: "on" names one of ${TARGETS.join(', ')}`);
      else if (step.on.pane && !PANE_KINDS.includes(step.on.pane.kind)) problems.push(`${at}: pane kind is one of ${PANE_KINDS.join(', ')}`);
    }
    for (const label of labelsOf(step)) if (!text.includes(label)) problems.push(`${at}: "${label}" isn't in the plugin's source`);
  }
}

/** Everything wrong with the shot list, setups and clip scripts; empty when they're good. */
export function validate(media, repo = REPO) {
  const problems = [];
  const text = pluginText(repo);
  const names = new Set();
  const assets = new Set();
  const size = media.screen;
  if (!Array.isArray(size) || size.length !== 2) problems.push('shots.json: screen is [width, height]');
  const depends = (where, item) => {
    if (!item.depends?.length) problems.push(`${where}: needs "depends", the source files it shows`);
    for (const f of [...(item.depends || []), ...(item.frame || [])]) if (!fs.existsSync(path.join(repo, f))) problems.push(`${where}: no file ${f}`);
  };
  const setup = (where, item) => { if (!media.setups[item.setup]) problems.push(`${where}: unknown setup "${item.setup}"`); };
  for (const shot of media.shots) {
    const where = `shot ${shot.name}`;
    if (!/^[a-z0-9-]+$/.test(shot.name || '')) problems.push(`${where}: names are lower-case letters, digits and dashes`);
    if (names.has(shot.name)) problems.push(`${where}: listed twice`);
    if (assets.has(shot.asset)) problems.push(`${where}: another shot writes ${shot.asset}`);
    if (!shot.asset?.startsWith(SHOT_DIR) || !shot.asset.endsWith('.png')) problems.push(`${where}: asset is a .png under ${SHOT_DIR}`);
    if (shot.continues) {
      const before = media.shots[media.shots.indexOf(shot) - 1];
      if (before?.name !== shot.continues) problems.push(`${where}: "continues" names the shot just before it`);
    } else setup(where, shot);
    names.add(shot.name);
    assets.add(shot.asset);
    depends(where, shot);
    checkSteps(where, shot.steps, problems, text);
    const crop = Object.keys(shot.crop || {});
    if (!crop.length || !crop.every((k) => CROPS.includes(k))) problems.push(`${where}: crop takes ${CROPS.join(', ')}`);
    for (const label of [shot.crop?.dialog, ...(shot.crop?.ribbon || [])]) if (label && !text.includes(label)) problems.push(`${where}: "${label}" isn't in the plugin's source`);
  }
  for (const clip of media.clips) {
    const where = `clip ${clip.name}`;
    setup(where, clip);
    depends(where, clip);
    if (!clip.title || !clip.summary) problems.push(`${where}: needs a title and a summary`);
    checkSteps(where, [...(clip.prepare || []), ...(clip.steps || [])], problems, text);
    const captions = clip.steps?.filter((s) => s.caption).length ?? 0;
    if (!captions) problems.push(`${where}: has no captions`);
    if (!clip.narration?.length) problems.push(`${where}: has no narration`);
    for (const [i, line] of (clip.narration || []).entries()) {
      const at = `${where} narration ${i + 1}`;
      const before = clip.narration[i - 1];
      if (!Number.isInteger(line.cue) || line.cue < 1 || line.cue > captions) problems.push(`${at}: "cue" is the number of a captioned step, 1 to ${captions}`);
      if (!(line.after >= 0)) problems.push(`${at}: "after" is seconds, 0 or more`);
      if (before && (line.cue < before.cue || (line.cue === before.cue && line.after <= before.after))) problems.push(`${at}: lines are in the order they're spoken`);
      if (!line.text || /[;:]|->|→/.test(line.text)) problems.push(`${at}: needs text without a colon, semicolon or arrow`);
    }
    for (const s of clip.steps || []) {
      if (s.caption && /[;:]|->|→/.test(s.caption)) problems.push(`${where}: caption "${s.caption}" has a colon, semicolon or arrow`);
      // A key box is on these windows, so they're never on camera.
      const shows = JSON.stringify(s);
      if (/"(id|ribbon)":"(settings|Settings)"|"title":"(Settings|Setup)"/.test(shows)) problems.push(`${where}: Settings and Setup are never recorded (they have a key box)`);
    }
  }
  return problems;
}

/** The shots to take, in list order. A shot that continues another brings it along. */
export function selectShots(media, only) {
  if (!only?.length) return media.shots;
  const unknown = only.filter((n) => !media.shots.some((s) => s.name === n));
  if (unknown.length) throw new Error(`no such shot: ${unknown.join(', ')}`);
  const wanted = new Set(only);
  for (let i = media.shots.length - 1; i >= 0; i--) if (wanted.has(media.shots[i].name) && media.shots[i].continues) wanted.add(media.shots[i].continues);
  return media.shots.filter((s) => wanted.has(s.name));
}

export function findClip(media, name) {
  const clip = media.clips.find((c) => c.name === name);
  if (!clip) throw new Error(`no such clip: ${name}. Clips: ${media.clips.map((c) => c.name).join(', ')}`);
  return clip;
}

/** What the runner in the VM gets: the items with their setups written out. */
export function plan(media, items) {
  return {
    screen: media.screen,
    items: items.map((i) => ({ ...i, setup: i.continues ? null : { name: i.setup, ...media.setups[i.setup] } })),
  };
}

// ---- cropping

/** The smallest rectangle holding all of them, grown by the margin and kept on the screen. Rectangles are [x, y, width, height]. */
export function cropRect(rects, margin, [screenW, screenH]) {
  if (!rects?.length) throw new Error('nothing to crop to');
  if (rects.some(([, , w, h]) => !(w > 0 && h > 0))) throw new Error(`an element has no size: ${JSON.stringify(rects)}`);
  const left = Math.max(0, Math.min(...rects.map((r) => r[0])) - margin);
  const top = Math.max(0, Math.min(...rects.map((r) => r[1])) - margin);
  const right = Math.min(screenW, Math.max(...rects.map((r) => r[0] + r[2])) + margin);
  const bottom = Math.min(screenH, Math.max(...rects.map((r) => r[1] + r[3])) + margin);
  if (right <= left || bottom <= top) throw new Error(`the crop is off the screen: ${JSON.stringify(rects)}`);
  return [left, top, right - left, bottom - top];
}

const ffmpeg = (args) => execFileSync('ffmpeg', ['-hide_banner', '-loglevel', 'error', '-y', ...args], { stdio: ['ignore', 'pipe', 'inherit'] });

// ---- manifest and staleness

// Line endings differ between a Windows checkout and CI's, so hashes are of the text with LF.
const fileText = (repo, f) => fs.readFileSync(path.join(repo, f), 'utf8').replace(/\r\n/g, '\n');

// "depends" is what a take is about. "frame" is what it only shows around that, such as the ribbon: when such a file only
// gained or reordered text (a new button), the retake waits for main instead of happening on every branch, and only
// release.ps1 insists (--strict). Text that was removed or changed may be a label the take shows, so it counts in full.
const sources = (item) => [...item.depends, ...(item.frame || [])];

export function fingerprint(item, repo = REPO, media = null) {
  const files = {};
  const strings = {};
  const labels = {};
  for (const f of sources(item).sort()) {
    if (!fs.existsSync(path.join(repo, f))) continue;
    const text = fileText(repo, f);
    files[f] = sha(text);
    if (f.endsWith('.cs')) strings[f] = sha(uiStrings(text).join('\n'));
    if (item.frame?.includes(f)) labels[f] = uiStrings(text).map((t) => sha(t).slice(0, 8)).sort();
  }
  // Narration is voiced over a finished take, so changing it doesn't make the take stale.
  const { depends, frame, narration, ...definition } = item;
  const setup = item.setup && media ? media.setups[item.setup] : null;
  return { definition: sha(JSON.stringify([definition, setup])), files, strings, ...(item.frame ? { labels } : {}) };
}

/** Why one item needs taking again, most telling reason first; empty when it's current. */
export function staleReasons(recorded, now, item) {
  if (!recorded) return ['never taken'];
  const reasons = [];
  if (recorded.definition !== now.definition) reasons.push('its script changed');
  const changed = new Set();
  for (const f of sources(item)) {
    if (!now.files[f]) { reasons.push(`${f} is gone`); changed.add(f); }
    else if (recorded.strings?.[f] !== now.strings[f]) { reasons.push(`the text on screen changed in ${f}`); changed.add(f); }
    else if (recorded.files?.[f] !== now.files[f] && !changed.has(f)) reasons.push(`${f} changed`);
  }
  return reasons;
}

/** Whether every piece of text a take recorded in a frame file is still there, as many times. */
export function onlyAdded(before, after) {
  if (!before || !after) return false;
  const have = new Map();
  for (const h of after) have.set(h, (have.get(h) || 0) + 1);
  return before.every((h) => { const n = have.get(h) || 0; have.set(h, n - 1); return n > 0; });
}

export function readManifest(repo = REPO) {
  const file = path.join(repo, MANIFEST);
  return fs.existsSync(file) ? readJson(file) : { shots: {}, clips: {} };
}

function writeManifest(manifest, repo = REPO) {
  const sorted = (o) => Object.fromEntries(Object.keys(o).sort().map((k) => [k, o[k]]));
  fs.mkdirSync(path.dirname(path.join(repo, MANIFEST)), { recursive: true });
  fs.writeFileSync(path.join(repo, MANIFEST), JSON.stringify({ shots: sorted(manifest.shots), clips: sorted(manifest.clips) }, null, 2) + '\n');
}

export function staleReport(media, manifest, repo = REPO) {
  const out = [];
  for (const [kind, items, recorded] of [['shot', media.shots, manifest.shots], ['clip', media.clips, manifest.clips]]) {
    for (const item of items) {
      const was = recorded?.[item.name];
      const now = fingerprint(item, repo, media);
      const reasons = staleReasons(was, now, item);
      if (!reasons.length) continue;
      const frameOnly = !staleReasons(was, now, { depends: item.depends }).length
        && (item.frame || []).every((f) => now.files[f] && onlyAdded(was.labels?.[f], now.labels?.[f]));
      out.push({ kind, name: item.name, reasons, frameOnly });
    }
  }
  return out;
}

/** The stale shots and clips among the names given, or all of them. */
export function selectStale(media, manifest, only, repo = REPO) {
  const known = new Set([...media.shots, ...media.clips].map((i) => i.name));
  const unknown = (only || []).filter((n) => !known.has(n));
  if (unknown.length) throw new Error(`no such shot or clip: ${unknown.join(', ')}`);
  return staleReport(media, manifest, repo).filter((s) => !only?.length || only.includes(s.name));
}

// A source file that changed with the same text on screen and the same script may show nothing new. Anything else does.
const plainChange = (item, reasons) => reasons.every((r) => sources(item).some((f) => r === `${f} changed`));

/** The stale names accept takes: every stale shot and clip of that name has only plain file changes. */
export function acceptable(media, stale) {
  const item = (s) => (s.kind === 'shot' ? media.shots : media.clips).find((i) => i.name === s.name);
  const retake = new Set(stale.filter((s) => !plainChange(item(s), s.reasons)).map((s) => s.name));
  return [...new Set(stale.map((s) => s.name))].filter((n) => !retake.has(n));
}

/** Records the current fingerprint of each named shot and clip, for a take that still matches the product. */
export function accept(media, names, repo = REPO) {
  if (!names.length) throw new Error('accept needs the names of the shots or clips');
  const manifest = readManifest(repo);
  const done = [];
  for (const name of names) {
    const found = [['shot', media.shots, manifest.shots], ['clip', media.clips, manifest.clips]]
      .map(([kind, items, recorded]) => ({ kind, item: items.find((i) => i.name === name), recorded: recorded[name], records: recorded }))
      .filter((f) => f.item);
    if (!found.length) throw new Error(`no such shot or clip: ${name}`);
    for (const { kind, item, recorded, records } of found) {
      if (!recorded) throw new Error(`${kind} ${name} has never been taken, so there is nothing to keep`);
      const now = fingerprint(item, repo, media);
      const reasons = staleReasons(recorded, now, item);
      if (!reasons.length) continue;
      if (!plainChange(item, reasons)) throw new Error(`${kind} ${name} has to be retaken, because ${reasons.join(', ')}`);
      records[name] = { ...recorded, ...now };
      done.push(`${kind} ${name} (${reasons.join(', ')})`);
    }
  }
  writeManifest(manifest, repo);
  return done;
}

const commit = (repo) => execFileSync('git', ['-C', repo, 'rev-parse', '--short', 'HEAD'], { encoding: 'utf8' }).trim();
const today = () => new Date().toISOString().slice(0, 10);

// ---- finishing a capture

/** Crops, optimizes (lossless PNG) and files each capture, and records it in the manifest. */
export function finishShots(media, captureDir, repo = REPO) {
  const manifest = readManifest(repo);
  const done = [];
  for (const shot of media.shots) {
    const raw = path.join(captureDir, `${shot.name}.png`);
    const meta = path.join(captureDir, `${shot.name}.json`);
    if (!fs.existsSync(raw) || !fs.existsSync(meta)) continue;
    const { rects, screen } = readJson(meta);
    // A window, dialog or pane is cut at its own edge; anything smaller gets the list's margin around it.
    const whole = ['window', 'dialog', 'pane', 'region'].some((k) => shot.crop?.[k]);
    const [x, y, w, h] = cropRect(rects, shot.margin ?? (whole ? 0 : media.margin), screen);
    const out = path.join(repo, shot.asset);
    fs.mkdirSync(path.dirname(out), { recursive: true });
    ffmpeg(['-i', raw, '-vf', `crop=${w}:${h}:${x}:${y}`, '-frames:v', '1', '-pix_fmt', 'rgb24', '-compression_level', '9', '-pred', 'mixed', '-update', '1', out]);
    manifest.shots[shot.name] = { asset: shot.asset, commit: commit(repo), date: today(), size: [w, h], ...fingerprint(shot, repo, media) };
    done.push(shot.name);
  }
  writeManifest(manifest, repo);
  return done;
}

const stamp = (seconds) => {
  const ms = Math.round(seconds * 1000);
  const p = (n, w = 2) => String(n).padStart(w, '0');
  return `${p(Math.floor(ms / 3600000))}:${p(Math.floor(ms / 60000) % 60)}:${p(Math.floor(ms / 1000) % 60)}.${p(ms % 1000, 3)}`;
};

/** Cues from the runner's log: each caption shows from its step until the next one, the last until the end. */
export function cues(events) {
  const captions = events.filter((e) => e.type === 'caption');
  const end = Math.max(...events.map((e) => e.t));
  return captions.map((c, i) => ({ start: c.t, end: i + 1 < captions.length ? captions[i + 1].t : end, text: c.text })).filter((c) => c.end > c.start);
}

export function vtt(list) {
  return 'WEBVTT\n\n' + list.map((c, i) => `${i + 1}\n${stamp(c.start)} --> ${stamp(c.end)}\n${c.text}\n`).join('\n');
}

/** The release a take belongs to: the latest tag, or the one after it when the plugin has changed since. */
export function releaseVersion(repo = REPO) {
  const git = (...args) => execFileSync('git', ['-C', repo, ...args], { encoding: 'utf8' }).trim();
  const tag = git('describe', '--tags', '--abbrev=0', '--match', 'v*');
  const [major, minor, patch] = tag.slice(1).split('.').map(Number);
  const changed = git('diff', '--name-only', tag, 'HEAD', '--', 'src', 'styleguide');
  return `${major}.${minor}.${changed ? patch + 1 : patch}`;
}

/** The silent take as an MP4, with its poster, a thumbnail and the captions to review it by. The narrator takes it from here. */
export function finishClip(media, name, captureDir, outDir, repo = REPO) {
  const clip = findClip(media, name);
  const events = fs.readFileSync(path.join(captureDir, 'events.jsonl'), 'utf8').split('\n').filter(Boolean).map((l) => JSON.parse(l.replace(/^﻿/, '')));
  const list = cues(events);
  if (!list.length) throw new Error('the take has no captions');
  const dir = path.join(outDir, `house-style-${clip.name}`);
  fs.mkdirSync(dir, { recursive: true });
  const video = path.join(dir, 'video.mp4');
  ffmpeg(['-i', path.join(captureDir, 'take.mkv'), '-c:v', 'libx264', '-preset', 'slow', '-crf', '24', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', '-an', video]);
  const length = Math.max(...events.map((e) => e.t));
  const at = String(events.find((e) => e.type === 'poster')?.t ?? Math.min(1, length / 2));
  ffmpeg(['-ss', at, '-i', video, '-frames:v', '1', '-update', '1', path.join(dir, 'thumbnail.png')]);
  ffmpeg(['-ss', at, '-i', video, '-frames:v', '1', '-c:v', 'libwebp', '-quality', '85', path.join(dir, `${clip.name}.webp`)]);
  fs.writeFileSync(path.join(dir, 'captions.vtt'), vtt(list));
  const manifest = readManifest(repo);
  manifest.clips[clip.name] = { commit: commit(repo), date: today(), version: releaseVersion(repo), seconds: Math.round(length), ...fingerprint(clip, repo, media) };
  writeManifest(manifest, repo);
  return dir;
}

// ---- command line

/** What `stale` prints and its exit code. Frame staleness fails only with strict. warnOnly (DOCS_CHECKS=warn) fails
 *  nothing and names the file each warning is about: the screenshot, or the clip's script. strict overrides it. */
export function staleOutput(media, stale, { strict = false, ci = false, warnOnly = false } = {}) {
  const lines = [];
  const later = strict ? [] : stale.filter((s) => s.frameOnly);
  const due = stale.filter((s) => !later.includes(s));
  const warn = warnOnly && !strict;
  const file = (s) => (s.kind === 'shot' ? media.shots.find((i) => i.name === s.name).asset : `tests/e2e/media/clips/${s.name}.json`);
  const say = (level, s, text) => lines.push(ci ? `::${level} ${warn ? `file=${file(s)},` : ''}title=Stale ${s.kind}::${text}` : text);
  for (const s of due) say(warn ? 'warning' : 'error', s, `Retake ${s.kind} ${s.name}. ${s.reasons.join(', ')}.`);
  for (const s of later) say('warning', s, `Retake on main after merge: ${s.kind} ${s.name}. Only its frame is stale: ${s.reasons.join(', ')}.`);
  lines.push(`${stale.length} of ${media.shots.length + media.clips.length} shots and clips need retaking${later.length ? `, ${later.length} of them on main after merge` : ''}.`);
  const summary = ci && later.length
    ? `### Docs media to retake on main\n\n${later.map((s) => `- ${s.kind} ${s.name}: ${s.reasons.join(', ')}`).join('\n')}\n\nRun vm.ps1 docs-update on main's state. A release is blocked until then.\n`
    : '';
  if (!due.length) return { code: 0, lines, summary };
  const names = acceptable(media, due).join(' ');
  const help = [
    'On the PC with the test VM, run this and commit what it changes.',
    '  powershell.exe -NoProfile -File tests\\e2e\\vm.ps1 docs-update',
    ...(names ? [
      `If you compared the current ${names} with the running product and nothing shown differs, run this instead and commit media.json.`,
      `  node tests/e2e/media/media.mjs accept ${names}`,
    ] : []),
  ];
  lines.push(ci ? `::${warn ? 'warning' : 'error'} title=Stale docs media::${help.join('%0A')}` : help.join('\n'));
  return { code: warn ? 0 : 1, lines, summary };
}

function report(media, only, strict) {
  const out = staleOutput(media, selectStale(media, readManifest(), only), { strict, ci: !!process.env.GITHUB_ACTIONS, warnOnly: process.env.DOCS_CHECKS === 'warn' });
  out.lines.forEach((l) => console.log(l));
  if (out.summary && process.env.GITHUB_STEP_SUMMARY) fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, out.summary);
  return out.code;
}

function main(argv) {
  const [verb, ...rest] = argv;
  const flag = (name) => { const i = rest.indexOf(name); return i < 0 ? null : rest[i + 1]; };
  const only = () => flag('--only')?.split(',').filter(Boolean);
  const media = loadMedia();
  switch (verb) {
    case 'validate': {
      const problems = validate(media);
      problems.forEach((p) => console.error(p));
      console.log(`${media.shots.length} shots, ${media.clips.length} clips, ${problems.length} problems`);
      return problems.length ? 1 : 0;
    }
    case 'plan': {
      const problems = validate(media);
      if (problems.length) { problems.forEach((p) => console.error(p)); return 1; }
      const items = rest[0] === 'clip' ? [findClip(media, flag('--name'))] : selectShots(media, only());
      // ASCII only, so no console code page between here and the VM can change a label.
      console.log(JSON.stringify(plan(media, items)).replace(/[\u007f-\uffff]/g, (c) => `\\u${c.charCodeAt(0).toString(16).padStart(4, '0')}`));
      return 0;
    }
    case 'stale': {
      if (!rest.includes('--json')) return report(media, only(), rest.includes('--strict'));
      console.log(JSON.stringify(selectStale(media, readManifest(), only())));
      return 0;
    }
    case 'accept': {
      const done = accept(media, rest);
      console.log(done.length ? `kept the current take of ${done.join(', ')}` : 'already current, nothing to change');
      return 0;
    }
    case 'finish-shots': {
      const done = finishShots(media, rest[0]);
      console.log(`wrote ${done.length} screenshots: ${done.join(', ')}`);
      return done.length ? 0 : 1;
    }
    case 'finish-clip':
      console.log(finishClip(media, flag('--name'), rest[0], flag('--out')));
      return 0;
    default:
      console.error('verbs: validate, plan, finish-shots, finish-clip, stale, accept');
      return 201;
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try { process.exitCode = main(process.argv.slice(2)); }
  catch (e) { console.error(e.message); process.exitCode = 1; }
}
