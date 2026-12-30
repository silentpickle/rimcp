#!/usr/bin/env python3
"""Stage a clean Workshop folder and ZIP from existing release builds."""  # noqa: EXE001

import argparse  # noqa: I001
from datetime import datetime
import hashlib
import json
from pathlib import Path
import re
import shutil
import stat
import tomllib
import xml.etree.ElementTree as ET
import zipfile


AGENT_KIT = "RiMCP/Agents"
PAGES = "https://github.com/silentpickle/rimcp/blob/main/"
PICTURES = "https://raw.githubusercontent.com/silentpickle/rimcp/main/"
LINKED_PAGES = ("README.md", "CHANGELOG.md")


def stated_versions(root: Path) -> dict[str, str]:
    """Return the version each released file states, by file."""
    about = ET.parse(root / "RiMCP/About/About.xml").findtext("modVersion", "").strip()  # noqa: S314
    cargo = tomllib.loads((root / "McpProxy/Cargo.toml").read_text(encoding="utf-8"))
    plugin = json.loads((root / AGENT_KIT / ".claude-plugin/plugin.json").read_text(encoding="utf-8"))
    return {
        "RiMCP/About/About.xml": about,
        "McpProxy/Cargo.toml": cargo["package"]["version"],
        f"{AGENT_KIT}/.claude-plugin/plugin.json": plugin["version"],
    }


def with_web_links(page: str) -> str:
    """Point a page's links at GitHub: the mod folder has neither docs/ nor the repository's layout."""
    page = re.sub(r"\]\((?!https?:|#)", f"]({PAGES}", page)
    return page.replace('src="RiMCP/', f'src="{PICTURES}RiMCP/')


def agent_kit_files(root: Path) -> dict[str, str]:
    """Return every file of the agent kit, with its place in the mod folder."""
    kit = sorted(path for path in (root / AGENT_KIT).rglob("*") if path.is_file() and path.name != ".DS_Store")
    return {str(path.relative_to(root)): str(path.relative_to(root / "RiMCP")) for path in kit}


def release_version(root: Path) -> str:
    """Return the version to release, once every file that states it agrees."""
    versions = stated_versions(root)
    version = versions["RiMCP/About/About.xml"]
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?", version):
        raise ValueError("About.xml must contain a valid modVersion")  # noqa: EM101, TRY003
    if f"## [{version}] - " not in (root / "CHANGELOG.md").read_text(encoding="utf-8"):
        raise ValueError(f"CHANGELOG.md has no dated heading for {version}")  # noqa: EM102, TRY003
    if len(set(versions.values())) > 1:
        raise ValueError(f"These versions must match: {versions}")  # noqa: EM102, TRY003
    return version


def copy_release_file(source: Path, destination: Path, relative: str) -> None:
    """Copy one file into the mod folder, with web links in the pages that link to the repository."""
    destination.parent.mkdir(parents=True, exist_ok=True)
    if relative in LINKED_PAGES:
        destination.write_text(with_web_links(source.read_text(encoding="utf-8")), encoding="utf-8")
    else:
        shutil.copyfile(source, destination)


def main() -> None:  # noqa: D103
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output-dir", type=Path, help="new directory for release files")
    parser.add_argument("--proxy-root", type=Path, help="directory containing the four published helpers")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    version = release_version(root)
    proxy_root = (args.proxy_root or root / "RiMCP/Tools/McpProxy").resolve()
    files = {
        "RiMCP/About/About.xml": "About/About.xml",
        "RiMCP/About/Preview.png": "About/Preview.png",
        "RiMCP/Assemblies/RiMCP.dll": "Assemblies/RiMCP.dll",
        "RiMCP/Defs/MainButtonDefs/RiMCP_MainButtons.xml": "Defs/MainButtonDefs/RiMCP_MainButtons.xml",
        "RiMCP/Textures/UI/RiMCP/QuickControl.png": "Textures/UI/RiMCP/QuickControl.png",
        "RiMCP/Tools/McpProxy/rimcp-proxy": "Tools/McpProxy/rimcp-proxy",
        "RiMCP/Tools/McpProxy/rimcp-proxy.cmd": "Tools/McpProxy/rimcp-proxy.cmd",
        "LICENSE": "LICENSE",
        "README.md": "README.md",
        "CHANGELOG.md": "CHANGELOG.md",
        **agent_kit_files(root),
    }
    for rid in ("win-x64", "linux-x64", "osx-x64", "osx-arm64"):
        executable = "RiMCP.McpProxy.exe" if rid == "win-x64" else "RiMCP.McpProxy"
        for name in (executable, "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"):
            relative = f"Tools/McpProxy/{rid}/{name}"
            files[str(proxy_root / rid / name)] = relative
    if (root / "RiMCP/About/PublishedFileId.txt").exists():
        files["RiMCP/About/PublishedFileId.txt"] = "About/PublishedFileId.txt"

    for source in files:
        if not (root / source).is_file():
            raise FileNotFoundError(f"Missing release file: {source}. Build the mod and publish all proxies first.")  # noqa: EM102, TRY003

    if str(root).encode() in (root / "RiMCP/Assemblies/RiMCP.dll").read_bytes():
        raise ValueError("RiMCP.dll names this folder. Rebuild it, so that it doesn't show where it was built.")  # noqa: EM101, TRY003

    output = args.output_dir or root / ".dotnet-home/releases" / f"v{version}"
    output = output.resolve()
    if output.exists():
        raise FileExistsError(f"Output already exists: {output}. Use --output-dir with a new directory.")  # noqa: EM102, TRY003
    output.mkdir(parents=True)
    staging = output / "RiMCP"
    archive = output / f"RimMCP-Campaign-Fork-v{version}.zip"
    with zipfile.ZipFile(archive, "x", zipfile.ZIP_DEFLATED, compresslevel=6) as package:
        for source, relative in files.items():
            destination = staging / relative
            copy_release_file(root / source, destination, relative)
            mode = 0o755 if destination.name in ("rimcp-proxy", "RiMCP.McpProxy") else 0o644
            destination.chmod(mode)
            modified = datetime.fromtimestamp((root / source).stat().st_mtime).timetuple()[:6]  # noqa: DTZ006
            entry = zipfile.ZipInfo(f"RiMCP/{relative}", modified)
            entry.create_system = 3
            entry.external_attr = (stat.S_IFREG | mode) << 16
            entry.compress_type = zipfile.ZIP_DEFLATED
            with destination.open("rb") as data, package.open(entry, "w") as target:
                shutil.copyfileobj(data, target)

    digest = hashlib.sha256()
    with archive.open("rb") as data:
        for chunk in iter(lambda: data.read(1024 * 1024), b""):
            digest.update(chunk)
    archive.with_suffix(".zip.sha256").write_text(f"{digest.hexdigest()}  {archive.name}\n", encoding="ascii")
    print(f"Workshop folder: {staging}")
    print(f"Release archive: {archive}")
    print(f"SHA256: {digest.hexdigest()}")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, ET.ParseError) as error:
        raise SystemExit(f"Packaging failed: {error}")  # noqa: B904, EM102, TRY003
