#!/usr/bin/env python3
"""Build an INTERNAL string DTO generation view and an original-number-wire adapter plan.

The server OpenAPI and its JSON number wire contract are never changed. Only the
explicitly named components.schemas numeric leaves are adapted. Standard library only.
"""
from __future__ import annotations

import argparse
import copy
from decimal import Decimal
from functools import partial
import hashlib
import importlib.util
import os
from pathlib import Path
import re
import sys
from urllib.parse import unquote, urlsplit

_spec = importlib.util.spec_from_file_location("exact_number_projection", Path(__file__).parents[1] / "exact-numbers/project.py")
_base = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_base)
ProjectionError = _base.ProjectionError
strict_load, encode_json, resolve = _base.strict_load, _base.encode_json, _base.resolve
fail, child = _base.fail, _base.child

MAX_DOCUMENT_BYTES = 4 * 1024 * 1024
METHODS = {"get", "put", "post", "delete", "options", "head", "patch", "trace"}
UNICODE_CHAR = r"[^\x00-\x9f\s\ud800-\udfff\ufeff]"
SEGMENT_VALUE = re.compile(rf"(?:[A-Za-z0-9._~-]|{UNICODE_CHAR})+")
LITERAL_SEGMENT = re.compile(rf"(?:[A-Za-z0-9._~!$&'()*+,;=:@-]|{UNICODE_CHAR})*")
TEMPLATE_SEGMENT = re.compile(r"\{([A-Za-z0-9_~-]+)\}")
COMPOSITIONS = {"allOf", "oneOf", "anyOf"}
OAS31_DIALECT = "https://spec.openapis.org/oas/3.1/dialect/base"


def route_segments(path: str) -> tuple[tuple[str | None, ...], list[str]]:
    """Decode each literal once for matching; retain the original path in the plan."""
    if "//" in path:
        fail(f"Ambiguous application path: {path}")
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
            try:
                literal = unquote(segment, errors="strict")
            except UnicodeDecodeError:
                fail(f"Invalid UTF-8 path segment: {path}")
            if literal in {".", ".."} or not LITERAL_SEGMENT.fullmatch(literal):
                fail(f"Invalid application path segment: {path}")
            segments.append(literal)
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


def normalize_bounds(schema: dict, path: str) -> None:
    # In 3.1 the inclusive and exclusive limits are independent assertions.
    for key in ("minimum", "maximum"):
        exclusive = "exclusive" + key.title()
        if exclusive not in schema:
            continue
        limit = _base.numeric(schema.pop(exclusive), child(path, exclusive))
        if key in schema:
            inclusive = _base.numeric(schema[key], child(path, key))
            if (inclusive > limit if key == "minimum" else inclusive < limit):
                continue
        schema[key] = limit
        schema[exclusive] = True
    if "minimum" in schema and schema.get("maximum") == schema["minimum"] and (
            schema.get("exclusiveMinimum") or schema.get("exclusiveMaximum")):
        fail(f"Empty numeric interval at {path}")


