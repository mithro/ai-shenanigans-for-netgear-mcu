#!/usr/bin/env python3
"""Build a GS108Ev2 or GS108Ev3 SPI flash image from Netgear's published file.

On-flash layout (inferred, see docs/gs108e-hardware.md):

  0x002000  factory data: "FACT", MAC address, 4 bytes not known, serial number
  0x010000  v2 image, or
  0x030000  v3 image

Netgear does not publish the loader, so the rest stays erased.
"""
import argparse
import os
import re
import sys

FLASH_SIZE = 0x100000
FACTORY = 0x2000
SERIAL_SIZE = 20
START = {b"GS108Ev2": 0x10000, b"GS108Ev3": 0x30000}


def build(image, mac, serial):
    model = image[0x22:0x2A]
    if image[0x0E:0x12] != b"UMHD" or model not in START:
        raise ValueError("not a GS108Ev2 or GS108Ev3 image")
    length = image[0x12:0x1A]
    if length != b"%08X" % len(image):
        raise ValueError(f"the header gives the length as {length!r}, but the file has {len(image):#x} bytes")
    if START[model] + len(image) > FLASH_SIZE:
        raise ValueError("the image does not fit in the flash")
    flash = bytearray(b"\xff" * FLASH_SIZE)
    factory = b"FACT" + mac + bytes(4) + serial.ljust(SERIAL_SIZE, b"\0")
    flash[FACTORY : FACTORY + len(factory)] = factory
    flash[START[model] : START[model] + len(image)] = image
    return bytes(flash)


def mac_address(text):
    if not re.fullmatch(r"[0-9a-fA-F]{2}(:[0-9a-fA-F]{2}){5}", text):
        raise argparse.ArgumentTypeError(f"{text!r} is not a MAC address like 02:00:00:00:00:01")
    return bytes.fromhex(text.replace(":", ""))


def serial_number(text):
    data = os.fsencode(text)
    if len(data) > SERIAL_SIZE:
        raise argparse.ArgumentTypeError(f"{len(data)} bytes long, at most {SERIAL_SIZE} fit")
    return data


def main():
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("image")
    p.add_argument("output")
    p.add_argument("--mac", type=mac_address, default="02:00:00:00:00:01")
    p.add_argument("--serial", type=serial_number, default="SIMULATED")
    a = p.parse_args()
    try:
        with open(a.image, "rb") as f:
            image = f.read()
        flash = build(image, a.mac, a.serial)
        with open(a.output, "wb") as f:
            f.write(flash)
    except OSError as e:
        sys.exit(f"{e.filename}: {e.strerror}")
    except ValueError as e:
        sys.exit(f"{a.image}: {e}")


if __name__ == "__main__":
    main()
