"""Build only the workspace caption sample from source. GameRoot is read-only."""
import argparse
import hashlib
from pathlib import Path
import re
import subprocess
import tempfile


SOURCE = Path(__file__).resolve().parent
CAPTION = "KKS.CaptionDemo.dll"
DRIVER = "KKS.WorkspaceCaption.dll"
PACKAGE = "KksWorkspaceCaption"
RELEASE_SHA256 = "b0ece509f1d1cfd8fe82b6d5eec61368b309e792a3fcdc3f058c267653644c98"
MODULES = (
    "mscorlib", "netstandard", "System", "System.Core", "Assembly-CSharp",
    "UnityEngine", "UnityEngine.CoreModule", "UnityEngine.InputLegacyModule",
    "UnityEngine.UI", "UnityEngine.UIModule", "UnityEngine.TextRenderingModule",
)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def compiler():
    listing = subprocess.check_output(["dotnet", "--list-sdks"], text=True)
    candidates = []
    for version, root in re.findall(r"^(\d+\.\d+\.\d+) \[(.+)\]$", listing, re.M):
        csc = Path(root, version, "Roslyn", "bincore", "csc.dll")
        numbers = tuple(map(int, version.split(".")))
        if numbers[0] >= 6 and csc.is_file():
            candidates.append((numbers, csc))
    if not candidates:
        raise ValueError("Install a stable .NET SDK (6 or newer) with Roslyn.")
    return max(candidates)[1]


def pathmap(path):
    return str(path).replace("=", "==").replace(",", ",,")


def inventory(directory):
    return {p.relative_to(directory): digest(p) for p in directory.rglob("*") if p.is_file()}


def build(game_root, release):
    if release.name.lower() != "unityhotreload.dll" or digest(release) != RELEASE_SHA256:
        raise ValueError("Expected UnityHotReload.dll from the author's v1.0.1 release.")
    managed = game_root / "CharaStudio_Data" / "Managed"
    references = [managed / (name + ".dll") for name in MODULES]
    references.append(game_root / "BepInEx" / "core" / "BepInEx.dll")
    for path in [game_root / "CharaStudio.exe", *references]:
        if not path.is_file():
            raise ValueError(f"Missing Studio reference or entry: {path}")

    csc = compiler()
    out = SOURCE / "out"
    out.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="build-", dir=out) as scratch:
        work = Path(scratch)
        tree = work / "game-root"
        plugins = tree / "BepInEx" / "plugins" / PACKAGE
        plugins.mkdir(parents=True)
        cc = ["dotnet", str(csc), "/nologo", "/noconfig", "/nostdlib+", "/target:library",
              "/langversion:7.3", "/optimize+", "/deterministic+", "/warnaserror+",
              f"/pathmap:{pathmap(work)}=/_/build,{pathmap(SOURCE)}=/_/src"]
        pins = {"Release": RELEASE_SHA256}
        for kind, revision in (("A", 1), ("B", 2), ("C", 3), ("NoSymbols", 3)):
            dest = plugins if kind == "A" else tree / PACKAGE / kind
            dest.mkdir(parents=True, exist_ok=True)
            symbols = ["/debug-"] if kind == "NoSymbols" else ["/debug:portable", "/pdb:KKS.CaptionDemo.pdb"]
            subprocess.run([*cc, *symbols, f"/define:REVISION_{revision}", f'/r:"{references[0]}"',
                            f"/out:{CAPTION}", str(SOURCE / "Caption.cs")], cwd=dest, check=True)
            dll = dest / CAPTION
            pins[kind] = digest(dll)
            if kind in ("B", "C"):
                pins[kind + "Pdb"] = digest(dll.with_suffix(".pdb"))

        pin_source = work / "BuildHashes.cs"
        pin_source.write_text("internal static class BuildHashes {\n" + "".join(
            f'    internal const string {name} = "{value}";\n' for name, value in pins.items()
        ) + "}\n", encoding="ascii")
        # Roslyn parses an unquoted comma or equals sign as reference syntax.
        refs = [f'/r:"{p}"' for p in [*references, release, plugins / CAPTION]]
        subprocess.run([*cc, *refs, f"/out:{DRIVER}", str(SOURCE / "WorkspaceCaption.cs"),
                        str(pin_source)], cwd=plugins, check=True)

        result = out / "game-root"
        if result.exists():
            if inventory(result) != inventory(tree):
                raise ValueError("Existing out/game-root differs. Move it aside before rebuilding.")
        else:
            tree.rename(result)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-root", type=Path, required=True, help="Authorized KKS Studio with BepInEx 5")
    parser.add_argument("--hot-reload", type=Path, required=True, help="Official v1.0.1 UnityHotReload.dll")
    args = parser.parse_args()
    try:
        print(build(args.game_root.resolve(), args.hot_reload.resolve()))
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"Build failed: {error}\n")
