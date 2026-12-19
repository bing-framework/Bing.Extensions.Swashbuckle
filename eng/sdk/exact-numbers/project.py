#!/usr/bin/env python3
"""Project explicitly selected OpenAPI 3.0 numeric schemas to a new string wire contract.

No third party modules, binary floating point parsing, or in-place source edits.
See docs/sdk-numeric-strings.md for the supported contract and its deployment boundary.
"""

from __future__ import annotations

import argparse
import copy
from decimal import Decimal
from fractions import Fraction
import hashlib
import json
import os
from pathlib import Path
import re
import sys
import tempfile


class ProjectionError(ValueError):
    pass


KINDS = {
    "int64": ("integer", "int64", "int64-string", r"^(0|-?[1-9][0-9]*)$(?![\s\S])"),
    "uint64": ("integer", "uint64", "uint64-string", r"^(0|[1-9][0-9]*)$(?![\s\S])"),
    "decimal": ("number", "decimal", "decimal-string", r"^-?(0|[1-9][0-9]*)(\.[0-9]+)?$(?![\s\S])"),
}
BOUNDS = {
    "int64": (-(2**63), 2**63 - 1),
    "uint64": (0, 2**64 - 1),
    "decimal": (-79228162514264337593543950335, 79228162514264337593543950335),
}
NUMERIC_KEYS = {"minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf"}
ANNOTATIONS = {
    "title", "description", "nullable", "readOnly", "writeOnly", "deprecated", "xml", "externalDocs",
}
LEAF_KEYS = ANNOTATIONS | NUMERIC_KEYS | {"type", "format", "enum", "default", "example"}
CONTAINER_KEYS = ANNOTATIONS | {
    "$ref", "type", "format", "properties", "additionalProperties", "required", "items",
    "minItems", "maxItems", "uniqueItems", "minProperties", "maxProperties", "default", "example",
}


def fail(message: str) -> None:
    raise ProjectionError(message)


def escape(token: str) -> str:
    return token.replace("~", "~0").replace("/", "~1")


def child(pointer: str, token: str) -> str:
    return pointer + "/" + escape(token)


def tokens(pointer: str) -> list[str]:
    if not isinstance(pointer, str) or not pointer.startswith("/"):
        fail(f"Expected an absolute JSON Pointer, got {pointer!r}")
    if re.search(r"~(?![01])", pointer):
        fail(f"Invalid JSON Pointer escape: {pointer}")
    return [part.replace("~1", "/").replace("~0", "~") for part in pointer[1:].split("/")]


def resolve(document: object, pointer: str) -> object:
    value = document
    for token in tokens(pointer):
        if isinstance(value, dict) and token in value:
            value = value[token]
        elif isinstance(value, list) and re.fullmatch(r"0|[1-9][0-9]*", token) and int(token) < len(value):
            value = value[int(token)]
        else:
            fail(f"JSON Pointer does not exist: {pointer}")
    return value


def strict_load(data: bytes) -> object:
    def pairs(entries: list[tuple[str, object]]) -> dict:
        result = {}
        for key, value in entries:
            if key in result:
                fail(f"Duplicate JSON key: {key!r}")
            result[key] = value
        return result

    def constant(value: str) -> None:
        fail(f"Non-finite JSON number: {value}")

    try:
        return json.loads(data.decode("utf-8-sig"), parse_float=Decimal,
                          object_pairs_hook=pairs, parse_constant=constant)
    except (UnicodeError, ValueError) as error:
        fail(f"Invalid UTF-8 JSON: {error}")


def encode_json(value: object, level: int = 0) -> str:
    """A small JSON writer that emits Decimal tokens without a float intermediate."""
    indent = "  " * level
    nested = "  " * (level + 1)
    if isinstance(value, dict):
        return "{\n" + ",\n".join(nested + json.dumps(k, ensure_ascii=True) + ": " + encode_json(v, level + 1)
                                      for k, v in value.items()) + "\n" + indent + "}" if value else "{}"
    if isinstance(value, list):
        return "[\n" + ",\n".join(nested + encode_json(v, level + 1) for v in value) + "\n" + indent + "]" if value else "[]"
    if isinstance(value, Decimal):
        if not value.is_finite():
            fail("Cannot serialize a non-finite Decimal")
        return str(value)
    return json.dumps(value, ensure_ascii=True, allow_nan=False)


