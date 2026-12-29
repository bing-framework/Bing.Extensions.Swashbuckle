"""Verify the packaged assets and Swashbuckle dependency groups for each target."""
import json
import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

package = pathlib.Path(sys.argv[1])
versions = json.loads(pathlib.Path(__file__).with_name("swashbuckle-versions.json").read_bytes())
frameworks = versions["frameworks"]
with zipfile.ZipFile(package) as archive:
    entries = set(archive.namelist())
    spec = ET.fromstring(archive.read("Bing.Extensions.Swashbuckle.nuspec"))
    groups = {
        group.attrib["targetFramework"].lower().lstrip("."): {
            dep.attrib["id"]: dep.attrib["version"] for dep in group
        }
        for group in spec.findall(".//{*}dependencies/{*}group")
    }
    for framework, row in frameworks.items():
        for suffix in ("dll", "xml"):
            name = f"lib/{framework}/Bing.Extensions.Swashbuckle.{suffix}"
            if name not in entries:
                sys.exit(f"Missing {name} in {package}")
        deps = groups.get(framework, {})
        expected = (row["generator"], row["ui"], versions["openApi"])
        actual = (deps.get("Swashbuckle.AspNetCore"), deps.get("Swashbuckle.AspNetCore.SwaggerUI"),
                  deps.get("Microsoft.OpenApi.Readers"))
        if actual != expected:
            sys.exit(f"{framework}: expected Swashbuckle/UI/Readers {expected}, got {actual}")
    if "README.md" not in entries:
        sys.exit("Package README is missing")
print(f"PACKAGE_CONTENTS_PASS: {package}; {len(frameworks)} TFMs with XML and dependency groups")