def normalize_openapi31(source: dict) -> tuple[dict, dict[str, str]]:
    """Lower only schema positions to the existing internal NSwag/adapter model."""
    document = copy.deepcopy(source)
    if document.pop("jsonSchemaDialect", OAS31_DIALECT) != OAS31_DIALECT:
        fail("Unsupported jsonSchemaDialect for OpenAPI 3.1")
    document["openapi"] = "3.0.3"
    schemas, _ = _base.discover(document)
    unsupported = {"nullable", "$id", "$anchor", "$dynamicRef", "$dynamicAnchor", "$defs", "prefixItems",
                   "contains", "unevaluatedItems", "unevaluatedProperties", "patternProperties",
                   "dependentSchemas", "if", "then", "else"}
    for path, schema in schemas.items():
        if schema.pop("$schema", OAS31_DIALECT) != OAS31_DIALECT:
            fail(f"Unsupported schema dialect at {path}")
        if unsupported.intersection(schema):
            fail(f"Unsupported OpenAPI 3.1 keywords at {path}: {sorted(unsupported.intersection(schema))}")
        if "$ref" in schema:
            # A description applies to this use site only, never to the shared target.
            if set(schema) - {"$ref", "title", "description"}:
                fail(f"Unsupported reference siblings at {path}")
            schema.pop("title", None)
            schema.pop("description", None)
            continue
        if "const" in schema:
            value = schema.pop("const")
            if not isinstance(value, (str, int, Decimal)) or isinstance(value, bool):
                fail(f"Expected a numeric or string const at {path}")
            if "enum" in schema and (not isinstance(schema["enum"], list) or not any(
                    entry == value and not isinstance(entry, bool) for entry in schema["enum"])):
                fail(f"const is outside enum at {path}")
            schema["enum"] = [value]
            if isinstance(value, str):
                schema.setdefault("type", "string")
        types = schema.get("type")
        if isinstance(types, list):
            concrete = [item for item in types if item != "null"]
            if (len(concrete) != 1 or types.count("null") > 1 or
                    concrete[0] not in ("boolean", "string", "integer", "number", "array", "object")):
                fail(f"Expected one concrete type and optional null at {path}")
            schema["type"] = concrete[0]
            if "null" in types and ("enum" not in schema or isinstance(schema["enum"], list) and None in schema["enum"]):
                schema["nullable"] = True
        normalize_bounds(schema, path)

    # Keep the source branch indexes until the plan and reference report are built.
    unions = {}
    targets = {s["$ref"] for s in schemas.values() if isinstance(s.get("$ref"), str)}
    null_paths = {path for path, schema in schemas.items() if schema.get("type") == "null"}
    for path, schema in schemas.items():
        for keyword in COMPOSITIONS.intersection(schema):
            branches = schema[keyword]
            if keyword == "allOf" or {"type": "null"} not in branches:
                if schema.get("nullable"):
                    fail(f"Nullable composition needs an explicit null alternative at {path}")
                continue
            others = [branch for branch in branches if branch != {"type": "null"}]
            if (not others or len(others) != len(branches) - 1 or
                    "type" in schema and not schema.get("nullable")):
                fail(f"Ambiguous null alternative at {path}")
            kind = "object"
            for branch in others:
                ref = branch.get("$ref")
                target = schemas.get(ref[1:], {}) if isinstance(ref, str) and ref.startswith("#/") else branch
                if target.get("nullable"):
                    fail(f"Overlapping nullable alternatives at {path}")
                if len(others) == 1 and target.get("type") in ("integer", "number"):
                    kind = target["type"]
                    if set(schema) - _base.ANNOTATIONS - {keyword, "type", "default", "example"}:
                        fail(f"Unsupported constraints on nullable number at {path}")
                elif not ref or target.get("type") != "object":
                    fail(f"Expected a number or object references alongside null at {path}")
            if schema.get("type", kind) != kind:
                fail(f"Conflicting nullable alternative type at {path}")
            array = child(path, keyword)
            if any("#" + child(array, str(i)) in targets for i in range(len(branches))):
                fail(f"Cannot preserve a reference into nullable alternatives at {array}")
            null_paths.remove(child(array, str(branches.index({"type": "null"}))))
            schema.update(type=kind, nullable=True)
            unions[path] = keyword
    if null_paths:
        fail(f"Standalone null types are unsupported at {min(null_paths)}")
    return document, unions


