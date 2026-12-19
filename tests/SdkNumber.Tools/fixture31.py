"""The same number-wire HTTP fixture authored with OpenAPI 3.1 schema keywords."""
from decimal import Decimal
from pathlib import Path
import sys

from test_plan import FIXTURE, tool


def document31():
    document = tool.bounded_load((FIXTURE / "numeric.openapi.json").read_bytes())
    document["openapi"] = "3.1.1"
    schemas = document["components"]["schemas"]
    fields = schemas["ExactPayload"]["properties"]
    fields["nullableSigned"] = {"type": ["null", "integer"], "format": "int64", "default": None}
    fields["constrainedAmount"] = {
        "type": "number", "format": "decimal", "exclusiveMinimum": Decimal("0.1"),
        "exclusiveMaximum": 10, "multipleOf": Decimal("0.1"), "default": Decimal("0.2")}
    fields["shared"]["description"] = "Shared transaction details"
    schemas["ResponseNumber"] = {
        "type": "integer", "format": "uint64", "readOnly": True, "const": 18446744073709551615}
    detail = schemas["NullableExactPayload"]
    del detail["nullable"]
    detail["type"] = ["object", "null"]
    ledger = schemas["LedgerChange"]
    del ledger["nullable"], ledger["type"]
    ledger["oneOf"].append({"type": "null"})
    for name, tag in (("CounterChange", "counter"), ("ChargeChange", "charge")):
        schemas[name]["properties"]["kind"] = {"type": "string", "const": tag}
    return document


if __name__ == "__main__":
    Path(sys.argv[1]).write_text(tool.encode_json(document31()) + "\n", encoding="utf-8")
