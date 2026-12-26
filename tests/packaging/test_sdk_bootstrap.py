import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path


class SdkBootstrapTests(unittest.TestCase):
    def test_export_follows_powershell_location(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder) / "checkout"
            (root / "eng").mkdir(parents=True)
            shutil.copy(Path(__file__).resolve().parents[2] / "eng/export-documents.ps1", root / "eng")
            result = subprocess.run(["pwsh", "-NoProfile", "-Command", """
Set-Location checkout
function dotnet {
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'run') { $args[$args.IndexOf('--export-openapi') + 1] }
}
& ./eng/export-documents.ps1
"""], cwd=folder, capture_output=True, text=True, check=True)
            # Windows 运行器的 TEMP 可能使用 8.3 短路径，PowerShell 会展开目录名。
            self.assertEqual(Path(result.stdout.strip()).resolve(), root.resolve() / "artifacts/openapi")

    def test_clean_checkout_reaches_tool_install(self):
        for script in ("generate-clients.ps1", "verify-enum-sdk.ps1"):
            with self.subTest(script=script), tempfile.TemporaryDirectory() as folder:
                root = Path(folder) / "checkout"
                (root / "eng").mkdir(parents=True)
                eng = Path(__file__).resolve().parents[2] / "eng"
                shutil.copy(eng / script, root / "eng")
                if script == "generate-clients.ps1":
                    sdk = root / "eng/sdk"
                    sdk.mkdir()
                    for helper in (eng / "sdk").glob("ConvertTo-Sdk*.ps1"):
                        shutil.copy(helper, sdk)
                docs = root / "artifacts/openapi"
                docs.mkdir(parents=True)
                (docs / "demo.json").write_text('{"openapi":"3.0.1","paths":{}}')
                # 执行真实的工具查询，在安装前停止，避免联网。
                result = subprocess.run(["pwsh", "-NoProfile", "-Command", """
Set-Location checkout
function dotnet {
    if ($args[1] -eq 'update') { [Environment]::Exit(42) }
    & (Get-Command dotnet -CommandType Application) @args
}
& ./eng/""" + script], cwd=folder, capture_output=True)
                self.assertEqual(result.returncode, 42, result.stderr)
                if script == "generate-clients.ps1":
                    self.assertTrue((root / "artifacts/sdk").is_dir())
