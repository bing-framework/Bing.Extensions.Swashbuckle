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
                if ($mode -eq 'incomplete' -and $id.EndsWith('Aggregation') -and $ext -eq 'snupkg') { continue }
                Set-Content "$($args[-1])/$id.1.6.0-rc.1.$ext" "$id-$mode"
            }
        }
        nuget { Add-Content calls.txt push }
        default { throw 'Unexpected command' }
    }
}
$mode = $args[0]
& ./eng/pack-candidate.ps1 -Publish:($mode -eq 'publish')
""", encoding="utf-8")

    def invoke(self, mode):
        calls = self.root / "calls.txt"
        calls.write_text("")
        result = subprocess.run(["pwsh", "-NoProfile", "-File", "mock.ps1", mode],
                                cwd=self.root, capture_output=True)
        return result.returncode, calls.read_text().splitlines()

    def test_publish_reuses_existing_files(self):
        self.assertEqual(self.invoke("pack"), (0, ["pack"] * 5))
        self.assertEqual(self.invoke("publish"), (0, ["push"] * 5))

    def test_incomplete_repack_cannot_reuse_previous_symbols(self):
        self.assertEqual(self.invoke("pack")[0], 0)
        before = {p.name: p.read_bytes() for p in self.feed.iterdir()}
        self.assertNotEqual(self.invoke("incomplete")[0], 0)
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
