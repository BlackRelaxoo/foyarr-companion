#!/usr/bin/env python3
"""Builds what a release needs. Used by the release workflow and by the test in a real Jellyfin.

  release.py package --out dist [--url URL]   the plugin's zip, its SHA-256 and its entry for the manifest
  release.py manifest --entries DIR --out F   Jellyfin's plugin manifest from the entries of all releases
"""

import argparse
import datetime
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
PROJECT = ROOT / "src/FoyarrCompanion/FoyarrCompanion.csproj"
DLL = ROOT / "src/FoyarrCompanion/bin/Release/net10.0/FoyarrCompanion.dll"
REPOSITORY = "https://github.com/BlackRelaxoo/foyarr-companion"

PLUGIN = {
    "guid": "6a1f1c0e-5d5b-4b7e-9d0a-3c1f7e2b8a46",
    "name": "Foyarr Companion",
    "overview": "Lets the Foyarr TV app reach Seerr through Jellyfin.",
    "description": (
        "Requests, their progress and rows such as “Coming soon” in the Foyarr app for Android TV and Fire TV. "
        "Seerr only has to be reachable from the Jellyfin server; its address and API key never leave it. "
        "Requests count for the person who makes them."
    ),
    "owner": "BlackRelaxoo",
    "category": "General",
}


def properties(*names):
    """Ask the build, so that the version and Jellyfin's version are written down only once."""
    answer = subprocess.run(
        ["dotnet", "msbuild", str(PROJECT), "-nologo", f"-getProperty:{','.join(names)}"],
        check=True, capture_output=True, text=True).stdout
    return json.loads(answer)["Properties"]


def changelog(version):
    """The section of CHANGELOG.md for this version, or a short line while there is none."""
    text = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8")
    section = re.search(rf"^## \[{re.escape(version)}\][^\n]*\n(.*?)(?=^## |^\[|\Z)", text, re.M | re.S)
    return section.group(1).strip() if section else "Not released."


def package(out, url):
    values = properties("CompanionVersion", "JellyfinPluginVersion", "JellyfinVersion")
    version = values["CompanionVersion"]
    out.mkdir(parents=True, exist_ok=True)
    archive = out / f"foyarr-companion-{version}.zip"

    # The same commit always gives the same zip.
    seconds = int(os.environ.get("SOURCE_DATE_EPOCH") or subprocess.run(
        ["git", "-C", str(ROOT), "log", "-1", "--format=%ct"], check=True, capture_output=True, text=True).stdout)
    time = datetime.datetime.fromtimestamp(seconds, datetime.timezone.utc)
    with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as file:
        for path in (DLL, ROOT / "LICENSE"):
            entry = zipfile.ZipInfo(path.name, time.timetuple()[:6])
            entry.compress_type = zipfile.ZIP_DEFLATED
            entry.external_attr = 0o644 << 16
            file.writestr(entry, path.read_bytes())

    content = archive.read_bytes()
    (out / f"{archive.name}.sha256").write_text(f"{hashlib.sha256(content).hexdigest()}  {archive.name}\n")
    entry = {
        "version": values["JellyfinPluginVersion"],
        "changelog": changelog(version),
        "targetAbi": values["JellyfinVersion"] + ".0",
        "sourceUrl": url or f"{REPOSITORY}/releases/download/v{version}/{archive.name}",
        # Jellyfin compares this one and knows only MD5. The SHA-256 lies next to the zip.
        "checksum": hashlib.md5(content).hexdigest(),
        "timestamp": time.strftime("%Y-%m-%dT%H:%M:%SZ"),
    }
    (out / "manifest-entry.json").write_text(json.dumps(entry, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(archive)


def manifest(entries, out):
    versions = [json.loads(path.read_text(encoding="utf-8")) for path in sorted(entries.rglob("manifest-entry.json"))]
    versions.sort(key=lambda v: [int(n) for n in v["version"].split(".")], reverse=True)
    numbers = [v["version"] for v in versions]
    if len(set(numbers)) != len(numbers):
        sys.exit(f"The same version twice: {numbers}")
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps([PLUGIN | {"versions": versions}], indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"{out}: {', '.join(numbers) or 'no versions yet'}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    one = commands.add_parser("package")
    one.add_argument("--out", type=pathlib.Path, required=True)
    one.add_argument("--url", help="where the zip will be, if not at the GitHub release")
    all_ = commands.add_parser("manifest")
    all_.add_argument("--entries", type=pathlib.Path, required=True)
    all_.add_argument("--out", type=pathlib.Path, required=True)
    arguments = parser.parse_args()
    if arguments.command == "package":
        package(arguments.out, arguments.url)
    else:
        manifest(arguments.entries, arguments.out)


if __name__ == "__main__":
    main()
