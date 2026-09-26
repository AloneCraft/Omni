"""SolarSystem デモの元データを ExternalData/SolarSystem/sources.json に従って取得・検証する。

- 保存先は sources.json の root（ExternalData/SolarSystem/Originals）。Git 管理外。
- sha256 と bytes は初回の検証済み取得で sources.json に記録し、以後は一致を検査する。
- volatile=true（HTML ページ）は配信側のマークアップ変更で値が変わりうるため、不一致を警告に留める。
  中身の妥当性は Tools/GenerateSolarSystemModelData.py が解析した表で検査する。
- 既存ファイルは再取得せず検査だけ行う。--verify-only で取得せず検査のみ。
"""
import argparse
import hashlib
import json
import os
import sys
import time
import urllib.request

PROJECT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCES = os.path.join(PROJECT, "ExternalData", "SolarSystem", "sources.json")


def digest(path):
    sha = hashlib.sha256()
    with open(path, "rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            sha.update(chunk)
    return sha.hexdigest()


def download(url, target):
    temporary = target + ".part"
    request = urllib.request.Request(url, headers={"User-Agent": "Omni-SolarSystem-DataFetch/1"})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=180) as response, open(temporary, "wb") as out:
                while True:
                    chunk = response.read(1 << 20)
                    if not chunk:
                        break
                    out.write(chunk)
            os.replace(temporary, target)
            return
        except Exception as error:  # 一時的な通信失敗だけ再試行し、最後は失敗を返す
            if os.path.exists(temporary):
                os.remove(temporary)
            if attempt == 2:
                raise
            print("retry", url, error, flush=True)
            time.sleep(3)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify-only", action="store_true")
    args = parser.parse_args()
    document = json.load(open(SOURCES, encoding="utf-8"))
    root = os.path.join(PROJECT, document["root"])
    failures = []
    warnings = []
    changed = False
    for entry in document["files"]:
        target = os.path.join(root, entry["path"])
        os.makedirs(os.path.dirname(target), exist_ok=True)
        if not os.path.exists(target):
            if args.verify_only:
                failures.append("missing " + entry["path"])
                continue
            print("download", entry["id"], flush=True)
            download(entry["url"], target)
        sha = digest(target)
        size = os.path.getsize(target)
        if entry.get("sha256"):
            if entry["sha256"] != sha or entry.get("bytes") != size:
                message = "sha256/bytes mismatch " + entry["path"]
                (warnings if entry.get("volatile") else failures).append(message)
            continue
        entry["sha256"] = sha
        entry["bytes"] = size
        changed = True
    if changed:
        with open(SOURCES, "w", encoding="utf-8", newline="\n") as stream:
            json.dump(document, stream, ensure_ascii=False, indent=2)
            stream.write("\n")
    total = sum(entry.get("bytes") or 0 for entry in document["files"])
    print("files=%d totalBytes=%d failures=%d warnings=%d" % (
        len(document["files"]), total, len(failures), len(warnings)))
    for warning in warnings:
        print("WARN", warning)
    for failure in failures:
        print("FAIL", failure)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
