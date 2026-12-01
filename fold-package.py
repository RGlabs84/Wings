#!/usr/bin/env python3
"""Fold the Wings of the Valkyrie release package: HexiumDist/WingsoftheValkyrie-v<ver>-hexium.zip.

Same checks as the studio's other fold scripts (StabbyMcStabface's is the model); the zip keeps this mod's own layout:

    HexiumDist/{manifest.json, README.md, CHANGELOG.md, LICENSE.md, icon.png}            -> the zip root
    HexiumDist/WingsoftheValkyrie/plugins/WingsoftheValkyrie.{dll,pdb}                    -> plugins/

README.md is FORGED from README.src.md (README schema v3.1, ../libs-Tools/readme-forge/forge_readme.py) at every fold,
and copied over the repository's README.md. Never edit either by hand.

USAGE
    dotnet build -c Release
    python fold-package.py                    forge the README, build the zip if it does not exist yet, verify it
    python fold-package.py --check-badges     ... and fetch every badge once (200 + SVG)
    python fold-package.py --force            rebuild a zip that exists

It refuses to fold when anything is missing, stale or inconsistent. An existing zip is left alone unless --force: an
uploaded version is frozen; change anything that ships and bump the version instead. The fold is deterministic (fixed
timestamps and attributes).
"""
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import zipfile

ROOT = os.path.dirname(os.path.abspath(__file__))
HEX = os.path.join(ROOT, "HexiumDist")
LIBS = os.path.abspath(os.environ.get("LIBS_TOOLS") or os.path.join(ROOT, "..", "libs-Tools"))
if not os.path.isfile(os.path.join(LIBS, "pdb_match.py")):
    raise SystemExit(f"libs-Tools/pdb_match.py not found under {LIBS} (set LIBS_TOOLS)")
sys.path.insert(0, LIBS)
sys.dont_write_bytecode = True
from pdb_match import check as pdb_check  # noqa: E402

NAME = "WingsoftheValkyrie"
PACKAGE = "Wings_of_the_Valkyrie"
FORGE = os.path.join(LIBS, "readme-forge", "forge_readme.py")
BUILT = os.path.join(ROOT, "bin", "Release", "net48")
STAGED = os.path.join(HEX, NAME, "plugins")
MAX_DESCRIPTION = 250

# entry in the zip -> file on disk
ENTRIES = {n: os.path.join(HEX, n) for n in ("manifest.json", "README.md", "CHANGELOG.md", "LICENSE.md", "icon.png")}
ENTRIES.update({f"plugins/{NAME}.{ext}": os.path.join(STAGED, f"{NAME}.{ext}") for ext in ("dll", "pdb")})


def read(path):
    with open(path, "rb") as fh:
        return fh.read()


def read_text(path):
    return read(path).decode("utf-8-sig") if os.path.isfile(path) else ""


def sources():
    """Every file in this project that goes into the DLL, plus the shared ServerSync.cs."""
    out = [os.path.join(ROOT, f"{NAME}.csproj"), os.path.join(LIBS, "ServerSync.cs")]
    for folder in (ROOT, os.path.join(ROOT, "VFX")):
        out += [os.path.join(folder, f) for f in os.listdir(folder) if f.endswith(".cs")]
    icons = os.path.join(ROOT, "Resources", "Icons")
    out += [os.path.join(icons, f) for f in os.listdir(icons) if f.endswith(".png")]
    return out


