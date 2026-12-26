"""Lints the corpus with main's engine and this branch's, and prints every difference. See README.md.
  python regress.py [--base origin/main]
"""
import argparse, collections, io, os, shutil, subprocess, sys, tarfile, tempfile
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
P = lambda *a: os.path.join(HERE, *a)
SKIP = shutil.ignore_patterns('bin', 'obj')

def side(root, name, work):
    """Builds the linter against the engine under root and lints with root's style guide and the sample team guide."""
    exe = os.path.join(work, name, 'regress')
    shutil.copytree(P('regress'), exe, ignore=SKIP)
    subprocess.run(['dotnet', 'build', exe, '-nologo', '-v', 'q', '-p:CoreProject=' + os.path.join(root, 'src', 'FlareAI.Core', 'FlareAI.Core.csproj')], check=True, stdout=subprocess.DEVNULL)
    guide = os.path.join(work, name, 'TeamGuide')
    company = os.path.join(guide, 'Content', 'Resources', 'StyleGuide', 'Company')
    shutil.copytree(os.path.join(root, 'styleguide', 'Content', 'Resources', 'StyleGuide', 'Company'), company)
    shutil.copytree(P('team-guide'), guide, dirs_exist_ok=True)
    out = os.path.join(work, name + '.tsv')
    subprocess.run([os.path.join(exe, 'bin', 'Debug', 'net48', 'Regress.exe'), os.path.join(root, 'styleguide'), guide, out,
                    os.path.join(REPO, 'corpus'), P('gold', 'must-not.txt')], check=True)
    return io.open(out, encoding='utf-8').read().split('\n')

def main():
    sys.stdout.reconfigure(encoding='utf-8')
    a = argparse.ArgumentParser(); a.add_argument('--base', default='origin/main'); a = a.parse_args()
    work = tempfile.mkdtemp(prefix='hs-regress-')
    try:
        base = os.path.join(work, 'base-src'); os.makedirs(base)
        tar = subprocess.run(['git', '-C', REPO, 'archive', a.base, 'src/FlareAI.Core', 'styleguide', 'Directory.Build.props'], check=True, capture_output=True).stdout
        tarfile.open(fileobj=io.BytesIO(tar)).extractall(base, filter='data')
        head = os.path.join(work, 'head-src')
        for part in ('src/FlareAI.Core', 'styleguide'):
            shutil.copytree(os.path.join(REPO, part), os.path.join(head, part), ignore=SKIP)
        shutil.copy(os.path.join(REPO, 'Directory.Build.props'), head)
        old, new = side(base, 'base', work), side(head, 'head', work)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    key = lambda lines: collections.Counter(l for l in lines if l)
    gone, added = key(old) - key(new), key(new) - key(old)
    print('%d issues with %s, %d with this branch' % (sum(key(old).values()), a.base, sum(key(new).values())))
    for title, diff in (('REMOVED', gone), ('ADDED', added)):
        print('%s: %d' % (title, sum(diff.values())))
        groups = collections.defaultdict(list)
        for line in diff.elements():
            f = line.split('\t')
            groups[(f[4], f[5], f[6])].append(f)
        for (match, use, rule), hits in sorted(groups.items(), key=lambda g: -len(g[1])):
            print('  %4d  "%s" -> %s  [%s]' % (len(hits), match, use, rule))
            for f in hits[:2]:
                i = int(f[2])
                print('          %s: ...%s...' % (f[0], f[7][max(0, i - 50):i + 60]))

if __name__ == '__main__':
    main()
