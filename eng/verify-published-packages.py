"""Restore all seven packages from nuget.org and run the existing .NET 10 consumers."""
import argparse
import hashlib
import json
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile
from collections import Counter
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
FEED = ROOT / "artifacts/packages"
PUBLIC = "https://api.nuget.org/v3/index.json"
PROJECTS = ("OptionalModules.PackageConsumer", "FluentValidation.PackageConsumer")


def verify_dependencies(target):
    versions = json.loads(Path(__file__).with_name("swashbuckle-versions.json").read_bytes())
    row = versions["frameworks"]["net10.0"]
    expected = {
        "Swashbuckle.AspNetCore": row["generator"],
        "Swashbuckle.AspNetCore.Swagger": row["generator"],
        "Swashbuckle.AspNetCore.SwaggerGen": row["generator"],
        "Swashbuckle.AspNetCore.SwaggerUI": row["ui"],
        "Microsoft.OpenApi": versions["openApi"],
        "Microsoft.OpenApi.Readers": versions["openApi"],
    }
    for package, version in expected.items():
        if f"{package}/{version}" not in target:
            raise ValueError(f"net10.0 missing {package}/{version}")
    return expected


def verify_package(candidate, installed, source):
    if candidate.name.lower() != installed.name.lower():
        raise ValueError(f"Unexpected package version: {installed.name}, expected {candidate.name}")
    metadata = json.loads(installed.with_name(".nupkg.metadata").read_bytes())
    if metadata["source"] != source:
        raise ValueError(f"Unexpected source for {candidate.name}: {metadata['source']}")
    # 仓库签名单独交给 NuGet 验证，包内的其他文件必须与验收包逐项相同。
    with zipfile.ZipFile(candidate) as expected, zipfile.ZipFile(installed) as actual:
        left, right = Counter(expected.namelist()), Counter(actual.namelist())
        for name in (left.keys() | right.keys()) - {".signature.p7s"}:
            if left[name] != 1 or right[name] != 1 or expected.read(name) != actual.read(name):
                raise ValueError(f"Package content mismatch: {candidate.name} / {name}")


def verify_ui_output(candidate, output):
    with zipfile.ZipFile(candidate) as archive:
        for entry in archive.infolist():
            if entry.filename.startswith("tools/BingUI/") and not entry.is_dir():
                file = output / entry.filename.removeprefix("tools/")
                if not file.is_file() or file.read_bytes() != archive.read(entry):
                    raise ValueError(f"Missing or changed UI file: {file}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rehearse", action="store_true", help="Use the local candidate feed only for Bing packages")
    args = parser.parse_args()
    subprocess.run(["pwsh", "-NoProfile", "-File", "eng/pack-candidate.ps1", "-VerifyOnly"], cwd=ROOT, check=True)
    version = subprocess.check_output(["dotnet", "msbuild", "src/Bing.Extensions.Swashbuckle",
                                       "-getProperty:PackageVersion", "-nologo"], cwd=ROOT, text=True).strip()
    manifest = json.loads((FEED / f"candidate-{version}.json").read_bytes())
    run = Path(tempfile.mkdtemp(prefix="consumption-", dir=ROOT / "artifacts"))
    source = str(FEED) if args.rehearse else PUBLIC
    print(f"Checking {version} from {source} in {run}", flush=True)
    config = ET.parse(ROOT / "tests" / PROJECTS[0] / "NuGet.Config")
    if args.rehearse:
        config.find(".//add[@key='local-candidate']").set("value", source)
    else:
        for section in ("packageSources", "packageSourceMapping"):
            node = config.find(section)
            node.remove(node.find("*[@key='local-candidate']"))
    config.write(run / "NuGet.Config", encoding="utf-8")
    shutil.copy(ROOT / "version.props", run)
    props = ["-p:TargetFrameworks=net10.0", f"-p:TestPackageVersion=[{version}]", "-p:TestUIAssets=true"]
    cache = run / "packages"
    resolved = {}
    dependencies = {}
    for name in PROJECTS:
        project = run / "tests" / name
        project.mkdir(parents=True)
        for file in (ROOT / "tests" / name).iterdir():
            if file.suffix in {".cs", ".csproj", ".js"}:
                shutil.copy(file, project)
        subprocess.run(["dotnet", "restore", project, "--configfile", run / "NuGet.Config",
                        "--packages", cache, "--no-http-cache", *props], cwd=run, check=True)
        assets = json.loads((project / "obj/project.assets.json").read_bytes())
        dependencies[name] = verify_dependencies(assets["targets"]["net10.0"])
        for key, item in assets["libraries"].items():
            if key.startswith("Bing.Extensions.Swashbuckle/") or key.startswith("Bing.Extensions.Swashbuckle."):
                package, actual_version = key.split("/")
                resolved[package] = cache / item["path"] / f"{package}.{actual_version}.nupkg".lower()

    packages = []
    for file in manifest:
        if not file.endswith(".nupkg"):
            continue
        package = file.removesuffix(f".{version}.nupkg")
        if package not in resolved:
            raise ValueError(f"Package not restored: {package}")
        verify_package(FEED / file, resolved[package], source)
        info = {"id": package, "sha256": hashlib.sha256(resolved[package].read_bytes()).hexdigest()}
        if not package.endswith(".Assets"):
            with zipfile.ZipFile(FEED / file) as z:
                info["assemblySha256"] = hashlib.sha256(z.read(f"lib/net10.0/{package}.dll")).hexdigest()
        packages.append(info)
    if not args.rehearse:
        subprocess.run(["dotnet", "nuget", "verify", *resolved.values(), "--all"], cwd=run, check=True)
    report = {"version": version, "source": source, "packages": packages, "dependencies": dependencies,
              "commit": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()}
    (run / "packages.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    for name in PROJECTS:
        project = run / "tests" / name
        subprocess.run(["dotnet", "build", project, "-c", "Release", "--no-restore", *props], cwd=run, check=True)
        output = project / "bin/Release/net10.0"
        command = ["dotnet", output / f"{name}.dll"]
        if name == PROJECTS[0]:
            for file in manifest:
                if file.endswith(f".Assets.{version}.nupkg"):
                    verify_ui_output(FEED / file, output)
            command += ["--report", run / "consumer-result.json", "--candidate-manifest", run / "packages.json"]
        subprocess.run(command, cwd=run, check=True, timeout=60)
    report["status"] = "REHEARSAL_PASS" if args.rehearse else "PUBLISHED_PASS"
    (run / "result.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"{report['status']} version={version} packages={len(packages)} evidence={run}")


if __name__ == "__main__":
    try:
        main()
    except (subprocess.CalledProcessError, subprocess.TimeoutExpired, OSError, ValueError) as error:
        raise SystemExit(f"Package verification failed: {error}") from error
