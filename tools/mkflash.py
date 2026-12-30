#!/usr/bin/env python3
"""Build a bootable GS105PE SPI flash image from Netgear's published files.

On-flash layout (see docs/gs105pe-hardware.md):

  0x000000  loader (first two bytes: size of the shared window, 0x4000)
  0x001002  runtime payload bytes 0x0000-0x2ffd  -> code 0x1000-0x3ffd
  0x01c000  runtime payload bytes 0x2ffe-...     -> PSBANK 3, 4, ... at 0x4000
  0x1fc000  MAC address (0xfc000 with --size 1)
"""
import argparse
import struct
import sys

HEADER = 20
SPLIT = 0x2FFE
SIZES = {1: 0x100000, 2: 0x200000}      # MB; a 1 MB part ignores the top address bit
MAC_ADDRESS = 0x1FC000
MAGIC = 0x12345678


def parse_image(data):
    """Check both checksums and return the payload."""
    if len(data) < HEADER + SPLIT:
        raise ValueError(f"image is too short: {len(data)} bytes")
    magic, length, hdr_sum, payload_sum = struct.unpack(">4I", data[:16])
    header, payload = data[:HEADER], data[HEADER:]
    if magic != MAGIC:
        raise ValueError(f"bad magic {magic:#x}")
    if length != len(payload):
        raise ValueError(f"length field {length:#x}, payload is {len(payload):#x}")
    want = sum(header[:8]) + sum(header[12:])
    if hdr_sum != want:
        raise ValueError(f"header checksum {hdr_sum:#x}, computed {want:#x}")
    want = (sum(payload) + sum(0xFF - b for b in header)) & 0xFFFFFFFF
    if payload_sum != want:
        raise ValueError(f"payload checksum {payload_sum:#x}, computed {want:#x}")
    return payload


def build(loader, image, mac, size=SIZES[2]):
    payload = parse_image(image)
    if loader[:2] != b"\x00\x40":
        raise ValueError("not a loader: it does not start with 00 40")
    if len(loader) > 0x1C000:
        raise ValueError("loader overlaps the runtime image")
    if 0x1C000 + len(payload) - SPLIT > MAC_ADDRESS % size:
        raise ValueError("runtime image overlaps the settings area")
    if any(loader[0x1002:0x4000]):
        raise ValueError("loader's hole at 0x1002-0x3fff is not empty")
    flash = bytearray(b"\xff" * size)
    flash[: len(loader)] = loader
    flash[0x1002:0x4000] = payload[:SPLIT]
    flash[0x1C000 : 0x1C000 + len(payload) - SPLIT] = payload[SPLIT:]
    flash[MAC_ADDRESS % size : MAC_ADDRESS % size + 6] = mac
    return bytes(flash)


def main():
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("loader")
    p.add_argument("image")
    p.add_argument("output")
    p.add_argument("--mac", default="02:00:00:00:00:01")
    p.add_argument("--size", type=int, choices=SIZES, default=2, help="flash size in MB (default 2)")
    a = p.parse_args()
    mac = bytes.fromhex(a.mac.replace(":", ""))
    if len(mac) != 6:
        sys.exit("MAC address must be 6 bytes")
    with open(a.loader, "rb") as f:
        loader = f.read()
    with open(a.image, "rb") as f:
        image = f.read()
    try:
        flash = build(loader, image, mac, SIZES[a.size])
    except ValueError as e:
        sys.exit(f"mkflash: {e}")
    with open(a.output, "wb") as f:
        f.write(flash)


if __name__ == "__main__":
    main()
