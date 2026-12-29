"""Verify the optional adapter's assets and bounded dependency groups."""
import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

adapter, core = map(pathlib.Path, sys.argv[1:3])
with zipfile.ZipFile(adapter) as archive:
    entries = set(archive.namelist())
    for tfm in ("netstandard2.0", "netcoreapp3.1", "net5.0", "net6.0", "net8.0", "net10.0"):
        for suffix in ("dll", "xml"):
            assert f"lib/{tfm}/Bing.Extensions.Swashbuckle.FluentValidation.{suffix}" in entries
    assert {"README.md", "LICENSE", "icon.png"} <= entries
    spec = ET.fromstring(archive.read(next(x for x in entries if x.endswith(".nuspec"))))
    groups = spec.findall(".//{*}dependencies/{*}group")
    assert len(groups) == 6
    for group in groups:
        dependencies = {x.attrib["id"]: x.attrib["version"] for x in group}
        assert "Bing.Extensions.Swashbuckle" in dependencies
        expected = "[11.12.0, 13.0.0)" if group.attrib["targetFramework"] in ("net8.0", "net10.0") else "[11.12.0, 12.0.0)"
        assert dependencies["FluentValidation"] == expected, dependencies
with zipfile.ZipFile(core) as archive:
    spec = ET.fromstring(archive.read(next(x for x in archive.namelist() if x.endswith(".nuspec"))))
    assert not any("FluentValidation" in x.attrib["id"] for x in spec.findall(".//{*}dependency"))
print("FV_PACKAGE_CONTENTS_PASS: six TFMs, XML, assets, bounded FV dependencies; core remains independent")
