#!/usr/bin/env python3
"""Turn SDCC's Intel HEX output into a GS105PE flash image.

The image starts with the size of the shared window (00 40), then code address 0.
Address 0x4000 of banks 1 to 4 gets a marker, "BANK01" and so on, for the psbank and
mapflash tests.  With --size the image is padded to a whole flash, for the simulation.
"""
import argparse
import sys

CODE_LIMIT = 0x3FFE
BANK_SIZE = 0xC000


def parse_hex(text):
    code = bytearray(b"\xff" * CODE_LIMIT)
    used = 0
    for number, line in enumerate(text.split(), 1):
        try:
            if line[0] != ":":
                raise ValueError("no colon")
            record = bytes.fromhex(line[1:])
            if len(record) < 5 or len(record) != record[0] + 5:
                raise ValueError("wrong length")
            if sum(record) & 0xFF:
                raise ValueError("wrong checksum")
        except ValueError as e:
            raise ValueError(f"line {number}: {e}") from None
        address, kind, data = record[1] << 8 | record[2], record[3], record[4:-1]
        if kind == 1:
            return bytes(code), used
        if kind != 0:
            raise ValueError(f"line {number}: record type {kind} is not supported")
        if address + len(data) > CODE_LIMIT:
            raise ValueError(f"code at {address:#x} does not fit in the shared window")
        code[address : address + len(data)] = data
        used += len(data)
    raise ValueError("no end record")


def build(code, size, mac):
    image = bytearray(b"\x00\x40" + code)
    for bank in range(1, 5):
        image += (b"BANK%02d" % bank).ljust(BANK_SIZE if bank < 4 else 16, b"\xff")
    if size:
        image = image.ljust(size, b"\xff")
    if mac:
        if len(image) < 0x1FC006:
            raise ValueError("a MAC address needs --size 0x200000")
        image[0x1FC000:0x1FC006] = mac
    return bytes(image)


def main():
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("input")
    p.add_argument("output")
    p.add_argument("--size", type=lambda x: int(x, 0), default=0, help="pad to this many bytes")
    p.add_argument("--mac", type=lambda x: bytes.fromhex(x.replace(":", "")), help="store this MAC address")
    a = p.parse_args()
    if a.mac is not None and len(a.mac) != 6:
        sys.exit("MAC address must be 6 bytes")
    try:
        with open(a.input) as f:
            code, used = parse_hex(f.read())
        image = build(code, a.size, a.mac)
    except ValueError as e:
        sys.exit(f"mkopen: {a.input}: {e}")
    with open(a.output, "wb") as f:
        f.write(image)
    print(f"{a.output}: {used} bytes of code, {CODE_LIMIT - used} free")


if __name__ == "__main__":
    main()
