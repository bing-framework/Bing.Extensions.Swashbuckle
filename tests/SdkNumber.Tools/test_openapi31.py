import copy
from decimal import Decimal
import hashlib
import json
from pathlib import Path
import tempfile
import unittest

from fixture31 import document31
from test_plan import FIXTURE, SIGNED, tool

PAYLOAD = "/components/schemas/ExactPayload"
FIELDS = PAYLOAD + "/properties/"
DIALECT = "https://spec.openapis.org/oas/3.1/dialect/base"


class OpenApi31Tests(unittest.TestCase):
    def setUp(self):
        self.doc = document31()
        self.mapping = tool.bounded_load((FIXTURE / "mapping.json").read_bytes())
        self.schemas = self.doc["components"]["schemas"]
        self.fields = self.schemas["ExactPayload"]["properties"]
        media = self.doc["paths"]["/v1/number/echo"]["post"]["requestBody"]["content"]["application/json"]
        self.example = media["examples"]["limits"]["value"]

    def project(self):
        return tool.make(self.doc, self.mapping)

    def test_equivalent_contracts_produce_the_same_adapter_plan(self):
        original = copy.deepcopy(self.doc)
        old = tool.bounded_load((FIXTURE / "numeric.openapi.json").read_bytes())
        view, plan, report = self.project()
        self.assertEqual(tool.make(old, self.mapping)[1], plan)
        self.assertEqual("3.0.3", view["openapi"])
        self.assertEqual("3.1.1", report["sourceOpenApi"])
        self.assertEqual(original, self.doc)
        self.assertEqual(["18446744073709551615"], plan["schemas"]["/components/schemas/ResponseNumber"]["enum"])
        self.assertEqual({"counter", "charge"}, set(plan["schemas"]["/components/schemas/LedgerChange"]["discriminator"]["mapping"]))

    def test_nullable_required_and_nested_types_remain_independent(self):
        self.schemas["ExactPayload"]["required"].append("nullableSigned")
        self.fields["signedValues"]["type"] = ["array", "null"]
        self.fields["signedValues"]["items"]["type"] = ["integer", "null"]
        self.fields["amountsByKey"]["additionalProperties"]["type"] = ["null", "number"]
        self.fields["label"]["type"] = ["string"]
        view, plan, _ = self.project()
        for name in ("nullableSigned", "signedValues", "signedValues/items", "amountsByKey/additionalProperties"):
            self.assertTrue(plan["schemas"][FIELDS + name]["nullable"])
            self.assertTrue(tool.resolve(view, FIELDS + name)["nullable"])
        self.assertIn("nullableSigned", plan["schemas"][PAYLOAD]["requiredRequest"])
        self.assertNotIn("signedValues", plan["schemas"][PAYLOAD]["omitResponse"])
        self.assertEqual("string", tool.resolve(view, FIELDS + "label")["type"])

    def test_constraint_intersection_preserves_exact_bounds_and_original_report(self):
        leaf = self.fields["constrainedAmount"]
        lower = Decimal("0.1000000000000000000000000001")
        leaf.update(minimum=lower, exclusiveMinimum=Decimal("0.1"), maximum=10, exclusiveMaximum=10)
        _, plan, report = self.project()
        node = plan["schemas"][FIELDS + "constrainedAmount"]
        self.assertEqual(str(lower), node["minimum"])
        self.assertFalse(node.get("exclusiveMinimum"))
        self.assertTrue(node["exclusiveMaximum"])
        entry = next(change for change in report["changes"] if change["pointer"] == FIELDS + "constrainedAmount")
        self.assertEqual(leaf, entry["before"])
        self.assertEqual("0.2", entry["after"]["default"])

    def test_const_restricts_nullable_type_and_uses_exact_numeric_membership(self):
        leaf = self.fields["nullableSigned"]
        leaf.pop("default")
        leaf.update(const=9007199254740993, enum=[None, 9007199254740992, 9007199254740993])
        self.example["nullableSigned"] = 9007199254740993
        view, plan, _ = self.project()
        self.assertFalse(plan["schemas"][FIELDS + "nullableSigned"]["nullable"])
        self.assertEqual(["9007199254740993"], plan["schemas"][FIELDS + "nullableSigned"]["enum"])
        self.assertNotIn("const", tool.resolve(view, FIELDS + "nullableSigned"))

    def test_ref_annotations_leave_shared_target_and_example_data_alone(self):
        self.doc["jsonSchemaDialect"] = DIALECT
        self.schemas["SharedNumeric"]["$schema"] = DIALECT
        self.fields["shared"]["title"] = "Shared amount"
        literal = {"type": ["string", "null"], "const": 42, "$ref": "data"}
        self.doc["x-raw"] = literal
        self.fields["shared"]["description"] = "Local usage"
        self.example["metadata"] = literal
        view, plan, _ = self.project()
        self.assertEqual("/components/schemas/SharedNumeric", plan["schemas"][FIELDS + "shared"]["ref"])
        self.assertNotIn("description", view["components"]["schemas"]["SharedNumeric"])
        self.assertEqual(literal, view["x-raw"])
        self.assertEqual(literal, view["paths"]["/v1/number/echo"]["post"]["requestBody"]["content"]
                         ["application/json"]["examples"]["limits"]["value"]["metadata"])
        self.assertNotIn("jsonSchemaDialect", view)

    def test_local_ref_target_nullable_does_not_change_its_other_uses(self):
        self.fields["otherShared"] = {"anyOf": [{"type": "null"}, {"$ref": "#/components/schemas/SharedNumeric"}]}
        view, plan, _ = self.project()
        self.assertTrue(plan["schemas"][FIELDS + "otherShared"]["nullable"])
        self.assertTrue(tool.resolve(view, FIELDS + "otherShared")["nullable"])
        self.assertFalse(plan["schemas"]["/components/schemas/SharedNumeric"]["nullable"])
        self.assertFalse(plan["schemas"][FIELDS + "shared"]["nullable"])

    def test_inline_numeric_alternative_preserves_selection_and_example_pointers(self):
        self.fields["nullableSigned"] = {
            "anyOf": [{"type": "null"}, {"type": "integer", "format": "int64", "minimum": 7}],
            "default": None, "example": 9007199254740993}
        pointer = FIELDS + "nullableSigned"
        selection = next(entry for entry in self.mapping["selections"] if entry["pointer"] == pointer)
        selection["pointer"] += "/anyOf/1"
        view, plan, report = self.project()
        field = tool.resolve(view, pointer)
        self.assertEqual(("string", True, None, "9007199254740993"),
                         (field["type"], field["nullable"], field["default"], field["example"]))
        self.assertNotIn("anyOf", field)
        self.assertEqual({"kind": "int64", "minimum": "7", "nullable": True}, plan["schemas"][pointer])
        self.assertFalse(plan["schemas"][selection["pointer"]]["nullable"])
        self.assertIn(selection["pointer"], [change["pointer"] for change in report["changes"]])

    def test_nullable_numeric_ref_keeps_enum_local_and_converts_non_null_payloads(self):
        pointer = FIELDS + "optionalKind"
        self.fields["optionalKind"] = {
            "oneOf": [{"$ref": "#/components/schemas/NumericKind"}, {"type": "null"}], "default": None}
        self.example["optionalKind"] = -9223372036854775808
        view, plan, _ = self.project()
        self.assertIn(None, plan["schemas"][pointer]["enum"])
        self.assertNotIn(None, plan["schemas"]["/components/schemas/NumericKind"]["enum"])
        self.assertEqual("string", tool.resolve(view, pointer)["type"])
        self.assertIsNone(tool.resolve(view, pointer)["default"])
        example = view["paths"]["/v1/number/echo"]["post"]["requestBody"]["content"]["application/json"]
        self.assertEqual("-9223372036854775808", example["examples"]["limits"]["value"]["optionalKind"])
        self.example["optionalKind"] = 1
        with self.assertRaisesRegex(tool.ProjectionError, "enum"):
            self.project()

    def test_nullable_numeric_union_does_not_drop_wrapper_constraints(self):
        self.fields["optionalKind"] = {
            "anyOf": [{"$ref": "#/components/schemas/NumericKind"}, {"type": "null"}], "maximum": 0}
        with self.assertRaisesRegex(tool.ProjectionError, "optionalKind"):
            self.project()

    def test_object_composition_never_treats_a_nullable_number_as_an_object(self):
        self.fields["badLayout"] = {"allOf": [
            {"anyOf": [{"$ref": "#/components/schemas/NumericKind"}, {"type": "null"}]}]}
        with self.assertRaisesRegex(tool.ProjectionError, "badLayout"):
            self.project()

    def test_nullable_type_does_not_override_enum_excluding_null(self):
        leaf = self.fields["nullableSigned"]
        leaf.update(enum=[1, 2], default=1)
        with self.assertRaisesRegex(tool.ProjectionError, "examples/limits/value/nullableSigned"):
            self.project()
        self.example["nullableSigned"] = 1
        _, plan, _ = self.project()
        self.assertFalse(plan["schemas"][FIELDS + "nullableSigned"]["nullable"])

    def test_ambiguous_or_null_only_types_fail_at_the_source_pointer(self):
        for value in (["number", "integer"], ["integer", "integer"], [], ["null"], "null", ["integer", None]):
            self.fields["signed"]["type"] = value
            with self.subTest(value=value), self.assertRaisesRegex(tool.ProjectionError, SIGNED):
                self.project()

    def test_reference_assertions_and_nonlocal_resolution_are_not_erased(self):
        for extra in ({"minimum": 2}, {"type": "object"}, {"readOnly": True}, {"$id": "relative"},
                      {"$dynamicRef": "#amount"}, {"$ref": "other.json#/SharedNumeric"}):
            self.fields["shared"] = {"$ref": "#/components/schemas/SharedNumeric", **extra}
            with self.subTest(extra=extra), self.assertRaisesRegex(tool.ProjectionError, FIELDS + "shared"):
                self.project()

    def test_unsupported_dialect_or_untracked_schema_branch_fails(self):
        for key in ("$schema", "$dynamicRef", "$id", "if", "prefixItems", "patternProperties"):
            self.schemas["ExactPayload"][key] = "https://example.org/unsupported"
            with self.subTest(key=key), self.assertRaisesRegex(tool.ProjectionError, PAYLOAD):
                self.project()
            del self.schemas["ExactPayload"][key]
        self.doc["jsonSchemaDialect"] = "https://example.org/custom"
        with self.assertRaisesRegex(tool.ProjectionError, "jsonSchemaDialect"):
            self.project()

    def test_mixed_legacy_keywords_and_impossible_number_constraints_fail(self):
        for extra in ({"nullable": True}, {"exclusiveMaximum": True}, {"const": None},
                      {"const": 2, "enum": [1]}, {"minimum": 2, "exclusiveMaximum": 2}):
            self.fields["signed"] = {"type": "integer", "format": "int64", **extra}
            with self.subTest(extra=extra), self.assertRaisesRegex(tool.ProjectionError, SIGNED):
                self.project()

    def test_nullable_composition_must_not_accept_an_overlapping_oneof(self):
        self.schemas["ChargeChange"]["type"] = ["null", "object"]
        with self.assertRaisesRegex(tool.ProjectionError, "LedgerChange"):
            self.project()

    def test_references_into_nullable_unions_never_silently_switch_targets(self):
        for name in ("A", "B", "C"):
            self.schemas[name] = {"type": "object", "properties": {name: {"type": "string"}}}
        for keyword, index in (("oneOf", 0), ("anyOf", 1)):
            branches = [{"$ref": "#/components/schemas/" + name} for name in ("A", "B", "C")]
            branches.insert(index, {"type": "null"})
            self.schemas["OptionalUnion"] = {keyword: branches}
            self.fields["alias"] = {"$ref": f"#/components/schemas/OptionalUnion/{keyword}/{index + 1}"}
            with self.subTest(keyword=keyword), self.assertRaisesRegex(tool.ProjectionError, "OptionalUnion"):
                self.project()

    def test_report_pointers_still_identify_the_original_branches_when_null_is_first(self):
        branches = self.schemas["LedgerChange"]["oneOf"]
        branches.insert(0, branches.pop())
        _, plan, report = self.project()
        impacts = [link for link in report["referenceImpacts"] if "/LedgerChange/oneOf/" in link["pointer"]]
        self.assertEqual(2, len(impacts))
        for link in impacts:
            self.assertEqual("#" + link["target"], tool.resolve(self.doc, link["pointer"]))
            self.assertIn(link["pointer"].removesuffix("/$ref"), plan["schemas"])
        self.assertNotIn("/components/schemas/LedgerChange/oneOf/0", plan["schemas"])

    def test_cli_hashes_31_source_and_does_not_publish_a_failed_projection(self):
        with tempfile.TemporaryDirectory() as temp:
            source, view, plan, report = [Path(temp, name + ".json") for name in ("source", "view", "plan", "report")]
            data = (tool.encode_json(self.doc) + "\n").encode("utf-8")
            source.write_bytes(data)
            args = ["--input", str(source), "--mapping", str(FIXTURE / "mapping.json"),
                    "--output", str(view), "--plan", str(plan), "--report", str(report)]
            self.assertEqual(0, tool.main(args))
            self.assertEqual(data, source.read_bytes())
            self.assertEqual(hashlib.sha256(data).hexdigest(), json.loads(plan.read_bytes())["sourceSha256"])
            before = [path.read_bytes() for path in (view, plan, report)]
            self.fields["signed"]["type"] = ["integer", "string"]
            source.write_text(tool.encode_json(self.doc), encoding="utf-8")
            self.assertEqual(2, tool.main(args))
            self.assertEqual(before, [path.read_bytes() for path in (view, plan, report)])
