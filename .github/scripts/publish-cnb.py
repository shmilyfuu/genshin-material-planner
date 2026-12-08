"""Publish verified desktop planner assets to a public CNB release repository."""
import hashlib
import json
import os
import re
import subprocess
import tempfile
import time
import traceback
from pathlib import Path
from urllib.parse import quote, urljoin, urlsplit

import requests

API = "https://api.cnb.cool"
TOKEN = os.environ.get("CNB_TOKEN", "")
REPO = os.environ.get("CNB_REPO", "").strip().removeprefix("https://cnb.cool/").rstrip("/").removesuffix(".git")
BRANCH = os.environ.get("CNB_BRANCH", "").strip()
VERSION = os.environ.get("VERSION", "")
PROJECT = "genshin-material-planner"
TAG = PROJECT
PRE = VERSION.count(".") == 3
VERSION_TAG = PROJECT + "-v" + VERSION
PACKAGE = "GenshinPlanner-WebView2-v" + VERSION + ("-test" if PRE else "") + "-win-x64.zip"
NAMES = (PACKAGE, PACKAGE + ".sha256")
ROOT = Path("dist")


def log(message):
    print(message, flush=True)


def api(method, path, *, data=None, params=None, allowed=(200,), operation="request"):
    url = urljoin(API + "/", path)
    parsed = urlsplit(url)
    if parsed.scheme != "https" or parsed.netloc != "api.cnb.cool":
        raise RuntimeError("Unexpected CNB API origin")
    try:
        r = requests.request(method, url, headers={"Authorization": "Bearer " + TOKEN,
                             "Accept": "application/json"}, json=data, params=params,
                             timeout=(20, 90), allow_redirects=False)
    except requests.RequestException:
        raise RuntimeError("CNB API network error") from None
    if r.status_code not in allowed:
        detail = ""
        if operation in ("release list", "release detail", "release creation", "asset upload URL"):
            try:
                payload = r.json()
                if isinstance(payload, dict):
                    parts = [str(payload[k]) for k in ("code", "message", "msg", "error", "error_description")
                             if isinstance(payload.get(k), (str, int))]
                    detail = " | ".join(parts)
            except ValueError:
                pass
            detail = detail.replace(TOKEN, "[REDACTED]") if TOKEN else detail
            detail = re.sub(r"https?://[^\s]+", "[URL]", detail)
            detail = re.sub(r"[\r\n\x00-\x1f]", " ", detail)[:500]
            if detail:
                detail = ": " + detail
        raise RuntimeError(f"CNB API {method} ({operation}): HTTP {r.status_code}{detail}")
    if not r.content:
        return None
    try:
        return r.json()
    except ValueError:
        if method in ("POST", "DELETE") and r.status_code in (200, 201, 204):
            return None
        raise RuntimeError("Invalid CNB API response") from None


def releases():
    for page in range(1, 101):
        batch = api("GET", f"/{REPO}/-/releases", params={"page": page, "page_size": 50}, operation="release list")
        if batch is None:
            return
        if not isinstance(batch, list):
            raise RuntimeError("Invalid CNB release list")
        yield from batch
        if len(batch) < 50:
            return
    raise RuntimeError("CNB release pagination limit exceeded")


def find_release(tag):
    return next((r for r in releases() if r.get("tag_name") == tag), None)


def asset_names(release):
    assets = release.get("assets")
    if assets is None:
        return set()
    if not isinstance(assets, list) or any(not isinstance(a, dict) for a in assets):
        raise RuntimeError("Invalid CNB release asset list")
    return {a["name"] for a in assets if isinstance(a.get("name"), str)}


def release_detail(release):
    rid = quote(str(release["id"]), safe="")
    detail = api("GET", f"/{REPO}/-/releases/{rid}", operation="release detail")
    if not isinstance(detail, dict) or str(detail.get("id")) != str(release["id"]):
        raise RuntimeError("Invalid CNB release detail")
    return detail