def numeric(value: object, at: str) -> int | Decimal:
    if type(value) is not int and not isinstance(value, Decimal):
        fail(f"Expected an exact JSON number at {at}; strings and booleans are not numeric tokens")
    return value


def numeric_text(value: object, kind: str, at: str) -> str:
    number = numeric(value, at)
    low, high = BOUNDS[kind]
    if not low <= number <= high:
        fail(f"{kind} is out of range at {at}: {number}")
    if kind != "decimal":
        if number != int(number):
            fail(f"Expected an integral {kind} value at {at}")
        return str(int(number))
    decimal = Decimal(number)
    _, digits, exponent = decimal.as_tuple()
    coefficient = int("".join(map(str, digits)))
    while coefficient and exponent < 0 and coefficient % 10 == 0:
        coefficient //= 10
        exponent += 1
    if coefficient and (exponent < -28 or coefficient * 10**max(0, exponent) > BOUNDS["decimal"][1]):
        fail(f"Value at {at} cannot be represented exactly by System.Decimal (96-bit coefficient, scale <= 28)")
    if not coefficient:
        return "0"
    text = format(decimal, "f")
    return text.rstrip("0").rstrip(".") if "." in text else text


def validate_value(value: object, schema: dict, kind: str, at: str) -> object:
    if value is None and schema.get("nullable") is True:
        if "enum" in schema and None not in schema["enum"]:
            fail(f"Null is outside enum at {at}")
        return None
    result = numeric_text(value, kind, at)
    number = numeric(value, at)
    for key, is_min in (("minimum", True), ("maximum", False)):
        if key not in schema:
            continue
        boundary = numeric(schema[key], at + "/" + key)
        exclusive = schema.get("exclusive" + key.title(), False)
        valid = number > boundary if is_min and exclusive else number >= boundary if is_min else number < boundary if exclusive else number <= boundary
        if not valid:
            fail(f"Value violates {key} at {at}")
    if "multipleOf" in schema and (Fraction(number) / Fraction(schema["multipleOf"])).denominator != 1:
        fail(f"Value violates multipleOf at {at}")
    if "enum" in schema and value not in schema["enum"]:
        fail(f"Value is outside enum at {at}")
    return result


def schema_children(path: str, schema: dict) -> list[str]:
    result = []
    for key in ("properties",):
        if key in schema:
            if not isinstance(schema[key], dict):
                fail(f"Expected schema map at {path}/{key}")
            result += [child(child(path, key), name) for name in schema[key]]
    for key in ("items", "additionalProperties", "not"):
        if isinstance(schema.get(key), dict):
            result.append(child(path, key))
    for key in ("allOf", "oneOf", "anyOf"):
        if key in schema:
            if not isinstance(schema[key], list):
                fail(f"Expected schema array at {path}/{key}")
            result += [child(child(path, key), str(index)) for index in range(len(schema[key]))]
    return result


def discover(document: dict) -> tuple[dict[str, dict], list[tuple[str, str]]]:
    roots = []
    holders = []
    if not isinstance(document.get("components", {}), dict):
        fail("components must be an object")
    definitions = document.get("components", {}).get("schemas", {})
    if not isinstance(definitions, dict):
        fail("components.schemas must be an object")
    roots += [child("/components/schemas", name) for name in definitions]

    def walk(value: object, path: str) -> None:
        if isinstance(value, dict):
            if isinstance(value.get("schema"), dict):
                root = child(path, "schema")
                roots.append(root)
                holders.append((path, root))
            for key, entry in value.items():
                if key not in {"schema", "schemas", "example", "examples", "default", "enum"} and not key.startswith("x-"):
                    walk(entry, child(path, key))
        elif isinstance(value, list):
            for index, entry in enumerate(value):
                walk(entry, child(path, str(index)))

    walk(document, "")
    schemas = {}
    pending = roots[:]
    while pending:
        path = pending.pop()
        if path in schemas:
            continue
        schema = resolve(document, path)
        if not isinstance(schema, dict):
            fail(f"Expected an OpenAPI 3.0 schema object at {path}")
        schemas[path] = schema
        pending += schema_children(path, schema)
        ref = schema.get("$ref")
        if isinstance(ref, str) and ref.startswith("#/"):
            pending.append(ref[1:])
    return schemas, holders


