// The labels a pull request has now. The workflow's event data is from when the run started, and stays that way when the
// job is run again, so GitHub is asked first.
const REPO = 'abmorrill4/house-style';

export async function pullRequestLabels(env = process.env, ask = fetch) {
  if (env.PR_NUMBER) {
    try {
      const headers = { Accept: 'application/vnd.github+json', 'User-Agent': 'house-style-docs' };
      if (env.GITHUB_TOKEN) headers.Authorization = `Bearer ${env.GITHUB_TOKEN}`;
      const res = await ask(`https://api.github.com/repos/${REPO}/pulls/${Number(env.PR_NUMBER)}`, { headers });
      if (res.ok) return (await res.json()).labels.map((l) => l.name);
      console.log(`labels: GitHub answered ${res.status} (${(await res.text?.())?.slice(0, 200) ?? ""}), using the labels the run started with.`);
    } catch (err) {
      console.log(`labels: ${err.message}, using the labels the run started with.`);
    }
  }
  return (env.PR_LABELS || '').split(',').filter(Boolean);
}
