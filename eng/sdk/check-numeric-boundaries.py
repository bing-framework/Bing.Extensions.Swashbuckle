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


def finding_identity(entry, context):
    if not isinstance(entry, dict) or any(not isinstance(entry.get(field), str)
                                          for field in ("pointer", "risk", "value")):
        raise ValueError(f"{context} requires string pointer, risk and value")
    pointer = entry["pointer"]
    if (pointer and not pointer.startswith("/")) or "~" in pointer.replace("~0", "").replace("~1", ""):
        raise ValueError(f"{context} pointer must be a JSON Pointer")
    if entry["risk"] not in ("JAVASCRIPT_UNSAFE_INTEGER", "BINARY64_DECIMAL_ROUNDING"):
        raise ValueError(f"{context} requires a known numeric risk")
    return pointer, entry["risk"], entry["value"]


def apply_reviews(findings, reviews):
    if (not isinstance(reviews, dict) or type(reviews.get("version")) is not int or reviews["version"] != 1
            or not isinstance(reviews.get("entries"), list)):
        raise ValueError("Reviews must contain version 1 and an entries array")
    entries = {}
    for entry in reviews["entries"]:
        identity = finding_identity(entry, "Review")
        if (entry.get("status") not in ("REVIEWED", "IGNORED", "DEFERRED")
                or not isinstance(entry.get("reason"), str) or not entry["reason"].strip()):
            raise ValueError("Review requires a known risk, REVIEWED/IGNORED/DEFERRED status and a non-empty reason")
        if identity in entries:
            raise ValueError(f"Duplicate review for {identity!r}")
        entries[identity] = entry
    matched = set()
    for finding in findings:
        identity = (finding["pointer"], finding["risk"], finding["value"])
        entry = entries.get(identity)
        finding["review"] = {"status": "UNREVIEWED"} if entry is None else {
            "status": entry["status"], "reason": entry["reason"]}
        matched.add(identity)
    return [entry for identity, entry in entries.items() if identity not in matched]


def compare_findings(findings, previous):
    if not isinstance(previous, dict) or not isinstance(previous.get("findings"), list):
        raise ValueError("Previous report requires a findings array")
    source_hash = previous.get("sourceSha256")
    if (not isinstance(source_hash, str) or len(source_hash) != 64
            or any(character not in "0123456789abcdefABCDEF" for character in source_hash)):
        raise ValueError("Previous report requires a sourceSha256 hash")
    old = {}
    for entry in previous["findings"]:
        identity = finding_identity(entry, "Previous report finding")[:2]
        if identity in old:
            raise ValueError(f"Duplicate previous report finding for {identity!r}")
        old[identity] = entry
    current = set()
    for finding in findings:
        identity = (finding["pointer"], finding["risk"])
        current.add(identity)
        former = old.get(identity)
        if former is None:
            finding["change"] = "NEW"
        elif finding["value"] == former["value"]:
            finding["change"] = "UNCHANGED"
        else:
            finding["change"] = "CHANGED"
            finding["previousValue"] = former["value"]
    removed = [{**{key: value for key, value in entry.items()
                   if key in ("pointer", "risk", "value", "exceedsCSharpInt64")}, "change": "REMOVED"}
               for identity, entry in old.items() if identity not in current]
    return {"previousSourceSha256": previous["sourceSha256"], "removedFindings": removed}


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
    parser = argparse.ArgumentParser(description="Report numeric risks without changing the source document.")
    parser.add_argument("document", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--fail-on-risk", action="store_true", help="Exit 2 if any current numeric risk exists")
    parser.add_argument("--reviews", type=Path, help="Version 1 field reviews with exact pointer, risk and value")
    parser.add_argument("--previous-report", type=Path, help="Compare with a saved numeric report")
    parser.add_argument("--fail-on-new-risk", action="store_true",
                        help="Exit 2 for NEW/CHANGED risks without REVIEWED/IGNORED status; requires --previous-report")
    args = parser.parse_args()
    if args.fail_on_new_risk and args.previous_report is None:
        parser.error("--fail-on-new-risk requires --previous-report")
    try:
        if args.output.is_symlink():
            parser.error("Output must not be a symbolic link")
        for input_path in (args.document, args.reviews, args.previous_report):
            if input_path is not None and (input_path.resolve() == args.output.resolve() or (
                    args.output.exists() and args.output.samefile(input_path))):
                parser.error("Output must not overwrite the document, reviews or previous report")
        source = args.document.read_bytes()
        findings = inspect(json.loads(source.decode("utf-8-sig"), parse_float=Decimal, parse_constant=Decimal))
        report = {
            "sourceSha256": hashlib.sha256(source).hexdigest(),
            "status": "REVIEW_REQUIRED" if findings else "PASS",
            "findings": findings,
        }
        if args.reviews is not None or args.previous_report is not None:
            reviews = json.loads(args.reviews.read_text(encoding="utf-8-sig")) if args.reviews is not None else {
                "version": 1, "entries": []}
            report["unmatchedReviews"] = apply_reviews(findings, reviews)
        if args.previous_report is not None:
            previous = json.loads(args.previous_report.read_text(encoding="utf-8-sig"))
            report["comparison"] = compare_findings(findings, previous)
        if args.fail_on_new_risk:
            unhandled = sum(1 for finding in findings if finding["change"] in ("NEW", "CHANGED")
                            and finding["review"]["status"] not in ("REVIEWED", "IGNORED"))
            report["incrementalGate"] = {"status": "BLOCKED" if unhandled else "PASS", "unhandledRiskCount": unhandled}
        write_report(args.output, report)
    except (ValueError, OSError, RuntimeError) as error:
        parser.error(str(error))
    print(f"SDK_NUMERIC_REPORT risks={len(findings)}; source unchanged; {args.output}")
    if (args.fail_on_risk and findings) or (args.fail_on_new_risk and report["incrementalGate"]["unhandledRiskCount"]):
        raise SystemExit(2)


if __name__ == "__main__":
    main()
