#!/usr/bin/env python3
"""Build an INTERNAL string DTO generation view and an original-number-wire adapter plan.

The server OpenAPI and its JSON number wire contract are never changed. Only the
explicitly named components.schemas numeric leaves are adapted. Standard library only.
"""
from __future__ import annotations

import argparse
from decimal import Decimal
import hashlib
import importlib.util
import os
from pathlib import Path
import re
import sys
from urllib.parse import quote, urlsplit

_spec = importlib.util.spec_from_file_location("exact_number_projection", Path(__file__).parents[1] / "exact-numbers/project.py")
_base = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_base)
ProjectionError = _base.ProjectionError
strict_load, encode_json, resolve = _base.strict_load, _base.encode_json, _base.resolve
fail, child = _base.fail, _base.child

MAX_DOCUMENT_BYTES = 4 * 1024 * 1024
METHODS = {"get", "put", "post", "delete", "options", "head", "patch", "trace"}
SEGMENT_VALUE = re.compile(r"[A-Za-z0-9._~-]+")
TEMPLATE_SEGMENT = re.compile(r"\{([A-Za-z0-9_~-]+)\}")


def route_segments(path: str) -> tuple[tuple[str | None, ...], list[str]]:
    """Keep literal routing unchanged; a parameter occupies one complete segment."""
    names = []
    segments = []
    for segment in path.split("/")[1:]:
        if "{" in segment or "}" in segment:
            match = TEMPLATE_SEGMENT.fullmatch(segment)
            if not match or match[1] in names:
                fail(f"Use distinct whole-segment path template parameters: {path}")
            names.append(match[1])
            segments.append(None)
        else:
            segments.append(segment)
    literal = "/" + "/".join("parameter" if segment is None else segment for segment in segments)
    if (re.search(r"[%?#\\]", literal) or quote(literal, safe="/-._~!$&'()*+,;=:@") != literal
            or "//" in literal or any(segment in {".", ".."} for segment in segments)):
        fail(f"Only unambiguous, unescaped static paths or whole-segment templates are supported: {path}")
    return tuple(segments), names


def routes_overlap(left: tuple[str | None, ...], right: tuple[str | None, ...]) -> bool:
    if len(left) != len(right):
        return False
    for one, two in zip(left, right):
        if one is not None and two is not None and one != two:
            return False
        if one is None and two is not None and not SEGMENT_VALUE.fullmatch(two):
            return False
        if two is None and one is not None and not SEGMENT_VALUE.fullmatch(one):
            return False
    return True


def bounded_load(data: bytes) -> object:
    if len(data) > MAX_DOCUMENT_BYTES:
        fail("Document exceeds the 4 MiB input budget")
    value = strict_load(data)

    def visit(entry: object, depth: int = 0) -> None:
        if depth > 64:
            fail("Document exceeds the depth 64 budget")
        if type(entry) is int and len(str(abs(entry))) > 256:
            fail("Numeric token exceeds the 256 digit budget")
        if isinstance(entry, Decimal):
            _, digits, exponent = entry.as_tuple()
            if len(digits) > 256 or abs(exponent) > 256:
                fail("Numeric token exceeds the 256 digit/exponent budget")
        if isinstance(entry, dict):
            for item in entry.values():
                visit(item, depth + 1)
        if isinstance(entry, list):
            for item in entry:
                visit(item, depth + 1)
    visit(value)
    return value


