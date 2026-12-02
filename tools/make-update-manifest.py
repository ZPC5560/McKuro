import argparse
import hashlib
import json
import os
import subprocess
import base64
from datetime import datetime

def calculate_sha256(file_path):
    sha256 = hashlib.sha256()
    with open(file_path, "rb") as f:
        while chunk := f.read(8192):
            sha256.update(chunk)
    return sha256.hexdigest()

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--tag", required=True)
    parser.add_argument("--dist", required=True)
    parser.add_argument("--repo", required=True)
    parser.add_argument("--key")
    parser.add_argument("--out-dir")
    args = parser.parse_args()

    out_dir = args.out_dir or args.dist
    if not os.path.exists(out_dir):
        os.makedirs(out_dir)

    assets = {}
    for filename in os.listdir(args.dist):
        path = os.path.join(args.dist, filename)
        if os.path.isfile(path) and filename.endswith(('.exe', '.zip', '.dmg', '.deb', '.rpm')):
            assets[filename] = {
                "FileName": filename,
                "Size": os.path.getsize(path),
                "Sha256": calculate_sha256(path),
                "Url": f"https://github.com/{args.repo}/releases/download/{args.tag}/{filename}"
            }

    manifest = {
        "Version": args.tag,
        "PublishedAt": datetime.utcnow().isoformat() + "Z",
        "Channel": "stable",
        "Assets": assets
    }

    manifest_path = os.path.join(out_dir, "update.json")
    with open(manifest_path, "w") as f:
        json.dump(manifest, f, indent=2)

    if args.key:
        sig_path = os.path.join(out_dir, "update.json.sig")
        # Sign update.json
        # Using openssl dgst -sha256 -sign <key> <file> -binary | base64
        cmd = ["openssl", "dgst", "-sha256", "-sign", args.key, "-binary", manifest_path]
        result = subprocess.run(cmd, capture_output=True, check=True)
        with open(sig_path, "wb") as f:
            f.write(base64.b64encode(result.stdout))

if __name__ == "__main__":
    main()
