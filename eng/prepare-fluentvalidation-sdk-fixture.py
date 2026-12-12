"""Keep the canonical export intact; narrow only NSwag's unsupported UInt64 enum in a smoke fixture."""
import json
import pathlib

root = pathlib.Path(__file__).resolve().parents[1]
source = root / "artifacts/fluentvalidation/openapi/openapi-v1.json"
document = json.loads(source.read_text(encoding="utf-8-sig"))
schema = document["components"]["schemas"]["DemoState"]
assert schema["enum"] == [0, 1, 18446744073709551615], "Canonical UInt64 precision changed"
assert schema["x-enumNames"] == ["Draft", "Ready", "Maximum"]
# NSwag 14.7.1 emits a long enum whose UInt64 maximum cannot compile (CS0266).
# The full document stays available for that limitation; this separate fixture
# exercises request variants and constraints with the tool's supported enum range.
for key in ("enum", "x-enumNames", "x-enumDescriptions"):
    schema[key] = schema[key][:2]
output = root / "artifacts/fluentvalidation/sdk-fixture"
output.mkdir(parents=True, exist_ok=True)
(output / source.name).write_text(json.dumps(document, ensure_ascii=False, indent=2), encoding="utf-8")
(output / "tool-limitations.txt").write_text(
    "NSwag 14.7.1: the canonical UInt64.MaxValue enum generates a long enum (CS0266).\n"
    "This compile smoke excludes only that enum member from a separate fixture.\n"
    "Canonical JSON/YAML and precision assertions retain the exact UInt64 value.\n",
    encoding="utf-8",
)
print("FV_SDK_FIXTURE_READY: canonical UInt64 exact; separate supported-range enum fixture")