def make(document: object, mapping: object) -> tuple[dict, dict, dict]:
    # Reuse the reviewed pure projection functions, never the old wire identity/CLI.
    # Their numeric work is bounded by bounded_load before the public CLI invokes us.
    view, projection = _base.project(document, mapping)
    schemas, holders = _base.discover(document)
    selected = {entry["pointer"]: entry["kind"] for entry in mapping["selections"]}
    affected = set(projection["affectedSchemaPointers"])
    for pointer, schema in schemas.items():
        if "$ref" in schema and (not isinstance(schema["$ref"], str) or not schema["$ref"].startswith("#/")):
            fail(f"External schema references are unsupported: {pointer}")
        if any(keyword in schema for keyword in ("allOf", "oneOf", "anyOf", "not")):
            fail(f"Composition schemas are unsupported by this adapter version: {pointer}")
        if "$ref" in schema and set(schema) != {"$ref"}:
            fail(f"Reference siblings are unsupported: {pointer}")
        if any(key in schema and type(schema[key]) is not bool for key in ("readOnly", "writeOnly")) or (schema.get("readOnly") and schema.get("writeOnly")):
            fail(f"readOnly/writeOnly must be booleans and cannot both be true: {pointer}")

    def annotation(schema: dict, key: str) -> bool:
        seen = set()
        while "$ref" in schema:
            target = schema["$ref"][1:]
            if target in seen or len(seen) >= 64:
                fail("Direction annotation reference cycle/depth budget exceeded")
            seen.add(target)
            schema = schemas[target]
        return schema.get(key) is True

    nodes = {}
    for pointer in sorted(affected):
        schema = schemas[pointer]
        node = {"nullable": schema.get("nullable") is True}
        if pointer in selected:
            node["kind"] = selected[pointer]
            for key in ("minimum", "maximum", "multipleOf"):
                if key in schema:
                    node[key] = str(schema[key])
            for key in ("exclusiveMinimum", "exclusiveMaximum"):
                if key in schema:
                    node[key] = schema[key]
            if "enum" in schema:
                node["enum"] = [None if item is None else str(item) for item in schema["enum"]]
        elif "$ref" in schema:
            node["ref"] = schema["$ref"][1:]
        else:
            if schema.get("type") == "array" or "items" in schema:
                if not isinstance(schema.get("items"), dict):
                    fail(f"Affected arrays require an explicit items schema: {pointer}")
                node.update(type="array", items=child(pointer, "items"))
            elif schema.get("type") == "object" or "properties" in schema or "additionalProperties" in schema:
                node.update(type="object", properties={name: child(child(pointer, "properties"), name)
                            for name in schema.get("properties", {})})
                node["omitRequest"] = [name for name, prop in schema.get("properties", {}).items() if annotation(prop, "readOnly")]
                node["omitResponse"] = [name for name, prop in schema.get("properties", {}).items() if annotation(prop, "writeOnly")]
                if isinstance(schema.get("additionalProperties"), dict) and child(pointer, "additionalProperties") in affected:
                    node["additionalProperties"] = child(pointer, "additionalProperties")
                if "required" in schema:
                    if not isinstance(schema["required"], list) or not all(isinstance(name, str) for name in schema["required"]):
                        fail(f"Invalid required array at {pointer}")
                    node["required"] = schema["required"]
                    node["requiredRequest"] = [name for name in schema["required"] if name not in node["omitRequest"]]
                    node["requiredResponse"] = [name for name in schema["required"] if name not in node["omitResponse"]]
                    # One generated DTO serves both directions; the adapter enforces the
                    # original directional requirements, while these DTO fields may be absent.
                    resolve(view, pointer)["required"] = [name for name in schema["required"]
                        if name not in node["omitRequest"] and name not in node["omitResponse"]]
            else:
                fail(f"Unsupported affected schema shape at {pointer}")
        nodes[pointer] = node

    paths = document.get("paths")
    if not isinstance(paths, dict):
        fail("paths must be an object")
    operations = []
    template_shapes = {}
    template_operations = []
    any_affected = False
    for owner in [document] + list(paths.values()) + [operation for item in paths.values() if isinstance(item, dict) for method, operation in item.items() if method in METHODS and isinstance(operation, dict)]:
        for server in owner.get("servers", []) if isinstance(owner, dict) else []:
            if not isinstance(server, dict) or not isinstance(server.get("url"), str) or "{" in server["url"] or urlsplit(server["url"]).path not in ("", "/"):
                fail("This version requires application paths in paths and server URLs without path prefixes/variables")
    def body(holder: object, at: str, *, request: bool, no_body: bool = False) -> str | None:
        if not isinstance(holder, dict) or "$ref" in holder:
            fail(f"Inline request/response objects are required at {at}")
        if "headers" in holder:
            if not isinstance(holder["headers"], dict):
                fail(f"Response headers must be objects: {at}")
            for name, header in holder["headers"].items():
                if not isinstance(header, dict) or "$ref" in header:
                    fail(f"Inline response headers are required: {at}/headers/{name}")
                schema_path = child(child(child(at, "headers"), name), "schema")
                if schema_path in affected:
                    fail(f"Affected response header is unsupported: {schema_path}")
        if "content" not in holder:
            if not no_body:
                fail(f"Body is missing content/media/schema: {at}; only 204/304 may omit content")
            return None
        content = holder["content"]
        if not isinstance(content, dict) or not content:
            fail(f"Content must contain an explicit media/schema: {at}")
        found = None
        for media, entry in content.items():
            if not isinstance(entry, dict) or not isinstance(entry.get("schema"), dict):
                fail(f"Media entry is missing schema: {at}/content/{media}")
            schema_path = child(child(child(at, "content"), media), "schema")
            if schema_path in affected:
                if media.lower() != "application/json":
                    fail(f"Affected non-JSON/form/multipart/streaming media is unsupported: {at}/content/{media}")
                found = schema_path
        if found and set(content) != {"application/json"}:
            fail(f"Affected body must have exactly application/json content: {at}")
        return found

    def parameters(owner: dict, at: str) -> dict:
        entries = owner.get("parameters", [])
        if not isinstance(entries, list):
            fail(f"Parameters must be arrays at {at}")
        found = {}
        for index, parameter in enumerate(entries):
            param_path = child(child(at, "parameters"), str(index))
            if not isinstance(parameter, dict) or "$ref" in parameter:
                fail(f"Inline parameters are required at {param_path}")
            if any(root == param_path or root.startswith(param_path + "/") for root in affected):
                fail(f"Affected query/header/path/cookie parameters are unsupported: {param_path}")
            name, location = parameter.get("name"), parameter.get("in")
            if not isinstance(name, str) or not name or location not in {"query", "header", "path", "cookie"}:
                fail(f"Parameters require a nonempty name and a supported in location: {param_path}")
            key = (name, location)
            if key in found:
                fail(f"Duplicate parameter name/in at {param_path}")
            if location == "path" and parameter.get("required") is not True:
                fail(f"Path parameters must declare required: true at {param_path}")
            found[key] = parameter
        return found

    for path, item in paths.items():
        if not isinstance(path, str) or not path.startswith("/") or not isinstance(item, dict) or "$ref" in item:
            fail(f"Inline absolute path items are required: {path!r}")
        segments, names = route_segments(path)
        path_at = child("/paths", path)
        path_parameters = parameters(item, path_at)
        if names:
            if segments in template_shapes and template_shapes[segments] != path:
                fail(f"Identical template hierarchies cannot use different parameter names: {path}")
            template_shapes[segments] = path
        for method, operation in item.items():
            if method not in METHODS:
                continue
            at = child(child("/paths", path), method)
            if not isinstance(operation, dict):
                fail(f"Operation must be an object: {at}")
            effective_parameters = {**path_parameters, **parameters(operation, at)}
            declared_names = {name for name, location in effective_parameters if location == "path"}
            if declared_names != set(names):
                fail(f"Path template parameters must exactly match the declared path parameters at {at}")
            request_schema = body(operation["requestBody"], child(at, "requestBody"), request=True) if "requestBody" in operation else None
            responses = operation.get("responses")
            if not isinstance(responses, dict) or not responses:
                fail(f"Operation is missing declared responses: {at}")
            result = {}
            for status, response in responses.items():
                if not re.fullmatch(r"[1-5][0-9]{2}|default", status):
                    fail(f"Use explicit HTTP response statuses or default at {at}: {status}")
                result[status] = body(response, child(child(at, "responses"), status), request=False, no_body=status in {"204", "304"})
            if request_schema or any(result.values()):
                any_affected = True
                if "callbacks" in operation:
                    fail(f"Callbacks are unsupported on affected operations: {at}")
            request_required = operation.get("requestBody", {}).get("required", False)
            if type(request_required) is not bool:
                fail(f"requestBody.required must be a boolean: {at}")
            entry = {"method": method.upper(), "path": path, "requestSchema": request_schema,
                     "requestRequired": request_required, "responses": result}
            if names:
                entry["pathParameters"] = names
                for other_method, other_path, other_segments in template_operations:
                    if method == other_method and routes_overlap(segments, other_segments):
                        fail(f"Overlapping path templates for {method.upper()}: {other_path} and {path}")
                template_operations.append((method, path, segments))
            operations.append(entry)
    if not any_affected:
        fail("No selected numeric schema is reachable from a supported JSON operation")
    identities = [(entry["method"], entry["path"]) for entry in operations]
    if len(set(identities)) != len(identities):
        fail("Overlapping operation method/path identities")
    plan = {"version": 1, "contract": "original-number-wire-client-adapter", "schemas": nodes,
            "operations": operations,
            "budgets": {"maxBodyBytes": 1048576, "maxDepth": 64, "maxTokens": 100000,
                        "maxNumberChars": 256, "maxExponent": 256}}
    report = {"version": 1, "status": "PASS", "contract": plan["contract"],
              "generationView": "internal-string-dto-only", "changes": projection["changes"],
              "affectedSchemaPointers": sorted(affected), "referenceImpacts": projection["referenceImpacts"],
              "updatedExamples": projection["updatedExamples"], "operations": operations,
              "boundary": "Original OpenAPI and server number tokens are unchanged; install the matching plan and adapter with the generated SDK."}
    return view, plan, report


