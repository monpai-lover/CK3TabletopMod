"""Create an installable WorldBox Mods archive. Requires Python 3.9+ and the tabletop bundle."""

import argparse
import hashlib
import json
import shutil
import struct
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MOD = "CK3TabletopMod"
BUNDLE = "ABPackages/ck3_tabletop.bundle"
RELEASE_SHA256 = "b273a195ba1ff7c3d1c060636e61f13f605c7dd98bec15c208a0d728e7c18c8a"
ATLAS_SIZES = {
    "Data/CK3Cavalry.png": (384, 480),
    "Data/CK3Liveries.png": (1536, 960),
    "Data/CK3RangedCavalry.png": (1536, 768),
    "Data/CK3Practice.png": (512, 256),
    "Data/CK3Powers.png": (64, 32),
    "Data/Script/Readings.png": (2048, 1688),
}
# Mirror deploy-local.ps1. Never copy development assemblies or Unity editor files.
FOLDERS = {
    "Code": (".cs",),
    "WordLibraries": (".txt",),
    "Locales": (".json",),
    "Data": (".bin.gz", ".json.gz", ".json", ".jpg", ".png"),
}


def files():
    paths = {
        "mod.json",
        "default_config.json",
        "icon.png",
        BUNDLE,
        "ABPackages/tabletop_metrics.json",
        "Data/Script/NOTICE.txt",
    }
    for folder, extensions in FOLDERS.items():
        subset = set()
        for path in (ROOT / folder).rglob("*"):
            rel = path.relative_to(ROOT)
            if any(p.startswith(".") or p in {"bin", "obj"} for p in rel.parts):
                continue
            if path.is_file() and path.name.endswith(extensions):
                subset.add(rel.as_posix())
        if not subset:
            raise ValueError(f"No runtime files under {folder}/")
        paths.update(subset)
    if len({p.casefold() for p in paths}) != len(paths):
        raise ValueError("Case-insensitive filename collision")
    for name in sorted(paths | ATLAS_SIZES.keys()):
        path = ROOT / name
        if path.resolve() != path or not path.is_file() or not path.stat().st_size:
            raise ValueError(f"Missing, empty or linked runtime file: {name}")
        if name.endswith(".json"):
            json.loads(path.read_text(encoding="utf-8-sig"))
        if name in ATLAS_SIZES:
            with path.open("rb") as src:
                header = src.read(24)
            if (
                header[:8] != b"\x89PNG\r\n\x1a\n"
                or len(header) != 24
                or struct.unpack(">II", header[16:24]) != ATLAS_SIZES[name]
            ):
                raise ValueError(f"Unexpected sprite sheet: {name}")
        yield name


def digest(stream):
    sha = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b""):
        sha.update(block)
    return sha.hexdigest()


def package(output, expected):
    if output.suffix.lower() != ".zip" or output.is_symlink():
        raise ValueError("Select a .zip output file")
    output.parent.mkdir(parents=True, exist_ok=True)
    names = list(files())
    with tempfile.TemporaryDirectory(dir=output.parent) as staging:
        archive = Path(staging) / "mod.zip"
        with zipfile.ZipFile(archive, "w") as target:
            for name in names:
                # Stable time and permissions make identical inputs reproducible.
                info = zipfile.ZipInfo(f"{MOD}/{name}")
                info.create_system = 3
                info.external_attr = 0o100644 << 16
                if not name.endswith((".bundle", ".gz", ".png", ".jpg")):
                    info.compress_type = zipfile.ZIP_DEFLATED
                with (ROOT / name).open("rb") as src, target.open(info, "w") as dst:
                    shutil.copyfileobj(src, dst, 1024 * 1024)
        with zipfile.ZipFile(archive) as check:
            for name in check.namelist():
                with check.open(name) as src:
                    actual = digest(src)  # Also validate the ZIP entry's CRC.
                if name == f"{MOD}/{BUNDLE}" and actual != expected.lower():
                    raise ValueError(f"Unexpected bundle SHA-256: {actual}")
        with archive.open("rb") as src:
            checksum = digest(src)
        archive.replace(output)
    print(f"{len(names)} files, {output.stat().st_size} bytes")
    print(f"{checksum}  {output.name}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "output", type=Path, help="Destination .zip, replaced on success"
    )
    parser.add_argument(
        "--bundle-sha256",
        default=RELEASE_SHA256,
        help="Expected SHA-256 for a custom local bundle (default: release 1.1.0)",
    )
    args = parser.parse_args()
    package(args.output, args.bundle_sha256)
