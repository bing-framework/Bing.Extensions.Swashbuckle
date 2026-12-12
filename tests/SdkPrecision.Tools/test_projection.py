from __future__ import annotations

import copy
from decimal import Decimal
import importlib.util
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[2]
TOOL = ROOT / "eng/sdk/exact-numbers/project.py"
SPEC = importlib.util.spec_from_file_location("exact_number_projection", TOOL)
tool = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(tool)
FIXTURE = ROOT / "tests/SdkPrecision.Fixture"
SIGNED = "/components/schemas/ExactPayload/properties/signed"


class ProjectionTests(unittest.TestCase):
    def setUp(self):
        self.document = tool.strict_load((FIXTURE / "numeric.openapi.json").read_bytes())
        self.mapping = tool.strict_load((FIXTURE / "mapping.json").read_bytes())

    def leaf(self, path=SIGNED):
        return tool.resolve(self.document, path)

    def rejected(self, message):
        return self.assertRaisesRegex(tool.ProjectionError, message)

    def test_all_selected_fields_are_strings_and_original_document_stays_identical(self):
        before = copy.deepcopy(self.document)
        output, report = tool.project(self.document, self.mapping)
        self.assertEqual(before, self.document)
        self.assertEqual(8, len(report["changes"]))
        for entry in self.mapping["selections"]:
            projected = tool.resolve(output, entry["pointer"])
            self.assertEqual("string", projected["type"])
            self.assertFalse(tool.NUMERIC_KEYS.intersection(projected))
            self.assertEqual(entry["kind"], projected["x-exact-numbers"]["kind"])
        self.assertEqual("boolean", output["components"]["schemas"]["ExactPayload"]["properties"]["forceError"]["type"])

    def test_request_response_and_nested_examples_and_defaults_are_exact(self):
        output, report = tool.project(self.document, self.mapping)
        operation = output["paths"]["/v2/exact/echo"]["post"]
        example = operation["requestBody"]["content"]["application/json"]["examples"]["limits"]["value"]
        self.assertEqual("-9223372036854775808", example["signed"])
        self.assertEqual("18446744073709551615", example["unsigned"])
        self.assertEqual("12345678901234567890123456.78", example["amount"])
        self.assertEqual(["9007199254740991", "9007199254740992", "9007199254740993"], example["signedValues"])
        self.assertEqual({"精确金额": "-12345678901234567890123456.78"}, example["amountsByKey"])
        self.assertIsNone(example["nullableSigned"])
        self.assertEqual("9223372036854775807", operation["responses"]["400"]["content"]["application/json"]["example"]["code"])
        self.assertEqual("9007199254740993", tool.resolve(output, SIGNED)["default"])
        self.assertEqual(8, len(report["updatedExamples"]))
        self.assertTrue(any(entry["target"] == SIGNED for entry in report["referenceImpacts"]))

    def test_decimal_tokens_never_pass_through_float_in_read_write(self):
        data = b'{"high":18446744073709551615,"fraction":12345678901234567890123456.78,"tiny":1e-28}'
        parsed = tool.strict_load(data)
        self.assertIsInstance(parsed["fraction"], Decimal)
        encoded = tool.encode_json(parsed)
        self.assertIn("12345678901234567890123456.78", encoded)
        self.assertEqual(parsed, tool.strict_load(encoded.encode()))

    def test_numeric_constraints_become_honest_metadata(self):
        self.document["paths"] = {}
        self.leaf().update(minimum=0, maximum=100, exclusiveMinimum=True, exclusiveMaximum=True, multipleOf=5, default=10, example=95)
        output, _ = tool.project(self.document, self.mapping)
        result = tool.resolve(output, SIGNED)
        self.assertFalse(tool.NUMERIC_KEYS.intersection(result))
        self.assertEqual({"exclusiveMaximum": True, "exclusiveMinimum": True, "maximum": "100", "minimum": "0", "multipleOf": "5"}, result["x-exact-numbers"]["numericConstraints"])

    def test_enum_pattern_is_escaped_closed_and_rejects_newlines(self):
        output, _ = tool.project(self.document, self.mapping)
        enum = output["components"]["schemas"]["NumericKind"]
        self.assertNotIn("enum", enum)
        self.assertEqual(["-9223372036854775808", "0", "9223372036854775807"], enum["x-exact-numbers"]["enum"])
        for value in enum["x-exact-numbers"]["enum"]:
            self.assertIsNotNone(re.search(enum["pattern"], value))
        for value in ("1", "9223372036854775807\n", "00", "+0", "92233720368547758070"):
            self.assertIsNone(re.search(enum["pattern"], value))
        self.document["components"]["schemas"]["NumericKind"] = {"type": "number", "format": "decimal", "enum": [Decimal("1.25"), Decimal("2.5")]}
        self.document["paths"] = {}
        mapping = {"version": 1, "selections": [{"pointer": "/components/schemas/NumericKind", "kind": "decimal"}]}
        output, _ = tool.project(self.document, mapping)
        pattern = output["components"]["schemas"]["NumericKind"]["pattern"]
        self.assertIsNotNone(re.search(pattern, "1.25"))
        self.assertIsNone(re.search(pattern, "1x25"))

    def test_integer_patterns_reject_exponent_fraction_plus_leading_zero_and_negative_zero(self):
        for kind in ("int64", "uint64"):
            pattern = tool.KINDS[kind][3]
            for value in ("1e3", "1.0", "+1", "01", "-0", "1\n", " 1", "1 "):
                self.assertIsNone(re.search(pattern, value), (kind, value))

    def test_decimal_enum_and_examples_normalize_equivalent_numeric_tokens(self):
        self.document["paths"] = {}
        self.document["components"]["schemas"]["NumericKind"] = {
            "type": "number", "format": "decimal", "enum": [Decimal("1.2500"), Decimal("-0.0")],
            "default": Decimal("1.25"), "example": 0,
        }
        output, _ = tool.project(self.document, {"version": 1, "selections": [{"pointer": "/components/schemas/NumericKind", "kind": "decimal"}]})
        enum = output["components"]["schemas"]["NumericKind"]
        self.assertEqual(["1.25", "0"], enum["x-exact-numbers"]["enum"])
        self.assertIsNotNone(re.search(enum["pattern"], enum["default"]))
        self.assertIsNotNone(re.search(enum["pattern"], enum["example"]))

    def test_nullable_enum_requires_explicit_null_to_preserve_allowed_values(self):
        enum = self.document["components"]["schemas"]["NumericKind"]
        enum["nullable"] = True
        with self.rejected("Nullable enum without an explicit null"):
            tool.project(self.document, self.mapping)
        enum["enum"].append(None)
        enum["default"] = None
        output, _ = tool.project(self.document, self.mapping)
        self.assertIsNone(output["components"]["schemas"]["NumericKind"]["default"])

    def test_duplicate_keys_and_nonfinite_tokens_are_rejected(self):
        for data in (b'{"a":1,"a":2}', b'{"a":{"b":0,"b":1}}', b'{"n":NaN}', b'{"n":Infinity}', b'{"n":-Infinity}'):
            with self.rejected("Duplicate|Non-finite|Invalid"):
                tool.strict_load(data)

    def test_invalid_mappings_do_not_guess(self):
        for entry in (
            {"pointer": "/components/schemas/Absent", "kind": "int64"},
            {"pointer": "/components/schemas/ExactPayload", "kind": "int64"},
            {"pointer": SIGNED, "kind": "uint64"},
            {"pointer": SIGNED, "kind": []},
            {"pointer": SIGNED, "kind": "int64", "extra": True},
            {"pointer": "/paths/~1v2~1exact~1echo/post/requestBody/content/application~1json/schema", "kind": "int64"},
            {"pointer": SIGNED + "/example", "kind": "int64"},
            {"pointer": "/components/schemas/*", "kind": "int64"},
            {"pointer": "/components/schemas/Bad~2Pointer", "kind": "int64"},
        ):
            with self.rejected("."):
                tool.project(self.document, {"version": 1, "selections": [entry]})
        self.mapping["selections"].append(self.mapping["selections"][0])
        with self.rejected("Duplicate selection"):
            tool.project(self.document, self.mapping)

    def test_invalid_selected_examples_are_rejected_instead_of_left_numeric(self):
        for value in ("9223372036854775807", True, None, 9223372036854775808, Decimal("1.5")):
            self.leaf()["example"] = value
            with self.rejected("Expected|range"):
                tool.project(self.document, self.mapping)

    def test_invalid_nested_media_example_is_rejected(self):
        example = self.document["paths"]["/v2/exact/echo"]["post"]["requestBody"]["content"]["application/json"]["examples"]["limits"]["value"]
        example["amountsByKey"]["精确金额"] = "1.25"
        with self.rejected("Expected an exact JSON number"):
            tool.project(self.document, self.mapping)

    def test_decimal_values_must_be_exactly_representable(self):
        for value in (Decimal("0.00000000000000000000000000001"), Decimal("79228162514264337593543950335.1")):
            self.leaf("/components/schemas/ExactPayload/properties/amount")["example"] = value
            with self.rejected("represented exactly|range"):
                tool.project(self.document, self.mapping)
        self.assertEqual("0.0000000000000000000000000001", tool.numeric_text(Decimal("1e-28"), "decimal", "test"))

    def test_invalid_enum_default_is_rejected(self):
        self.document["components"]["schemas"]["NumericKind"]["default"] = 1
        with self.rejected("outside enum"):
            tool.project(self.document, self.mapping)

    def test_fraction_multiple_of_validation_uses_exact_arithmetic(self):
        schema = {"type": "number", "format": "decimal", "multipleOf": Decimal("0.0000000000000000000000000001")}
        value = Decimal("12345678901234567890123456.78")
        self.assertEqual(str(value), tool.validate_value(value, schema, "decimal", "test"))
        schema["multipleOf"] = Decimal("0.03")
        with self.rejected("multipleOf"):
            tool.validate_value(Decimal("0.1"), schema, "decimal", "test")

    def test_invalid_constraints_are_rejected(self):
        for updates in ({"minimum": "0"}, {"exclusiveMinimum": 1}, {"multipleOf": 0}, {"minimum": 5, "maximum": 1}):
            document = copy.deepcopy(self.document)
            tool.resolve(document, SIGNED).update(updates)
            with self.rejected("."):
                tool.project(document, self.mapping)

    def test_affected_composition_or_ref_siblings_fail_fast(self):
        for schema in ({"allOf": [{"$ref": "#/components/schemas/ExactPayload"}]}, {"$ref": "#/components/schemas/ExactPayload", "nullable": True}):
            self.document["components"]["schemas"]["Wrapper"] = schema
            with self.rejected("unsupported|siblings"):
                tool.project(self.document, self.mapping)

    def test_only_explicit_property_item_dictionary_paths_can_be_selected(self):
        self.document["components"]["schemas"]["Wrapper"] = {"allOf": [{"type": "integer", "format": "int64"}]}
        with self.rejected("Only explicit"):
            tool.project(self.document, {"version": 1, "selections": [{"pointer": "/components/schemas/Wrapper/allOf/0", "kind": "int64"}]})

    def test_external_or_reference_examples_fail_with_remediation(self):
        media = self.document["paths"]["/v2/exact/echo"]["post"]["requestBody"]["content"]["application/json"]
        for example in ({"$ref": "#/components/examples/limits"}, {"externalValue": "https://invalid.example/limits.json"}, {}):
            media["examples"] = {"limits": example}
            with self.rejected("Inline the affected example"):
                tool.project(self.document, self.mapping)

    def test_recursive_references_propagate_affected_status_and_examples(self):
        self.document["components"]["schemas"]["A"] = {"type": "object", "properties": {"b": {"$ref": "#/components/schemas/B"}, "payload": {"$ref": "#/components/schemas/ExactPayload"}}}
        self.document["components"]["schemas"]["B"] = {"type": "object", "properties": {"a": {"$ref": "#/components/schemas/A"}}, "example": {"a": {"payload": {"signed": 9007199254740993}}}}
        output, report = tool.project(self.document, self.mapping)
        self.assertEqual("9007199254740993", output["components"]["schemas"]["B"]["example"]["a"]["payload"]["signed"])
        self.assertIn("/components/schemas/B", report["affectedSchemaPointers"])

    def test_unsupported_selected_validation_keyword_is_rejected(self):
        self.leaf()["allOf"] = []
        with self.rejected("Unsupported"):
            tool.project(self.document, self.mapping)

    def test_unselected_complex_schemas_are_preserved(self):
        schema = {"allOf": [{"type": "string", "pattern": "a"}], "example": "abc"}
        self.document["components"]["schemas"]["Untouched"] = schema
        output, _ = tool.project(self.document, self.mapping)
        self.assertEqual(schema, output["components"]["schemas"]["Untouched"])

    def test_openapi_31_is_explicitly_rejected(self):
        self.document["openapi"] = "3.1.0"
        with self.rejected("Only OpenAPI 3.0"):
            tool.project(self.document, self.mapping)

    def test_cli_produces_hash_report_without_changing_source(self):
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory) / "string.json"
            report = Path(directory) / "report.json"
            source = FIXTURE / "numeric.openapi.json"
            original = source.read_bytes()
            result = subprocess.run([sys.executable, str(TOOL), "--input", str(source), "--mapping", str(FIXTURE / "mapping.json"), "--output", str(output), "--report", str(report)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            manifest = json.loads(report.read_bytes())
            self.assertEqual(tool.hashlib.sha256(original).hexdigest(), manifest["sourceSha256"])
            self.assertEqual(tool.hashlib.sha256(output.read_bytes()).hexdigest(), manifest["outputSha256"])
            self.assertEqual(original, source.read_bytes())

    def test_source_alias_and_failures_leave_old_output_intact(self):
        with tempfile.TemporaryDirectory() as directory:
            source = Path(directory) / "numeric.json"
            source.write_bytes((FIXTURE / "numeric.openapi.json").read_bytes())
            original = source.read_bytes()
            result = tool.main(["--input", str(source), "--mapping", str(FIXTURE / "mapping.json"), "--output", str(source), "--report", str(Path(directory) / "report.json")])
            self.assertEqual(2, result)
            self.assertEqual(original, source.read_bytes())
            output = Path(directory) / "old.json"
            output.write_bytes(b"old-output")
            with patch.object(tool.os, "replace", side_effect=OSError("publication failure")):
                with self.assertRaises(OSError):
                    tool.atomic_write(output, b"new-output")
            self.assertEqual(b"old-output", output.read_bytes())
            self.assertEqual(["numeric.json", "old.json"], sorted(path.name for path in Path(directory).iterdir()))

    def test_cli_rejects_symbolic_output_and_report_without_replacing_links(self):
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / "target.json"
            target.write_bytes(b"old-target")
            link = Path(directory) / "link.json"
            try:
                link.symlink_to(target)
            except OSError as error:
                self.skipTest(f"Platform does not permit a real file symlink: {error}")
            for output, report in ((link, Path(directory) / "report.json"), (Path(directory) / "output.json", link)):
                result = subprocess.run([sys.executable, str(TOOL), "--input", str(FIXTURE / "numeric.openapi.json"),
                                         "--mapping", str(FIXTURE / "mapping.json"), "--output", str(output), "--report", str(report)], capture_output=True, text=True)
                self.assertEqual(2, result.returncode, result.stdout + result.stderr)
                self.assertIn("must not be symbolic links", result.stderr)
                self.assertTrue(link.is_symlink())
                self.assertEqual(b"old-target", target.read_bytes())
            self.assertFalse((Path(directory) / "report.json").exists())
            self.assertFalse((Path(directory) / "output.json").exists())

    def test_document_publication_failure_preserves_old_output_and_exposes_report_mismatch(self):
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory) / "output.json"
            report = Path(directory) / "report.json"
            output.write_bytes(b"old-document")
            replace = tool.os.replace

            def publish(source, destination):
                if destination == output:
                    raise OSError("document publication failure")
                replace(source, destination)

            with patch.object(tool.os, "replace", side_effect=publish):
                result = tool.main(["--input", str(FIXTURE / "numeric.openapi.json"), "--mapping", str(FIXTURE / "mapping.json"),
                                    "--output", str(output), "--report", str(report)])
            self.assertEqual(2, result)
            self.assertEqual(b"old-document", output.read_bytes())
            self.assertNotEqual(json.loads(report.read_bytes())["outputSha256"], tool.hashlib.sha256(output.read_bytes()).hexdigest())
            self.assertEqual(["output.json", "report.json"], sorted(path.name for path in Path(directory).iterdir()))


if __name__ == "__main__":
    unittest.main()
