#!/usr/bin/env python3
"""Build a GS108Ev2 or GS108Ev3 SPI flash image from Netgear's published file.

On-flash layout (inferred, see docs/gs108e-hardware.md):

  0x002000  factory data: "FACT", MAC address, 4 bytes not known, serial number
  0x010000  v2 image, or
  0x030000  v3 image

Netgear does not publish the loader, so the rest stays erased.
"""
import argparse
import sys

FLASH_SIZE = 0x100000
FACTORY = 0x2000
START = {b"GS108Ev2": 0x10000, b"GS108Ev3": 0x30000}


def build(image, mac, serial):
    model = image[0x22:0x2A]
    if image[0x0E:0x12] != b"UMHD" or model not in START:
        raise ValueError("not a GS108Ev2 or GS108Ev3 image")
    if int(image[0x12:0x1A], 16) != len(image):
        raise ValueError("the length in the header does not match the file")
    flash = bytearray(b"\xff" * FLASH_SIZE)
    factory = b"FACT" + mac + bytes(4) + serial.ljust(20, b"\0")
    flash[FACTORY : FACTORY + len(factory)] = factory
    flash[START[model] : START[model] + len(image)] = image
    return bytes(flash)


def main():
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("image")
    p.add_argument("output")
    p.add_argument("--mac", default="02:00:00:00:00:01")
    p.add_argument("--serial", default="SIMULATED")
    a = p.parse_args()
    mac = bytes.fromhex(a.mac.replace(":", ""))
    if len(mac) != 6 or len(a.serial) > 20:
        sys.exit("the MAC address must be 6 bytes, the serial number at most 20")
    with open(a.image, "rb") as f:
        image = f.read()
    with open(a.output, "wb") as f:
        f.write(build(image, mac, a.serial.encode()))


if __name__ == "__main__":
    main()
