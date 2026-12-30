#!/usr/bin/env python3
"""Turn SDCC's Intel HEX output into a GS105PE flash image.

The image starts with the size of the shared window (00 40), then code address 0.
Address 0x4000 of banks 1 to 4 gets a marker, "BANK01" and so on, for the psbank and
mapflash tests.  The program's build id is set to the CRC-32 of its code.

For a real switch use --overlay with a full copy of its flash: everything that the program
does not replace is kept, such as the MAC address and the settings.  --size fills the
rest of the flash with ff instead, which is only for the simulation.
"""
import argparse
import os
import sys
import zlib

CODE_LIMIT = 0x3FFE
BANK_SIZE = 0xC000
BANKS = (1, 2, 3, 4)
DUMP_SIZES = (0x100000, 0x200000)
BUILD_ID = b"@BUILD@@"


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
            if used == 0:
                raise ValueError("the file contains no code")
            return bytes(code), used
        if kind != 0:
            raise ValueError(f"line {number}: record type {kind} is not supported")
        if address + len(data) > CODE_LIMIT:
            raise ValueError(f"code at {address:#x} does not fit in the shared window")
        code[address : address + len(data)] = data
        used += len(data)
    raise ValueError("no end record")


def set_build_id(code):
    if code.count(BUILD_ID) != 1:
        raise ValueError(f"expected one place for the build id, found {code.count(BUILD_ID)}")
    return code.replace(BUILD_ID, b"%08x" % zlib.crc32(code))


def build(code, size=0, mac=None, dump=None):
    # Address 0x4000 of a bank is this far into the flash
    markers = {0x4000 + (bank - 1) * BANK_SIZE: b"BANK%02d" % bank for bank in BANKS}
    smallest = max(markers) + 16
    if dump is not None:
        if len(dump) not in DUMP_SIZES or dump[:2] != b"\x00\x40":
            raise ValueError("the dump is not a complete GS105PE flash of 1 or 2 MB")
        image = bytearray(dump)
    else:
        if size and size < smallest:
            raise ValueError(f"--size {size:#x} is too small, the image needs {smallest:#x}")
        image = bytearray(b"\xff" * (size or smallest))
    image[: 2 + CODE_LIMIT] = b"\x00\x40" + set_build_id(code)
    for address, marker in markers.items():
        image[address : address + len(marker)] = marker
    if mac:
        if len(image) < 0x1FC006:
            raise ValueError("a MAC address needs --size 0x200000")
        image[0x1FC000:0x1FC006] = mac
    return bytes(image)


def mac_address(text):
    mac = bytes.fromhex(text.replace(":", ""))
    if len(mac) != 6:
        raise ValueError
    return mac


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("input")
    p.add_argument("output")
    group = p.add_mutually_exclusive_group()
    group.add_argument("--size", type=lambda x: int(x, 0), default=0, help="pad with ff to this many bytes")
    group.add_argument("--overlay", metavar="DUMP", help="put the program into a copy of this flash dump")
    p.add_argument("--mac", type=mac_address, help="store this MAC address, for the simulation")
    a = p.parse_args()
    if a.overlay and a.mac:
        p.error("--mac cannot be used with --overlay, which keeps the switch's own address")
    try:
        # The dump may be the only copy of the switch's loader and MAC address
        for source in (a.overlay, a.input):
            if source and os.path.exists(a.output) and os.path.samefile(a.output, source):
                raise ValueError(f"the output {a.output} is the same file as {source}")
        if a.overlay and os.path.exists(a.output):
            raise ValueError(f"{a.output} exists; with --overlay the output must be a new file")
        dump = None
        if a.overlay:
            with open(a.overlay, "rb") as f:
                dump = f.read()
        with open(a.input, encoding="ascii") as f:
            code, used = parse_hex(f.read())
        image = build(code, a.size, a.mac, dump)
        with open(a.output, "xb" if a.overlay else "wb") as f:
            f.write(image)
    except (OSError, ValueError) as e:
        sys.exit(f"mkopen: {a.input}: {e}")
    print(f"{a.output}: {used} bytes of code, {CODE_LIMIT - used} free")


if __name__ == "__main__":
    main()