def project(document: object, mapping: object, *, compose_objects=None) -> tuple[dict, dict]:
    if not isinstance(document, dict) or not re.fullmatch(r"3\.0\.\d+", str(document.get("openapi", ""))):
        fail("Only OpenAPI 3.0.x JSON documents are supported")
    if not isinstance(mapping, dict) or set(mapping) != {"version", "selections"} or type(mapping["version"]) is not int or mapping["version"] != 1:
        fail("Mapping must contain only version: 1 and selections")
    entries = mapping["selections"]
    if not isinstance(entries, list) or not entries:
        fail("selections must be a nonempty array of explicit {pointer, kind} objects")
    schemas, holders = discover(document)
    selected = {}
    changes = []
    output = copy.deepcopy(document)
    for entry in entries:
        if not isinstance(entry, dict) or set(entry) != {"pointer", "kind"}:
            fail("Every selection must contain only pointer and kind")
        pointer, kind = entry["pointer"], entry["kind"]
        parts = tokens(pointer)
        if len(parts) < 3 or parts[:2] != ["components", "schemas"]:
            fail(f"Select a named components.schemas type or its property/items/additionalProperties leaf: {pointer}")
        suffix = parts[3:]
        while suffix:
            if suffix[0] == "properties" and len(suffix) >= 2:
                suffix = suffix[2:]
            elif (compose_objects and suffix[0] in {"allOf", "oneOf", "anyOf"} and len(suffix) >= 2
                  and re.fullmatch(r"0|[1-9][0-9]*", suffix[1])):
                suffix = suffix[2:]
            elif suffix[0] in {"items", "additionalProperties"}:
                suffix = suffix[1:]
            else:
                fail(f"Only explicit properties/items/additionalProperties selection paths are supported: {pointer}")
        if pointer in selected:
            fail(f"Duplicate selection: {pointer}")
        if not isinstance(kind, str) or kind not in KINDS:
            fail(f"Unknown kind {kind!r}; expected int64, uint64 or decimal")
        schema = resolve(document, pointer)
        if pointer not in schemas or not isinstance(schema, dict):
            fail(f"Selection is not a schema leaf: {pointer}")
        expected_type, expected_format, new_format, pattern = KINDS[kind]
        if schema.get("type") != expected_type or schema.get("format") != expected_format:
            fail(f"Select a {expected_type}/{expected_format} schema for kind {kind}: {pointer}")
        unsupported = set(schema) - LEAF_KEYS - {key for key in schema if key.startswith("x-")}
        if unsupported or "x-exact-numbers" in schema:
            fail(f"Unsupported or already projected leaf at {pointer}: {sorted(unsupported or {'x-exact-numbers'})}; author a separate explicit schema")
        for key in ("nullable", "exclusiveMinimum", "exclusiveMaximum"):
            if key in schema and type(schema[key]) is not bool:
                fail(f"{key} must be boolean at {pointer}")
        for key in ("minimum", "maximum", "multipleOf"):
            if key in schema:
                numeric(schema[key], child(pointer, key))
        for key in ("minimum", "maximum"):
            if "exclusive" + key.title() in schema and key not in schema:
                fail(f"exclusive{key.title()} requires {key} at {pointer}")
        if "minimum" in schema and "maximum" in schema and schema["minimum"] > schema["maximum"]:
            fail(f"minimum exceeds maximum at {pointer}")
        if "multipleOf" in schema and schema["multipleOf"] <= 0:
            fail(f"multipleOf must be positive at {pointer}")
        replacement = copy.deepcopy(schema)
        metadata = {"kind": kind, "sourceType": expected_type, "sourceFormat": expected_format,
                    "range": {"minimum": str(BOUNDS[kind][0]), "maximum": str(BOUNDS[kind][1])}}
        if any(key in schema for key in NUMERIC_KEYS):
            metadata["numericConstraints"] = {key: str(schema[key]) if type(schema[key]) is not bool else schema[key]
                                               for key in sorted(NUMERIC_KEYS) if key in schema}
        if "enum" in schema:
            if not isinstance(schema["enum"], list) or not schema["enum"]:
                fail(f"enum must be a nonempty numeric array at {pointer}")
            if schema.get("nullable") is True and None not in schema["enum"]:
                fail(f"Nullable enum without an explicit null member at {pointer}; set nullable false or include null before projection")
            values = [validate_value(value, schema, kind, child(child(pointer, "enum"), str(i))) for i, value in enumerate(schema["enum"])]
            nonnull = list(dict.fromkeys(value for value in values if value is not None))
            if not nonnull:
                fail(f"A numeric enum must have a non-null member at {pointer}")
            pattern = "^(" + "|".join(re.escape(value) for value in nonnull) + r")$(?![\s\S])"
            metadata["enum"] = values
            metadata["enumProjection"] = "closed-string-pattern"
        for key in NUMERIC_KEYS | {"enum"}:
            replacement.pop(key, None)
        replacement.update(type="string", format=new_format, pattern=pattern)
        replacement["x-exact-numbers"] = metadata
        selected[pointer] = kind
        target = resolve(output, pointer)
        target.clear()
        target.update(replacement)
        changes.append({"pointer": pointer, "kind": kind, "before": copy.deepcopy(schema), "after": target})

    reverse = {path: set() for path in schemas}
    references = []
    for path, schema in schemas.items():
        dependencies = schema_children(path, schema)
        if isinstance(schema.get("$ref"), str) and schema["$ref"].startswith("#/"):
            dependencies.append(schema["$ref"][1:])
            references.append({"pointer": child(path, "$ref"), "target": schema["$ref"][1:]})
        for dependency in dependencies:
            reverse[dependency].add(path)
    affected = set(selected)
    pending = list(selected)
    while pending:
        for parent in reverse[pending.pop()]:
            if parent not in affected:
                affected.add(parent)
                pending.append(parent)
    # Only the number-wire adapter supplies a compiler for composed objects.
    layouts = compose_objects(schemas, affected, output, selected) if compose_objects else {}
    for path in affected - set(selected):
        schema = schemas[path]
        unsupported = set(schema) - CONTAINER_KEYS - {key for key in schema if key.startswith("x-")}
        if path in layouts:
            unsupported -= {"allOf", "oneOf", "anyOf", "discriminator"}
        if unsupported:
            fail(f"Affected schema {path} has unsupported keywords {sorted(unsupported)}; flatten/author its string wire schema explicitly")
        if "$ref" in schema and set(schema) != {"$ref"}:
            fail(f"Affected $ref has siblings at {path}; use an unambiguous standalone schema")

    updated_examples = []

    def convert(path: str, value: object, at: str, depth: int = 0) -> object:
        if path not in affected:
            return copy.deepcopy(value)
        if depth > 200:
            fail(f"Example/reference recursion is too deep at {at}")
        schema = schemas[path]
        if path in selected:
            return validate_value(value, schema, selected[path], at)
        if "$ref" in schema:
            return convert(schema["$ref"][1:], value, at, depth + 1)
        if value is None:
            if schema.get("nullable") is True:
                return None
            fail(f"Non-nullable affected example is null at {at}")
        if "numericAlternative" in layouts.get(path, {}):
            return convert(layouts[path]["numericAlternative"], value, at, depth + 1)
        if path in layouts or schema.get("type") == "object" or "properties" in schema or "additionalProperties" in schema:
            if not isinstance(value, dict):
                fail(f"Expected an object example at {at}")
            result = copy.deepcopy(value)
            layout = layouts.get(path, {})
            properties = layout.get("properties", {})
            if "discriminator" in layout:
                dispatch = layout["discriminator"]
                label = value.get(dispatch["propertyName"])
                if not isinstance(label, str) or label not in dispatch["mapping"]:
                    fail(f"Missing or unknown discriminator at {at}")
                properties = dispatch["mapping"][label]["properties"]
                if (value.keys() & layout["properties"].keys()) - properties.keys():
                    fail(f"Example contains inactive branch fields at {at}")
            for key, entry in value.items():
                if key in properties:
                    result[key] = convert(properties[key], entry, child(at, key), depth + 1)
                elif key in schema.get("properties", {}):
                    result[key] = convert(child(child(path, "properties"), key), entry, child(at, key), depth + 1)
                elif isinstance(schema.get("additionalProperties"), dict):
                    result[key] = convert(child(path, "additionalProperties"), entry, child(at, key), depth + 1)
            return result
        if schema.get("type") == "array" or "items" in schema:
            if not isinstance(value, list) or not isinstance(schema.get("items"), dict):
                fail(f"Expected an array with an explicit items schema at {at}")
            return [convert(child(path, "items"), entry, child(at, str(i)), depth + 1) for i, entry in enumerate(value)]
        fail(f"Cannot project an affected example at {at}; author an explicit string wire schema")

    for path in sorted(affected):
        for key in ("default", "example"):
            if key in schemas[path]:
                target = resolve(output, path)
                target[key] = convert(path, schemas[path][key], child(path, key))
                updated_examples.append(child(path, key))
    for holder_path, schema_path in holders:
        if schema_path not in affected:
            continue
        holder = resolve(document, holder_path)
        target = resolve(output, holder_path)
        if "example" in holder and "examples" in holder:
            fail(f"Both example and examples are present at {holder_path}")
        if "example" in holder:
            target["example"] = convert(schema_path, holder["example"], child(holder_path, "example"))
            updated_examples.append(child(holder_path, "example"))
        if "examples" in holder:
            if not isinstance(holder["examples"], dict):
                fail(f"Expected a named examples object at {holder_path}")
            for name, example in holder["examples"].items():
                example_path = child(child(holder_path, "examples"), name)
                if not isinstance(example, dict) or "$ref" in example or "externalValue" in example or "value" not in example:
                    fail(f"Inline the affected example value at {example_path}; references/external examples are not projected")
                target["examples"][name]["value"] = convert(schema_path, example["value"], child(example_path, "value"))
                updated_examples.append(child(example_path, "value"))
    report = {"version": 1, "status": "PASS", "contract": "new-opt-in-string-wire-version",
              "changes": changes, "updatedExamples": updated_examples,
              "affectedSchemaPointers": sorted(affected),
              "referenceImpacts": [ref for ref in references if ref["target"] in affected],
              "boundary": "Patterns enforce lexical form/enum membership; host validation must enforce numeric bounds, scale and multipleOf."}
    if layouts:
        report["objectLayouts"] = layouts
    return output, report


