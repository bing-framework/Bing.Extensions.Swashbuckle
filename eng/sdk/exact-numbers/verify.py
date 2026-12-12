#!/usr/bin/env python3
"""Run the isolated exact string contract projection, code generation and real HTTP matrix."""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request


ROOT = Path(__file__).resolve().parents[3]
DEFAULT = ROOT / "artifacts/followup-20261203/sdk-precision"


def sha(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def run(command: list[str], log: Path, timeout: int = 120) -> str:
    result = subprocess.run(command, cwd=ROOT, text=True, encoding="utf-8", errors="replace",
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
    log.write_text(result.stdout, encoding="utf-8")
    if result.returncode:
        print(result.stdout, file=sys.stderr)
        raise RuntimeError(f"Exit {result.returncode}: {' '.join(command)}; evidence: {log}")
    print(f"PASS {log.name}", flush=True)
    return result.stdout


def port() -> int:
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        return listener.getsockname()[1]


def serve(tfm: str, output: Path) -> tuple[subprocess.Popen, str, object]:
    base = f"http://127.0.0.1:{port()}"
    log = (output / f"fixture-{tfm}.log").open("w", encoding="utf-8")
    dll = ROOT / f"tests/SdkPrecision.Fixture/bin/Release/{tfm}/SdkPrecision.Fixture.dll"
    process = subprocess.Popen(["dotnet", str(dll), "--urls", base], cwd=ROOT, stdout=log,
                               stderr=subprocess.STDOUT, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    deadline = time.monotonic() + 20
    try:
        while time.monotonic() < deadline:
            if process.poll() is not None:
                raise RuntimeError(f"{tfm} fixture exited before readiness; see {log.name}")
            try:
                with urllib.request.urlopen(base + "/health", timeout=1) as response:
                    if response.status == 200:
                        return process, base, log
            except (OSError, urllib.error.URLError):
                time.sleep(0.1)
        raise RuntimeError(f"{tfm} fixture readiness timed out; see {log.name}")
    except BaseException:
        process.terminate()
        process.wait(timeout=10)
        log.close()
        raise


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--artifacts", type=Path, default=DEFAULT)
    args = parser.parse_args()
    output = args.artifacts.resolve()
    if output == ROOT or ROOT in output.parents and not output.is_relative_to(ROOT / "artifacts/followup-20261203"):
        parser.error("Use a new evidence directory under artifacts/followup-20261203, or an external directory")
    output.mkdir(parents=True, exist_ok=True)
    source = ROOT / "tests/SdkPrecision.Fixture/numeric.openapi.json"
    original_sha = sha(source)
    manifest = {"status": "RUNNING", "sourceSha256Before": original_sha, "results": [],
                "boundary": "Isolated new string wire fixture; no production protocol or existing SDK template is changed."}
    try:
        run([sys.executable, "-m", "unittest", "discover", "-s", "tests/SdkPrecision.Tools", "-p", "test_projection.py", "-v"], output / "tool-tests.log")
        run(["pwsh", "-NoProfile", "-File", str(ROOT / "eng/sdk/exact-numbers/generate.ps1"), "-ArtifactDirectory", str(output)], output / "generation.log")
        generated = output / "generated"
        run(["dotnet", "build", "tests/SdkPrecision.Fixture/SdkPrecision.Fixture.csproj", "-c", "Release", "--nologo", "-v", "minimal"], output / "fixture-build.log")
        run(["dotnet", "build", "tests/SdkPrecision.CSharp/SdkPrecision.CSharp.csproj", "-c", "Release", "--nologo", "-v", "minimal", "-p:GeneratedPrecisionSdk=" + str(generated / "Client.cs")], output / "csharp-build.log")
        consumer = output / "consumer"
        consumer.mkdir(exist_ok=True)
        program = (ROOT / "tests/SdkPrecision.TypeScript/Program.ts").read_text(encoding="utf-8")
        (consumer / "Program.ts").write_text(program.replace('"__GENERATED_CLIENT__"', '"../generated/Client"'), encoding="utf-8")
        config = {"compilerOptions": {"target": "ES2022", "module": "CommonJS", "lib": ["ES2022", "DOM"],
                                      "types": [], "strict": True, "noEmitOnError": True,
                                      "rootDir": str(output), "outDir": str(output / "compiled")},
                  "files": [str(consumer / "Program.ts"), str(generated / "Client.ts")]}
        (output / "tsconfig.json").write_text(json.dumps(config, indent=2) + "\n", encoding="utf-8")
        tsc = next((ROOT / candidate for candidate in (
            "eng/contract/node_modules/typescript/lib/tsc.js",
            "tests/SdkConsumer.TypeScript/node_modules/typescript/lib/tsc.js"
        ) if (ROOT / candidate).is_file()), None)
        if tsc is None:
            raise RuntimeError("An existing TypeScript compiler in eng/contract or tests/SdkConsumer.TypeScript is required; this harness never installs dependencies")
        run(["node", str(tsc), "--project", str(output / "tsconfig.json")], output / "typescript-build.log")
        for tfm in ("net6.0", "net10.0"):
            process, base, server_log = serve(tfm, output)
            try:
                csharp_report = output / f"csharp-http-{tfm}.json"
                run(["dotnet", str(ROOT / f"tests/SdkPrecision.CSharp/bin/Release/{tfm}/SdkPrecision.CSharp.dll"), base + "/", str(csharp_report)], output / f"csharp-http-{tfm}.log", timeout=60)
                csharp = json.loads(csharp_report.read_bytes())
                stdout = run(["node", str(output / "compiled/consumer/Program.js"), base], output / f"typescript-http-{tfm}.log", timeout=60)
                line = next(line for line in stdout.splitlines() if line.startswith("SDK_PRECISION_TYPESCRIPT_RESULT "))
                typescript = json.loads(line.split(" ", 1)[1])
                (output / f"typescript-http-{tfm}.json").write_text(json.dumps(typescript, indent=2) + "\n", encoding="utf-8")
                if csharp["status"] != "PASS" or typescript["status"] != "PASS":
                    raise RuntimeError(f"HTTP consumers failed for {tfm}")
                manifest["results"].append({"fixtureTfm": tfm, "csharpPassed": csharp["passed"], "typescriptPassed": typescript["passed"]})
            finally:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=10)
                server_log.close()
        if sha(source) != original_sha:
            raise RuntimeError("Original numeric source changed during verification")
        manifest.update(status="PASS", sourceSha256After=sha(source))
        scope_paths = [path for folder in (ROOT / "eng/sdk/exact-numbers", ROOT / "tests/SdkPrecision.Tools",
                                          ROOT / "tests/SdkPrecision.Fixture", ROOT / "tests/SdkPrecision.CSharp", ROOT / "tests/SdkPrecision.TypeScript")
                       for path in folder.rglob("*") if path.is_file() and not set(path.relative_to(folder).parts).intersection({"bin", "obj", "__pycache__"})]
        evidence_paths = [source, generated / "Client.cs", generated / "Client.ts", output / "strings.openapi.json", tsc,
                          ROOT / "artifacts/tools/nswag/nswag.exe"]
        for tfm in ("net6.0", "net10.0"):
            evidence_paths += [ROOT / f"tests/SdkPrecision.Fixture/bin/Release/{tfm}/SdkPrecision.Fixture.dll",
                               ROOT / f"tests/SdkPrecision.CSharp/bin/Release/{tfm}/SdkPrecision.CSharp.dll"]
        def name(path: Path) -> str:
            return path.relative_to(ROOT).as_posix() if path.is_relative_to(ROOT) else str(path)
        manifest["sourceHashes"] = {name(path): sha(path) for path in sorted(set(scope_paths))}
        manifest["artifactHashes"] = {name(path): sha(path) for path in evidence_paths}
        manifest["tools"] = {
            "python": sys.version, "node": run(["node", "--version"], output / "node-version.log").strip(),
            "nswag": "14.7.1", "typescript": json.loads((tsc.parents[1] / "package.json").read_bytes())["version"]
        }
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
        manifest.update(status="FAIL", error=str(error))
        print(str(error), file=sys.stderr)
    finally:
        (output / "verification.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"SDK_PRECISION_{manifest['status']} {output / 'verification.json'}", flush=True)
    return 0 if manifest["status"] == "PASS" else 1


if __name__ == "__main__":
    sys.exit(main())
