"""Hand-assembled 8051 program that exercises flag and addressing corner cases.

Each case stores result bytes in XDATA from address 0.  Expected values are
worked out by hand from the MCS-51 instruction set description, not taken from
the simulator.
"""
import sys

STORE_A = [0xF0, 0xA3]                 # MOVX @DPTR,A ; INC DPTR
STORE_PSW = [0xE5, 0xD0] + STORE_A     # MOV A,PSW ; store
STORE_B = [0xE5, 0xF0] + STORE_A
CLR_PSW = [0x75, 0xD0, 0x00]

# (name, code, expected bytes)
CASES = [
    # 0x7f + 1 = 0x80: AC, OV, odd parity
    ("ADD overflow", CLR_PSW + [0x74, 0x7F, 0x24, 0x01] + STORE_A + STORE_PSW, [0x80, 0x45]),
    # 0xff + 0 + carry = 0x00: C and AC, no OV, even parity
    ("ADDC carry in", CLR_PSW + [0xD3, 0x74, 0xFF, 0x34, 0x00] + STORE_A + STORE_PSW, [0x00, 0xC0]),
    # 0x80 - 1 = 0x7f: AC (low nibble borrows), OV, odd parity
    ("SUBB overflow", CLR_PSW + [0x74, 0x80, 0x94, 0x01] + STORE_A + STORE_PSW, [0x7F, 0x45]),
    # 0x00 - 0x00 - 1 = 0xff: C, AC, no OV, even parity
    ("SUBB borrow in", CLR_PSW + [0xD3, 0xE4, 0x94, 0x00] + STORE_A + STORE_PSW, [0xFF, 0xC0]),
    # 0x50 * 0xa0 = 0x3200 sets OV, clears C (example in Intel's manual)
    ("MUL", CLR_PSW + [0xD3, 0x74, 0x50, 0x75, 0xF0, 0xA0, 0xA4] + STORE_A + STORE_PSW + STORE_B, [0x00, 0x04, 0x32]),
    # 251 / 18 = 13 remainder 17 (example in Intel's manual)
    ("DIV", CLR_PSW + [0x74, 0xFB, 0x75, 0xF0, 0x12, 0x84] + STORE_A + STORE_B, [0x0D, 0x11]),
    # divide by zero sets OV
    ("DIV by zero", CLR_PSW + [0xE4, 0x75, 0xF0, 0x00, 0x84] + STORE_PSW, [0x04]),
    # BCD 56 + 67 + 1 = 124 (example in Intel's manual)
    ("DA A", CLR_PSW + [0xD3, 0x74, 0x56, 0x34, 0x67, 0xD4] + STORE_A + [0xE4, 0x33] + STORE_A, [0x24, 0x01]),
    # XCHD swaps low nibbles only: A=36, @R0=75 -> 35, 76
    ("XCHD", [0x78, 0x20, 0x75, 0x20, 0x75, 0x74, 0x36, 0xD6] + STORE_A + [0xE6] + STORE_A, [0x35, 0x76]),
    # RRC with carry: 0xc5, C=0 -> 0x62, C=1; then RLC gives 0xc5 back
    ("RRC/RLC", CLR_PSW + [0x74, 0xC5, 0x13] + STORE_A + [0x33] + STORE_A, [0x62, 0xC5]),
    ("SWAP", [0x74, 0xC5, 0xC4] + STORE_A, [0x5C]),
    # CJNE sets carry when left < right, and branches over the INC
    ("CJNE", CLR_PSW + [0x74, 0x10, 0xB4, 0x20, 0x01, 0x04] + STORE_A + STORE_PSW, [0x10, 0x81]),
    # Bit 0x07 is bit 7 of IRAM 0x20
    ("SETB/CPL", [0x75, 0x20, 0x00, 0xD2, 0x07, 0xB2, 0x00, 0xE5, 0x20] + STORE_A, [0x81]),
    # Direct 0x90 is an SFR, indirect 0x90 is RAM
    ("upper RAM", [0x78, 0x90, 0x76, 0x5A, 0x74, 0x00, 0xE6] + STORE_A, [0x5A]),
    # Register bank 1: R0 is IRAM 0x08
    ("register bank", [0x75, 0xD0, 0x08, 0x78, 0x77, 0x75, 0xD0, 0x00, 0xE5, 0x08] + STORE_A, [0x77]),
    # MOV direct,direct has the source first: IRAM 31 = IRAM 30
    ("MOV dir,dir", [0x75, 0x30, 0x99, 0x85, 0x30, 0x31, 0xE5, 0x31] + STORE_A, [0x99]),
    # MOVC A,@A+PC: fetches the byte after the SJMP
    ("MOVC PC", [0x74, 0x02, 0x83, 0x80, 0x01, 0xA7] + STORE_A, [0xA7]),
    # DJNZ runs the INC three times
    ("DJNZ", [0xE4, 0x7F, 0x03, 0x04, 0xDF, 0xFD] + STORE_A, [0x03]),
    # PUSH/POP through the stack at 0x40
    ("PUSH/POP", [0x75, 0x81, 0x40, 0x75, 0x32, 0xC3, 0xC0, 0x32, 0xD0, 0x33, 0xE5, 0x33] + STORE_A
     + [0xE5, 0x81] + STORE_A, [0xC3, 0x40]),
]


