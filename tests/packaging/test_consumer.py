import json
from pathlib import Path
import subprocess
import tempfile
import unittest


VERIFY = Path(__file__).resolve().parents[2] / "eng/verify-consumer-packages.ps1"


class ConsumerTests(unittest.TestCase):
    def test_cache_and_resolved_dependencies_must_match_candidate(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            name = "Bing.Extensions.Swashbuckle"
            (root / (name + ".1.0.0.nupkg")).write_bytes(b"candidate")
            cache = root / name.lower() / "1.0.0"
            cache.mkdir(parents=True)
            installed = cache / (name.lower() + ".1.0.0.nupkg")
            installed.write_bytes(b"candidate")
            packages = {name + "/1.0.0": {"compile": {"lib/net8.0/" + name + ".dll": {}}}}
            for suffix in ("", ".Swagger", ".SwaggerGen"):
                packages["Swashbuckle.AspNetCore" + suffix + "/8.1.4"] = {}
            packages["Swashbuckle.AspNetCore.SwaggerUI/10.3.1"] = {}
            for suffix in ("", ".Readers"):
                packages["Microsoft.OpenApi" + suffix + "/1.6.30"] = {}

            def check():
                (root / "assets.json").write_text(json.dumps({
                    "targets": {"net8.0": packages}, "packageFolders": {str(root): {}}
                }))
                return subprocess.run(["pwsh", "-NoProfile", "-File", str(VERIFY),
                                       "-AssetsFile", "assets.json", "-Framework", "net8.0",
                                       "-PackageDirectory", ".", "-PackageVersion", "1.0.0"],
                                      cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)

            result = check()
            self.assertEqual(result.returncode, 0, result.stdout)
            installed.write_bytes(b"stale")
            self.assertIn(b"SHA256 mismatch", check().stdout)
            installed.write_bytes(b"candidate")
            del packages["Swashbuckle.AspNetCore.SwaggerGen/8.1.4"]
            self.assertIn(b"SwaggerGen/8.1.4", check().stdout)
