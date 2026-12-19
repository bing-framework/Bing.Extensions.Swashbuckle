import json
import runpy
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch


class AuditTests(unittest.TestCase):
    def check_report(self, report):
        script = Path(__file__).resolve().parents[2] / "eng/verify-audit.py"
        result = subprocess.CompletedProcess([], 0, json.dumps(report), "")
        with tempfile.TemporaryDirectory() as folder:
            args = [str(script), "sample.csproj", str(Path(folder) / "audit.json")]
            with patch.object(sys, "argv", args), patch("subprocess.run", return_value=result):
                runpy.run_path(str(script))

    def test_empty_report_cannot_pass(self):
        for report in ({}, {"projects": []}):
            with self.subTest(report=report), self.assertRaisesRegex(SystemExit, "no projects"):
                self.check_report(report)

    def test_clean_project_without_framework_details_passes(self):
        self.check_report({"projects": [{"path": "sample.csproj"}]})

    def test_transitive_high_severity_fails(self):
        package = {"id": "Example", "resolvedVersion": "1.0", "vulnerabilities": [{"severity": "High"}]}
        framework = {"framework": "net10.0", "transitivePackages": [package]}
        with self.assertRaisesRegex(SystemExit, "Example"):
            self.check_report({"projects": [{"path": "sample.csproj", "frameworks": [framework]}]})