def resolve_target():
    target = BRANCH or "main"
    ref = "refs/heads/" + target
    # Use the Git ref itself rather than assuming an API response schema.
    result = subprocess.run(
        ["git", "-c", "credential.helper=", "ls-remote", "--exit-code", "--heads",
         f"https://cnb.cool/{REPO}", ref],
        capture_output=True, text=True, timeout=30,
        env={**os.environ, "GIT_TERMINAL_PROMPT": "0"})
    for line in result.stdout.splitlines():
        fields = line.split()
        if result.returncode == 0 and len(fields) == 2 and fields[1] == ref and re.fullmatch(r"[0-9a-f]{40}", fields[0]):
            log(f"CNB release target: {target} ({fields[0]})")
            return fields[0]
    raise RuntimeError(f"Cannot resolve public CNB Git ref {ref}: git exit {result.returncode}")


def get_release(tag, title, pre=False):
    release = find_release(tag)
    if release is None:
        target = resolve_target()
        log(f"Creating CNB release: {tag}; target={target}; prerelease={pre}")
        release = api("POST", f"/{REPO}/-/releases", allowed=(201,), operation="release creation", data={
            "tag_name": tag, "target_commitish": target, "name": title,
            "body": "Verified release assets from GitHub Actions.",
            "draft": False, "prerelease": pre, "make_latest": "false",
        })
    if not isinstance(release, dict) or not release.get("id") or release.get("draft"):
        raise RuntimeError("Invalid CNB release")
    release = release_detail(release)
    if release.get("tag_name") != tag or release.get("draft"):
        raise RuntimeError("CNB release identity mismatch")
    log(f"CNB release ready: {tag}; id={release['id']}; assets={len(asset_names(release))}; asset field={type(release.get('assets')).__name__}")
    return release


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def public_url(tag, name):
    return f"https://cnb.cool/{REPO}/-/releases/download/{quote(tag, safe='')}/{quote(name, safe='')}"


def public_download_once(tag, name, target, limit):
    try:
        with requests.get(public_url(tag, name), stream=True, timeout=(20, 120)) as r:
            if r.status_code != 200:
                raise RuntimeError(f"Anonymous download HTTP {r.status_code}: {name}")
            total = 0
            with target.open("wb") as f:
                for chunk in r.iter_content(1024 * 1024):
                    total += len(chunk)
                    if total > limit:
                        raise RuntimeError(f"Anonymous download exceeds expected size: {name}")
                    f.write(chunk)
    except requests.RequestException:
        raise RuntimeError(f"Anonymous download network error: {name}") from None


def public_download(tag, name, target, limit):
    for attempt in range(4):
        try:
            return public_download_once(tag, name, target, limit)
        except RuntimeError:
            if attempt == 3:
                raise
            time.sleep(3 * (attempt + 1))

def verify(tag, path, expected):
    for attempt in range(4):
        try:
            with tempfile.TemporaryDirectory() as tmp:
                target = Path(tmp) / path.name
                public_download(tag, path.name, target, path.stat().st_size)
                if sha(target) != expected:
                    raise RuntimeError(f"Anonymous download digest mismatch: {path.name}")
            log(f"Anonymous SHA-256 verified: {path.name}")
            return
        except RuntimeError:
            if attempt == 3:
                raise
            time.sleep(3 * (attempt + 1))


