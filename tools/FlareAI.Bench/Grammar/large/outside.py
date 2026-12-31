"""Harper, LanguageTool and LanguageTool with n-grams over each half's blocks.

    python -I -X utf8 outside.py <harper|lt|ltn> <open|sealed>...

Writes runs/<half>/<tool>.jsonl: {id, lints:[{rule, start, end (code points), suggestion|null}]}.
LanguageTool's server listens on 127.0.0.1 only and is asked directly, so the text stays on this PC.
"""
import http.client, json, os, socket, subprocess, sys, threading, time, urllib.parse
from concurrent.futures import ThreadPoolExecutor

ROOT = os.environ["HS_LARGE"]    # the work folder
DOWN = os.environ["HS_TOOLS"]    # harper, languagetool, jre and ngrams
JAVA = os.path.join(DOWN, "jre", "jdk-21.0.13.1+2-jre", "bin", "java.exe")
LT = os.path.join(DOWN, "languagetool", "LanguageTool-6.6")
HARPER = os.path.join(DOWN, "harper", "bin", "harper-cli.exe")


def rows(half):
    with open(os.path.join(ROOT, "sets", half, "inputs.jsonl"), encoding="utf-8-sig") as f:
        return [json.loads(l) for l in f if l.strip()]


def save(half, tool, data, items):
    with open(os.path.join(ROOT, "runs", half, tool + ".jsonl"), "w", encoding="utf-8", newline="\n") as f:
        for r, a in zip(data, items):
            f.write(json.dumps({"id": r["id"], "lints": a}) + "\n")


def harper(half):
    data = rows(half)
    work = os.path.join(ROOT, "work", "harper-" + half)
    os.makedirs(work, exist_ok=True)
    for i, r in enumerate(data):
        with open(os.path.join(work, "%06d.txt" % i), "w", encoding="utf-8", newline="") as f:
            f.write(r["input"])

    def batch(start):
        names = ["%06d.txt" % i for i in range(start, min(start + 200, len(data)))]
        p = subprocess.run([HARPER, "lint", "--format", "json", "--no-color", "--quiet", "-u", "no-user-dictionary.txt", "-f", "no-file-dictionaries"] + names,
                           cwd=work, capture_output=True)
        out = json.loads(p.stdout.decode("utf-8"))
        return {o["file"]: o["lints"] for o in out}

    found = {}
    with ThreadPoolExecutor(8) as pool:
        for part in pool.map(batch, range(0, len(data), 200)):
            found.update(part)
    items = [[{"rule": l["rule"], "start": l["span"]["char_start"], "end": l["span"]["char_end"],
               "suggestion": (l["suggestions"] or [None])[0]} for l in found["%06d.txt" % i]] for i in range(len(data))]
    save(half, "harper", data, items)
    print(half, "harper", len(data), "blocks", sum(map(len, items)), "lints", flush=True)


def server(port, ngrams):
    with socket.socket() as s:
        if s.connect_ex(("127.0.0.1", port)) == 0:
            sys.exit("Something already listens on port %d." % port)
    command = [JAVA, "-Xmx6g", "-cp", os.path.join(LT, "languagetool-server.jar"), "org.languagetool.server.HTTPServer", "--port", str(port)]
    if ngrams:
        config = os.path.join(ROOT, "work", "lt-ngram.properties")
        with open(config, "w", encoding="utf-8") as f:
            f.write("languageModel=" + os.path.join(DOWN, "ngrams").replace("\\", "/") + "\n")
        command += ["--config", config]
    log = os.path.join(ROOT, "work", "lt-%d.log" % port)
    return subprocess.Popen(command, cwd=os.path.join(ROOT, "work"), stdout=open(log, "w"), stderr=subprocess.STDOUT)


def lt(tool, halves):
    port = 8197 if tool == "lt" else 8198
    process = server(port, tool == "ltn")

    local = threading.local()

    def check(text):
        # One connection a thread, kept open: a new one for every block uses up this PC's ports.
        body = urllib.parse.urlencode({"language": "en-US", "text": text}).encode()
        for attempt in (0, 1):
            c = getattr(local, "c", None)
            if c is None:
                c = local.c = http.client.HTTPConnection("127.0.0.1", port, timeout=600)
            try:
                c.request("POST", "/v2/check", body, {"Content-Type": "application/x-www-form-urlencoded"})
                r = c.getresponse()
                data = r.read()
                if r.status != 200:
                    raise RuntimeError("LanguageTool answered %d" % r.status)
                return json.loads(data)["matches"]
            except (http.client.HTTPException, OSError):
                c.close()
                local.c = None
                if attempt:
                    raise

    def lints(text):
        units = text.encode("utf-16-le")
        at = lambda n: len(units[:2 * n].decode("utf-16-le", errors="ignore"))
        out = []
        for m in check(text):
            first = m["replacements"][0]["value"] if m["replacements"] else None
            out.append({"rule": m["rule"]["id"], "start": at(m["offset"]), "end": at(m["offset"] + m["length"]),
                        "suggestion": None if first is None else "Replace with: \u201c%s\u201d" % first})
        return out

    try:
        for _ in range(180):
            if process.poll() is not None:
                sys.exit("The server stopped.")
            try:
                check("Click Save.")
                break
            except OSError:
                time.sleep(1)
        else:
            sys.exit("The server didn't answer.")
        if tool == "ltn":
            # A confusion pair only the n-gram data catches, to show that it is loaded.
            print("n-gram probe", [m["rule"]["id"] for m in check("Please sing in to your account.")], flush=True)
        for half in halves:
            data = rows(half)
            began = time.time()
            with ThreadPoolExecutor(8) as pool:
                items = list(pool.map(lambda r: lints(r["input"]), data))
            save(half, tool, data, items)
            print(half, tool, len(data), "blocks", sum(map(len, items)), "lints", int(time.time() - began), "s", flush=True)
    finally:
        process.terminate()
        process.wait(30)


if __name__ == "__main__":
    tool, halves = sys.argv[1], sys.argv[2:]
    if tool == "harper":
        for h in halves:
            harper(h)
    else:
        lt(tool, halves)
