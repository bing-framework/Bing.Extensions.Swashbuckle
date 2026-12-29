import hashlib
import json
import shutil
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path


class PublishTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "eng").mkdir()
        shutil.copy(Path(__file__).resolve().parents[2] / "eng/pack-candidate.ps1", self.root / "eng")
        for project in (Path(__file__).resolve().parents[2] / "src").glob("*/*.csproj"):
            folder = self.root / "src" / project.stem
            folder.mkdir(parents=True)
            shutil.copy(project, folder)
        self.feed = self.root / "artifacts/packages"
        self.feed.mkdir(parents=True)
        (self.root / "mock.ps1").write_text("""
function Read-Host { '1.6.0-rc.1' }
function git {
    $global:LASTEXITCODE = 0
    if ($args -contains 'rev-parse') { Get-Content head.txt }
    if ($args -contains 'status' -and $mode -eq 'dirty') { ' M src/changed.cs' }
}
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
                $commit = Get-Content head.txt
                if ($mode -eq 'staleAsset' -and $id.EndsWith('.Assets')) { $commit = 'b' * 40 }
                if ($mode -eq 'staleSymbols' -and $ext -eq 'snupkg') { $commit = 'b' * 40 }
                $zip = [IO.Compression.ZipFile]::Open("$($args[-1])/$id.1.6.0-rc.1.$ext", 'Create')
                $writer = [IO.StreamWriter]::new($zip.CreateEntry("$id.nuspec").Open())
                $writer.Write("<package><metadata><id>$id</id><version>1.6.0-rc.1</version><repository commit='$commit'/></metadata></package>")
                $writer.Dispose()
                $props = ([xml](Get-Content -Raw $args[1])).Project.PropertyGroup
                if ($id.EndsWith('.Assets')) {
                    $folder = "tools/BingUI/$($props.AssetFolder)"
                    $files = @("buildTransitive/$id.targets", "$folder/LICENSE.txt", "$folder/$($props.AssetName)")
                    if ($props.AssetFolder -eq 'Scalar') { $files += "$folder/THIRD_PARTY_NOTICES" }
                } else {
                    $files = foreach ($tfm in ($props.TargetFrameworks -split ';')) {
                        if ($ext -eq 'snupkg') { "lib/$tfm/$id.pdb" }
                        else { "lib/$tfm/$id.dll"; "lib/$tfm/$id.xml" }
                    }
                }
                foreach ($file in $files) {
                    if ($mode -eq 'missingDll' -and $file -like 'lib/net8.0/*.Knife4j.dll') { continue }
                    $stream = $zip.CreateEntry($file).Open()
                    $stream.WriteByte(1)
                    $stream.Dispose()
                }
                $zip.Dispose()
            }
        }
        nuget { Add-Content calls.txt push }
        default { throw 'Unexpected command' }
    }
}
$mode = $args[0]
& ./eng/pack-candidate.ps1 -Publish:($mode -eq 'publish') -VerifyOnly:($mode -eq 'verify')
""", encoding="utf-8")
        (self.root / "head.txt").write_text("a" * 40)

    def invoke(self, mode):
        calls = self.root / "calls.txt"
        calls.write_text("")
        result = subprocess.run(["pwsh", "-NoProfile", "-File", "mock.ps1", mode],
                                cwd=self.root, capture_output=True)
        return result.returncode, calls.read_text().splitlines()

    def test_dirty_checkout_stops_before_packing(self):
        code, calls = self.invoke("dirty")
        self.assertNotEqual(code, 0)
        self.assertEqual(calls, [])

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

    def test_matching_hashes_from_another_commit_block_verify_and_publish(self):
        self.assertEqual(self.invoke("pack")[0], 0)
        (self.root / "head.txt").write_text("b" * 40)
        for mode in ("verify", "publish"):
            code, calls = self.invoke(mode)
            self.assertNotEqual(code, 0)
            self.assertEqual(calls, [])

    def test_incomplete_repack_cannot_reuse_previous_symbols(self):
        self.assertEqual(self.invoke("pack")[0], 0)
        before = {p.name: p.read_bytes() for p in self.feed.iterdir()}
        for mode in ("incomplete", "missingDll", "missingAsset", "staleAsset", "staleSymbols"):
            with self.subTest(mode=mode):
                self.assertNotEqual(self.invoke(mode)[0], 0)
                self.assertEqual({p.name: p.read_bytes() for p in self.feed.iterdir()}, before)

    def test_incomplete_contents_fail_even_when_the_manifest_matches(self):
        self.assertEqual(self.invoke("pack")[0], 0)
        manifest = next(self.feed.glob("candidate-*.json"))
        original = manifest.read_bytes()
        for pattern, suffix in (("*Knife4j.1*.nupkg", ".dll"), ("*Aggregation*.nupkg", ".xml"),
                                ("*FluentValidation*.snupkg", ".pdb"), ("*Scalar.Assets*.nupkg", "THIRD_PARTY_NOTICES"),
                                ("*Knife4j.Assets*.nupkg", ".jar"), ("*Scalar.Assets*.nupkg", ".targets")):
            with self.subTest(suffix=suffix):
                package = next(self.feed.glob(pattern))
                saved = package.read_bytes()
                with zipfile.ZipFile(package) as archive:
                    files = {name: archive.read(name) for name in archive.namelist()}
                missing = next(name for name in files if name.endswith(suffix))
                del files[missing]
                with zipfile.ZipFile(package, "w") as archive:
                    for name, data in files.items():
                        archive.writestr(name, data)
                hashes = json.loads(original)
                hashes[package.name] = hashlib.sha256(package.read_bytes()).hexdigest().upper()
                manifest.write_text(json.dumps(hashes))
                code, calls = self.invoke("verify")
                package.write_bytes(saved)
                manifest.write_bytes(original)
                self.assertNotEqual(code, 0, missing)
                self.assertEqual(calls, [])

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
