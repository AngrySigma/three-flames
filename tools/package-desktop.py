#!/usr/bin/env python3
"""Build both portable playtest archives on Linux."""

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import zipfile


ROOT = Path(__file__).resolve().parents[1]
GAME = Path("src/Tavern.Game")
VERSION = "4.5.1.stable.mono"
TITLE = "The Three Flames"
INTERFACE_FONTS = {
    "im-fell-english.ttf": "LICENSE-IMFellEnglish.txt",
    "cabin-sketch-bold.ttf": "LICENSE-CabinSketch.txt",
    "texgyrepagella-regular.otf": "LICENSE-Pagella.txt",
}


def stage_sources(stage):
    # Copy working versions of tracked files, excluding local imports, builds and saves.
    tracked = subprocess.check_output(
        ["git", "ls-files", "-z", "--", "global.json", "src", "content", "tools/content.py"], cwd=ROOT
    )
    files = {Path(os.fsdecode(name)) for name in tracked.split(b"\0") if name}
    files.add(GAME / "export_presets.cfg")
    for path in files:
        (stage / path).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / path, stage / path)


def write_licenses(editor, stage):
    licenses = stage / "Licenses"
    licenses.mkdir()
    fonts = stage / GAME / "fonts"
    for filename in [*INTERFACE_FONTS, *INTERFACE_FONTS.values()]:
        path = fonts / filename
        if not path.is_file() or not path.stat().st_size:
            raise RuntimeError(f"Missing desktop font or license in tracked sources: {filename}")
    for path in fonts.glob("LICENSE-*.txt"):
        shutil.copyfile(path, licenses / path.name)
    shutil.copyfile(stage / GAME / "art/town/regional-terrain-ATTRIBUTION.txt",
                    licenses / "regional-terrain-ATTRIBUTION.txt")
    audio = stage / GAME / "audio"
    # Keep the track list and CC0 source credits, omitting editor walkthroughs.
    tracks = (audio / "README.md").read_text().split("[TownMusic.cs]", 1)[0]
    effects = (audio / "watch/README.md").read_text()
    (licenses / "Music.txt").write_text(tracks.rstrip() + "\n\n" + effects)

    # Use the exact engine's built-in license and library credits.
    script = stage / "credits.gd"
    script.write_text("""extends SceneTree
func _initialize():
    var output = FileAccess.open("Licenses/Godot.txt", FileAccess.WRITE)
    output.store_line(Engine.get_license_text())
    for component in Engine.get_copyright_info():
        output.store_line(component.name)
        for part in component.parts:
            output.store_line("\\n".join(part.copyright))
            output.store_line(part.license)
    var licenses = Engine.get_license_info()
    for name in licenses:
        output.store_line(name)
        output.store_line(licenses[name])
    output.close()
    quit()
""")
    subprocess.run([editor, "--headless", "--script", script], cwd=stage, check=True, timeout=60)


