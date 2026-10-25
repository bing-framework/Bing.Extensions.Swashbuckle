"""Check that the packed library contains every supported TFM, XML docs and README."""
import pathlib
import sys
import zipfile

package = pathlib.Path(sys.argv[1])
frameworks = ("netstandard2.0", "netcoreapp3.1", "net5.0", "net6.0", "net10.0")
with zipfile.ZipFile(package) as archive:
    entries = set(archive.namelist())
    for framework in frameworks:
        for suffix in ("dll", "xml"):
            name = f"lib/{framework}/Bing.Extensions.Swashbuckle.{suffix}"
            if name not in entries:
                sys.exit(f"Missing {name} in {package}")
    if "README.md" not in entries:
        sys.exit("Package README is missing")
print(f"PACKAGE_CONTENTS_PASS: {package}; five TFMs with XML documentation")
