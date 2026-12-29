"""Verify the packaged assets and Swashbuckle dependency groups for each target."""
import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

package = pathlib.Path(sys.argv[1])
frameworks = {
    "netstandard2.0": ("7.3.2", None),
    "netcoreapp3.1": ("7.3.2", None),
    "net5.0": ("7.3.2", None),
    "net6.0": ("7.3.2", None),
    "net8.0": ("8.1.4", "10.3.1"),
    "net9.0": ("8.1.4", "10.3.1"),
    "net10.0": ("8.1.4", "11.0.1"),
}
with zipfile.ZipFile(package) as archive:
    entries = set(archive.namelist())
    spec = ET.fromstring(archive.read("Bing.Extensions.Swashbuckle.nuspec"))
    groups = {
        group.attrib["targetFramework"].lower().lstrip("."): {
            dep.attrib["id"]: dep.attrib["version"] for dep in group
        }
        for group in spec.findall(".//{*}dependencies/{*}group")
    }
    for framework, expected in frameworks.items():
        for suffix in ("dll", "xml"):
            name = f"lib/{framework}/Bing.Extensions.Swashbuckle.{suffix}"
            if name not in entries:
                sys.exit(f"Missing {name} in {package}")
        deps = groups.get(framework, {})
        actual = (deps.get("Swashbuckle.AspNetCore"), deps.get("Swashbuckle.AspNetCore.SwaggerUI"))
        if actual != expected:
            sys.exit(f"{framework}: expected Swashbuckle/UI {expected}, got {actual}")
    if "README.md" not in entries:
        sys.exit("Package README is missing")
print(f"PACKAGE_CONTENTS_PASS: {package}; {len(frameworks)} TFMs with XML and dependency groups")