def package(editor, stage, preset, rid, executable):
    name = f"ThreeFlames-{preset.lower().replace(' ', '-')}"
    folder = stage / name
    folder.mkdir()
    binary = folder / executable
    # Suppress debug symbols at compile time. Removing PDBs afterwards leaves
    # their absolute build paths in the assembly debug directories.
    subprocess.run(
        [editor, "--headless", "--path", stage / GAME, "--export-release", preset, binary],
        cwd=stage, check=True, env=dict(os.environ, DebugType="none", DebugSymbols="false")
    )

    windows = rid == "win-x64"
    native = "coreclr.dll" if windows else "libcoreclr.so"
    data, = folder.glob("data_Tavern.Game_*")
    if any(folder.rglob("*.pdb")):
        raise RuntimeError(f"Unexpected debug symbols in {folder}")
    for file in (binary, binary.with_suffix(".pck"), data / native, data / "Tavern.Game.dll",
                 data / "Tavern.Application.dll", data / "Tavern.Core.dll"):
        if not file.stat().st_size:
            raise RuntimeError(f"Empty export file: {file}")

    # Mount the exported pack away from the editor project so loose fonts cannot mask omissions.
    subprocess.run(
        [editor, "--headless", "--script", ROOT / "tools/check-export-fonts.gd",
         "--", binary.with_suffix(".pck"), *INTERFACE_FONTS],
        cwd=stage, check=True, timeout=60
    )

    licenses = folder / "Licenses"
    shutil.copytree(stage / "Licenses", licenses)
    runtime = json.loads((data / "Tavern.Game.runtimeconfig.json").read_text())
    frameworks = runtime["runtimeOptions"]["includedFrameworks"]
    version = next(item["version"] for item in frameworks if item["name"] == "Microsoft.NETCore.App")
    packages = Path(subprocess.check_output(
        ["dotnet", "nuget", "locals", "global-packages", "--list"], cwd=stage, text=True
    ).strip().split(": ", 1)[1])
    pack = packages / f"microsoft.netcore.app.runtime.{rid}" / version
    for notice in ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"):
        shutil.copyfile(pack / notice, licenses / f"DotNet-{notice}")

    launch = "Double-click ThreeFlames.exe." if windows else "Run ./ThreeFlames.x86_64 from this folder."
    saves = (r"%APPDATA%\Godot\app_userdata\The Three Flames" if windows else
             "~/.local/share/godot/app_userdata/The Three Flames")
    (folder / "PLAY.txt").write_text(f"""{TITLE}

Extract the whole archive. Keep the game files together.
{launch}

Open Settings on the title screen or from the Esc menu in town to adjust
music and sound effects separately. Set either slider to zero to mute it.
Your settings apply to all towns.

Choose New Game. Visit the Market and buy a few torches before you enter
The Three Flames. You can only pack supplies you already own.
Choose Hire retainers, then Characters and Any class. Offer terms and
finish recruitment. Choose Prepare expedition and select your party.
Pack a torch or pack a lantern and a flask of lamp oil separately.
Reuse the lantern on later trips. Check your oil supply each time.
Cancelling preparation is free. Sending the party takes one watch.
Use Pass watch until you receive news. Open the Library
and choose All journals, or choose a dungeon to read just its journals.
Click the letter in the header or press N to reread notices.

Choose Continue to resume the autosave. In town, open Menu or press Esc
and choose Save Game to keep a separate copy. Load Game restores a copy.
When you start over or load another save, the game keeps the town you
leave as a separate copy. To back up all saves, close the game and copy
the whole folder at
{saves}
""", encoding="utf-8")

    if windows:
        archive = stage / f"{name}.zip"
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as output:
            for file in sorted(folder.rglob("*")):
                if file.is_file():
                    output.write(file, file.relative_to(stage))
    else:
        binary.chmod(0o755)
        archive = stage / f"{name}.tar.gz"
        with tarfile.open(archive, "w:gz", compresslevel=6) as output:
            output.add(folder, arcname=name)
    return archive


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True, type=Path, help="Godot 4.5.1 .NET executable")
    parser.add_argument("--out", required=True, type=Path, help="Archive destination directory")
    args = parser.parse_args()
    editor = args.godot.resolve()
    data = Path(os.environ.get("XDG_DATA_HOME", Path.home() / ".local/share"))
    templates = data / "godot/export_templates" / VERSION
    for name in ("windows_release_x86_64.exe", "linux_release.x86_64"):
        if not (templates / name).is_file():
            parser.error(f"Install the .NET templates in {templates} (missing {name})")
    args.out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=args.out.resolve()) as temp:
        stage = Path(temp)
        stage_sources(stage)
        write_licenses(editor, stage)
        subprocess.run([editor, "--headless", "--path", stage / GAME, "--import"],
                       cwd=stage, check=True)
        linux = package(editor, stage, "Linux x64", "linux-x64", "ThreeFlames.x86_64")
        windows = package(editor, stage, "Windows x64", "win-x64", "ThreeFlames.exe")
        for archive in (linux, windows):
            destination = args.out / archive.name
            archive.replace(destination)
            print(destination, destination.stat().st_size, "bytes")


if __name__ == "__main__":
    main()
