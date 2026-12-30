#!/usr/bin/env python3
"""Build and stage the native MCP helper for the current platform."""  # noqa: EXE001

import argparse  # noqa: I001
import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
from typing import TypedDict
import urllib.request


TARGETS = {
    "win-x64": "x86_64-pc-windows-msvc",
    "linux-x64": "x86_64-unknown-linux-musl",
    "osx-x64": "x86_64-apple-darwin",
    "osx-arm64": "aarch64-apple-darwin",
}


class CommandOptions(TypedDict):
    """What every cargo and rustc call here shares."""

    cwd: Path
    env: dict[str, str]
    check: bool


class Package(TypedDict):
    """A crate in `cargo metadata`, as far as the notices read it."""

    name: str
    version: str
    id: str
    source: str | None
    manifest_path: str
    license: str | None
    license_file: str | None
    repository: str | None


class Node(TypedDict):
    """A crate the build resolved to."""

    id: str


class Resolve(TypedDict):
    """The crates the build resolved to."""

    nodes: list[Node]


class Metadata(TypedDict):
    """What `cargo metadata` prints, as far as this script reads it."""

    packages: list[Package]
    resolve: Resolve
    target_directory: str


def native_rid() -> str:  # noqa: D103
    system = {"Windows": "win", "Linux": "linux", "Darwin": "osx"}.get(platform.system())
    architecture = {"AMD64": "x64", "x86_64": "x64", "arm64": "arm64", "aarch64": "arm64"}.get(platform.machine())
    rid = f"{system}-{architecture}"
    if rid not in TARGETS:
        raise ValueError(f"Unsupported build platform: {platform.system()} {platform.machine()}")  # noqa: EM102, TRY003
    return rid


def ensure_target(target: str, command_options: CommandOptions) -> None:
    """Install the Rust target with rustup, or accept a toolchain that already builds for it natively."""
    if shutil.which("rustup") is not None:
        subprocess.run(["rustup", "target", "add", target], **command_options)  # noqa: PLW1510, S603, S607
        return
    details = subprocess.run(["rustc", "-vV"], capture_output=True, text=True, **command_options).stdout  # noqa: PLW1510, S607
    host = next((line.split(":", 1)[1].strip() for line in details.splitlines() if line.startswith("host:")), "")
    if host != target:
        raise ValueError(  # noqa: TRY003
            f"Rust here builds for {host or 'an unknown host'}, not {target}. Install rustup to add that target."  # noqa: EM102
        )


def dependency_notices(metadata: Metadata, rust_version: str) -> str:  # noqa: D103
    parts = [f"Rust {rust_version} standard library (MIT OR Apache-2.0)"]
    for name in ("LICENSE-MIT", "LICENSE-APACHE"):
        url = f"https://raw.githubusercontent.com/rust-lang/rust/{rust_version}/{name}"
        with urllib.request.urlopen(url, timeout=30) as response:
            parts.append(response.read().decode("utf-8"))
    resolved = {node["id"] for node in metadata["resolve"]["nodes"]}
    for package in sorted(metadata["packages"], key=lambda item: (item["name"], item["version"])):
        if not package["source"] or package["id"] not in resolved:
            continue
        directory = Path(package["manifest_path"]).parent
        parts.append(
            f"{package['name']} {package['version']}\n{package['license'] or ''}\n{package['repository'] or ''}"
        )
        files: set[Path] = set()
        for child in directory.iterdir():
            if child.name.lower().startswith(("license", "copying", "notice")):
                if child.is_file():
                    files.add(child)
                elif child.is_dir():
                    files.update(path for path in child.rglob("*") if path.is_file())
        license_file = package.get("license_file")
        if license_file:
            files.add(directory / license_file)
        for path in sorted(files):
            parts.append(f"{path.relative_to(directory)}\n{path.read_text(encoding='utf-8')}")  # noqa: PERF401
    return "\n\n".join(parts) + "\n"


def main() -> None:  # noqa: D103
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rid", choices=TARGETS, help="defaults to the current platform")
    parser.add_argument("--output-root", type=Path, help="defaults to RiMCP/Tools/McpProxy")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    rid = args.rid or native_rid()
    if rid != native_rid():
        raise ValueError(f"Build {rid} on a matching native host.")  # noqa: EM102, TRY003
    if rid == "linux-x64" and shutil.which("musl-gcc") is None:
        raise ValueError("Install musl-tools (musl-gcc) to build the standalone Linux helper.")  # noqa: EM101, TRY003

    target = TARGETS[rid]
    environment = dict(os.environ)
    if rid.startswith("osx-"):
        environment["MACOSX_DEPLOYMENT_TARGET"] = "10.15" if rid == "osx-x64" else "11.0"
    command_options: CommandOptions = {"cwd": root, "env": environment, "check": True}
    ensure_target(target, command_options)
    cargo = ["cargo", "build", "--locked", "--release", "--manifest-path", "McpProxy/Cargo.toml", "--target", target]
    subprocess.run(cargo, **command_options)  # noqa: PLW1510, S603
    metadata: Metadata = json.loads(
        subprocess.run(  # noqa: PLW1510, S603
            [  # noqa: S607
                "cargo",
                "metadata",
                "--locked",
                "--manifest-path",
                "McpProxy/Cargo.toml",
                "--format-version",
                "1",
                "--filter-platform",
                target,
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
            **command_options,
        ).stdout
    )
    rust_version = subprocess.run(  # noqa: PLW1510
        ["rustc", "--version"],  # noqa: S607
        capture_output=True,
        text=True,
        **command_options,
    ).stdout.split()[1]
    notices = dependency_notices(metadata, rust_version)
    output = (args.output_root or root / "RiMCP/Tools/McpProxy").resolve() / rid
    output.mkdir(parents=True, exist_ok=True)
    suffix = ".exe" if rid == "win-x64" else ""
    binary = Path(metadata["target_directory"]) / target / "release" / f"rimcp-proxy{suffix}"
    helper = output / f"RiMCP.McpProxy{suffix}"
    shutil.copyfile(binary, helper)
    helper.chmod(0o755)
    shutil.copyfile(root / "LICENSE", output / "LICENSE.TXT")
    (output / "THIRD-PARTY-NOTICES.TXT").write_text(notices, encoding="utf-8")
    print(f"Published {rid}: {helper} ({helper.stat().st_size:,} bytes)")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        raise SystemExit(f"Publishing failed: {error}")  # noqa: B904, EM102, TRY003
