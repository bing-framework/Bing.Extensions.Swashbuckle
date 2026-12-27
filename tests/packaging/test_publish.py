import hashlib
import json
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path


class PublishTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "eng").mkdir()
        shutil.copy(Path(__file__).resolve().parents[2] / "eng/pack-candidate.ps1", self.root / "eng")
        self.feed = self.root / "artifacts/packages"
        self.feed.mkdir(parents=True)
        (self.root / "mock.ps1").write_text("""
function Read-Host { '1.6.0-rc.1' }
function dotnet {
    $global:LASTEXITCODE = 0
    switch ($args[0]) {
        msbuild { '1.6.0-rc.1' }
        pack {
            Add-Content calls.txt pack
            $id = [IO.Path]::GetFileNameWithoutExtension($args[1])
            foreach ($ext in 'nupkg','snupkg') {
                if ($id.EndsWith('.Assets') -and ($ext -eq 'snupkg' -or $mode -eq 'missingAsset')) { continue }
                if ($mode -eq 'incomplete' -and $id.EndsWith('Aggregation') -and $ext -eq 'snupkg') { continue }
                Set-Content "$($args[-1])/$id.1.6.0-rc.1.$ext" "$id-$mode"
            }
        }
        nuget { Add-Content calls.txt push }
        default { throw 'Unexpected command' }
    }
}
$mode = $args[0]
& ./eng/pack-candidate.ps1 -Publish:($mode -eq 'publish') -VerifyOnly:($mode -eq 'verify')
""", encoding="utf-8")

    def invoke(self, mode):
        calls = self.root / "calls.txt"
        calls.write_text("")
        result = subprocess.run(["pwsh", "-NoProfile", "-File", "mock.ps1", mode],
                                cwd=self.root, capture_output=True)
        return result.returncode, calls.read_text().splitlines()

    def test_publish_reuses_existing_files(self):
        self.assertEqual(self.invoke("pack"), (0, ["pack"] * 7))
        self.assertEqual(self.invoke("publish"), (0, ["push"] * 7))

    def test_manifest_matches_packages_and_can_be_verified_offline(self):
        self.assertEqual(self.invoke("pack")[0], 0)
        manifest = json.loads(next(self.feed.glob("candidate-*.json")).read_text())
        self.assertEqual(len(manifest), 12)
        for ui in ("Knife4j", "Scalar"):
            self.assertIn(f"Bing.Extensions.Swashbuckle.{ui}.Assets.1.6.0-rc.1.nupkg", manifest)
        for name, digest in manifest.items():
            self.assertEqual(hashlib.sha256((self.feed / name).read_bytes()).hexdigest().upper(), digest)
        self.assertEqual(self.invoke("verify"), (0, []))
        next(self.feed.glob("*.Assets.*.nupkg")).write_bytes(b"changed")
        for mode in ("verify", "publish"):
            code, calls = self.invoke(mode)
            self.assertNotEqual(code, 0)
            self.assertEqual(calls, [])

    def test_incomplete_repack_cannot_reuse_previous_symbols(self):
        self.assertEqual(self.invoke("pack")[0], 0)
        before = {p.name: p.read_bytes() for p in self.feed.iterdir()}
        for mode in ("incomplete", "missingAsset"):
            self.assertNotEqual(self.invoke(mode)[0], 0)
        self.assertEqual({p.name: p.read_bytes() for p in self.feed.iterdir()}, before)

    def test_package_changes_block_all_uploads(self):
        self.assertEqual(self.invoke("pack")[0], 0)
        for ext in ("nupkg", "snupkg"):
            package = next(self.feed.glob("*Aggregation*." + ext))
            original = package.read_bytes()
            package.write_bytes(b"changed")
            code, calls = self.invoke("publish")
            self.assertNotEqual(code, 0)
            self.assertEqual(calls, [])
            package.write_bytes(original)
