import importlib.util
import hashlib
import json
import os
from decimal import Decimal
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("numeric", Path(__file__).with_name("check-numeric-boundaries.py"))
numeric = importlib.util.module_from_spec(spec)
spec.loader.exec_module(numeric)


class NumericBoundaries(unittest.TestCase):
    def test_safe_integer_boundaries_and_booleans(self):
        self.assertEqual([], numeric.inspect([9007199254740991, -9007199254740991, True, Decimal("12.5")]))

    def test_exact_values_and_json_pointer_are_preserved(self):
        result = numeric.inspect({"a/b~c": [18446744073709551615, -9007199254740992, Decimal("0.1")]})
        self.assertEqual("/a~1b~0c/0", result[0]["pointer"])
        self.assertEqual("18446744073709551615", result[0]["value"])
        self.assertTrue(result[0]["exceedsCSharpInt64"])
        self.assertFalse(result[1]["exceedsCSharpInt64"])
        self.assertEqual("BINARY64_DECIMAL_ROUNDING", result[2]["risk"])

    def test_equivalent_integer_texts_report_the_same_range_risk(self):
        values = json.loads("[10000000000000000,10000000000000000.0,1e16]", parse_float=Decimal)

        self.assertEqual([
            {"pointer": "/0", "value": "10000000000000000", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": False},
            {"pointer": "/1", "value": "10000000000000000.0", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": False},
            {"pointer": "/2", "value": "1E+16", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": False},
        ], numeric.inspect(values))

    def test_safe_integer_boundaries_accept_equivalent_number_spellings(self):
        values = json.loads("""[
            9007199254740991,9007199254740991.0,9.007199254740991e15,
            -9007199254740991,-9007199254740991.0,-9.007199254740991e15,
            0,-0.0,0e100
        ]""", parse_float=Decimal)

        self.assertEqual([], numeric.inspect(values))

    def test_signed_two_to_53_is_unsafe_for_every_number_spelling(self):
        for text in ("9007199254740992", "9007199254740992.0", "9.007199254740992e15",
                     "-9007199254740992", "-9007199254740992.0", "-9.007199254740992e15"):
            with self.subTest(text=text):
                value = json.loads(text, parse_float=Decimal)
                self.assertEqual([
                    {"pointer": "", "value": str(value), "risk": "JAVASCRIPT_UNSAFE_INTEGER",
                     "exceedsCSharpInt64": False}
                ], numeric.inspect(value))

    def test_int64_range_is_independent_of_number_spelling(self):
        cases = (
            ("9223372036854775807", False), ("9223372036854775807.0", False),
            ("9.223372036854775807e18", False),
            ("-9223372036854775808", False), ("-9223372036854775808.0", False),
            ("-9.223372036854775808e18", False),
            ("9223372036854775808", True), ("9223372036854775808.0", True),
            ("9.223372036854775808e18", True),
            ("-9223372036854775809", True), ("-9223372036854775809.0", True),
            ("-9.223372036854775809e18", True),
        )
        for text, exceeds_int64 in cases:
            with self.subTest(text=text):
                value = json.loads(text, parse_float=Decimal)
                integer_risks = [finding for finding in numeric.inspect(value)
                                 if finding["risk"] == "JAVASCRIPT_UNSAFE_INTEGER"]
                self.assertEqual([
                    {"pointer": "", "value": str(value), "risk": "JAVASCRIPT_UNSAFE_INTEGER",
                     "exceedsCSharpInt64": exceeds_int64}
                ], integer_risks)

    def test_integral_decimal_keeps_rounding_risk_and_exact_value(self):
        result = numeric.inspect({"a/b~c": [Decimal("9007199254740993.00")]})

        self.assertEqual([
            {"pointer": "/a~1b~0c/0", "value": "9007199254740993.00",
             "risk": "JAVASCRIPT_UNSAFE_INTEGER", "exceedsCSharpInt64": False},
            {"pointer": "/a~1b~0c/0", "value": "9007199254740993.00",
             "risk": "BINARY64_DECIMAL_ROUNDING"},
        ], result)

    def test_non_integral_decimals_only_report_binary64_rounding(self):
        for text in ("0.1", "10000000000000000.5", "-10000000000000000.5", "1e-400"):
            with self.subTest(text=text):
                value = Decimal(text)
                self.assertEqual([
                    {"pointer": "", "value": str(value), "risk": "BINARY64_DECIMAL_ROUNDING"}
                ], numeric.inspect(value))

    def test_large_finite_exponent_reports_range_and_binary64_overflow(self):
        self.assertEqual([
            {"pointer": "", "value": "1E+400", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": True},
            {"pointer": "", "value": "1E+400", "risk": "BINARY64_DECIMAL_ROUNDING"},
        ], numeric.inspect(Decimal("1e400")))

    def test_non_finite_decimals_are_rejected_with_json_pointer(self):
        for text in ("NaN", "sNaN", "Infinity", "-Infinity"):
            with self.subTest(text=text):
                with self.assertRaisesRegex(ValueError, r"Non-finite.*a~1b~0c/0"):
                    numeric.inspect({"a/b~c": [Decimal(text)]})

    def test_cli_fail_on_risk_uses_numeric_semantics_and_keeps_source(self):
        cases = (
            ("10000000000000000", 2, "REVIEW_REQUIRED", "JAVASCRIPT_UNSAFE_INTEGER"),
            ("10000000000000000.0", 2, "REVIEW_REQUIRED", "JAVASCRIPT_UNSAFE_INTEGER"),
            ("1e16", 2, "REVIEW_REQUIRED", "JAVASCRIPT_UNSAFE_INTEGER"),
            ("-9.007199254740992e15", 2, "REVIEW_REQUIRED", "JAVASCRIPT_UNSAFE_INTEGER"),
            ("0.1", 2, "REVIEW_REQUIRED", "BINARY64_DECIMAL_ROUNDING"),
            ("12.5", 0, "PASS", None),
            ("9.007199254740991e15", 0, "PASS", None),
        )
        for text, exit_code, status, risk in cases:
            with self.subTest(text=text):
                process, report = self.run_cli(text, fail_on_risk=True)
                self.assertEqual(exit_code, process.returncode, process.stderr)
                self.assertEqual("", process.stderr)
                self.assertEqual(status, report["status"])
                self.assertEqual({"sourceSha256", "status", "findings"}, set(report))
                if risk is None:
                    self.assertEqual([], report["findings"])
                else:
                    self.assertEqual(risk, report["findings"][0]["risk"])
                    self.assertEqual("/a~1b~0c/0", report["findings"][0]["pointer"])
                    self.assertEqual(str(json.loads(text, parse_float=Decimal)), report["findings"][0]["value"])

    def test_cli_reports_risk_without_failing_unless_requested(self):
        process, report = self.run_cli("1e16")

        self.assertEqual(0, process.returncode, process.stderr)
        self.assertEqual("REVIEW_REQUIRED", report["status"])
        self.assertEqual("JAVASCRIPT_UNSAFE_INTEGER", report["findings"][0]["risk"])

    def test_cli_rejects_non_json_numbers_without_writing_a_report(self):
        for text in ("NaN", "Infinity", "-Infinity"):
            with self.subTest(text=text):
                process, report = self.run_cli(text, fail_on_risk=True)
                self.assertEqual(2, process.returncode)
                self.assertIn("Non-finite", process.stderr)
                self.assertIn("/a~1b~0c/0", process.stderr)
                self.assertNotIn("Traceback", process.stderr)
                self.assertIsNone(report)

    def test_cli_rejects_input_as_report(self):
        self.assert_rejected_alias("same")

    def test_cli_rejects_hard_link_to_input(self):
        self.assert_rejected_alias("hardlink")

    def test_cli_rejects_symbolic_link_to_input(self):
        self.assert_rejected_alias("symlink")

    def test_failed_publish_leaves_old_report_and_no_temporary_files(self):
        with tempfile.TemporaryDirectory() as temp:
            output = Path(temp) / "report.json"
            output.write_bytes(b'{"old":true}')
            with patch.object(Path, "replace", side_effect=PermissionError("report locked")):
                with self.assertRaises(PermissionError):
                    numeric.write_report(output, {"new": True})
            self.assertEqual(b'{"old":true}', output.read_bytes())
            self.assertEqual([output], list(Path(temp).iterdir()))

    def assert_rejected_alias(self, kind):
        with tempfile.TemporaryDirectory() as temp:
            source = Path(temp) / "source.json"
            original = b'{"example": 9007199254740993}\n'
            source.write_bytes(original)
            output = Path(temp) / "report.json"
            if kind == "same":
                output = source
            elif kind == "hardlink":
                os.link(source, output)
            else:
                try:
                    output.symlink_to(source)
                except (OSError, NotImplementedError) as error:
                    self.skipTest(f"Symbolic links unavailable: {error}")

            result = subprocess.run([sys.executable, "-B", numeric.__file__, source, output],
                                    capture_output=True, text=True, timeout=10)
            self.assertEqual(original, source.read_bytes())
            self.assertTrue(output.samefile(source))
            self.assertEqual(2, result.returncode)
            self.assertIn("Output", result.stderr)
            self.assertNotIn("Traceback", result.stderr)
            self.assertNotIn("source unchanged", result.stdout)

    def run_cli(self, number_text, fail_on_risk=False):
        with tempfile.TemporaryDirectory() as temp:
            source_path = Path(temp) / "source.json"
            report_path = Path(temp) / "reports" / "numeric.json"
            source = ('\ufeff{ "a/b~c": [ ' + number_text + ' ] }\n').encode("utf-8")
            source_path.write_bytes(source)
            command = [sys.executable, "-B", str(Path(numeric.__file__)), str(source_path), str(report_path)]
            if fail_on_risk:
                command.append("--fail-on-risk")
            process = subprocess.run(command, capture_output=True, text=True, timeout=10)
            self.assertEqual(source, source_path.read_bytes())
            report = json.loads(report_path.read_text(encoding="utf-8")) if report_path.exists() else None
            if report is not None:
                self.assertEqual(hashlib.sha256(source).hexdigest(), report["sourceSha256"])
            return process, report


if __name__ == "__main__":
    unittest.main()