def upload(release, tag, path, overwrite=False):
    rid = quote(str(release["id"]), safe="")
    expected = sha(path)
    for attempt in range(1, 4):
        try:
            signed = api("POST", f"/{REPO}/-/releases/{rid}/asset-upload-url", allowed=(201,), operation="asset upload URL",
                         data={"asset_name": path.name, "size": path.stat().st_size,
                               "overwrite": overwrite, "ttl": 0})
            if not isinstance(signed, dict) or not all(isinstance(signed.get(k), str) and signed[k] for k in ("upload_url", "verify_url")):
                raise RuntimeError("CNB upload URL response lacks required fields")
            url = signed["upload_url"]
            confirmation = urljoin(API + "/", signed["verify_url"])
            parsed_upload = urlsplit(url)
            if parsed_upload.scheme != "https" or not parsed_upload.hostname or parsed_upload.username or parsed_upload.password or urlsplit(confirmation).scheme != "https" or urlsplit(confirmation).netloc != "api.cnb.cool":
                raise RuntimeError("Invalid signed upload or confirmation origin")
            log(f"Uploading {path.name}: {path.stat().st_size} bytes; attempt {attempt}/3; "
                f"authorization expires_in_sec={signed.get('expires_in_sec')}")
            # CNB-hosted upload endpoints accept Bearer authentication. Never send
            # the access token to a separate presigned object-storage host.
            args = ["curl", "--silent", "--output", os.devnull, "--connect-timeout", "20",
                    "--max-time", "900", "--request", "PUT", "--upload-file", str(path),
                    "--write-out", "%{http_code} %{size_upload} %{speed_upload} %{time_total}"]
            if parsed_upload.netloc in ("api.cnb.cool", "cnb.cool"):
                args += ["--header", "Authorization: Bearer " + TOKEN]
            args += ["--url", url]
            result = subprocess.run(args, capture_output=True, text=True, timeout=910)
            fields = result.stdout.strip().split()
            if len(fields) == 4:
                try:
                    code, sent, speed, elapsed = map(float, fields)
                    log(f"Upload metrics: HTTP {int(code)}, {int(sent)} bytes, "
                        f"{speed / 1024:.1f} KiB/s, {elapsed:.1f}s")
                except (ValueError, OverflowError):
                    pass
            if result.returncode or not fields or fields[0] not in ("200", "201", "204"):
                raise RuntimeError(f"CNB upload failed: curl exit {result.returncode}, HTTP {fields[0] if fields and re.fullmatch(r'\d{3}', fields[0]) else 'unknown'}")
            api("POST", confirmation, params={"ttl": 0}, allowed=(200, 201, 204), operation="asset confirmation")
            log(f"CNB upload confirmed: {path.name}")
            for check in range(4):
                try:
                    verify(tag, path, expected)
                    return
                except RuntimeError:
                    if check == 3:
                        raise
                    time.sleep(3)
        except (RuntimeError, subprocess.TimeoutExpired, KeyError) as e:
            log(str(e) if isinstance(e, RuntimeError) else f"Upload failure: {type(e).__name__}")
            if not overwrite:
                current = find_release(tag)
                if current and path.name in asset_names(release_detail(current)):
                    verify(tag, path, expected)
                    return
            if attempt == 3:
                raise RuntimeError(f"CNB upload failed after three attempts: {path.name}") from None
            time.sleep(attempt * 5)


def release_version(record):
    match = re.fullmatch(re.escape(PROJECT) + r"-v(\d+\.\d+\.\d+(?:\.\d+)?)", record.get("tag_name", ""))
    if not match or record.get("draft") is not False:
        raise RuntimeError("Invalid project release record")
    parts = tuple(map(int, match[1].split(".")))
    if record.get("prerelease") is not (len(parts) == 4):
        raise RuntimeError("Invalid release channel")
    package = "GenshinPlanner-WebView2-v" + match[1] + ("-test" if len(parts) == 4 else "") + "-win-x64.zip"
    assets = record.get("assets")
    if not isinstance(assets, list) or len(assets) != 2 or {a.get("name") for a in assets} != {package, package + ".sha256"}:
        raise RuntimeError("Invalid project asset names")
    for asset in assets:
        if not re.fullmatch(r"sha256:[a-f0-9]{64}", asset.get("digest", "")) or not isinstance(asset.get("size"), int) or asset["size"] <= 0:
            raise RuntimeError("Invalid project asset digest or size")
    return parts


def retained(entries):
    for entry in entries:
        release_version(entry)
    if len({entry["tag_name"] for entry in entries}) != len(entries):
        raise RuntimeError("Duplicate release records")
    return sorted((entry for pre in (False, True) for entry in sorted(
        (e for e in entries if e["prerelease"] is pre), key=release_version, reverse=True)[:3]), key=release_version, reverse=True)


def channel_tag(pre):
    return PROJECT + ("-test" if pre else "")


def channel_release(pre):
    tag = channel_tag(pre)
    title = "原神养成规划 · " + ("测试版" if pre else "正式版")
    release = get_release(tag, title, pre)
    if release.get("name") != title or bool(release.get("prerelease")) != pre:
        api("PATCH", f"/{REPO}/-/releases/{quote(str(release['id']), safe='')}",
            data={"name": title, "prerelease": pre, "make_latest": "false"}, operation="channel metadata")
        release = release_detail(release)
    return release


