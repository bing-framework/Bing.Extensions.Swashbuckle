from __future__ import annotations
import copy
from decimal import Decimal
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
TOOL = ROOT / "eng/sdk/number-wire/project.py"
SPEC = importlib.util.spec_from_file_location("number_wire_plan", TOOL)
tool = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(tool)
FIXTURE = ROOT / "tests/SdkNumber.Fixture"
SIGNED = "/components/schemas/ExactPayload/properties/signed"


class PlanTests(unittest.TestCase):
    def setUp(self):
        self.document = tool.bounded_load((FIXTURE / "numeric.openapi.json").read_bytes())
        self.mapping = tool.bounded_load((FIXTURE / "mapping.json").read_bytes())
        self.operation = self.document["paths"]["/v1/number/echo"]["post"]

    def plan(self):
        return tool.make(self.document, self.mapping)

    def test_internal_view_has_unique_number_wire_identity_and_preserves_source(self):
        before = copy.deepcopy(self.document)
        view, plan, report = self.plan()
        self.assertEqual(before, self.document)
        self.assertEqual("original-number-wire-client-adapter", report["contract"])
        self.assertEqual("internal-string-dto-only", report["generationView"])
        self.assertEqual(11, len(report["changes"]))
        self.assertEqual("integer", tool.resolve(self.document, SIGNED)["type"])
        self.assertEqual("string", tool.resolve(view, SIGNED)["type"])
        self.assertEqual("int64", plan["schemas"][SIGNED]["kind"])

    def test_plan_keeps_original_exact_constraints_and_enum(self):
        _, plan, _ = self.plan()
        self.assertEqual("9223372036854775807", plan["schemas"][SIGNED]["maximum"])
        constrained = plan["schemas"]["/components/schemas/ExactPayload/properties/constrainedAmount"]
        self.assertEqual("0.1", constrained["minimum"])
        self.assertEqual("0.1", constrained["multipleOf"])
        self.assertTrue(constrained["exclusiveMinimum"] and constrained["exclusiveMaximum"])
        self.assertEqual(["-9223372036854775808", "0", "9223372036854775807"], plan["schemas"]["/components/schemas/NumericKind"]["enum"])

    def test_directional_required_follows_refs_and_keeps_view_optional(self):
        tool.resolve(self.document, SIGNED)["readOnly"] = True
        unsigned = "/components/schemas/ExactPayload/properties/unsigned"
        tool.resolve(self.document, unsigned)["writeOnly"] = True
        view, plan, _ = self.plan()
        node = plan["schemas"]["/components/schemas/ExactPayload"]
        self.assertNotIn("signed", node["requiredRequest"])
        self.assertIn("unsigned", node["requiredRequest"])
        self.assertIn("signed", node["requiredResponse"])
        self.assertNotIn("unsigned", node["requiredResponse"])
        self.assertEqual(["signed"], node["omitRequest"])
        self.assertEqual(["unsigned"], node["omitResponse"])
        self.assertEqual([], plan["schemas"]["/components/schemas/SharedNumeric"]["requiredRequest"])
        self.assertNotIn("signed", view["components"]["schemas"]["ExactPayload"]["required"])
        self.assertNotIn("unsigned", view["components"]["schemas"]["ExactPayload"]["required"])

    def test_invalid_direction_annotations_fail(self):
        leaf = tool.resolve(self.document, SIGNED)
        for flags in ({"readOnly": "true"}, {"readOnly": True, "writeOnly": True}):
            leaf.pop("readOnly", None); leaf.pop("writeOnly", None)
            leaf.update(flags)
            with self.subTest(flags=flags), self.assertRaisesRegex(tool.ProjectionError, "readOnly|writeOnly"):
                self.plan()

    def test_optional_body_default_and_explicit_required_are_preserved(self):
        holder = self.operation["requestBody"]
        for required in (None, False, True):
            holder.pop("required", None)
            if required is not None: holder["required"] = required
            self.assertEqual(required is True, next(item for item in self.plan()[1]["operations"] if item["path"] == "/v1/number/echo")["requestRequired"])

    def test_examples_and_defaults_are_exact_strings_only_in_view(self):
        view, _, report = self.plan()
        example = view["paths"]["/v1/number/echo"]["post"]["requestBody"]["content"]["application/json"]["examples"]["limits"]["value"]
        self.assertEqual("12345678901234567890123456.78", example["amount"])
        self.assertEqual("18446744073709551615", example["unsigned"])
        self.assertEqual("9223372036854775807", view["paths"]["/v1/number/echo"]["post"]["responses"]["400"]["content"]["application/json"]["example"]["code"])
        self.assertGreater(len(report["updatedExamples"]), 7)

    def test_full_static_path_method_and_real_status_schema(self):
        _, plan, _ = self.plan()
        operation = next(item for item in plan["operations"] if item["path"] == "/v1/number/echo")
        self.assertEqual(("POST", "/v1/number/echo"), (operation["method"], operation["path"]))
        self.assertNotEqual(operation["responses"]["200"], operation["responses"]["400"])
        self.assertNotIn("503", operation["responses"])

    def test_unselected_operations_are_explicitly_planned(self):
        self.document["paths"]["/unselected"] = {"post": {"operationId": "Plain", "responses": {"502": {"description": "raw", "content": {"text/plain": {"schema": {"type": "string"}}}}}}}
        _, plan, _ = self.plan()
        operation = next(item for item in plan["operations"] if item["path"] == "/unselected")
        self.assertIsNone(operation["requestSchema"])
        self.assertEqual({"502": None}, operation["responses"])

    def add_route(self, path, method="post", *, parameters=None):
        operation = copy.deepcopy(self.operation)
        self.document["paths"].setdefault(path, {})[method] = operation
        if parameters is not None:
            operation["parameters"] = parameters
        return operation

    @staticmethod
    def path_parameter(name="id", **values):
        return {"name": name, "in": "path", "required": True, "schema": {"type": "string"}, **values}

    def test_single_segment_templates_preserve_body_schema_and_parameter_names(self):
        self.add_route("/v1/number/items/{id}", parameters=[self.path_parameter()])
        _, plan, _ = self.plan()
        operation = next(item for item in plan["operations"] if item["path"] == "/v1/number/items/{id}")
        self.assertEqual(["id"], operation["pathParameters"])
        self.assertIn(operation["requestSchema"], plan["schemas"])
        self.assertIn(operation["responses"]["200"], plan["schemas"])

    def test_unselected_template_operation_is_explicitly_planned(self):
        self.document["paths"]["/plain/{id}"] = {"get": {"parameters": [self.path_parameter()], "responses": {"200": {"description": "plain", "content": {"application/json": {"schema": {"type": "string"}}}}}}}
        operation = next(item for item in self.plan()[1]["operations"] if item["path"] == "/plain/{id}")
        self.assertEqual(["id"], operation["pathParameters"])
        self.assertEqual({"200": None}, operation["responses"])

    def test_path_level_parameters_are_inherited_and_operation_override_by_name_and_location(self):
        route = "/accounts/{group}/items/{id}"
        operation = self.add_route(route, parameters=[self.path_parameter("id", description="overridden"), {"name": "id", "in": "query", "schema": {"type": "string"}}])
        self.document["paths"][route]["parameters"] = [self.path_parameter("group"), self.path_parameter("id"), {"name": "id", "in": "query", "schema": {"type": "boolean"}}]
        self.assertEqual(["group", "id"], next(item for item in self.plan()[1]["operations"] if item["path"] == route)["pathParameters"])
        operation.pop("parameters")
        self.assertEqual(["group", "id"], next(item for item in self.plan()[1]["operations"] if item["path"] == route)["pathParameters"])

    def test_missing_extra_nonrequired_or_duplicate_path_parameters_fail(self):
        for parameters in ([], [self.path_parameter("other")], [self.path_parameter(), self.path_parameter("extra")],
                           [self.path_parameter(required=False)], [self.path_parameter(required="true")],
                           [{key: value for key, value in self.path_parameter().items() if key != "required"}],
                           [self.path_parameter(), self.path_parameter()], [{"$ref": "#/components/parameters/Id"}]):
            with self.subTest(parameters=parameters):
                self.document["paths"].pop("/items/{id}", None)
                self.add_route("/items/{id}", parameters=parameters)
                with self.assertRaises(tool.ProjectionError): self.plan()
        self.document["paths"].pop("/items/{id}")
        self.add_route("/static", parameters=[self.path_parameter()])
        with self.assertRaises(tool.ProjectionError): self.plan()

    def test_duplicate_path_level_parameters_and_nonrequired_override_fail(self):
        route = "/items/{id}"
        operation = self.add_route(route)
        self.document["paths"][route]["parameters"] = [self.path_parameter(), self.path_parameter()]
        with self.assertRaises(tool.ProjectionError): self.plan()
        self.document["paths"][route]["parameters"] = [self.path_parameter()]
        operation["parameters"] = [self.path_parameter(required=False)]
        with self.assertRaises(tool.ProjectionError): self.plan()

    def test_overlapping_templates_fail_by_compatible_segments(self):
        for first, second in (("/items/{id}", "/items/{slug}"), ("/{entity}/me", "/books/{id}"),
                              ("/a/{group}/x/{id}", "/a/books/{slug}/{key}")):
            with self.subTest(first=first, second=second):
                paths = copy.deepcopy(self.document["paths"])
                for path in (first, second):
                    names = [segment[1:-1] for segment in path.split("/") if segment.startswith("{")]
                    self.add_route(path, parameters=[self.path_parameter(name) for name in names])
                with self.assertRaisesRegex(tool.ProjectionError, "[Oo]verlap|[Aa]mbigu|[Tt]emplate"): self.plan()
                self.document["paths"] = paths

    def test_disjoint_templates_and_static_priority_routes_are_planned(self):
        for path in ("/items/{id}", "/items/{id}/children", "/other/{id}", "/{id}/ending;a", "/fixed/{id}"):
            self.add_route(path, parameters=[self.path_parameter()])
        self.add_route("/items/static")
        self.add_route("/items/static.v1")
        self.assertTrue(self.plan()[1]["operations"])

    def test_dotted_literal_and_template_crossings_are_rejected(self):
        for literal in ("ending.a", "a..b", ".leading", "trailing.", "..."):
            with self.subTest(literal=literal):
                paths = copy.deepcopy(self.document["paths"])
                self.add_route("/{entity}/" + literal, parameters=[self.path_parameter("entity")])
                self.add_route("/fixed/{id}", parameters=[self.path_parameter()])
                with self.assertRaisesRegex(tool.ProjectionError, "[Oo]verlap"):
                    self.plan()
                self.document["paths"] = paths

    def test_dotted_template_crossings_with_different_methods_are_planned(self):
        self.add_route("/{entity}/ending.a", "get", parameters=[self.path_parameter("entity")])
        self.add_route("/fixed/{id}", "post", parameters=[self.path_parameter()])
        self.assertTrue(self.plan()[1]["operations"])

    def test_same_template_supports_different_methods_but_renamed_identical_hierarchy_fails(self):
        self.add_route("/items/{id}", parameters=[self.path_parameter()])
        self.add_route("/items/{id}", "get", parameters=[self.path_parameter()])
        self.assertEqual(2, sum(item["path"] == "/items/{id}" for item in self.plan()[1]["operations"]))
        self.add_route("/items/{slug}", "put", parameters=[self.path_parameter("slug")])
        with self.assertRaises(tool.ProjectionError): self.plan()

    def test_different_methods_can_use_crossing_template_segments(self):
        self.add_route("/{entity}/me", "get", parameters=[self.path_parameter("entity")])
        self.add_route("/books/{id}", "post", parameters=[self.path_parameter()])
        self.assertTrue(self.plan()[1]["operations"])

    def test_shared_refs_arrays_dictionaries_and_unselected_properties_are_explicit(self):
        _, plan, _ = self.plan()
        nodes = plan["schemas"]
        self.assertEqual(SIGNED, nodes["/components/schemas/SharedNumeric/properties/signed"]["ref"])
        payload = nodes["/components/schemas/ExactPayload"]
        self.assertIn("label", payload["properties"])
        self.assertNotIn(payload["properties"]["label"], nodes)
        self.assertIn("items", nodes["/components/schemas/ExactPayload/properties/signedValues"])
        self.assertIn("additionalProperties", nodes["/components/schemas/ExactPayload/properties/amountsByKey"])

    def test_duplicate_keys_trailing_invalid_escape_and_nonfinite_fail(self):
        for value in (b'{"x":1,"x":2}', b'{} false', b'{"x":"\\q"}', b'{"x":NaN}', b'\xff'):
            with self.subTest(value=value), self.assertRaises(tool.ProjectionError):
                tool.bounded_load(value)

    def test_input_number_exponent_depth_and_body_budgets_fail(self):
        for value in (b'{"x":1e999999999999}', b'{"x":' + b'1' * 257 + b'}', b'[' * 66 + b'0' + b']' * 66, b' ' * (tool.MAX_DOCUMENT_BYTES + 1)):
            with self.subTest(value=value[:50]), self.assertRaises((tool.ProjectionError, RecursionError)):
                tool.bounded_load(value)

    def test_decimal_read_write_has_no_float_rounding(self):
        raw = b'{"x":12345678901234567890123456.78,"y":1e-28}'
        value = tool.bounded_load(raw)
        self.assertIsInstance(value["x"], Decimal)
        self.assertEqual(value, tool.bounded_load(tool.encode_json(value).encode()))

    def test_invalid_mapping_duplicate_kind_and_nonleaf_fail(self):
        for entry in ({"pointer": SIGNED, "kind": "decimal"}, {"pointer": "/components/schemas/ExactPayload", "kind": "int64"}, {"pointer": SIGNED, "kind": "float"}):
            self.mapping["selections"] = [entry]
            with self.subTest(entry=entry), self.assertRaises(tool.ProjectionError): self.plan()
        self.mapping["selections"] = [{"pointer": SIGNED, "kind": "int64"}] * 2
        with self.assertRaises(tool.ProjectionError): self.plan()

    def test_affected_query_header_path_parameters_fail(self):
        for location in ("query", "header", "path", "cookie"):
            self.operation["parameters"] = [{"name": "n", "in": location, "schema": {"$ref": "#" + SIGNED}}]
            with self.subTest(location=location), self.assertRaisesRegex(tool.ProjectionError, "parameters"): self.plan()

    def test_response_header_fail(self):
        self.operation["responses"]["200"]["headers"] = {"X-N": {"schema": {"$ref": "#" + SIGNED}}}
        with self.assertRaisesRegex(tool.ProjectionError, "header"): self.plan()

    def test_non_json_form_multipart_streaming_fail(self):
        original = self.operation["requestBody"]["content"]
        for media in ("multipart/form-data", "application/x-www-form-urlencoded", "text/event-stream", "application/octet-stream"):
            self.operation["requestBody"]["content"] = {media: original["application/json"]}
            with self.subTest(media=media), self.assertRaisesRegex(tool.ProjectionError, "non-JSON"): self.plan()

    def test_missing_schema_empty_media_and_body_fail(self):
        for content in ({}, {"application/json": {}}, {"application/json": {"schema": None}}):
            self.operation["requestBody"]["content"] = content
            with self.subTest(content=content), self.assertRaises(tool.ProjectionError): self.plan()
        del self.operation["requestBody"]["content"]
        with self.assertRaises(tool.ProjectionError): self.plan()

    def test_missing_response_media_schema_fails(self):
        del self.operation["responses"]["400"]["content"]
        with self.assertRaisesRegex(tool.ProjectionError, "missing content"): self.plan()

    def test_no_body_204_is_explicitly_supported(self):
        self.operation["responses"]["204"] = {"description": "no content"}
        self.assertIsNone(next(item for item in self.plan()[1]["operations"] if item["path"] == "/v1/number/echo")["responses"]["204"])

    def test_external_ref_compositions_and_ref_siblings_fail(self):
        for schema in ({"$ref": "other.json#/X"}, {"allOf": [{"$ref": "#" + SIGNED}]}, {"$ref": "#" + SIGNED, "nullable": True}):
            self.document["components"]["schemas"]["Bad"] = schema
            with self.subTest(schema=schema), self.assertRaises(tool.ProjectionError): self.plan()

    def test_partial_repeated_ambiguous_and_encoded_path_templates_fail(self):
        item = self.document["paths"].pop("/v1/number/echo")
        item["post"]["parameters"] = [self.path_parameter()]
        for path in ("/v1/prefix-{id}", "/v1/{id}.json", "/v1/{id:int}", "/v1/{*id}", "/v1/{id}/{id}", "/v1/{}", "/v1/{id", "/v1/id}",
                     "/v1/%65cho/{id}", "/v1//{id}", "/v1/../{id}", "/v1/./{id}", "/v1\\{id}", "/v1/a b/{id}", "/v1/中文/{id}", "/v1/{id}?x=1", "/v1/{id}#fragment"):
            self.document["paths"] = {path: item}
            with self.subTest(path=path), self.assertRaises(tool.ProjectionError): self.plan()

    def test_existing_unescaped_static_punctuation_and_trailing_slash_stay_supported(self):
        for path in ("/v1/a.b", "/v1/a;b", "/v1/$value", "/v1/trailing/", "/"):
            self.add_route(path)
        self.assertTrue(self.plan()[1]["operations"])

    def test_server_path_prefix_variables_and_callback_fail(self):
        for url in ("https://example.test/api", "https://{host}/"):
            self.document["servers"] = [{"url": url}]
            with self.subTest(url=url), self.assertRaises(tool.ProjectionError): self.plan()
        self.document.pop("servers")
        self.operation["callbacks"] = {}
        with self.assertRaises(tool.ProjectionError): self.plan()

    def test_invalid_example_range_scale_enum_and_constraint_fail(self):
        leaf = tool.resolve(self.document, SIGNED)
        for value in (9223372036854775808, Decimal("1.5"), "1"):
            leaf["example"] = value
            with self.subTest(value=value), self.assertRaises(tool.ProjectionError): self.plan()

    def test_cli_hashes_original_is_unchanged_and_no_source_alias(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            source = FIXTURE / "numeric.openapi.json"
            before = source.read_bytes()
            command = [sys.executable, str(TOOL), "--input", str(source), "--mapping", str(FIXTURE / "mapping.json"),
                       "--output", str(folder / "view.json"), "--plan", str(folder / "plan.json"), "--report", str(folder / "report.json")]
            result = subprocess.run(command, capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            report = json.loads((folder / "report.json").read_bytes())
            self.assertEqual(tool.hashlib.sha256(before).hexdigest(), report["sourceSha256"])
            self.assertEqual(tool.hashlib.sha256((folder / "plan.json").read_bytes()).hexdigest(), report["planSha256"])
            self.assertEqual(tool.hashlib.sha256((folder / "view.json").read_bytes()).hexdigest(), report["viewSha256"])
            command[command.index("--output") + 1] = str(source)
            self.assertEqual(2, subprocess.run(command, capture_output=True).returncode)
            self.assertEqual(before, source.read_bytes())

    def test_cli_failure_leaves_existing_outputs_intact(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            source = folder / "bad.json"; source.write_bytes(b'{"openapi":3,"openapi":4}')
            for name in ("view", "plan", "report"): (folder / name).write_bytes(b"sentinel")
            result = tool.main(["--input", str(source), "--mapping", str(FIXTURE / "mapping.json"), "--output", str(folder / "view"), "--plan", str(folder / "plan"), "--report", str(folder / "report")])
            self.assertEqual(2, result)
            self.assertTrue(all((folder / name).read_bytes() == b"sentinel" for name in ("view", "plan", "report")))

    def test_destination_hardlink_and_symlink_identity_protection(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            source = folder / "source"; source.write_text("source")
            mapping = folder / "mapping"; mapping.write_text("mapping")
            destination = folder / "destination"; os.link(source, destination)
            with self.assertRaises(tool.ProjectionError): tool.protect([source, mapping, destination, folder / "plan", folder / "report"])
            destination.unlink()
            try: destination.symlink_to(source)
            except OSError: return  # Windows may lack symlink privilege; hardlink protection was still checked.
            with self.assertRaises(tool.ProjectionError): tool.protect([source, mapping, destination, folder / "plan", folder / "report"])

    def test_outputs_must_not_alias_each_other(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            first = folder / "one"; first.write_bytes(b"old")
            second = folder / "two"; os.link(first, second)
            with self.assertRaises(tool.ProjectionError): tool.protect([folder / "source", folder / "mapping", first, second, folder / "report"])


if __name__ == "__main__": unittest.main()