def atomic_write(path: Path, data: bytes) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(dir=path.parent, prefix="." + path.name + ".", suffix=".tmp", delete=False) as stream:
            temporary = Path(stream.name)
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        if temporary is not None and temporary.exists():
            temporary.unlink()


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", required=True, type=Path)
    parser.add_argument("--mapping", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--report", required=True, type=Path)
    args = parser.parse_args(argv)
    try:
        if args.output.is_symlink() or args.report.is_symlink():
            fail("Output and report must not be symbolic links; select distinct regular destination paths")
        paths = [path.resolve() for path in (args.input, args.mapping, args.output, args.report)]
        if len(set(paths)) != len(paths):
            fail("Input, mapping, output and report must be four distinct paths; source overwrite is forbidden")
        for source in paths[:2]:
            for destination in paths[2:]:
                if destination.exists() and os.path.samefile(source, destination):
                    fail("Output/report aliases a source file; source overwrite is forbidden")
        source_bytes = args.input.read_bytes()
        mapping_bytes = args.mapping.read_bytes()
        output, report = project(strict_load(source_bytes), strict_load(mapping_bytes))
        output_bytes = (encode_json(output) + "\n").encode("utf-8")
        report.update(sourcePath=str(paths[0]), outputPath=str(paths[2]),
                      sourceSha256=hashlib.sha256(source_bytes).hexdigest(),
                      mappingSha256=hashlib.sha256(mapping_bytes).hexdigest(),
                      outputSha256=hashlib.sha256(output_bytes).hexdigest())
        if args.input.read_bytes() != source_bytes or args.mapping.read_bytes() != mapping_bytes:
            fail("Input or mapping changed during projection; no output published")
        atomic_write(args.report, (encode_json(report) + "\n").encode("utf-8"))
        atomic_write(args.output, output_bytes)
        print(f"EXACT_NUMBERS_PROJECTION_PASS {len(report['changes'])} selections; {len(report['updatedExamples'])} examples/defaults")
        return 0
    except (ProjectionError, OSError, RecursionError) as error:
        print(f"EXACT_NUMBERS_PROJECTION_FAIL: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
