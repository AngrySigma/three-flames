#!/usr/bin/env python3
"""Build and load an editor patch in a temporary copy of the game CLI."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

if __package__:
    from . import editor, store
else:
    import editor
    import store


ROOT = Path(__file__).resolve().parents[2]
PROJECTS = ("Tavern.Core", "Tavern.Application", "Tavern.Cli")


def _stage(folder, candidate):
    """Only checkout sources provide executable files. Patches supply JSON values."""
    def copy(source):
        if source.resolve(strict=True) != source:
            raise ValueError(f"Unexpected linked project source: {source}")
        target = folder / source.relative_to(ROOT)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)

    for name in ("global.json", "content/CampaignContent.props", "tools/content.py"):
        copy(ROOT / name)
    for project in PROJECTS:
        src = ROOT / "src" / project
        copy(src / (project + ".csproj"))
        for directory, children, files in os.walk(src):
            children[:] = [d for d in children if d not in ("bin", "obj")]
            for name in files:
                if name.endswith(".cs"):
                    copy(Path(directory) / name)

    # Use the validated snapshot, without reopening sources or copying generated books.
    for row in candidate["files"]:
        target = folder / "content" / row["path"]
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(json.dumps(row["value"], ensure_ascii=False, allow_nan=False).encode())


def check_game(patch):
    candidate = store.apply(ROOT / "content", patch, write=False)
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise ValueError("The .NET 8 SDK is required for the game check.")
    with tempfile.TemporaryDirectory(prefix="three-flames-check-") as tmp:
        folder = Path(tmp)
        _stage(folder, candidate)
        # These three SDK projects have no package dependencies. Restore offline.
        (folder / "packages").mkdir()
        env = dict(os.environ, DOTNET_CLI_HOME=tmp, DOTNET_NOLOGO="1",
                   DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_GENERATE_ASPNET_CERTIFICATE="false")
        subprocess.run([dotnet, "build", "src/Tavern.Cli/Tavern.Cli.csproj",
                        "--disable-build-servers", "-m:1", "--nologo", "-v:q",
                        "--source", "packages", "--output", "check-bin",
                        f"-p:CampaignPython={sys.executable}"], cwd=folder, env=env, check=True)
        subprocess.run([dotnet, "check-bin/Tavern.Cli.dll", "check-content"],
                       cwd=folder, env=env, check=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("patch", type=Path, metavar="PATCH", help="editor changes JSON")
    args = parser.parse_args(argv)
    try:
        with args.patch.open("rb") as stream:
            patch = editor.read_patch(stream)
        check_game(patch)
    except subprocess.CalledProcessError:
        return 1  # SDK or game diagnostics already went to the terminal.
    except (ValueError, OSError) as exc:
        print(f"Game check failed: {exc}", file=sys.stderr)
        return 1
    print("Patch passed the game content check. Checkout unchanged.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