def compose_objects(schemas: dict, affected: set[str], view: dict, selected: dict, *, nullable_unions: dict) -> dict:
    """Keep source pointers per layout, including branches with different numeric leaves."""
    cache = {}
    tag_fields = set()

    def compatible(left, right):
        return left == right or (schemas[left] == schemas[right] and resolve(view, left) == resolve(view, right))

    def numeric_leaf(source):
        seen = set()
        while "$ref" in schemas[source]:
            if source in seen or len(seen) >= 64:
                fail(f"Numeric reference cycle/depth budget exceeded at {source}")
            seen.add(source)
            source = schemas[source]["$ref"][1:]
        return schemas[source] if source in selected else None

    def tagged_layout(path, keyword, items, branches, common, required):
        schema = schemas[path]
        tag = schema["discriminator"]["propertyName"]
        mapping = schema["discriminator"].get("mapping")
        if mapping is not None and (not isinstance(mapping, dict) or len(mapping) != len(branches)):
            fail(f"Incomplete discriminator mapping at {path}")
        variants, union, strings = {}, dict(common), {}
        for item, branch in zip(items, branches):
            properties = common | branch["properties"]
            names = list(dict.fromkeys([*required, *branch["required"]]))
            field = schemas[properties[tag]] if tag in properties else {}
            if tag not in names or field.get("type") != "string" or field.get("nullable") or field.get("readOnly") or field.get("writeOnly"):
                fail(f"Expected a required string discriminator in each branch at {path}")
            values = field.get("enum", [])
            labels = [key for key, ref in mapping.items() if "$ref" in item and ref == item["$ref"]] if mapping is not None else values
            if (not isinstance(labels, list) or len(labels) != 1 or not isinstance(labels[0], str)
                    or labels[0] in variants or ("enum" in field and values != labels)):
                fail(f"Ambiguous discriminator mapping or enum at {path}")
            variants[labels[0]] = {"properties": properties, "required": names}
            for name, source in properties.items():
                previous = union.setdefault(name, source)
                if name == tag:
                    tag_fields.add(source)
                elif name in common and not compatible(common[name], source):
                    fail(f"{path} has conflicting common property {name}")
                elif not compatible(previous, source):
                    left, right = numeric_leaf(previous), numeric_leaf(source)
                    if left is None or right is None:
                        fail(f"{path} has conflicting {keyword} property {name}")
                    field = strings.setdefault(name, {"type": "string"})
                    if left.get("nullable") or right.get("nullable"):
                        field["nullable"] = True
        # Only unconditional fields can be required on the common generated DTO.
        shared = [name for name in union if all(name in v["required"] for v in variants.values())]
        return {"properties": union, "required": shared, "strings": strings,
                "discriminator": {"propertyName": tag, "mapping": variants}}

    def layout(path: str, stack: tuple = ()) -> dict:
        if path in stack or len(stack) >= 64:
            fail(f"Composition reference cycle/depth budget exceeded at {path}")
        if path in cache:
            return cache[path]
        schema = schemas[path]
        if path in nullable_unions and schema.get("type") in ("integer", "number"):
            keyword = nullable_unions[path]
            index = next(i for i, item in enumerate(schema[keyword]) if item != {"type": "null"})
            leaf = child(child(path, keyword), str(index))
            if "$ref" in schemas[leaf]:
                leaf = schemas[leaf]["$ref"][1:]
            if leaf not in selected:
                fail(f"Expected a selected numeric alternative at {path}")
            return {"numericAlternative": leaf}
        if "$ref" in schema:
            ref = schema["$ref"]
            if not isinstance(ref, str) or not ref.startswith("#/") or len(schema) != 1:
                fail(f"Expected a standalone local reference at {path}")
            return layout(ref[1:], stack + (path,))
        keywords = COMPOSITIONS.intersection(schema)
        if (len(keywords) > 1 or "not" in schema or schema.get("type", "object") != "object"
                or "items" in schema or isinstance(schema.get("additionalProperties"), dict)):
            fail(f"Affected schema {path} has unsupported object composition")
        properties = {name: child(child(path, "properties"), name) for name in schema.get("properties", {})}
        required = schema.get("required", [])
        if not isinstance(required, list) or not all(isinstance(name, str) for name in required):
            fail(f"Invalid required array at {path}")
        required = dict.fromkeys(required)
        discriminator = schema.get("discriminator")
        tag = discriminator.get("propertyName") if isinstance(discriminator, dict) else None
        if "discriminator" in schema and not isinstance(tag, str):
            fail(f"Expected discriminator.propertyName at {path}")
        if keywords:
            keyword = next(iter(keywords))
            if not schema[keyword]:
                fail(f"Empty {keyword} at {path}")
            alternatives = keyword != "allOf"
            items = {i: item for i, item in enumerate(schema[keyword])
                     if path not in nullable_unions or item != {"type": "null"}}
            branches = [layout(child(child(path, keyword), str(i)), stack + (path,)) for i in items]
            if any("numericAlternative" in branch for branch in branches):
                fail(f"Cannot compose a nullable number as an object at {path}")
            if any("discriminator" in branch for branch in branches):
                fail(f"Nested discriminator layouts at the same object level are unsupported at {path}")
            first = branches[0]
            if alternatives and tag is not None and any(
                    branch["properties"].keys() != first["properties"].keys()
                    or set(branch["required"]) != set(first["required"])
                    or any(name != tag and not compatible(first["properties"][name], source)
                           for name, source in branch["properties"].items()) for branch in branches[1:]):
                cache[path] = tagged_layout(path, keyword, items.values(), branches, properties, required)
                return cache[path]
            for branch in branches:
                if alternatives:
                    if first["properties"].keys() != branch["properties"].keys():
                        fail(f"{path} has different {keyword} properties")
                    if set(first["required"]) != set(branch["required"]):
                        fail(f"{path} has different {keyword} required fields")
                for name, source in branch["properties"].items():
                    if alternatives and name == tag:
                        tag_fields.add(source)
                    previous = properties.setdefault(name, source)
                    if source == previous:
                        continue
                    left, right = schemas[previous], schemas[source]
                    if alternatives and name == tag and all(
                            prop.get("type") == "string" and set(prop) <= {"type", "enum"} for prop in (left, right)):
                        continue
                    # Equal source shapes can select different nested numeric leaves.
                    if not compatible(previous, source):
                        fail(f"{path} has conflicting {keyword} property {name}")
                required.update(dict.fromkeys(branch["required"]))
        if tag is not None and (tag not in properties or schemas[properties[tag]].get("type") != "string"):
            fail(f"Expected a string discriminator property at {path}")
        cache[path] = {"properties": properties, "required": list(required)}
        return cache[path]

    layouts = {path: layout(path) for path in sorted(affected) if COMPOSITIONS.intersection(schemas[path])}
    # NSwag also emits the named branches. Its generic enum converter requires
    # newer .NET, so keep their string constraints without generating enums.
    for path in tag_fields:
        field = resolve(view, path)
        if field.get("type") == "string" and "enum" in field:
            values = field.pop("enum")
            if not isinstance(values, list) or not all(isinstance(value, str) for value in values):
                fail(f"Expected string discriminator values at {path}")
            field["pattern"] = "^(" + "|".join(re.escape(value) for value in values) + r")$(?![\s\S])"
    return layouts


