import json
import runpy
import tempfile
import unittest
import warnings
import zipfile
from pathlib import Path


SCRIPT = Path(__file__).resolve().parents[2] / "eng/verify-published-packages.py"
SOURCE = "https://api.nuget.org/v3/index.json"


class PublishedPackageTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.candidate = self.root / "Example.1.6.0.nupkg"
        self.installed = self.root / "cache/example/1.6.0/example.1.6.0.nupkg"
        self.installed.parent.mkdir(parents=True)
        self.metadata = self.installed.with_name(".nupkg.metadata")
        self.metadata.write_text(json.dumps({"source": SOURCE}))
        self.files = {"Example.nuspec": b"metadata", "lib/net10.0/Example.dll": b"payload"}
        self.write_package(self.candidate, self.files)
        self.check = runpy.run_path(str(SCRIPT))["verify_package"]

    @staticmethod
    def write_package(path, files):
        with zipfile.ZipFile(path, "w") as archive:
            for name, data in files.items():
                archive.writestr(name, data)

    def test_repository_signature_can_change_archive_bytes(self):
        self.write_package(self.installed, {**self.files, ".signature.p7s": b"fixture"})
        self.check(self.candidate, self.installed, SOURCE)

    def test_changed_missing_and_extra_payloads_are_rejected(self):
        for files in ({**self.files, "lib/net10.0/Example.dll": b"changed"},
                      {"Example.nuspec": b"metadata"},
                      {**self.files, "build/Example.targets": b"extra"}):
            with self.subTest(files=files), self.assertRaisesRegex(ValueError, "Example"):
                self.write_package(self.installed, files)
                self.check(self.candidate, self.installed, SOURCE)

    def test_identical_local_copy_does_not_prove_publication(self):
        self.write_package(self.installed, self.files)
        self.metadata.write_text(json.dumps({"source": str(self.root)}))
        with self.assertRaisesRegex(ValueError, "source"):
            self.check(self.candidate, self.installed, SOURCE)

    def test_duplicate_entries_cannot_hide_different_bytes(self):
        self.write_package(self.installed, {**self.files, "Example.nuspec": b"other"})
        with warnings.catch_warnings(), zipfile.ZipFile(self.installed, "a") as archive:
            warnings.simplefilter("ignore", UserWarning)
            archive.writestr("Example.nuspec", b"metadata")
        with self.assertRaisesRegex(ValueError, "Example.nuspec"):
            self.check(self.candidate, self.installed, SOURCE)

    def test_ui_output_must_include_original_assets_and_notices(self):
        check = runpy.run_path(str(SCRIPT))["verify_ui_output"]
        self.write_package(self.candidate, {"tools/BingUI/Scalar/standalone.js": b"js",
                                            "tools/BingUI/Scalar/THIRD_PARTY_NOTICES": b"licenses"})
        output = self.root / "out"
        folder = output / "BingUI/Scalar"
        folder.mkdir(parents=True)
        (folder / "standalone.js").write_bytes(b"js")
        with self.assertRaisesRegex(ValueError, "THIRD_PARTY_NOTICES"):
            check(self.candidate, output)
        (folder / "THIRD_PARTY_NOTICES").write_bytes(b"licenses")
        check(self.candidate, output)
        (folder / "standalone.js").write_bytes(b"old")
        with self.assertRaisesRegex(ValueError, "standalone.js"):
            check(self.candidate, output)

    def test_wrong_resolved_version_is_rejected_even_with_identical_contents(self):
        wrong = self.installed.with_name("example.1.6.1.nupkg")
        self.write_package(wrong, self.files)
        with self.assertRaisesRegex(ValueError, "version"):
            self.check(self.candidate, wrong, SOURCE)

    def test_each_consumer_must_resolve_the_expected_net10_dependencies(self):
        check = runpy.run_path(str(SCRIPT))["verify_dependencies"]
        expected = {
            "Swashbuckle.AspNetCore": "8.1.4",
            "Swashbuckle.AspNetCore.Swagger": "8.1.4",
            "Swashbuckle.AspNetCore.SwaggerGen": "8.1.4",
            "Swashbuckle.AspNetCore.SwaggerUI": "11.0.1",
            "Microsoft.OpenApi": "1.6.30",
            "Microsoft.OpenApi.Readers": "1.6.30",
        }
        target = {f"{k}/{v}": {} for k, v in expected.items()}
        self.assertEqual(check(target), expected)
        for package, version in expected.items():
            with self.subTest(package=package):
                changed = target.copy()
                del changed[f"{package}/{version}"]
                changed[f"{package}/1.0.0"] = {}
                with self.assertRaisesRegex(ValueError, package):
                    check(changed)
