#!/usr/bin/env python3
"""Export a local Bing offline HTML document to PDF or genuine OOXML DOCX."""

import argparse
import base64
import json
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
import time

from docx_writer import PAPER_TWIPS, write_docx
from reading import XML_INVALID, parse_reading, safe_html


ROOT = Path(__file__).resolve().parents[2]
MAX_INPUT_BYTES = 64 * 1024 * 1024
MAX_FONT_BYTES = 32 * 1024 * 1024
FONT_TYPES = {".ttf": "font/ttf", ".otf": "font/otf", ".ttc": "font/collection",
              ".woff": "font/woff", ".woff2": "font/woff2"}


class ExportCancelled(Exception):
    pass


def local_path(value):
    if value.startswith(("\\\\", "//")) or "://" in value:
        raise ValueError("Only explicit local paths are supported")
    return Path(value).expanduser().absolute()


def read_limited(path, limit, kind):
    if not path.is_file():
        raise ValueError(f"{kind} is not a regular file: {path}")
    with path.open("rb") as source:
        data = source.read(limit + 1)
    if len(data) > limit:
        raise ValueError(f"{kind} exceeds {limit // 1024 // 1024} MiB")
    return data


def print_pdf(temporary, html, options, check_cancel):
    config = {"output": str(temporary), "html": html, "paper": options.paper,
              "landscape": options.landscape, "playwrightModule": str(local_path(options.playwright_module)),
              "timeoutMs": int(options.timeout * 1000)}
    command = [options.node, str(Path(__file__).with_name("print-pdf.cjs"))]
    child = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    try:
        child.stdin.write((json.dumps(config, ensure_ascii=True) + "\n").encode("utf-8"))
        child.stdin.flush()
        while child.poll() is None:
            check_cancel()
            time.sleep(0.05)
        stdout = child.stdout.read().decode("utf-8", errors="replace")
        stderr = child.stderr.read().decode("utf-8", errors="replace")
        check_cancel()
        if child.returncode != 0:
            raise ValueError("PDF export failed: " + stderr.strip())
        return json.loads(stdout)
    finally:
        if child.poll() is None:
            try:
                child.stdin.write(b"cancel\n")
                child.stdin.flush()
                child.wait(timeout=5)
            except (BrokenPipeError, OSError, subprocess.TimeoutExpired):
                child.terminate()
                try:
                    child.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    child.kill()
                    child.wait()
        for stream in (child.stdin, child.stdout, child.stderr):
            stream.close()