def make(document: object, mapping: object) -> tuple[dict, dict, dict]:
    original = document
    nullable_unions = {}
    if isinstance(document, dict) and re.fullmatch(r"3\.1\.\d+", str(document.get("openapi", ""))):
        document, nullable_unions = normalize_openapi31(document)
    # Reuse the reviewed pure projection functions, never the old wire identity/CLI.
    # Their numeric work is bounded by bounded_load before the public CLI invokes us.
    compose = partial(compose_objects, nullable_unions=nullable_unions)
    view, projection = _base.project(document, mapping, compose_objects=compose)
    layouts = projection.get("objectLayouts", {})
    projected = _base.discover(view)[0] if layouts else {}
    schemas, _ = _base.discover(document)
    selected = {entry["pointer"]: entry["kind"] for entry in mapping["selections"]}
    affected = set(projection["affectedSchemaPointers"])
    for path in nullable_unions.keys() - affected:
        resolve(view, path)[nullable_unions[path]].remove({"type": "null"})
    for pointer, schema in schemas.items():
        if "$ref" in schema and (not isinstance(schema["$ref"], str) or not schema["$ref"].startswith("#/")):
            fail(f"External schema references are unsupported: {pointer}")
        if "$ref" in schema and set(schema) != {"$ref"}:
            fail(f"Reference siblings are unsupported: {pointer}")
        if any(key in schema and type(schema[key]) is not bool for key in ("readOnly", "writeOnly")) or (schema.get("readOnly") and schema.get("writeOnly")):
            fail(f"readOnly/writeOnly must be booleans and cannot both be true: {pointer}")

    def composition_branches(schema: dict) -> list[dict]:
        branches = [entry for keyword in ("allOf", "oneOf", "anyOf") for entry in schema.get(keyword, [])]
        if isinstance(schema.get("not"), dict):
            branches.append(schema["not"])
        return branches

    def annotation(schema: dict, key: str) -> bool:
        seen = set()
        while "$ref" in schema:
            target = schema["$ref"][1:]
            if target in seen or len(seen) >= 64:
                fail("Direction annotation reference cycle/depth budget exceeded")
            seen.add(target)
            schema = schemas[target]
        # The caller needs this property's direction even when its value is not
        # selected. Do not infer annotations hidden in composition at the same
        # value level; properties/items inside those branches describe other values.
        pending = [(branch, len(seen) + 1) for branch in composition_branches(schema)]
        inspected = {id(schema)}
        while pending:
            branch, depth = pending.pop()
            if depth > 64:
                fail("Direction annotation composition/reference depth budget exceeded")
            if id(branch) in inspected:
                continue
            inspected.add(id(branch))
            if branch.get("readOnly") is True or branch.get("writeOnly") is True:
                fail("Direction annotations inside composition schemas are unsupported")
            if "$ref" in branch:
                pending.append((schemas[branch["$ref"][1:]], depth + 1))
            pending.extend((entry, depth + 1) for entry in composition_branches(branch))
        return schema.get(key) is True

    def object_fields(properties, required):
        omit_request = [name for name, src in properties.items() if annotation(schemas[src], "readOnly")]
        omit_response = [name for name, src in properties.items() if annotation(schemas[src], "writeOnly")]
        return {"properties": properties, "omitRequest": omit_request, "omitResponse": omit_response,
                "requiredRequest": [name for name in required if name not in omit_request],
                "requiredResponse": [name for name in required if name not in omit_response]}

    nodes = {}
    for pointer in sorted(affected):
        schema = schemas[pointer]
        node = {"nullable": schema.get("nullable") is True}
        leaf = layouts.get(pointer, {}).get("numericAlternative", pointer)
        if leaf in selected:
            if leaf != pointer:
                # Reuse the converted numeric shape, not its default or null policy.
                target = projected[pointer]
                target.pop(nullable_unions[pointer])
                target.update({key: value for key, value in projected[leaf].items()
                               if key in ("type", "format", "pattern", "x-exact-numbers")})
                schema = schemas[leaf]
            node["kind"] = selected[leaf]
            for key in ("minimum", "maximum", "multipleOf"):
                if key in schema:
                    node[key] = str(schema[key])
            for key in ("exclusiveMinimum", "exclusiveMaximum"):
                if key in schema:
                    node[key] = schema[key]
            if "enum" in schema:
                node["enum"] = [None if item is None else str(item) for item in schema["enum"]]
                if leaf != pointer:
                    node["enum"].append(None)
        elif "$ref" in schema:
            node["ref"] = schema["$ref"][1:]
        else:
            if schema.get("type") == "array" or "items" in schema:
                if not isinstance(schema.get("items"), dict):
                    fail(f"Affected arrays require an explicit items schema: {pointer}")
                node.update(type="array", items=child(pointer, "items"))
            elif pointer in layouts or schema.get("type") == "object" or "properties" in schema or "additionalProperties" in schema:
                target = projected[pointer] if layouts else resolve(view, pointer)
                if pointer in layouts:
                    layout = layouts[pointer]
                    properties = layout["properties"]
                    required = layout["required"]
                    target.update(type="object", properties={name: projected[src] for name, src in properties.items()})
                    for keyword in COMPOSITIONS:
                        target.pop(keyword, None)
                    discriminator = target.pop("discriminator", None)
                    if discriminator:
                        target["properties"][discriminator["propertyName"]] = {"type": "string"}
                    if "discriminator" in layout:
                        dispatch = layout["discriminator"]
                        # NSwag eagerly initializes defaults, even for a different branch.
                        for name, field in target["properties"].items():
                            if "default" in field and any(name not in variant["properties"] for variant in dispatch["mapping"].values()):
                                target["properties"][name] = {key: value for key, value in field.items() if key != "default"}
                        target["properties"].update(layout["strings"])
                        node["discriminator"] = {"propertyName": dispatch["propertyName"], "mapping": {
                            label: object_fields(**variant) for label, variant in dispatch["mapping"].items()}}
                else:
                    properties = {name: child(child(pointer, "properties"), name) for name in schema.get("properties", {})}
                    required = schema.get("required", [])
                if not isinstance(required, list) or not all(isinstance(name, str) for name in required):
                    fail(f"Invalid required array at {pointer}")
                node.update(type="object", **object_fields(properties, required))
                if isinstance(schema.get("additionalProperties"), dict) and child(pointer, "additionalProperties") in affected:
                    node["additionalProperties"] = child(pointer, "additionalProperties")
                if required or "required" in schema:
                    node["required"] = required
                    # One generated DTO serves both directions; the adapter enforces the
                    # original directional requirements, while these DTO fields may be absent.
                    variants = node["discriminator"]["mapping"].values() if "discriminator" in node else [node]
                    target["required"] = [name for name in required if all(
                        name not in variant["omitRequest"] and name not in variant["omitResponse"] for variant in variants)]
            else:
                fail(f"Unsupported affected schema shape at {pointer}")
        nodes[pointer] = node

    # References into an inline branch may no longer resolve after flattening.
    for schema in projected.values():
        if "$ref" in schema:
            resolve(view, schema["$ref"][1:])

    paths = document.get("paths")
    if not isinstance(paths, dict):
        fail("paths must be an object")
    operations = []
    identities = set()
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
            if segments in template_shapes and template_shapes[segments] != names:
                fail(f"Identical template hierarchies cannot use different parameter names: {path}")
            template_shapes[segments] = names
        for method, operation in item.items():
            if method not in METHODS:
                continue
            if (method, segments) in identities:
                fail(f"Duplicate operation method/path after decoding: {method} {path}")
            identities.add((method, segments))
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
    version = 2 if any("discriminator" in node for node in nodes.values()) else 1
    plan = {"version": version, "contract": "original-number-wire-client-adapter", "schemas": nodes,
            "operations": operations,
            "budgets": {"maxBodyBytes": 1048576, "maxDepth": 64, "maxTokens": 100000,
                        "maxNumberChars": 256, "maxExponent": 256}}
    report = {"version": 1, "status": "PASS", "contract": plan["contract"],
              "generationView": "internal-string-dto-only", "changes": projection["changes"],
              "affectedSchemaPointers": sorted(affected), "referenceImpacts": projection["referenceImpacts"],
              "updatedExamples": projection["updatedExamples"], "operations": operations,
              "boundary": "Original OpenAPI and server number tokens are unchanged; install the matching plan and adapter with the generated SDK."}
    if document is not original:
        report["sourceOpenApi"] = original["openapi"]
        for change in report["changes"]:
            change["before"] = resolve(original, change["pointer"])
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
