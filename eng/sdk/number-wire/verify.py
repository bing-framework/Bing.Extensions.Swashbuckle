#!/usr/bin/env python3
"""Verify original-number-wire SDK planning, real NSwag generation, codecs and HTTP.

Uses existing pinned tools only. Evidence directories are single-use so diagnostic
logs are never silently replaced by a later passing candidate.
"""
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
ALLOWED = ROOT / "artifacts/sdk-extension-20261204"
EVIDENCE_ROOTS = (ALLOWED, ROOT / "artifacts/continuation-20261203/sdk-number", ROOT / "artifacts/sdk-dotted-path-20261204")


def sha(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def name(path: Path) -> str:
    return path.relative_to(ROOT).as_posix() if path.is_relative_to(ROOT) else str(path)


def scope() -> list[Path]:
    folders = [ROOT / "eng/sdk/number-wire"] + [ROOT / ("tests/SdkNumber." + item) for item in ("Tools", "Fixture", "CSharp", "TypeScript", "Browser")]
    paths = [path for folder in folders for path in folder.rglob("*") if path.is_file()
             and not set(path.relative_to(folder).parts).intersection({"bin", "obj", "__pycache__"})]
    return sorted(paths + [ROOT / 'eng/sdk/exact-numbers/project.py', ROOT / 'tests/browser/number-wire.cjs',
                           ROOT / 'tests/browser/package-lock.json'])


def port() -> int:
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        return listener.getsockname()[1]


def serve(tfm: str, output: Path) -> tuple[subprocess.Popen, str, object]:
    base = f"http://127.0.0.1:{port()}"
    log = (output / f"fixture-{tfm}.log").open("w", encoding="utf-8")
    command = ["dotnet", str(ROOT / f"tests/SdkNumber.Fixture/bin/Release/{tfm}/SdkNumber.Fixture.dll"), "--urls", base]
    process = subprocess.Popen(command, cwd=ROOT, stdout=log, stderr=subprocess.STDOUT,
                               creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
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
    parser.add_argument("--artifacts", type=Path, default=ALLOWED / "final")
    parser.add_argument("--openapi", choices=("3.0", "3.1"), default="3.0", help="OpenAPI input fixture version")
    parser.add_argument("--stage", choices=("codec", "all"), default="all", help="codec runs L0/L1; all also runs real HTTP")
    parser.add_argument("--browser", nargs="*", choices=("chromium", "firefox", "webkit"),
                        help="Run browser consumers against both HTTP targets (default: chromium)")
    args = parser.parse_args()
    engines = [] if args.browser is None else list(dict.fromkeys(args.browser or ["chromium"]))
    output = args.artifacts.resolve()
    if not any(output.is_relative_to(allowed.resolve()) for allowed in EVIDENCE_ROOTS):
        parser.error("Evidence must stay under a declared SDK artifacts directory")
    if engines and args.stage != 'all':
        parser.error('--browser requires --stage all')
    if output.exists() and any(output.iterdir()):
        parser.error("Use a new empty evidence directory; existing diagnostic evidence is immutable")
    output.mkdir(parents=True, exist_ok=True)
    source = ROOT / "tests/SdkNumber.Fixture/numeric.openapi.json"
    mapping = ROOT / "tests/SdkNumber.Fixture/mapping.json"
    vectors = ROOT / "tests/SdkNumber.Tools/codec-vectors.json"
    manifest: dict = {"status": "RUNNING", "stage": args.stage, "browser": bool(engines), "engines": engines,
                      "contract": "original-number-wire-client-adapter",
                      "openapi": args.openapi, "mappingSha256Before": sha(mapping), "commands": [], "results": [],
                      "sourceHashes": {name(path): sha(path) for path in scope()},
                      "boundary": "Original OpenAPI and HTTP number tokens remain unchanged. Only the internal DTO generation view uses strings."}

    def run(command: list[str], log_name: str, timeout: int = 120) -> str:
        record = {"command": command, "cwd": str(ROOT), "log": log_name, "timeoutSeconds": timeout}
        manifest["commands"].append(record)
        start = time.monotonic()
        try:
            result = subprocess.run(command, cwd=ROOT, text=True, encoding="utf-8", errors="replace", stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
            record.update(exitCode=result.returncode, seconds=round(time.monotonic() - start, 3))
            (output / log_name).write_text(result.stdout, encoding="utf-8")
            record["logSha256"] = sha(output / log_name)
            if result.returncode:
                print("\n".join(line for line in result.stdout.splitlines() if not line.startswith("SDK_NUMBER_TYPESCRIPT_RESULT ")), file=sys.stderr)
                raise RuntimeError(f"Exit {result.returncode}: {' '.join(command)}; evidence: {output / log_name}")
            print(f"PASS {log_name}", flush=True)
            return result.stdout
        except subprocess.TimeoutExpired as error:
            content = error.stdout or b""
            (output / log_name).write_bytes(content if isinstance(content, bytes) else content.encode("utf-8"))
            record.update(exitCode=None, status="TIMEOUT", seconds=round(time.monotonic() - start, 3))
            raise

    def ts_result(stdout: str, path: Path) -> dict:
        line = next(line for line in stdout.splitlines() if line.startswith("SDK_NUMBER_TYPESCRIPT_RESULT "))
        value = json.loads(line.split(" ", 1)[1])
        path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        if value["status"] != "PASS":
            raise RuntimeError("TypeScript consumer failed: " + str(path))
        return value

    try:
        if args.openapi == "3.1":
            source = output / "numeric-3.1.openapi.json"
            run([sys.executable, "tests/SdkNumber.Tools/fixture31.py", str(source)], "fixture31.log")
        manifest["sourceSha256Before"] = sha(source)
        tool_log = run([sys.executable, "-m", "unittest", "discover", "-s", "tests/SdkNumber.Tools", "-p", "test_*.py", "-v"], "tool-tests.log")
        manifest["toolTests"] = next(line.strip() for line in tool_log.splitlines() if line.startswith("Ran "))
        run(["pwsh", "-NoProfile", "-File", str(ROOT / "eng/sdk/number-wire/generate.ps1"),
             "-ArtifactDirectory", str(output), "-InputDocument", str(source)], "generation.log")
        generated = output / "generated"
        plan = output / "number-plan.json"
        if json.loads(plan.read_bytes())["sourceSha256"] != manifest["sourceSha256Before"]:
            raise RuntimeError("Generated plan does not match the selected OpenAPI input")
        run(["dotnet", "build", "tests/SdkNumber.CSharp/SdkNumber.CSharp.csproj", "-c", "Release", "--nologo", "-v", "minimal", "-p:GeneratedNumberSdk=" + str(generated / "Client.cs")], "csharp-build.log")
        if args.stage == "all":
            run(["dotnet", "build", "tests/SdkNumber.Fixture/SdkNumber.Fixture.csproj", "-c", "Release", "--nologo", "-v", "minimal"], "fixture-build.log")
        consumer = output / "consumer"; consumer.mkdir()
        runtime = output / "runtime"; runtime.mkdir()
        program = (ROOT / "tests/SdkNumber.TypeScript/Program.ts").read_text(encoding="utf-8")
        (consumer / "Program.ts").write_text(program.replace('"__GENERATED_CLIENT__"', '"../generated/Client"').replace('"__NUMBER_WIRE__"', '"../runtime/numberWire"'), encoding="utf-8")
        (runtime / "numberWire.ts").write_bytes((ROOT / "eng/sdk/number-wire/typescript/numberWire.ts").read_bytes())
        config = {"compilerOptions": {"target": "ES2022", "module": "CommonJS", "lib": ["ES2022", "DOM"], "types": [], "strict": True, "noEmitOnError": True, "rootDir": str(output), "outDir": str(output / "compiled")},
                  "files": [str(consumer / "Program.ts"), str(generated / "Client.ts"), str(runtime / "numberWire.ts")]}
        (output / "tsconfig.json").write_text(json.dumps(config, indent=2) + "\n", encoding="utf-8")
        tsc = next((ROOT / candidate for candidate in ("eng/contract/node_modules/typescript/lib/tsc.js", "tests/SdkConsumer.TypeScript/node_modules/typescript/lib/tsc.js") if (ROOT / candidate).is_file()), None)
        if tsc is None or json.loads((tsc.parents[1] / "package.json").read_bytes())["version"] != "5.9.3":
            raise RuntimeError("Existing TypeScript 5.9.3 in eng/contract or tests/SdkConsumer.TypeScript is required; dependencies are never installed/upgraded")
        run(["node", str(tsc), "--project", str(output / "tsconfig.json")], "typescript-build.log")
        browser_files = []
        if engines:
            browser_source = output / 'browser'; browser_source.mkdir()
            (browser_source / 'Program.ts').write_bytes((ROOT / 'tests/SdkNumber.Browser/Program.ts').read_bytes())
            browser_config = {'compilerOptions': {**config['compilerOptions'], 'module': 'ES2022', 'outDir': str(output / 'browser-compiled')},
                              'files': [str(browser_source / 'Program.ts'), str(generated / 'Client.ts'), str(runtime / 'numberWire.ts')]}
            (output / 'tsconfig.browser.json').write_text(json.dumps(browser_config, indent=2) + '\n', encoding='utf-8')
            run(['node', str(tsc), '--project', str(output / 'tsconfig.browser.json')], 'browser-build.log')
            browser_files = [output / 'browser-compiled' / part for part in ('browser/Program.js', 'generated/Client.js', 'runtime/numberWire.js')]
        ts = output / "compiled/consumer/Program.js"
        for tfm in ("net6.0", "net10.0"):
            report = output / f"csharp-codec-{tfm}.json"
            dll = ROOT / f"tests/SdkNumber.CSharp/bin/Release/{tfm}/SdkNumber.CSharp.dll"
            run(["dotnet", str(dll), "--codec", str(report), str(plan), str(vectors)], f"csharp-codec-{tfm}.log", 60)
            result = json.loads(report.read_bytes())
            if result["status"] != "PASS": raise RuntimeError("C# codec failed")
            manifest["results"].append({"mode": "codec", "tfm": tfm, "csharpPassed": result["passed"]})
        typescript = ts_result(run(["node", str(ts), "--codec", str(plan), str(vectors)], "typescript-codec.log", 60), output / "typescript-codec.json")
        manifest["results"].append({"mode": "codec", "runtime": "node", "typescriptPassed": typescript["passed"]})
        if args.stage == "all":
            for tfm in ("net6.0", "net10.0"):
                process, base, server_log = serve(tfm, output)
                manifest.setdefault("fixtures", []).append({"tfm": tfm, "baseUrl": base, "pid": process.pid, "log": Path(server_log.name).name})
                try:
                    report = output / f"csharp-http-{tfm}.json"
                    dll = ROOT / f"tests/SdkNumber.CSharp/bin/Release/{tfm}/SdkNumber.CSharp.dll"
                    run(["dotnet", str(dll), base + "/", str(report), str(plan), str(vectors)], f"csharp-http-{tfm}.log", 60)
                    csharp = json.loads(report.read_bytes())
                    typescript = ts_result(run(["node", str(ts), base, str(plan), str(vectors)], f"typescript-http-{tfm}.log", 60), output / f"typescript-http-{tfm}.json")
                    if csharp["status"] != "PASS": raise RuntimeError("C# HTTP consumer failed")
                    manifest["results"].append({"mode": "http", "fixtureTfm": tfm, "csharpPassed": csharp["passed"], "typescriptPassed": typescript["passed"]})
                    for engine in engines:
                        stem = f'browser-{tfm}' + ('' if engine == 'chromium' else '-' + engine)
                        run(['node', 'tests/browser/number-wire.cjs', base, tfm, str(output), engine], stem + '.log', 90)
                        browser_report = output / (stem + '.json')
                        browser = json.loads(browser_report.read_bytes())
                        if browser['status'] != 'PASS' or browser['engine'] != engine:
                            raise RuntimeError(f'{engine} consumer failed')
                        manifest['results'].append({'mode': 'browser', 'fixtureTfm': tfm, 'engine': engine,
                                                    'typescriptPassed': browser['passed'], 'browser': browser['browser']})
                        browser_files.append(browser_report)
                finally:
                    process.terminate()
                    try: process.wait(timeout=10)
                    except subprocess.TimeoutExpired:
                        process.kill(); process.wait(timeout=10)
                    server_log.close()
                    manifest["fixtures"][-1]["terminated"] = process.poll() is not None
        current = {name(path): sha(path) for path in scope()}
        if current != manifest["sourceHashes"] or sha(source) != manifest["sourceSha256Before"] or sha(mapping) != manifest["mappingSha256Before"]:
            raise RuntimeError("Candidate/source identity changed while verification was running; evidence is not final")
        evidence = [source, mapping, vectors, generated / "Client.cs", generated / "Client.ts", plan, output / "internal-dto.openapi.json", output / "projection.json", tsc, ROOT / "artifacts/tools/nswag/nswag.exe", ts, output / "compiled/runtime/numberWire.js"] + browser_files
        for tfm in ("net6.0", "net10.0"):
            evidence.append(ROOT / f"tests/SdkNumber.CSharp/bin/Release/{tfm}/SdkNumber.CSharp.dll")
            if args.stage == "all": evidence.append(ROOT / f"tests/SdkNumber.Fixture/bin/Release/{tfm}/SdkNumber.Fixture.dll")
        manifest["artifactHashes"] = {name(path): sha(path) for path in evidence}
        manifest["tools"] = {"python": sys.version, "node": run(["node", "--version"], "node-version.log").strip(), "dotnet": run(["dotnet", "--info"], "dotnet-info.log"), "nswag": "14.7.1", "typescript": "5.9.3"}
        manifest.update(status="PASS", sourceSha256After=sha(source), mappingSha256After=sha(mapping))
    except (OSError, ValueError, RuntimeError, StopIteration, subprocess.SubprocessError) as error:
        manifest.update(status="FAIL", error=str(error))
        print(str(error), file=sys.stderr)
    finally:
        (output / "verification.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"SDK_NUMBER_{manifest['status']} {output / 'verification.json'}", flush=True)
    return 0 if manifest["status"] == "PASS" else 1


if __name__ == "__main__":
    sys.exit(main())