def validate():
    errors, notes = [], []

    def need(ok, message):
        if not ok:
            errors.append(message)

    for entry, path in ENTRIES.items():
        need(os.path.isfile(path), f"missing: {os.path.relpath(path, ROOT)} ({entry})")

    csproj = re.search(r"<Version>([^<]+)</Version>", read_text(os.path.join(ROOT, f"{NAME}.csproj")))
    plugin = re.search(r'const string PluginVersion\s*=\s*"([^"]+)"', read_text(os.path.join(ROOT, f"{NAME}Plugin.cs")))
    version = plugin.group(1) if plugin else ""
    need(csproj and csproj.group(1) == version, "csproj <Version> and PluginVersion disagree")

    manifest = json.loads(read_text(os.path.join(HEX, "manifest.json")))
    need(manifest.get("name") == PACKAGE, f"manifest name is {manifest.get('name')!r}, expected {PACKAGE!r}")
    need(manifest.get("version_number") == version, f"manifest version {manifest.get('version_number')!r} is not {version!r}")
    need(len(manifest.get("description", "")) <= MAX_DESCRIPTION,
         f"description is {len(manifest.get('description', ''))} characters, over {MAX_DESCRIPTION}")
    need(bool(manifest.get("dependencies")), "manifest lists no dependencies")
    need(manifest.get("website_url", "").startswith("https://"), "website_url must be https://")

    for ext in ("dll", "pdb"):
        built, staged = os.path.join(BUILT, f"{NAME}.{ext}"), os.path.join(STAGED, f"{NAME}.{ext}")
        need(os.path.isfile(built), f"no Release build of the {ext} (dotnet build -c Release)")
        if os.path.isfile(built) and os.path.isfile(staged):
            need(read(built) == read(staged), f"the staged {ext} is not the Release build (stale copy)")
    dll = os.path.join(BUILT, f"{NAME}.dll")
    if os.path.isfile(dll):
        newer = [os.path.basename(p) for p in sources() if os.path.getmtime(p) > os.path.getmtime(dll)]
        need(not newer, f"the Release build is older than {', '.join(sorted(newer))}: rebuild")
    staged_dll, staged_pdb = os.path.join(STAGED, f"{NAME}.dll"), os.path.join(STAGED, f"{NAME}.pdb")
    if os.path.isfile(staged_dll) and os.path.isfile(staged_pdb):
        ok, message = pdb_check(staged_dll, staged_pdb)
        need(ok, "PDB: " + message)
        if ok:
            notes.append(message)

    icon = os.path.join(HEX, "icon.png")
    if os.path.isfile(icon):
        data = read(icon)
        need(data[:8] == b"\x89PNG\r\n\x1a\n" and data[16:24] == (256).to_bytes(4, "big") * 2, "icon.png must be a 256x256 PNG")

    readme = read_text(os.path.join(HEX, "README.md"))
    need(readme.startswith("<!-- README schema v3 -->"), "README line 1 must be the schema v3 marker (forge it)")
    need(f"VERSION-{version}-" in readme, f"README VERSION badge does not say {version}")
    need(f"NEW_IN_{version}" in readme, f"README has no NEW IN {version} banner")
    need(f"## {version}" in read_text(os.path.join(HEX, "CHANGELOG.md")), f"CHANGELOG has no '## {version}' section")
    return version, errors, notes


def fold(out_path):
    tmp = out_path + ".tmp"
    with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED) as zf:
        for entry, path in ENTRIES.items():
            info = zipfile.ZipInfo(entry, date_time=(1980, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            zf.writestr(info, read(path))
    with zipfile.ZipFile(tmp) as zf:
        assert zf.testzip() is None, "zip integrity check failed"
        assert zf.namelist() == list(ENTRIES), f"unexpected entries: {zf.namelist()}"
        for entry, path in ENTRIES.items():
            assert zf.read(entry) == read(path), f"{entry} in the zip differs from the file on disk"
    os.replace(tmp, out_path)


def main(argv):
    # -B: no __pycache__ from readme_gen.py; -X utf8: a piped Windows console is cp1252 and the forge prints runes
    forge = [sys.executable, "-I", "-B", "-X", "utf8", FORGE, os.path.join(ROOT, "README.src.md"),
             os.path.join(HEX, "README.md"), "--manifest", os.path.join(HEX, "manifest.json"), "--code-root", ROOT]
    if subprocess.run(forge + (["--check-badges"] if "--check-badges" in argv else [])).returncode != 0:
        print("NOT FOLDING - the README did not forge")
        return 1
    shutil.copyfile(os.path.join(HEX, "README.md"), os.path.join(ROOT, "README.md"))

    version, errors, notes = validate()
    for note in notes:
        print("note:", note)
    if errors:
        print("NOT FOLDING - fix these first:")
        for error in errors:
            print("  -", error)
        return 1

    out_path = os.path.join(HEX, f"{NAME}-v{version}-hexium.zip")
    if os.path.exists(out_path) and "--force" not in argv:
        print(f"{os.path.relpath(out_path, ROOT)} already exists - left alone (--force to rebuild; "
              "an uploaded version is frozen, bump the version instead)")
        return 0
    fold(out_path)
    print(f"{os.path.relpath(out_path, ROOT)}  {os.path.getsize(out_path):,} bytes  "
          f"sha256 {hashlib.sha256(read(out_path)).hexdigest()}")
    with zipfile.ZipFile(out_path) as zf:
        for info in zf.infolist():
            print(f"  {info.file_size:>9,}  {info.filename}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
