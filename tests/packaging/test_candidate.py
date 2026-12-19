import subprocess
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


def property_value(project, name):
    return subprocess.check_output(
        ["dotnet", "msbuild", str(project), "-nologo", "-getProperty:" + name],
        cwd=ROOT, text=True, encoding="utf-8"
    ).strip()


class CandidateTests(unittest.TestCase):
    def test_packages_and_consumers_use_one_new_version(self):
        versions = {property_value(p, "PackageVersion") for p in ROOT.glob("src/*/*.csproj")}
        self.assertEqual(len(versions), 1)
        version = versions.pop()
        self.assertNotEqual(version, "1.5.4", "v1.5.4 is already tagged")
        for name in ("PackageConsumer", "FluentValidation.PackageConsumer"):
            project = ROOT / "tests" / name / (name + ".csproj")
            self.assertEqual(property_value(project, "TestPackageVersion"), version)