def program():
    code, expected = [0x90, 0x00, 0x00], []
    for _, c, e in CASES:
        code += c
        expected += e
    code += [0x80, 0xFE]
    return bytes(code), bytes(expected)


def write_flash(path):
    code, _ = program()
    with open(path, "wb") as f:
        f.write((b"\x00\x40" + code).ljust(0x100000, b"\xff"))


def check_results(text):
    """Compare Renode's ReadBytes output with the expected bytes, by case."""
    got = [int(x, 16) for x in text.replace("[", " ").replace("]", " ").replace(",", " ").split() if x.startswith("0x")]
    pos, bad = 0, []
    for name, _, e in CASES:
        if got[pos : pos + len(e)] != e:
            bad.append(f"{name}: got {[hex(x) for x in got[pos:pos+len(e)]]}, expected {[hex(x) for x in e]}")
        pos += len(e)
    if bad:
        raise AssertionError("; ".join(bad))


def result_length():
    return len(program()[1])


if __name__ == "__main__":
    write_flash(sys.argv[1])


# Serial receive loops: wait for RI, then store SBUF in XDATA
SERIAL = {
    # JNB RI,$ ; CLR RI ; MOV A,SBUF ; MOVX @DPTR,A ; INC DPTR ; SJMP
    "clear first": [0x30, 0x98, 0xFD, 0xC2, 0x98, 0xE5, 0x99, 0xF0, 0xA3, 0x80, 0xF5],
    # As above, but reads SBUF before and after clearing RI, and stores both
    "read twice": [0x30, 0x98, 0xFD, 0xE5, 0x99, 0xF0, 0xA3, 0xC2, 0x98, 0xE5, 0x99, 0xF0, 0xA3, 0x80, 0xF1],
}


def write_serial_flash(path, order):
    # MOV SCON,#50 (mode 1, REN) ; MOV DPTR,#0
    code = [0x75, 0x98, 0x50, 0x90, 0x00, 0x00] + SERIAL[order]
    with open(path, "wb") as f:
        f.write(bytes([0x00, 0x40] + code).ljust(0x4000, b"\xff") + b"\x5a")


def write_bad_frame_flash(path):
    """Put a frame whose IP header length is too long for it in the RTL8367N's transmit ring at 9800."""
    frame = bytes.fromhex("ffffffffffff020000123456" "8899040000000001"      # Realtek's tag: send to port 1
                          "08004f00002e0001000040060000c0a80101c0a80102") + bytes(26)
    code = [0x90, 0x00, 0x00]
    for value in bytes([0, 0, 0, 0, 0, 0, 0, len(frame)]) + frame:
        code += [0x74, value, 0xF0, 0xA3]
    for sfr, value in ((0xB3, 0x00), (0xB4, 0x00), (0xB5, 0x00), (0xB6, 0x98), (0xB7, 10)):
        code += [0x75, sfr, value]
    with open(path, "wb") as f:
        f.write(bytes([0x00, 0x40] + code + [0x80, 0xFE]).ljust(0x4000, b"\xff"))


def _mov(*pairs):
    """MOV direct,#data for each (SFR, value)."""
    return [x for sfr, value in pairs for x in (0x75, sfr, value)]


# Write enable, then program 11 22 33 44 at flash 0x1000fe, across a 256-byte page end
PAGE_PROGRAM = _mov((0x9E, 0x18), (0xB2, 0x06), (0x80, 0x04),
                    (0xA9, 0xFE), (0xAA, 0x00), (0xAB, 0x10),
                    (0xAC, 0x11), (0xAD, 0x22), (0xAE, 0x33), (0xAF, 0x44),
                    (0x9E, 0x0C), (0xB2, 0x02), (0x80, 0x04))
# Write 1 to switch register 0x1322
CHIP_RESET = _mov((0xA2, 0x13), (0xA3, 0x22), (0xA4, 0x00), (0xA5, 0x01), (0xA0, 0x03))
FLASH_PROGRAMS = {
    # Ends with PSBANK 22, which shows flash 0x100000 at 0x4000, and SJMP $
    "page end": PAGE_PROGRAM + _mov((0x96, 0x16)) + [0x80, 0xFE],
    # The flash must stay as it was: nothing after the reset request may run
    "after reset request": CHIP_RESET + PAGE_PROGRAM + [0x80, 0xFE],
}


def write_flash_program(path, name):
    with open(path, "wb") as f:
        f.write(bytes([0x00, 0x40] + FLASH_PROGRAMS[name]).ljust(0x200000, b"\xff"))
