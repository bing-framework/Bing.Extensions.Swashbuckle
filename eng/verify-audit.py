"""Run the real NuGet audit and fail on High/Critical findings or audit errors."""
import json
import pathlib
import subprocess
import sys

project = sys.argv[1]
output = pathlib.Path(sys.argv[2])
result = subprocess.run(["dotnet", "list", project, "package", "--vulnerable", "--include-transitive", "--format", "json", "--no-restore"], capture_output=True, text=True, encoding="utf-8")
output.parent.mkdir(parents=True, exist_ok=True)
output.write_text(result.stdout, encoding="utf-8")
if result.returncode:
    sys.exit(result.stderr or result.stdout)
data = json.loads(result.stdout)
if data.get("problems"):
    sys.exit(str(data["problems"]))
if not data.get("projects"):
    sys.exit(f"NuGet audit returned no projects for {project}")
findings = []
for item in data["projects"]:
    for framework in item.get("frameworks", []):
        for package in framework.get("topLevelPackages", []) + framework.get("transitivePackages", []):
            for vulnerability in package.get("vulnerabilities", []):
                if vulnerability["severity"].lower() in ("high", "critical"):
                    findings.append(f"{framework['framework']}: {package['id']} {package['resolvedVersion']}: {vulnerability}")
if findings:
    sys.exit("\n".join(findings))
print(f"AUDIT_PASS: {project}; High/Critical=0; evidence={output}")