def github_assets(version):
    headers = {"Accept": "application/vnd.github+json"}
    token = os.environ.get("GH_TOKEN", "")
    if token:
        headers["Authorization"] = "Bearer " + token
    response = requests.get("https://api.github.com/repos/shmilyfuu/genshin-material-planner/releases/tags/desktop-v" + version,
                            timeout=(20, 60), headers=headers)
    if response.status_code != 200:
        raise RuntimeError("GitHub archive unavailable: " + version)
    release = response.json()
    if release.get("tag_name") != "desktop-v" + version or release.get("draft") or bool(release.get("prerelease")) != (version.count(".") == 3):
        raise RuntimeError("GitHub archive identity mismatch: " + version)
    return {a["name"]: a for a in release["assets"]}


def validate_archive(record):
    version = record["tag_name"].removeprefix(PROJECT + "-v")
    archived = github_assets(version)
    for asset in record["assets"]:
        remote = archived.get(asset["name"], {})
        if remote.get("digest") != asset["digest"] or remote.get("size") != asset["size"]:
            raise RuntimeError("GitHub archive metadata mismatch: " + asset["name"])


def seed_formal(root):
    version = "0.6.4"
    assets = github_assets(version)
    name = "GenshinPlanner-WebView2-v" + version + "-win-x64.zip"
    record = {"tag_name": PROJECT + "-v" + version, "draft": False, "prerelease": False, "assets": []}
    for filename in (name, name + ".sha256"):
        asset = assets[filename]
        digest = asset["digest"]
        expected_url = f"https://github.com/shmilyfuu/genshin-material-planner/releases/download/desktop-v{version}/{filename}"
        if asset["browser_download_url"] != expected_url or not re.fullmatch(r"sha256:[a-f0-9]{64}", digest):
            raise RuntimeError("Invalid GitHub archive")
        path = root / filename
        with requests.get(expected_url, stream=True, timeout=(20,120)) as response:
            response.raise_for_status()
            total = 0
            with path.open("wb") as out:
                for chunk in response.iter_content(1024*1024):
                    total += len(chunk)
                    if total > asset["size"]:
                        raise RuntimeError("GitHub archive size exceeded")
                    out.write(chunk)
        if total != asset["size"] or "sha256:" + sha(path) != digest:
            raise RuntimeError("GitHub archive digest mismatch")
        record["assets"].append({"name": filename, "size": total, "digest": digest})
    record["assets"].sort(key=lambda a:a["name"])
    return record


def migrate_record(record, release, root, local=False):
    version = release_version(record)
    tag = channel_tag(record["prerelease"])
    source_tag = record.get("download_tag", PROJECT)
    if source_tag not in (PROJECT, tag):
        raise RuntimeError("Invalid source channel")
    validate_archive(record)
    existing = asset_names(release_detail(release))
    for asset in reversed(record["assets"]):
        name = asset["name"]
        path = root / name
        if not local:
            if name in existing:
                public_download(tag, name, path, asset["size"])
            else:
                public_download(source_tag, name, path, asset["size"])
        if path.stat().st_size != asset["size"] or "sha256:" + sha(path) != asset["digest"]:
            raise RuntimeError("Source digest mismatch: " + name)
        if name in existing:
            verify(tag, path, asset["digest"][7:])
        else:
            upload(release, tag, path)
    return {**record, "download_tag": tag}


