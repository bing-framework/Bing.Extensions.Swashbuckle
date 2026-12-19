from __future__ import annotations
import copy
from decimal import Decimal
import importlib.util
import json
import os
from pathlib import Path
import re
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

    def test_unaffected_component_compositions_and_examples_stay_unchanged(self):
        definitions = self.document["components"]["schemas"]
        definitions["PlainNumber"] = {"type": "integer", "format": "int64", "example": 9007199254740993}
        for keyword in ("allOf", "oneOf", "anyOf", "not"):
            with self.subTest(keyword=keyword):
                branch = {"$ref": "#/components/schemas/PlainNumber"}
                definitions["PlainComposition"] = {keyword: branch if keyword == "not" else [branch],
                                                   "example": 9007199254740993, "default": 9007199254740993}
                before = copy.deepcopy(self.document)
                view, plan, report = self.plan()
                self.assertEqual(before, self.document)
                self.assertEqual(definitions["PlainComposition"], view["components"]["schemas"]["PlainComposition"])
                self.assertEqual(definitions["PlainNumber"], view["components"]["schemas"]["PlainNumber"])
                self.assertNotIn("/components/schemas/PlainComposition", plan["schemas"])
                self.assertNotIn("/components/schemas/PlainComposition", report["affectedSchemaPointers"])
                self.assertEqual("string", tool.resolve(view, SIGNED)["type"])

    def test_unaffected_inline_operation_compositions_stay_out_of_adapter_plan(self):
        for keyword in ("allOf", "oneOf", "anyOf", "not"):
            with self.subTest(keyword=keyword):
                branch = {"type": "object", "properties": {"ordinary": {"type": "integer", "format": "int64"}}}
                media = {"schema": {keyword: branch if keyword == "not" else [branch]},
                         "example": {"ordinary": 9007199254740993}}
                self.document["paths"]["/plain"] = {"post": {
                    "requestBody": {"content": {"application/json": copy.deepcopy(media)}},
                    "responses": {"200": {"description": "ordinary", "content": {"application/json": copy.deepcopy(media)}}}}}
                before = copy.deepcopy(self.document["paths"]["/plain"])
                view, plan, _ = self.plan()
                self.assertEqual(before, view["paths"]["/plain"])
                operation = next(item for item in plan["operations"] if item["path"] == "/plain")
                self.assertIsNone(operation["requestSchema"])
                self.assertEqual({"200": None}, operation["responses"])

    def test_unselected_composition_subtrees_of_affected_objects_stay_unchanged(self):
        definitions = self.document["components"]["schemas"]
        ordinary = "/components/schemas/ExactPayload/properties/label"
        payload = definitions["ExactPayload"]
        for keyword in ("allOf", "oneOf", "anyOf", "not"):
            with self.subTest(keyword=keyword):
                branch = {"$ref": "#" + ordinary}
                definitions["PlainComposition"] = {keyword: branch if keyword == "not" else [branch]}
                payload["properties"]["ordinary"] = {"type": "array", "items": {
                    "type": "object", "additionalProperties": {"$ref": "#/components/schemas/PlainComposition"}}}
                payload.setdefault("example", {})["ordinary"] = [{"key": "unchanged"}]
                before = copy.deepcopy(self.document)
                view, plan, report = self.plan()
                self.assertEqual(before, self.document)
                self.assertEqual(payload["properties"]["ordinary"], view["components"]["schemas"]["ExactPayload"]["properties"]["ordinary"])
                self.assertEqual([{"key": "unchanged"}], view["components"]["schemas"]["ExactPayload"]["example"]["ordinary"])
                self.assertEqual(definitions["PlainComposition"], view["components"]["schemas"]["PlainComposition"])
                self.assertNotIn("/components/schemas/PlainComposition", plan["schemas"])
                self.assertNotIn(ordinary, report["affectedSchemaPointers"])

    def test_allof_collects_inherited_numbers_directions_and_examples(self):
        definitions = self.document["components"]["schemas"]
        definitions["ExactAlias"] = {"$ref": "#/components/schemas/SharedNumeric"}
        definitions["Order"] = {
            "allOf": [{"$ref": "#/components/schemas/ExactAlias"},
                      {"type": "object", "properties": {"result": {"$ref": "#/components/schemas/ResponseNumber"}},
                       "required": ["result"]}],
            "properties": {"name": {"type": "string"}}, "required": ["name"],
            "example": {"signed": 9007199254740993, "result": 18446744073709551615, "name": "order"}}
        media = self.operation["responses"]["200"]["content"]["application/json"]
        media.update(schema={"$ref": "#/components/schemas/Order"}, example=definitions["Order"]["example"])
        before = copy.deepcopy(self.document)
        view, plan, _ = self.plan()
        self.assertEqual(before, self.document)
        order = view["components"]["schemas"]["Order"]
        self.assertNotIn("allOf", order)
        self.assertEqual({"signed", "label", "result", "name"}, set(order["properties"]))
        self.assertCountEqual(["signed", "name"], order["required"])
        self.assertEqual("9007199254740993", order["example"]["signed"])
        example = view["paths"]["/v1/number/echo"]["post"]["responses"]["200"]["content"]["application/json"]["example"]
        self.assertEqual("18446744073709551615", example["result"])
        node = plan["schemas"]["/components/schemas/Order"]
        self.assertEqual(SIGNED, plan["schemas"][node["properties"]["signed"]]["ref"])
        self.assertEqual(["result"], node["omitRequest"])
        self.assertCountEqual(["signed", "name", "result"], node["requiredResponse"])
        with self.assertRaisesRegex(tool.ProjectionError, "unsupported"):
            tool._base.project(self.document, self.mapping)

    def test_inline_allof_selection_keeps_source_identity_and_numeric_constraint(self):
        pointer = "/components/schemas/Invoice/allOf/0/properties/amount"
        self.document["components"]["schemas"]["Invoice"] = {
            "allOf": [{"type": "object", "properties": {
                "amount": {"type": "number", "format": "decimal", "minimum": Decimal("0.1")}}}],
            "example": {"amount": Decimal("9007199254740993.01")}}
        self.mapping["selections"].append({"pointer": pointer, "kind": "decimal"})
        view, plan, report = self.plan()
        invoice = view["components"]["schemas"]["Invoice"]
        self.assertEqual("string", invoice["properties"]["amount"]["type"])
        self.assertEqual("9007199254740993.01", invoice["example"]["amount"])
        self.assertEqual("0.1", plan["schemas"][pointer]["minimum"])
        self.assertEqual(pointer, report["changes"][-1]["pointer"])
        with self.assertRaisesRegex(tool.ProjectionError, "selection paths"):
            tool._base.project(self.document, self.mapping)

    def test_composed_nested_arrays_and_maps_convert_selected_values(self):
        definitions = self.document["components"]["schemas"]
        branch = {"type": "object", "properties": {"nested": {"type": "array", "items": {
            "type": "object", "additionalProperties": {"$ref": "#" + SIGNED}}}}}
        for keyword in ("allOf", "oneOf", "anyOf"):
            with self.subTest(keyword=keyword):
                definitions["Basket"] = {keyword: [branch], "default": {"nested": [{"value": 9007199254740993}]}}
                view, plan, _ = self.plan()
                self.assertEqual("9007199254740993", view["components"]["schemas"]["Basket"]["default"]["nested"][0]["value"])
                nested = plan["schemas"]["/components/schemas/Basket"]["properties"]["nested"]
                self.assertEqual("array", plan["schemas"][nested]["type"])

    def test_compatible_alternatives_share_precision_without_picking_a_discriminator_value(self):
        definitions = self.document["components"]["schemas"]
        for tag in ("paid", "sent"):
            definitions[tag] = {"type": "object", "required": ["state", "id"], "properties": {
                "state": {"type": "string", "enum": [tag]}, "id": {"$ref": "#" + SIGNED}}}
        for keyword in ("oneOf", "anyOf"):
            with self.subTest(keyword=keyword):
                definitions["Event"] = {keyword: [{"$ref": "#/components/schemas/" + tag} for tag in ("paid", "sent")],
                                        "discriminator": {"propertyName": "state"},
                                        "example": {"state": "sent", "id": 9223372036854775807}}
                view, plan, _ = self.plan()
                event = view["components"]["schemas"]["Event"]
                self.assertEqual({"state": "sent", "id": "9223372036854775807"}, event["example"])
                self.assertEqual({"type": "string"}, event["properties"]["state"])
                self.assertNotIn("discriminator", event)
                self.assertCountEqual(["state", "id"], plan["schemas"]["/components/schemas/Event"]["requiredRequest"])

    def test_tagged_alternatives_select_the_correct_numeric_leaf_and_example(self):
        schemas = self.document["components"]["schemas"]
        for keyword in ("oneOf", "anyOf"):
            with self.subTest(keyword=keyword):
                change = schemas["LedgerChange"]
                if keyword != "oneOf":
                    change[keyword] = change.pop("oneOf")
                change["example"] = {"delta": Decimal("0.1234567890123456789012345678"), "kind": "charge", "fee": 1}
                view, plan, _ = self.plan()
                self.assertEqual(2, plan["version"])
                dto = view["components"]["schemas"]["LedgerChange"]
                self.assertCountEqual(["kind", "delta"], dto["required"])
                self.assertEqual("string", dto["properties"]["delta"]["type"])
                self.assertEqual({"delta": "0.1234567890123456789012345678", "kind": "charge", "fee": "1"}, dto["example"])
                dispatch = plan["schemas"]["/components/schemas/LedgerChange"]["discriminator"]
                self.assertEqual("kind", dispatch["propertyName"])
                for label, kind, extra in (("counter", "int64", "revision"), ("charge", "decimal", "fee")):
                    variant = dispatch["mapping"][label]
                    self.assertCountEqual(["kind", "delta", extra], variant["requiredRequest"])
                    leaf = plan["schemas"][variant["properties"]["delta"]]
                    self.assertEqual(kind, plan["schemas"][leaf["ref"]]["kind"])

    def test_tagged_dto_does_not_initialize_another_branch_defaults(self):
        view, _, _ = self.plan()
        schemas = view["components"]["schemas"]
        self.assertNotIn("default", schemas["LedgerChange"]["properties"]["note"])
        self.assertEqual("counter-default", schemas["CounterChange"]["properties"]["note"]["default"])

    def test_tagged_dto_preserves_nullable_variant_for_shared_exact_number(self):
        schemas = self.document["components"]["schemas"]
        schemas["ChargeChange"]["properties"]["delta"] = {"$ref": "#/components/schemas/ExactPayload/properties/nullableSigned"}
        view, _, _ = self.plan()
        self.assertTrue(view["components"]["schemas"]["LedgerChange"]["properties"]["delta"].get("nullable"))

    def test_tagged_dto_requires_only_fields_present_in_both_directions(self):
        self.document["components"]["schemas"]["ExactPayload"]["properties"]["amount"]["readOnly"] = True
        view, plan, _ = self.plan()
        self.assertNotIn("delta", view["components"]["schemas"]["LedgerChange"]["required"])
        variants = plan["schemas"]["/components/schemas/LedgerChange"]["discriminator"]["mapping"]
        self.assertIn("delta", variants["counter"]["requiredRequest"])
        self.assertIn("delta", variants["charge"]["omitRequest"])
        self.assertIn("delta", variants["charge"]["requiredResponse"])

    def test_tagged_unselected_extension_is_not_a_numeric_selection(self):
        charge = self.document["components"]["schemas"]["ChargeChange"]
        charge["properties"]["delta"] = {"type": "number", "format": "double", "x-exact-numbers": {}}
        with self.assertRaisesRegex(tool.ProjectionError, "conflicting oneOf property delta"):
            self.plan()

    def test_tagged_without_mapping_requires_unique_single_value_enums(self):
        schemas = self.document["components"]["schemas"]
        del schemas["LedgerChange"]["discriminator"]["mapping"]
        _, plan, _ = self.plan()
        dispatch = plan["schemas"]["/components/schemas/LedgerChange"]["discriminator"]
        self.assertCountEqual(["counter", "charge"], dispatch["mapping"])
        for values in (["counter"], ["charge", "refund"], []):
            schemas["ChargeChange"]["properties"]["kind"]["enum"] = values
            with self.subTest(values=values), self.assertRaisesRegex(tool.ProjectionError, "discriminator"):
                self.plan()

    def test_tagged_alternatives_reject_incomplete_or_conflicting_mapping(self):
        change = self.document["components"]["schemas"]["LedgerChange"]
        for mapping in ({"counter": "#/components/schemas/CounterChange"},
                        {"charge": "#/components/schemas/CounterChange", "counter": "#/components/schemas/ChargeChange"},
                        {"charge": "#/components/schemas/Other", "counter": "#/components/schemas/CounterChange"}):
            change["discriminator"]["mapping"] = mapping
            with self.subTest(mapping=mapping), self.assertRaisesRegex(tool.ProjectionError, "discriminator"):
                self.plan()

    def test_tagged_examples_must_match_the_active_branch(self):
        change = self.document["components"]["schemas"]["LedgerChange"]
        for example in ({"delta": 1}, {"kind": "absent"}, {"kind": "charge", "revision": 5}):
            change["example"] = example
            with self.subTest(example=example), self.assertRaisesRegex(tool.ProjectionError, "discriminator|inactive"):
                self.plan()

    def test_unambiguous_legacy_schemas_keep_version_one(self):
        schemas = self.document["components"]["schemas"]
        del schemas["ExactPayload"]["properties"]["adjustment"]
        del schemas["NullableExactPayload"]["properties"]["adjustment"]
        del schemas["LedgerChange"]
        self.assertEqual(1, self.plan()[1]["version"])

    def test_discriminator_must_name_an_existing_string_property(self):
        error = self.document["components"]["schemas"]["PrecisionError"]
        error["oneOf"] = error["oneOf"][:1]
        for malformed in ("message", {}, {"propertyName": "missing"}, {"propertyName": "code"}):
            with self.subTest(discriminator=malformed), self.assertRaisesRegex(tool.ProjectionError, "discriminator"):
                error["discriminator"] = malformed
                self.plan()

    def test_named_discriminator_branches_use_constrained_strings_for_net6(self):
        view, _, _ = self.plan()
        for model, value in (("RequestedIssue", "requested-error"), ("InputIssue", "invalid-input")):
            field = view["components"]["schemas"][model]["properties"]["message"]
            self.assertNotIn("enum", field)
            self.assertIsNotNone(re.fullmatch(field["pattern"], value))
            self.assertIsNone(re.fullmatch(field["pattern"], value + "-extra"))
            self.assertEqual([value], self.document["components"]["schemas"][model]["properties"]["message"]["enum"])

    def test_composition_rejects_conflicting_properties_and_alternative_requirements(self):
        definitions = self.document["components"]["schemas"]
        base = {"type": "object", "properties": {"id": {"$ref": "#" + SIGNED}}}
        ordinary = {"type": "object", "properties": {"id": {"type": "integer", "format": "int64"}}}
        for keyword in ("allOf", "oneOf", "anyOf"):
            with self.subTest(keyword=keyword):
                definitions["Conflict"] = {keyword: [base, ordinary]}
                with self.assertRaisesRegex(tool.ProjectionError, "Conflict.*id"):
                    self.plan()
        definitions["Conflict"] = {"oneOf": [base, {**base, "required": ["id"]}]}
        with self.assertRaisesRegex(tool.ProjectionError, "Conflict.*required"):
            self.plan()

    def test_same_shape_different_nested_selections_cannot_share_a_wire_layout(self):
        detail = {"type": "object", "properties": {
            name: {"type": "integer", "format": "int64"} for name in ("id", "amount")}}
        branch = {"type": "object", "properties": {"detail": detail}}
        self.document["components"]["schemas"]["Event"] = {"anyOf": [branch, copy.deepcopy(branch)]}
        for index, name in enumerate(("id", "amount")):
            pointer = f"/components/schemas/Event/anyOf/{index}/properties/detail/properties/{name}"
            self.mapping["selections"].append({"pointer": pointer, "kind": "int64"})
        with self.assertRaisesRegex(tool.ProjectionError, "Event.*detail"):
            self.plan()

    def test_projection_does_not_emit_dangling_refs_to_flattened_inline_fields(self):
        schemas = self.document["components"]["schemas"]
        schemas["Order"] = {"allOf": [{"type": "object", "properties": {"id": {"$ref": "#" + SIGNED}}}]}
        schemas["Alias"] = {"$ref": "#/components/schemas/Order/allOf/0/properties/id"}
        with self.assertRaisesRegex(tool.ProjectionError, "Order/allOf/0/properties/id"):
            self.plan()

    def test_composition_stops_at_not_or_a_same_object_reference_cycle(self):
        schemas = self.document["components"]["schemas"]
        schemas["Bad"] = {"not": {"$ref": "#/components/schemas/SharedNumeric"}}
        with self.assertRaisesRegex(tool.ProjectionError, "unsupported.*not"):
            self.plan()
        schemas["Bad"] = {"allOf": [{"$ref": "#/components/schemas/Bad"}, {"$ref": "#/components/schemas/SharedNumeric"}]}
        with self.assertRaisesRegex(tool.ProjectionError, "cycle"):
            self.plan()

    def test_composed_property_direction_annotations_through_refs_fail(self):
        definitions = self.document["components"]["schemas"]
        payload = definitions["ExactPayload"]
        payload["properties"]["ordinary"] = {"$ref": "#/components/schemas/OrdinaryAlias"}
        definitions["OrdinaryAlias"] = {"$ref": "#/components/schemas/OrdinaryComposition"}
        for keyword in ("allOf", "oneOf", "anyOf", "not"):
            for flag in ("readOnly", "writeOnly"):
                with self.subTest(keyword=keyword, flag=flag):
                    definitions["OrdinaryDirection"] = {"type": "string", flag: True}
                    branch = {"$ref": "#/components/schemas/OrdinaryDirection"}
                    definitions["OrdinaryComposition"] = {keyword: branch if keyword == "not" else [branch]}
                    with self.assertRaisesRegex(tool.ProjectionError, "Direction annotations.*composition"):
                        self.plan()

    def test_composed_property_keeps_explicit_root_direction_and_ignores_nested_property_direction(self):
        payload = self.document["components"]["schemas"]["ExactPayload"]
        payload["required"].append("ordinary")
        for keyword in ("allOf", "oneOf", "anyOf", "not"):
            with self.subTest(keyword=keyword):
                branch = {"type": "object", "properties": {"nested": {"type": "string", "writeOnly": True}}}
                payload["properties"]["ordinary"] = {keyword: branch if keyword == "not" else [branch], "readOnly": True}
                view, plan, _ = self.plan()
                node = plan["schemas"]["/components/schemas/ExactPayload"]
                self.assertIn("ordinary", node["omitRequest"])
                self.assertNotIn("ordinary", node["omitResponse"])
                self.assertNotIn("ordinary", node["requiredRequest"])
                self.assertIn("ordinary", node["requiredResponse"])
                self.assertNotIn("ordinary", view["components"]["schemas"]["ExactPayload"]["required"])

    def test_unrelated_composed_direction_annotations_stay_unchanged(self):
        definitions = self.document["components"]["schemas"]
        for keyword in ("allOf", "oneOf", "anyOf", "not"):
            with self.subTest(keyword=keyword):
                branch = {"type": "string", "readOnly": True}
                definitions["OrdinaryComposition"] = {keyword: branch if keyword == "not" else [branch]}
                view, plan, _ = self.plan()
                self.assertEqual(definitions["OrdinaryComposition"], view["components"]["schemas"]["OrdinaryComposition"])
                self.assertNotIn("/components/schemas/OrdinaryComposition", plan["schemas"])

    def test_composed_direction_inspection_handles_unannotated_ref_cycles(self):
        definitions = self.document["components"]["schemas"]
        payload = definitions["ExactPayload"]
        payload["properties"]["ordinary"] = {"$ref": "#/components/schemas/OrdinaryComposition"}
        definitions["OrdinaryComposition"] = {"allOf": [{"$ref": "#/components/schemas/OrdinaryComposition"}]}
        node = self.plan()[1]["schemas"]["/components/schemas/ExactPayload"]
        self.assertNotIn("ordinary", node["omitRequest"])
        self.assertNotIn("ordinary", node["omitResponse"])

    def test_composed_direction_inspection_finds_annotations_after_ref_cycles(self):
        definitions = self.document["components"]["schemas"]
        definitions["ExactPayload"]["properties"]["ordinary"] = {"$ref": "#/components/schemas/OrdinaryComposition"}
        definitions["OrdinaryComposition"] = {"allOf": [
            {"anyOf": [{"type": "string", "writeOnly": True}]},
            {"$ref": "#/components/schemas/OrdinaryComposition"}]}
        with self.assertRaisesRegex(tool.ProjectionError, "Direction annotations.*composition"):
            self.plan()

    def test_composed_direction_inspection_enforces_reference_depth_budget(self):
        definitions = self.document["components"]["schemas"]
        definitions["ExactPayload"]["properties"]["ordinary"] = {"$ref": "#/components/schemas/OrdinaryComposition"}
        definitions["OrdinaryComposition"] = {"allOf": [{"$ref": "#/components/schemas/Direction0"}]}
        for index in range(61):
            definitions["Direction" + str(index)] = {"$ref": "#/components/schemas/Direction" + str(index + 1)}
        definitions["Direction61"] = {"type": "string"}
        node = self.plan()[1]["schemas"]["/components/schemas/ExactPayload"]
        self.assertNotIn("ordinary", node["omitRequest"])
        definitions["Direction61"] = {"$ref": "#/components/schemas/Direction62"}
        definitions["Direction62"] = {"type": "string"}
        with self.assertRaisesRegex(tool.ProjectionError, "Direction annotation.*depth budget"):
            self.plan()

    def test_external_ref_compositions_and_ref_siblings_fail(self):
        for schema in ({"$ref": "other.json#/X"}, {"allOf": [{"$ref": "#" + SIGNED}]}, {"$ref": "#" + SIGNED, "nullable": True}):
            self.document["components"]["schemas"]["Bad"] = schema
            with self.subTest(schema=schema), self.assertRaises(tool.ProjectionError): self.plan()

    def test_unicode_and_encoded_static_segments_keep_the_original_operation_identity(self):
        for path in ("/v1/中文/{id}", "/v1/%65cho/{id}", "/v1/%E8%AE%A2%E5%8D%95/{id}", "/v1/café/{id}"):
            self.add_route(path, parameters=[self.path_parameter()])
        operations = {item["path"]: item for item in self.plan()[1]["operations"]}
        self.assertEqual(["id"], operations["/v1/中文/{id}"]["pathParameters"])
        self.assertTrue(operations["/v1/%E8%AE%A2%E5%8D%95/{id}"]["requestSchema"])

    def test_route_conflicts_are_checked_after_decoding(self):
        self.add_route("/shop/订单")
        self.add_route("/shop/%e8%ae%a2%e5%8d%95")
        with self.assertRaisesRegex(tool.ProjectionError, "[Oo]verlap|[Dd]uplicate"):
            self.plan()
        del self.document["paths"]["/shop/订单"]
        self.add_route("/{group}/%E8%AE%A2%E5%8D%95", parameters=[self.path_parameter("group")])
        self.add_route("/shop/{id}", parameters=[self.path_parameter()])
        with self.assertRaisesRegex(tool.ProjectionError, "[Oo]verlap"):
            self.plan()

    def test_equivalent_encoded_templates_with_same_name_can_use_different_methods(self):
        self.add_route("/café/{id}", "get", parameters=[self.path_parameter()])
        self.add_route("/caf%C3%A9/{id}", "post", parameters=[self.path_parameter()])
        planned = [op for op in self.plan()[1]["operations"] if op["path"].startswith("/caf")]
        self.assertCountEqual(["GET", "POST"], [op["method"] for op in planned])

    def test_partial_repeated_ambiguous_and_malformed_path_templates_fail(self):
        item = self.document["paths"].pop("/v1/number/echo")
        item["post"]["parameters"] = [self.path_parameter()]
        for path in ("/v1/prefix-{id}", "/v1/{id}.json", "/v1/{id:int}", "/v1/{*id}", "/v1/{id}/{id}", "/v1/{}", "/v1/{id", "/v1/id}",
                     "/v1/%/{id}", "/v1/%C0%AF/{id}", "/v1/%2F/{id}", "/v1/%5C/{id}", "/v1/%7Bname%7D/{id}",
                     "/v1/%252F/{id}", "/v1/%2E./{id}", "/v1/%00/{id}", "/v1/%C2%A0/{id}", "/v1/%20/{id}",
                     "/v1//{id}", "/v1/../{id}", "/v1/./{id}", "/v1\\{id}", "/v1/a b/{id}", "/v1/{id}?x=1", "/v1/{id}#fragment"):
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
