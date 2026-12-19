import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path


class SdkBootstrapTests(unittest.TestCase):
    def test_clean_checkout_reaches_tool_install(self):
        for script in ("generate-clients.ps1", "verify-enum-sdk.ps1"):
            with self.subTest(script=script), tempfile.TemporaryDirectory() as folder:
                root = Path(folder)
                (root / "eng").mkdir()
                shutil.copy(Path(__file__).resolve().parents[2] / "eng" / script, root / "eng")
                docs = root / "artifacts/openapi"
                docs.mkdir(parents=True)
                (docs / "demo.json").write_text('{"openapi":"3.0.1","paths":{}}')
                # 执行真实的工具查询，在安装前停止，避免联网。
                result = subprocess.run(["pwsh", "-NoProfile", "-Command", """
function dotnet {
    if ($args[1] -eq 'update') { [Environment]::Exit(42) }
    & (Get-Command dotnet -CommandType Application) @args
}
& ./eng/""" + script], cwd=root, capture_output=True)
                self.assertEqual(result.returncode, 42, result.stderr)