def export(options):
    source = local_path(options.input).resolve(strict=True)
    output = local_path(options.output)
    if source.suffix.lower() not in {".html", ".htm"}:
        raise ValueError("Input must be a local .html or .htm document")
    if output.suffix.lower() not in {".pdf", ".docx"}:
        raise ValueError("Output extension must be .pdf or .docx")
    if source == output.resolve() or (output.exists() and os.path.samefile(source, output)):
        raise ValueError("Output must not overwrite the input document")
    if output.is_symlink():
        raise ValueError("Output must not be a symbolic link")
    if output.exists() and not output.is_file():
        raise ValueError("Output must be a regular file")
    if not options.font_name.strip() or len(options.font_name) > 200 or XML_INVALID.search(options.font_name) or any(ord(ch) < 32 for ch in options.font_name):
        raise ValueError("Font name must be a non-empty family name without control characters")
    if not 0 < options.timeout <= 3600:
        raise ValueError("Timeout must be greater than zero and at most 3600 seconds")
    cancel_file = local_path(options.cancel_file) if options.cancel_file else None
    cancelled = False
    deadline = time.monotonic() + options.timeout

    def handle_signal(number, frame):
        nonlocal cancelled
        cancelled = True

    def check_cancel():
        if cancelled or (cancel_file is not None and cancel_file.exists()):
            raise ExportCancelled("Export cancelled; the destination was not replaced")
        if time.monotonic() >= deadline:
            raise TimeoutError(f"Export exceeded {options.timeout:g} seconds; the destination was not replaced")

    previous = {number: signal.signal(number, handle_signal) for number in (signal.SIGINT, signal.SIGTERM)}
    temporary = None
    try:
        check_cancel()
        source_text = read_limited(source, MAX_INPUT_BYTES, "HTML input").decode("utf-8-sig", errors="strict")
        root, title = parse_reading(source_text, options.preset)
        check_cancel()
        font_data = None
        if options.font_file:
            if output.suffix.lower() != ".pdf":
                raise ValueError("--font-file applies to PDF; DOCX uses --font-name and does not embed fonts")
            font_file = local_path(options.font_file).resolve(strict=True)
            if font_file.suffix.lower() not in FONT_TYPES:
                raise ValueError("Font file must be TTF, OTF, TTC, WOFF, or WOFF2")
            font_data = "data:" + FONT_TYPES[font_file.suffix.lower()] + ";base64," + base64.b64encode(read_limited(font_file, MAX_FONT_BYTES, "Font file")).decode("ascii")
        check_cancel()
        output.parent.mkdir(parents=True, exist_ok=True)
        descriptor, name = tempfile.mkstemp(prefix=f".{output.name}.document-export-", suffix=".tmp", dir=output.parent)
        os.close(descriptor)
        temporary = Path(name)
        if output.suffix.lower() == ".docx":
            write_docx(temporary, root, title, options.font_name, options.paper, options.landscape)
            report = {"engine": "python-stdlib-ooxml"}
        else:
            html = safe_html(root, title, options.font_name, font_data)
            report = print_pdf(temporary, html, options, check_cancel)
        check_cancel()
        size = temporary.stat().st_size
        if size == 0:
            raise ValueError("Exporter produced an empty document")
        # The temporary is created beside the destination; replacement is one
        # filesystem operation. Failure and cancellation never truncate old output.
        with temporary.open("rb+") as result:
            os.fsync(result.fileno())
        report.update({"output": str(output), "bytes": size, "title": title, "preset": options.preset,
                       "format": output.suffix.lower()[1:], "paper": options.paper, "landscape": options.landscape})
        check_cancel()
        os.replace(temporary, output)
        temporary = None
        return report
    finally:
        if temporary is not None:
            temporary.unlink(missing_ok=True)
        for number, handler in previous.items():
            signal.signal(number, handler)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", help="UTF-8 offline .html/.htm input")
    parser.add_argument("--output", "-o", required=True, help="Destination .pdf or .docx (atomically replaced on success)")
    parser.add_argument("--paper", choices=PAPER_TWIPS, default="A4")
    parser.add_argument("--preset", choices=("full", "reading"), default="full",
                        help="Keep the input content or omit marked raw definitions and the full appendix")
    parser.add_argument("--landscape", action="store_true")
    parser.add_argument("--font-name", default="Microsoft YaHei", help="Font family for PDF and DOCX")
    parser.add_argument("--font-file", help="Explicit PDF font file; embedded as data, no source assets are loaded")
    parser.add_argument("--playwright-module", default=str(ROOT / "tests/browser/node_modules/playwright"), help="Local Playwright 1.62.1 module directory")
    parser.add_argument("--node", default="node", help="Node.js executable for PDF export")
    parser.add_argument("--timeout", type=float, default=120, help="Overall deadline in seconds (default: 120)")
    parser.add_argument("--cancel-file", help="Cancel when this explicit local marker file exists; marker is never removed")
    options = parser.parse_args(argv)
    try:
        report = export(options)
        print(json.dumps(report, ensure_ascii=True))
        return 0
    except ExportCancelled as error:
        print(str(error), file=sys.stderr)
        return 130
    except TimeoutError as error:
        print(str(error), file=sys.stderr)
        return 124
    except (OSError, ValueError, UnicodeError, subprocess.SubprocessError) as error:
        print(str(error), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
