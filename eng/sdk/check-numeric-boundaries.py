"""Report SDK number boundaries without rewriting any public OpenAPI value."""
import argparse
import hashlib
import json
import tempfile
from decimal import Decimal
from pathlib import Path


def inspect(value, pointer=""):
    findings = []
    if isinstance(value, dict):
        for key, item in value.items():
            findings.extend(inspect(item, pointer + "/" + key.replace("~", "~0").replace("/", "~1")))
    elif isinstance(value, list):
        for index, item in enumerate(value):
            findings.extend(inspect(item, pointer + "/" + str(index)))
    elif isinstance(value, (int, Decimal)) and not isinstance(value, bool):
        is_decimal = isinstance(value, Decimal)
        if is_decimal and not value.is_finite():
            raise ValueError(f"Non-finite number at JSON pointer {pointer!r}: {value}")
        if (not is_decimal or value == value.to_integral_value()) and (
                value < -9007199254740991 or value > 9007199254740991):
            findings.append({"pointer": pointer, "value": str(value), "risk": "JAVASCRIPT_UNSAFE_INTEGER",
                             "exceedsCSharpInt64": value < -9223372036854775808 or value > 9223372036854775807})
        if is_decimal and Decimal.from_float(float(value)) != value:
            findings.append({"pointer": pointer, "value": str(value), "risk": "BINARY64_DECIMAL_ROUNDING"})
    return findings


def write_report(output, report):
    output.parent.mkdir(parents=True, exist_ok=True)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=output.parent,
                                         suffix=".tmp", delete=False) as stream:
            temporary = Path(stream.name)
            json.dump(report, stream, ensure_ascii=False, indent=2)
        temporary.replace(output)
    finally:
        if temporary is not None:
            temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("document", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--fail-on-risk", action="store_true")
    args = parser.parse_args()
    try:
        if args.output.is_symlink():
            parser.error("Output must not be a symbolic link")
        if args.document.resolve() == args.output.resolve() or (
                args.output.exists() and args.output.samefile(args.document)):
            parser.error("Output must not overwrite the input document")
        source = args.document.read_bytes()
        findings = inspect(json.loads(source.decode("utf-8-sig"), parse_float=Decimal, parse_constant=Decimal))
        write_report(args.output, {
            "sourceSha256": hashlib.sha256(source).hexdigest(),
            "status": "REVIEW_REQUIRED" if findings else "PASS",
            "findings": findings,
        })
    except (ValueError, OSError, RuntimeError) as error:
        parser.error(str(error))
    print(f"SDK_NUMERIC_REPORT risks={len(findings)}; source unchanged; {args.output}")
    if args.fail_on_risk and findings:
        raise SystemExit(2)


if __name__ == "__main__":
    main()
