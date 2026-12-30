"""Finds every instruction of a program that writes a special function register.

SFRs can only be written by instructions that contain their address, so this list is
complete.  The model does not log writes to all of them.
"""
import os
import re
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "tools"))
from dis8051 import dis  # noqa: E402
from mkopen import parse_hex  # noqa: E402

# The linker's areas that hold instructions, not constants
AREAS = ["HOME", "GSINIT0", "GSINIT1", "GSINIT2", "GSINIT3", "GSINIT4", "GSINIT5", "GSINIT", "GSFINAL", "CSEG"]
CONSTANTS = ["CONST", "XINIT", "CABS"]
BYTE = re.compile(r"(?:(?:MOV|ORL|ANL|XRL|INC|DEC|POP|DJNZ) |XCH A,)([0-9a-f]{2})(?:,|$)")
BIT = re.compile(r"(?:(?:CLR|SETB|CPL|JBC) ([0-9a-f]{2})\.\d|MOV ([0-9a-f]{2})\.\d,C)")


def sfr_writes(name):
    """Yield (code address, SFR, instruction).  name is the path without .map and .bin."""
    with open(name + ".map") as f:
        found = re.findall(r"^\s*(?:C:)?\s+([0-9A-F]{8})\s+([sl])_(\w+)", f.read(), re.M)
    symbols = {(kind, area): int(value, 16) for value, kind, area in found}
    assert symbols.get(("l", "CSEG")), f"{name}.map has no code area"
    with open(name + ".bin", "rb") as f:
        image = f.read()
    # A new or renamed area must not be skipped silently
    known = sum(symbols.get(("l", area), 0) for area in AREAS + CONSTANTS)
    with open(name + ".ihx") as f:
        _, used = parse_hex(f.read())
    assert known >= used, f"{name}: the known areas have {known} bytes, the program has {used}"
    for area in AREAS:
        pc = symbols.get(("s", area), 0)
        end = pc + symbols.get(("l", area), 0)
        while pc < end:
            text, length = dis(image, pc + 2, pc)
            assert text != "???A5", f"bad instruction at {pc:04x}"
            match = BYTE.match(text) or BIT.match(text)
            if match:
                sfr = int(next(x for x in match.groups() if x), 16)
                if sfr >= 0x80:
                    yield pc, sfr, text
            pc += length


def sfr_writes_should_be_only(name, *allowed):
    allowed = {int(x, 16) for x in allowed}
    writes = list(sfr_writes(name))
    bad = [f"{pc:04x} {text}" for pc, sfr, text in writes if sfr not in allowed]
    assert not bad, "writes to other SFRs: " + "; ".join(bad)
    # The clock and serial port set-up must be in the list, or the search does not work
    assert {0x98, 0xA0, 0xC8} <= {sfr for _, sfr, _ in writes}, "the list of SFR writes is not complete"


def find_sfr_write(name, sfr):
    """Return the address of the only instruction that writes this SFR."""
    found = [pc for pc, x, _ in sfr_writes(name) if x == int(sfr, 16)]
    assert len(found) == 1, f"{len(found)} instructions write {sfr}"
    return found[0]
