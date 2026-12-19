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

    def test_field_reviews_keep_every_risk_visible_and_match_the_exact_value(self):
        reviews = {"version": 1, "entries": [
            {"pointer": "/a~1b~0c/0", "risk": "JAVASCRIPT_UNSAFE_INTEGER", "value": "10000000000000000",
             "status": "REVIEWED", "reason": "Consumer uses an exact integer parser."},
            {"pointer": "/a~1b~0c/1", "risk": "BINARY64_DECIMAL_ROUNDING", "value": "0.1",
             "status": "IGNORED", "reason": "Display-only example; rounding is accepted."},
            {"pointer": "/a~1b~0c/2", "risk": "BINARY64_DECIMAL_ROUNDING", "value": "0.2",
             "status": "DEFERRED", "reason": "Owner will decide in SDK-42."},
            {"pointer": "/a~1b~0c/3", "risk": "JAVASCRIPT_UNSAFE_INTEGER", "value": "9007199254740992",
             "status": "REVIEWED", "reason": "Only the former value was reviewed."},
        ]}

        for fail_on_risk, exit_code in ((False, 0), (True, 2)):
            with self.subTest(fail_on_risk=fail_on_risk):
                process, report = self.run_cli("10000000000000000, 0.1, 0.2, 9007199254740993",
                                               fail_on_risk=fail_on_risk, reviews=reviews)

                self.assertEqual(exit_code, process.returncode, process.stderr)
                self.assertEqual("", process.stderr)
                self.assertEqual("REVIEW_REQUIRED", report["status"])
                self.assertEqual([
                    {"pointer": "/a~1b~0c/0", "value": "10000000000000000", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
                     "exceedsCSharpInt64": False},
                    {"pointer": "/a~1b~0c/1", "value": "0.1", "risk": "BINARY64_DECIMAL_ROUNDING"},
                    {"pointer": "/a~1b~0c/2", "value": "0.2", "risk": "BINARY64_DECIMAL_ROUNDING"},
                    {"pointer": "/a~1b~0c/3", "value": "9007199254740993", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
                     "exceedsCSharpInt64": False},
                ], [{key: value for key, value in finding.items() if key != "review"}
                    for finding in report["findings"]])
                self.assertEqual([
                    {"status": "REVIEWED", "reason": "Consumer uses an exact integer parser."},
                    {"status": "IGNORED", "reason": "Display-only example; rounding is accepted."},
                    {"status": "DEFERRED", "reason": "Owner will decide in SDK-42."},
                    {"status": "UNREVIEWED"},
                ], [finding["review"] for finding in report["findings"]])
                self.assertEqual([reviews["entries"][3]], report["unmatchedReviews"])

    def test_invalid_or_ambiguous_field_reviews_are_rejected_before_publishing(self):
        entry = {"pointer": "/a~1b~0c/0", "risk": "JAVASCRIPT_UNSAFE_INTEGER", "value": "10000000000000000",
                 "status": "REVIEWED", "reason": "Exact parsing is verified."}
        cases = [
            [], {}, {"version": 2, "entries": []}, {"version": True, "entries": []},
            {"version": 1, "entries": {}}, {"version": 1, "entries": [None]},
            {"version": 1, "entries": [entry, dict(entry, status="IGNORED")]},
        ]
        for field in entry:
            cases.append({"version": 1, "entries": [{key: value for key, value in entry.items() if key != field}]})
        for field, value in (("pointer", "a/0"), ("pointer", "/a~2/0"), ("pointer", None),
                             ("risk", "UNKNOWN"), ("risk", []), ("value", 10000000000000000),
                             ("status", "APPROVED"), ("status", None),
                             ("reason", " \t"), ("reason", 42)):
            cases.append({"version": 1, "entries": [dict(entry, **{field: value})]})

        for reviews in cases:
            with self.subTest(reviews=reviews):
                process, report = self.run_cli("10000000000000000", reviews=reviews)

                self.assertEqual(2, process.returncode, process.stderr)
                self.assertIn("review", process.stderr.lower())
                self.assertNotIn("Traceback", process.stderr)
                self.assertIsNone(report)

    def test_previous_report_marks_new_changed_unchanged_and_removed_risks(self):
        previous = {"sourceSha256": "0" * 64, "status": "REVIEW_REQUIRED", "findings": [
            {"pointer": "/a~1b~0c/0", "value": "10000000000000000", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": False, "review": {"status": "REVIEWED", "reason": "Old value only."}},
            {"pointer": "/a~1b~0c/1", "value": "0.1", "risk": "BINARY64_DECIMAL_ROUNDING",
             "review": {"status": "IGNORED", "reason": "An old report is not a review file."}},
            {"pointer": "/a~1b~0c/2", "value": "0.2", "risk": "BINARY64_DECIMAL_ROUNDING",
             "change": "NEW", "review": {"status": "DEFERRED", "reason": "Historical metadata."}},
        ]}

        process, report = self.run_cli("10000000000000001, 0.1, 42, 9007199254740992",
                                       previous_report=previous)

        self.assertEqual(0, process.returncode, process.stderr)
        self.assertEqual("", process.stderr)
        self.assertEqual("REVIEW_REQUIRED", report["status"])
        self.assertEqual([
            {"pointer": "/a~1b~0c/0", "value": "10000000000000001", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": False, "review": {"status": "UNREVIEWED"}, "change": "CHANGED",
             "previousValue": "10000000000000000"},
            {"pointer": "/a~1b~0c/1", "value": "0.1", "risk": "BINARY64_DECIMAL_ROUNDING",
             "review": {"status": "UNREVIEWED"}, "change": "UNCHANGED"},
            {"pointer": "/a~1b~0c/3", "value": "9007199254740992", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": False, "review": {"status": "UNREVIEWED"}, "change": "NEW"},
        ], report["findings"])
        self.assertEqual({"previousSourceSha256": "0" * 64, "removedFindings": [
            {"pointer": "/a~1b~0c/2", "value": "0.2", "risk": "BINARY64_DECIMAL_ROUNDING", "change": "REMOVED"}
        ]}, report["comparison"])

    def test_invalid_or_ambiguous_previous_reports_are_rejected_before_publishing(self):
        finding = {"pointer": "/a~1b~0c/0", "value": "10000000000000000", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
                   "exceedsCSharpInt64": False}
        previous = {"sourceSha256": "0" * 64, "status": "REVIEW_REQUIRED", "findings": [finding]}
        cases = [[], {}, dict(previous, sourceSha256=42), dict(previous, sourceSha256="not-a-sha256"),
                 dict(previous, findings={}), dict(previous, findings=[None]),
                 dict(previous, findings=[finding, dict(finding, value="10000000000000001")])]
        for field in ("pointer", "risk", "value"):
            cases.append(dict(previous, findings=[{key: value for key, value in finding.items() if key != field}]))
        for field, value in (("pointer", "a/0"), ("pointer", "/a~2/0"), ("risk", "UNKNOWN"),
                             ("risk", []), ("value", 10000000000000000)):
            cases.append(dict(previous, findings=[dict(finding, **{field: value})]))

        for previous_report in cases:
            with self.subTest(previous_report=previous_report):
                process, report = self.run_cli("42", previous_report=previous_report)

                self.assertEqual(2, process.returncode, process.stderr)
                self.assertIn("previous report", process.stderr.lower())
                self.assertNotIn("Traceback", process.stderr)
                self.assertIsNone(report)

    def test_incremental_gate_only_blocks_new_or_changed_unhandled_risks(self):
        previous = {"sourceSha256": "0" * 64, "status": "REVIEW_REQUIRED", "findings": [
            {"pointer": "/a~1b~0c/0", "value": "10000000000000000", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
             "exceedsCSharpInt64": False}
        ]}
        reviewed = {"pointer": "/a~1b~0c/0", "value": "10000000000000001", "risk": "JAVASCRIPT_UNSAFE_INTEGER",
                    "status": "REVIEWED", "reason": "Exact parsing is verified for this value."}
        cases = (
            ("10000000000000000", None, 0, 0),
            ("10000000000000001", None, 2, 1),
            ("1e16", None, 2, 1),
            ("42", None, 0, 0),
            ("10000000000000000, 0.1", None, 2, 1),
            ("10000000000000001", reviewed, 0, 0),
            ("10000000000000001", dict(reviewed, status="IGNORED"), 0, 0),
            ("10000000000000001", dict(reviewed, status="DEFERRED"), 2, 1),
            ("10000000000000001", dict(reviewed, value="10000000000000000"), 2, 1),
            ("10000000000000001", dict(reviewed, pointer="/a~1b~0c/1"), 2, 1),
            ("10000000000000001", dict(reviewed, risk="BINARY64_DECIMAL_ROUNDING"), 2, 1),
            ("9007199254740993.00", dict(reviewed, value="9007199254740993.00"), 2, 1),
        )

        for number_text, entry, exit_code, unhandled in cases:
            with self.subTest(number_text=number_text, entry=entry):
                reviews = None if entry is None else {"version": 1, "entries": [entry]}
                process, report = self.run_cli(number_text, reviews=reviews, previous_report=previous,
                                               options=("--fail-on-new-risk",))

                self.assertEqual(exit_code, process.returncode, process.stderr)
                self.assertEqual("", process.stderr)
                self.assertIsNotNone(report)
                self.assertEqual({"status": "BLOCKED" if unhandled else "PASS", "unhandledRiskCount": unhandled},
                                 report["incrementalGate"])
                self.assertEqual("PASS" if number_text == "42" else "REVIEW_REQUIRED", report["status"])

        process, report = self.run_cli("10000000000000000", fail_on_risk=True, previous_report=previous,
                                       options=("--fail-on-new-risk",))
        self.assertEqual(2, process.returncode, process.stderr)
        self.assertIsNotNone(report)
        self.assertEqual("PASS", report["incrementalGate"]["status"])
        self.assertEqual("REVIEW_REQUIRED", report["status"])

    def test_incremental_gate_requires_an_explicit_previous_report(self):
        process, report = self.run_cli("42", options=("--fail-on-new-risk",))

        self.assertEqual(2, process.returncode)
        self.assertIn("requires --previous-report", process.stderr)
        self.assertNotIn("Traceback", process.stderr)
        self.assertIsNone(report)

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

    def test_cli_rejects_output_aliases_of_review_and_previous_report_inputs(self):
        for flag in ("--reviews", "--previous-report"):
            for kind in ("same", "hardlink", "symlink"):
                with self.subTest(flag=flag, kind=kind):
                    self.assert_rejected_alias(kind, flag)

    def test_failed_publish_leaves_old_report_and_no_temporary_files(self):
        with tempfile.TemporaryDirectory() as temp:
            output = Path(temp) / "report.json"
            output.write_bytes(b'{"old":true}')
            with patch.object(Path, "replace", side_effect=PermissionError("report locked")):
                with self.assertRaises(PermissionError):
                    numeric.write_report(output, {"new": True})
            self.assertEqual(b'{"old":true}', output.read_bytes())
            self.assertEqual([output], list(Path(temp).iterdir()))

    def assert_rejected_alias(self, kind, auxiliary_flag=None):
        with tempfile.TemporaryDirectory() as temp:
            source = Path(temp) / "source.json"
            original = b'{"example": 9007199254740993}\n'
            source.write_bytes(original)
            protected = source
            protected_original = original
            if auxiliary_flag is not None:
                protected = Path(temp) / "auxiliary.json"
                payload = {"version": 1, "entries": []} if auxiliary_flag == "--reviews" else {
                    "sourceSha256": "0" * 64, "status": "PASS", "findings": []}
                protected_original = json.dumps(payload).encode("utf-8")
                protected.write_bytes(protected_original)
            output = Path(temp) / "report.json"
            if kind == "same":
                output = protected
            elif kind == "hardlink":
                os.link(protected, output)
            else:
                try:
                    output.symlink_to(protected)
                except (OSError, NotImplementedError) as error:
                    self.skipTest(f"Symbolic links unavailable: {error}")

            command = [sys.executable, "-B", numeric.__file__, source, output]
            if auxiliary_flag is not None:
                command.extend([auxiliary_flag, protected])
            result = subprocess.run(command, capture_output=True, text=True, timeout=10)
            self.assertEqual(original, source.read_bytes())
            self.assertEqual(protected_original, protected.read_bytes())
            self.assertTrue(output.samefile(protected))
            self.assertEqual(2, result.returncode)
            self.assertIn("Output", result.stderr)
            self.assertNotIn("Traceback", result.stderr)
            self.assertNotIn("source unchanged", result.stdout)

    def run_cli(self, number_text, fail_on_risk=False, reviews=None, previous_report=None, options=()):
        with tempfile.TemporaryDirectory() as temp:
            source_path = Path(temp) / "source.json"
            report_path = Path(temp) / "reports" / "numeric.json"
            source = ('\ufeff{ "a/b~c": [ ' + number_text + ' ] }\n').encode("utf-8")
            source_path.write_bytes(source)
            command = [sys.executable, "-B", str(Path(numeric.__file__)), str(source_path), str(report_path)]
            if fail_on_risk:
                command.append("--fail-on-risk")
            auxiliary_inputs = {}
            for flag, payload in (("--reviews", reviews), ("--previous-report", previous_report)):
                if payload is not None:
                    path = Path(temp) / (flag.removeprefix("--") + ".json")
                    content = payload if isinstance(payload, str) else json.dumps(payload)
                    path.write_text(content, encoding="utf-8")
                    auxiliary_inputs[path] = path.read_bytes()
                    command.extend([flag, str(path)])
            command.extend(options)
            process = subprocess.run(command, capture_output=True, text=True, timeout=10)
            self.assertEqual(source, source_path.read_bytes())
            for path, original in auxiliary_inputs.items():
                self.assertEqual(original, path.read_bytes())
            report = json.loads(report_path.read_text(encoding="utf-8")) if report_path.exists() else None
            if report is not None:
                self.assertEqual(hashlib.sha256(source).hexdigest(), report["sourceSha256"])
            return process, report


if __name__ == "__main__":
    unittest.main()