def protect(paths: list[Path]) -> list[Path]:
    for path in paths[2:]:
        if path.is_symlink():
            fail("Output destinations must not be symbolic links")
    resolved = [path.resolve() for path in paths]
    if len(set(resolved)) != len(resolved):
        fail("Input, mapping, view, plan and report must be distinct; source overwrite is forbidden")
    for index, one in enumerate(resolved):
        for two in resolved[index + 1:]:
            if one.exists() and two.exists() and os.path.samefile(one, two):
                fail("Paths alias the same file; source overwrite and ambiguous output identities are forbidden")
    return resolved


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("input", "mapping", "output", "plan", "report"):
        parser.add_argument("--" + name, required=True, type=Path)
    args = parser.parse_args(argv)
    try:
        raw_paths = [args.input, args.mapping, args.output, args.plan, args.report]
        paths = protect(raw_paths)
        source, selection = paths[0].read_bytes(), paths[1].read_bytes()
        view, plan, report = make(bounded_load(source), bounded_load(selection))
        view_bytes = (encode_json(view) + "\n").encode("utf-8")
        identity = {"sourceSha256": hashlib.sha256(source).hexdigest(), "mappingSha256": hashlib.sha256(selection).hexdigest(),
                    "viewSha256": hashlib.sha256(view_bytes).hexdigest()}
        plan.update(identity)
        plan_bytes = (encode_json(plan) + "\n").encode("utf-8")
        report.update(identity, planSha256=hashlib.sha256(plan_bytes).hexdigest(), sourcePath=str(paths[0]),
                      mappingPath=str(paths[1]), viewPath=str(paths[2]), planPath=str(paths[3]))
        if protect(raw_paths) != paths or paths[0].read_bytes() != source or paths[1].read_bytes() != selection:
            fail("Source or path identity changed during planning; no output published")
        # Each publication is atomic; all three hashes must match before deployment.
        _base.atomic_write(paths[4], (encode_json(report) + "\n").encode("utf-8"))
        _base.atomic_write(paths[3], plan_bytes)
        _base.atomic_write(paths[2], view_bytes)
        print(f"SDK_NUMBER_PLAN_PASS {len(report['changes'])} selections; {len(plan['operations'])} operations")
        return 0
    except (ProjectionError, OSError, RecursionError, ValueError) as error:
        print(f"SDK_NUMBER_PLAN_FAIL: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
