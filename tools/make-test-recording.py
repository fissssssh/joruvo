#!/usr/bin/env python3
"""Convert an Annex-B H.264/H.265 elementary stream into a Joruvo .joruvo recording.

The recording contains the same byte stream the scrcpy video socket produces (codec id,
session packet, config packet, media packets), so the player can replay it through the real
reader/decoder path without a device.

Requires ffmpeg/ffprobe on PATH (only for packet boundaries; the stream itself is copied as-is).

Example:
    python tools/make-test-recording.py test.h264 out.joruvo --fps 60
"""

from __future__ import annotations

import argparse
import json
import os
import struct
import subprocess
import sys

MAGIC = b"DSCR"
VERSION = 1
CODEC_IDS = {"h264": 0x68323634, "h265": 0x68323635}
CONFIG_NAL_TYPES = {
    "h264": {7, 8},          # SPS, PPS
    "h265": {32, 33, 34},    # VPS, SPS, PPS
}


def run(cmd: list[str]) -> str:
    result = subprocess.run(cmd, capture_output=True, text=True)
    if result.returncode != 0:
        sys.stderr.write(result.stderr)
        raise SystemExit(f"command failed: {' '.join(cmd)}")
    return result.stdout


def probe(path: str) -> dict:
    return json.loads(
        run([
            "ffprobe", "-v", "error", "-select_streams", "v:0",
            "-show_entries", "stream=codec_name,width,height",
            "-of", "json", path,
        ])
    )["streams"][0]


def packets(path: str) -> list[tuple[int, str]]:
    text = run([
        "ffprobe", "-v", "error", "-show_packets",
        "-show_entries", "packet=size,flags", "-of", "csv=p=0", path,
    ])
    result = []
    for line in text.strip().splitlines():
        parts = line.split(",")
        if len(parts) >= 2:
            result.append((int(parts[0]), parts[1]))
    return result


def annexb_nals(data: bytes):
    offset = 0
    while True:
        start = data.find(b"\x00\x00\x01", offset)
        if start < 0:
            return
        payload_start = start + 3
        next_start = data.find(b"\x00\x00\x01", payload_start)
        end = len(data) if next_start < 0 else next_start
        yield data[payload_start], data[payload_start:end]
        offset = end


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", help="Annex-B .h264/.h265 file")
    parser.add_argument("output", help="output .joruvo path")
    parser.add_argument("--fps", type=float, default=60.0, help="frame rate used for synthetic PTS")
    parser.add_argument("--codec", choices=sorted(CODEC_IDS), help="override the detected codec")
    parser.add_argument("--no-config-check", action="store_true", help="skip SPS/PPS validation")
    args = parser.parse_args()

    info = probe(args.input)
    codec = args.codec or info["codec_name"]
    if codec not in CODEC_IDS:
        raise SystemExit(f"unsupported codec {codec}")
    width, height = int(info["width"]), int(info["height"])

    data = open(args.input, "rb").read()
    packet_list = packets(args.input)
    if sum(size for size, _ in packet_list) != len(data):
        raise SystemExit("ffprobe packet sizes do not cover the input file")

    first_au = data[: packet_list[0][0]]
    wanted = CONFIG_NAL_TYPES[codec]
    config = b""
    found = set()
    for header, payload in annexb_nals(first_au):
        nal_type = (header & 0x1F) if codec == "h264" else ((header >> 1) & 0x3F)
        if nal_type in wanted:
            config += b"\x00\x00\x00\x01" + payload
            found.add(nal_type)
    if not args.no_config_check and found != wanted:
        raise SystemExit(f"missing config NALs: expected {wanted}, found {found}")

    interval_us = max(1, round(1_000_000 / args.fps))
    offset = 0
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    with open(args.output, "wb") as f:
        f.write(MAGIC + bytes([VERSION, 0, 0, 0]))
        f.write(struct.pack(">I", CODEC_IDS[codec]))
        f.write(struct.pack(">III", 0x80000000, width, height))
        f.write(struct.pack(">Q", 1 << 62) + struct.pack(">I", len(config)) + config)

        for index, (size, flags) in enumerate(packet_list):
            au = data[offset:offset + size]
            offset += size
            pts = index * interval_us
            if "K" in flags:
                pts |= 1 << 61
            f.write(struct.pack(">Q", pts) + struct.pack(">I", size))
            f.write(au)

    print(f"wrote {args.output}: {width}x{height} {codec}, {len(packet_list)} packets, "
          f"{os.path.getsize(args.output)} bytes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