def prune(release, kept, pre):
    current = release_detail(release)
    tag = channel_tag(pre)
    keep = {a["name"] for r in kept if r["prerelease"] is pre for a in r["assets"]}
    versions = [release_version(r) for r in kept if r["prerelease"] is pre]
    cutoff = min(versions) if len(versions) == 3 else None
    migrated = {a["name"] for r in kept if r["prerelease"] is not pre for a in r["assets"]}
    for asset in current.get("assets") or []:
        name = asset.get("name","")
        match = re.fullmatch(r"GenshinPlanner-WebView2-v(\d+\.\d+\.\d+(?:\.\d+)?)(-test)?-win-x64\.zip(?:\.sha256)?", name)
        if not match or bool(match[2]) != (match[1].count(".") == 3) or name in keep:
            continue
        parts = tuple(map(int, match[1].split(".")))
        other = bool(match[2]) != pre
        if other:
            if not (not pre and bool(match[2])):
                continue
            test_versions = [release_version(r) for r in kept if r["prerelease"]]
            if name not in migrated and (len(test_versions) != 3 or parts >= min(test_versions)):
                continue
        elif cutoff is None or parts >= cutoff:
            continue
        remote = github_assets(match[1]).get(name,{})
        digest = remote.get("digest","")
        if not re.fullmatch(r"sha256:[a-f0-9]{64}",digest or "") or remote.get("size") != asset.get("size"):
            raise RuntimeError("Archive metadata mismatch: " + name)
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/name
            public_download(tag,name,path,remote["size"])
            if "sha256:" + sha(path) != digest:
                raise RuntimeError("Archive digest mismatch: " + name)
        api("DELETE", f"/{REPO}/-/releases/{quote(str(current['id']), safe='')}/assets/{quote(str(asset['id']), safe='')}",
            allowed=(200,204), operation="asset deletion")
        log("Removed archived CNB attachment: " + name)


def main():
    if not TOKEN or REPO != "ethanshmily/github-mirror":
        raise RuntimeError("CNB repository configuration invalid")
    if not re.fullmatch(r"(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)(?:\.[1-9]\d*)?", VERSION):
        raise RuntimeError("Invalid VERSION")
    expected = {name: sha(ROOT / name) for name in NAMES}
    if (ROOT/NAMES[1]).read_text(encoding="utf-8-sig").split()[0].lower()!=expected[NAMES[0]]:
        raise RuntimeError("Source checksum mismatch")
    record = {"tag_name": VERSION_TAG, "prerelease": PRE, "draft": False,
              "assets": [{"name": n, "digest": "sha256:" + expected[n], "size": (ROOT/n).stat().st_size} for n in sorted(NAMES)]}
    index_release = get_release("manifests", "Software release manifests")
    index_name = PROJECT + ".json"
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        index = root/index_name
        entries = []
        exists = index_name in asset_names(index_release)
        if exists:
            public_download("manifests", index_name, index, 4*1024*1024)
            manifest = json.loads(index.read_bytes())
            if manifest.get("schema")!=1 or manifest.get("project")!=PROJECT or not isinstance(manifest.get("releases"),list):
                raise RuntimeError("Invalid project manifest")
            entries = manifest["releases"]
        previous = next((e for e in entries if e["tag_name"]==VERSION_TAG),None)
        if previous is not None and {k:v for k,v in previous.items() if k!="download_tag"}!=record:
            raise RuntimeError("Immutable release record changed")
        entries = [e for e in entries if e["tag_name"]!=VERSION_TAG]+[record]
        seeded = None
        if not any(not e["prerelease"] for e in entries):
            seeded = seed_formal(root)
            entries.append(seeded)
        selected = retained(entries)
        releases_by_channel = {pre:channel_release(pre) for pre in (False,True)}
        kept = []
        for entry in selected:
            local = entry["tag_name"]==VERSION_TAG
            if local:
                for asset in entry["assets"]:
                    (root/asset["name"]).write_bytes((ROOT/asset["name"]).read_bytes())
            kept.append(migrate_record(entry,releases_by_channel[entry["prerelease"]],root,local or entry is seeded))
        content=(json.dumps({"schema":1,"project":PROJECT,"releases":kept},ensure_ascii=False,indent=2)+"\n").encode()
        if not index.exists() or index.read_bytes()!=content:
            index.write_bytes(content)
            upload(index_release,"manifests",index,overwrite=exists)
        for pre,release in releases_by_channel.items():
            prune(release,kept,pre)
    log("CNB channel releases and manifest verified: "+VERSION_TAG)


if __name__ == "__main__":
    try:
        main()
    except Exception as e:
        log(str(e) if isinstance(e, RuntimeError) else f"Unexpected {type(e).__name__}")
        for frame in traceback.extract_tb(e.__traceback__):
            if Path(frame.filename).name == Path(__file__).name:
                log(f"Failure location: {frame.name}:{frame.lineno}")
        raise SystemExit(1) from None
