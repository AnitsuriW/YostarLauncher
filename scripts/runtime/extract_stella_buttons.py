#!/usr/bin/env python3
"""Extract localized Start button artwork (normal + hover) from Stella Sora official launchers."""

import argparse
import json
import os
import re
import struct
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "assets", "StellaSora_JP")
REF_START = os.path.join(OUT_DIR, "start.png")
PNG_SIG = b"\x89PNG\r\n\x1a\n"

DEFAULT_CN_PATHS = [
    r"D:\YostarGames\StellaSora_CN_Gamelauncher",
]
DEFAULT_EN_PATHS = [
    r"D:\YostarGames\StellaSora_EN_Gamelauncher",
    r"D:\YostarGames\StellaSora_Global_Gamelauncher",
    r"D:\YostarGames\StellaSora_Gamelauncher",
]

NORMAL_RE = re.compile(r"^btn_start-[^/\\]+\.png$", re.IGNORECASE)
HOVER_RE = re.compile(r"^btn_start_h-[^/\\]+\.png$", re.IGNORECASE)


def png_dimensions(data):
    if len(data) < 24 or not data.startswith(PNG_SIG):
        raise ValueError("Not a valid PNG image")
    chunk_len, chunk_type = struct.unpack(">I4s", data[8:16])
    if chunk_type != b"IHDR" or chunk_len < 8:
        raise ValueError("PNG missing valid IHDR chunk")
    return struct.unpack(">II", data[16:24])


def resolve_asar(path):
    if not path:
        return None
    if os.path.isfile(path) and path.lower().endswith(".asar"):
        return path
    candidate = os.path.join(path, "resources", "app.asar")
    if os.path.isfile(candidate):
        return candidate
    candidate = os.path.join(path, "app.asar")
    if os.path.isfile(candidate):
        return candidate
    return None


def find_first_asar(candidates):
    for p in candidates:
        found = resolve_asar(p)
        if found:
            return found
    return None


def read_asar_header(fp):
    prefix = fp.read(16)
    if len(prefix) != 16:
        raise ValueError("Truncated ASAR header prefix")
    _, header_size, _, json_len = struct.unpack("<IIII", prefix)
    raw_json = fp.read(json_len)
    if len(raw_json) != json_len:
        raise ValueError("Truncated ASAR JSON header")
    header = json.loads(raw_json.decode("utf-8"))
    base_offset = 8 + header_size
    return header, base_offset


def walk_asar_files(node, prefix=""):
    files = node.get("files", {})
    for name, info in files.items():
        rel = f"{prefix}/{name}" if prefix else name
        if "files" in info:
            yield from walk_asar_files(info, rel)
        elif "offset" in info and "size" in info and not info.get("unpacked"):
            yield rel, name, int(info["offset"]), int(info["size"])


def extract_from_asar(asar_path, lang_code, ref_dims):
    normal_out = os.path.join(OUT_DIR, f"start-{lang_code}.png")
    hover_out = os.path.join(OUT_DIR, f"start-hover-{lang_code}.png")

    with open(asar_path, "rb") as fp:
        header, base_offset = read_asar_header(fp)
        normal_hit = None
        hover_hit = None
        for rel, name, offset, size in walk_asar_files(header):
            if NORMAL_RE.match(name) and normal_hit is None:
                normal_hit = (rel, offset, size)
            elif HOVER_RE.match(name) and hover_hit is None:
                hover_hit = (rel, offset, size)
        if not normal_hit or not hover_hit:
            raise FileNotFoundError(
                f"Could not find btn_start-*.png / btn_start_h-*.png in {asar_path} "
                f"(normal={normal_hit}, hover={hover_hit})"
            )

        for label, hit, dst in (
            ("normal", normal_hit, normal_out),
            ("hover", hover_hit, hover_out),
        ):
            rel, offset, size = hit
            fp.seek(base_offset + offset)
            data = fp.read(size)
            if len(data) != size:
                raise IOError(f"Short read for {rel}: got {len(data)} of {size} bytes")
            dims = png_dimensions(data)
            if ref_dims and dims != ref_dims:
                raise ValueError(
                    f"Dimension mismatch for {rel}: got {dims[0]}x{dims[1]}, "
                    f"expected {ref_dims[0]}x{ref_dims[1]}"
                )
            with open(dst, "wb") as out_fp:
                out_fp.write(data)
            print(f"[{lang_code}] {label}: {rel} -> {os.path.relpath(dst, ROOT)} ({dims[0]}x{dims[1]}, {len(data)} bytes)")


def main():
    parser = argparse.ArgumentParser(description="Extract Stella Sora localized Start button PNGs from app.asar.")
    parser.add_argument("--cn", nargs="?", const=DEFAULT_CN_PATHS[0], help="CN launcher directory or app.asar path")
    parser.add_argument("--en", nargs="?", const="__AUTO__", help="EN/Global launcher directory or app.asar path")
    args = parser.parse_args()

    ref_dims = None
    if os.path.isfile(REF_START):
        with open(REF_START, "rb") as fp:
            ref_dims = png_dimensions(fp.read())

    targets = []
    if args.cn:
        targets.append(("zh", [args.cn], True))
    if args.en:
        if args.en == "__AUTO__":
            targets.append(("en", DEFAULT_EN_PATHS, True))
        else:
            targets.append(("en", [args.en], True))
    if not targets:
        targets = [
            ("zh", DEFAULT_CN_PATHS, False),
            ("en", DEFAULT_EN_PATHS, False),
        ]

    extracted = 0
    for lang_code, candidates, required in targets:
        asar = find_first_asar(candidates)
        if not asar:
            msg = f"[{lang_code}] launcher app.asar not found in: {', '.join(candidates)}"
            if required:
                print(msg, file=sys.stderr)
                return 1
            print(msg + " (skipped)")
            continue
        extract_from_asar(asar, lang_code, ref_dims)
        extracted += 1

    if extracted == 0:
        print("No Stella Sora launchers found to extract.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
