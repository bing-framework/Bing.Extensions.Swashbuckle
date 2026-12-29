import json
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
    def test_sourcelink_build_tool_stays_private_to_the_library(self):
        for project in ROOT.glob("src/*/*.csproj"):
            with self.subTest(project=project.name):
                output = subprocess.check_output([
                    "dotnet", "msbuild", str(project), "-nologo", "-getItem:PackageReference",
                    "-p:TargetFramework=net10.0",
                ], cwd=ROOT, text=True, encoding="utf-8")
                for item in json.loads(output)["Items"]["PackageReference"]:
                    if item["Identity"] == "DotNetCore.SourceLink.Environment":
                        self.assertEqual(item.get("PrivateAssets"), "all")

    def test_artifacts_build_does_not_share_the_output_dll_between_targets(self):
        project = ROOT / "src/Bing.Extensions.Swashbuckle"
        paths = set()
        for framework in ("net6.0", "net8.0", "net9.0", "net10.0"):
            path = subprocess.check_output([
                "dotnet", "msbuild", str(project), "-nologo", "-getProperty:TargetPath",
                "-p:TargetFramework=" + framework, "-p:Configuration=Release",
                "-p:ArtifactsPath=" + str(ROOT / "artifacts/api-compat/test")
            ], cwd=ROOT, text=True, encoding="utf-8").strip()
            self.assertNotIn(path, paths, framework)
            paths.add(path)

    def test_swashbuckle_extensions_match_the_generator_for_each_target(self):
        for project, framework, version, extensions in (
            ("samples/Bing.Samples.Api_v6", "net6.0", "7.3.2", ["Annotations", "Newtonsoft"]),
            ("samples/Bing.Samples.Api", "net10.0", "8.1.4", ["Annotations", "Newtonsoft"]),
            ("tests/XmlDeploymentProbe", "net6.0", "7.3.2", ["SwaggerGen"]),
            ("tests/XmlDeploymentProbe", "net10.0", "8.1.4", ["SwaggerGen"]),
        ):
            with self.subTest(project=project, framework=framework):
                output = subprocess.check_output([
                    "dotnet", "msbuild", project, "-nologo", "-getItem:PackageReference",
                    "-p:TargetFramework=" + framework,
                ], cwd=ROOT, text=True, encoding="utf-8")
                refs = {item["Identity"]: item["Version"]
                        for item in json.loads(output)["Items"]["PackageReference"]}
                for extension in extensions:
                    self.assertEqual(refs["Swashbuckle.AspNetCore." + extension], version)

    def test_release_documentation_matches_package_version(self):
        version = property_value(ROOT / "src/Bing.Extensions.Swashbuckle", "PackageVersion")
        notes = f"docs/release-notes-{version}.md"
        for path in ("README.md", "CHANGELOG.md", "docs/upgrade-guide.md"):
            with self.subTest(path=path):
                link = Path(notes).name if path.startswith("docs/") else notes
                self.assertTrue(f"]({link}" in (ROOT / path).read_text(encoding="utf-8"),
                                f"{path} must link to {notes}")
        reference = f'Include="Bing.Extensions.Swashbuckle" Version="{version}"'
        for path in (notes, "docs/upgrade-guide.md"):
            with self.subTest(path=path):
                self.assertTrue((ROOT / path).is_file(), path)
                self.assertTrue(reference in (ROOT / path).read_text(encoding="utf-8"),
                                f"{path} must show {reference}")

    def test_packages_and_consumers_use_one_new_version(self):
        versions = {property_value(p, "PackageVersion") for p in ROOT.glob("src/*/*.csproj")}
        self.assertEqual(len(versions), 1)
        version = versions.pop()
        self.assertNotEqual(version, "1.5.4", "v1.5.4 is already tagged")
        for name in ("PackageConsumer", "FluentValidation.PackageConsumer"):
            project = ROOT / "tests" / name / (name + ".csproj")
            self.assertEqual(property_value(project, "TestPackageVersion"), version)
