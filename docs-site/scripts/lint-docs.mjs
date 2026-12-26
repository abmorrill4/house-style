// Lints the user guide pages and the home site with House Style itself: the style engine of the plugin, run through tools/FlareAI.Mcp,
// against the bundled style guide. Any finding fails the check (exit code 1; 2 when the checker can't run). Windows only,
// because the checker is a .NET Framework program.
//
// Text in bold or in quotes is a name or message from the product, which check-labels.mjs holds to the source. A finding
// inside one (Copy File Path, or an installer message) is skipped, because the page has to say it that way.
//
//   dotnet build tools/FlareAI.Mcp -c Release
//   node scripts/lint-docs.mjs [--exe <FlareAI.Mcp.exe>] [--json <file>] [files...]
//
// Pages that are generated or copied from elsewhere (rule reference, release notes, the contributor area) are not linted.
// On the home site the pictures of Flare (data-ui) are skipped, because their sample topics break rules on purpose.
import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { LEAD_IN, htmlBlocks, inName, markdownBlocks } from './lib/pages.mjs';

const SITE = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const ROOT = path.resolve(SITE, '..');
const DOCS = path.join(SITE, 'src', 'content', 'docs');
const HOME = path.join(ROOT, 'site');

const args = process.argv.slice(2);
const opt = (name, fallback) => {
  const i = args.indexOf(name);
  return i >= 0 ? args.splice(i, 2)[1] : fallback;
};
const exe = opt('--exe', path.join(ROOT, 'tools', 'FlareAI.Mcp', 'bin', 'Release', 'net48', 'FlareAI.Mcp.exe'));
const jsonOut = opt('--json', '');
const USER_DIRS = ['get-started', 'check-your-writing', 'ai-assists', 'team-style-guide', 'settings-and-privacy', 'troubleshooting'];

const walk = (dir) =>
  fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? walk(path.join(dir, e.name)) : [path.join(dir, e.name)]));
const files = args.length
  ? args.map((f) => path.resolve(f))
  : [path.join(SITE, 'roadmap.md'), path.join(DOCS, 'index.mdx'), ...USER_DIRS.flatMap((d) => walk(path.join(DOCS, d)))]
      .filter((f) => /\.mdx?$/.test(f))
      .concat(fs.readdirSync(HOME).filter((f) => f.endsWith('.html')).map((f) => path.join(HOME, f)));

if (!fs.existsSync(exe)) {
  console.error(`The checker isn't built: ${exe}\nRun: dotnet build tools/FlareAI.Mcp -c Release`);
  process.exit(2);
}

// The second guide is for these pages only (docs-site/lint-guide). It turns off a few rules and adds the ones for copy that
// sounds generated. The product's rules are not changed.
const child = spawn(exe, ['--guide', path.join(ROOT, 'styleguide'), '--guide', path.join(SITE, 'lint-guide')], { stdio: ['pipe', 'pipe', 'inherit'] });
const pending = new Map();
let buffer = '';
child.stdout.setEncoding('utf8');
child.stdout.on('data', (d) => {
  buffer += d;
  let n;
  while ((n = buffer.indexOf('\n')) >= 0) {
    const line = buffer.slice(0, n);
    buffer = buffer.slice(n + 1);
    if (!line.trim()) continue;
    const msg = JSON.parse(line);
    const p = pending.get(msg.id);
    if (p) { pending.delete(msg.id); msg.error ? p.reject(new Error(msg.error.message)) : p.resolve(msg.result); }
  }
});
let nextId = 1;
const rpc = (method, params) =>
  new Promise((resolve, reject) => {
    const id = nextId++;
    pending.set(id, { resolve, reject });
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
  });

await rpc('initialize', { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'lint-docs', version: '1' } });

const findings = [];
for (const file of files) {
  const bs = (file.endsWith('.html') ? htmlBlocks : markdownBlocks)(fs.readFileSync(file, 'utf8'));
  const page = path.relative(ROOT, file).replace(/\\/g, '/');
  for (const b of bs.filter((x) => x.leadIn)) findings.push({ file: page, line: b.line, severity: LEAD_IN.severity, match: b.text.slice(0, 40), rule: LEAD_IN.rule, message: LEAD_IN.message });
  if (!bs.length) continue;
  const res = await rpc('tools/call', {
    name: 'lint',
    arguments: { texts: bs.map((b) => b.text), headings: bs.flatMap((b, i) => (b.heading ? [i] : [])) },
  });
  for (const f of res.structuredContent.findings) {
    const b = bs[f.index];
    if (inName(b, f.start, f.length)) continue;
    findings.push({ file: page, line: b.line, severity: f.severity, match: f.match, replacement: f.replacement, rule: f.rule_id, message: f.message });
  }
}
child.stdin.end();

for (const f of findings) {
  const level = f.severity === 'error' ? 'error' : 'warning';
  console.log(`${f.file}:${f.line}: ${f.severity}: "${f.match}"${f.replacement ? ` -> "${f.replacement}"` : ''} (${f.rule}) ${f.message}`);
  if (process.env.GITHUB_ACTIONS) console.log(`::${level} file=${f.file},line=${f.line},title=House Style ${f.rule}::${f.message.replace(/[\r\n]+/g, ' ')}`);
}
console.log(`\n${findings.length} findings in ${files.length} pages.`);
if (findings.length) console.log('Reword the sentence. For a name or message from the product, put it in bold or quotes.');
if (jsonOut) fs.writeFileSync(jsonOut, JSON.stringify(findings, null, 1));
if (findings.length) process.exit(1);
