# Halves by project, written down before anything is run.  python -I split.py <split.json>
import sys
import json, hashlib
polished = "kubernetes django rust-book gitlab grafana godot ansible vue astro tauri opentofu traefik caddy helm blender prometheus".split()
rough = "home-assistant mattermost jellyfin freecad krita pihole syncthing borg restic immich paperless octoprint meshtastic qmk ardupilot synapse esphome".split()
split = {"open": [], "sealed": []}
for group, first in ((polished, 0), (rough, 1)):
    for i, p in enumerate(sorted(group, key=lambda x: hashlib.sha256(("grammar-data-1/" + x).encode()).hexdigest())):
        split["open" if (i + first) % 2 == 0 else "sealed"].append(p)
split["polished"], split["rough"] = polished, rough
json.dump(split, open(sys.argv[1], "w"), indent=1)
print({k: (len(v), v) for k, v in split.items() if k in ("open", "sealed")})
