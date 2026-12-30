#!/usr/bin/env python3
"""Map the banks, cross-bank calls and mask ROM calls of a GS108Ev2/v3 image.

usage: gs108e_map.py FILE [--rom] [--sfr] [--xdata] [--calls ADDR]

Follows the code from the reset and interrupt vectors, the ROM jump table and
every cross-bank stub.  See docs/gs108e-hardware.md for what the output means.
"""
import argparse
import collections
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from dis8051 import dis  # noqa: E402

ROM = 0xFF
TABLE = 0x106            # jump table shared with the mask ROM, 6 bytes per slot
COMMON = "C"
VECTORS = (0x00, 0x03, 0x0B, 0x5B)  # reset, INT0, timer 0, interrupt 11
# Keil's bank switch entry: PUSH 1f / MOV A,#hi / PUSH A, DPL, DPH / MOV 1f,#lo / MOV P1,#bank / RET
SWITCH = re.compile(rb"\xc0\x1f\x74.\xc0\xe0\xc0\x82\xc0\x83\x75\x1f.\x75\x90(.)\x22", re.S)


class Image:
    def __init__(self, data):
        if not data or len(data) % 0x10000 or data[0x0E:0x12] != b"UMHD":
            raise ValueError("not a GS108E image")
        self.blocks = [data[i : i + 0x10000] for i in range(0, len(data), 0x10000)]
        first = self.blocks[0]
        # The common area ends where the blocks stop being identical
        end = next((a for a in range(0x100, 0x10000) if any(b[a] != first[a] for b in self.blocks[1:])), None)
        if end is None:
            raise ValueError("the 64 KB blocks do not differ")
        self.window = end & 0xF000
        self.switch = {m.start(): m[1][0] for m in SWITCH.finditer(first[: self.window])}
        # PUSH DPL / PUSH DPH / RET: the same kind of call without a bank change
        self.switch.update({m.start(): COMMON for m in re.finditer(rb"\xc0\x82\xc0\x83\x22", first[: self.window])
                            if first[m.start() - 1] == first[m.start() - 3] or first[m.start() - 3] == 0x02})
        self.stubs = self.find_stubs()
        self.banks = self.match_banks()
        self.trace()

    def find_stubs(self):
        """MOV DPTR,#target followed by LJMP or AJMP to a bank switch entry."""
        c, stubs = self.blocks[0], {}
        for a in range(0x100, self.window - 6):
            if c[a] != 0x90:
                continue
            if c[a + 3] == 0x02:
                to = c[a + 4] << 8 | c[a + 5]
            elif c[a + 3] & 0x1F == 0x01:
                to = ((a + 5) & 0xF800) | (c[a + 3] >> 5) << 8 | c[a + 4]
            else:
                continue
            if to in self.switch:
                stubs[a] = (self.switch[to], c[a + 1] << 8 | c[a + 2])
        return stubs

    def after_return(self, block, address):
        """True if the code before address ends in RET, RETI, LJMP or SJMP."""
        b = self.blocks[block]
        return b[address - 1] in (0x22, 0x32) or b[address - 3] == 0x02 or b[address - 2] == 0x80

    def match_banks(self):
        """For each P1 value, score every 64 KB block by where the stub targets land."""
        self.scores = {}
        targets = collections.defaultdict(set)
        for bank, t in self.stubs.values():
            if bank != COMMON and t >= self.window:
                targets[bank].add(t)
        for bank, ts in sorted(targets.items()):
            s = [sum(self.after_return(i, t) for t in ts) for i in range(len(self.blocks))]
            self.scores[bank] = (len(ts), s)
        # The blocks are stored in bank order.  Banks with many targets prove it.  The v3
        # banks with one target hold the same routine, each at its own address.
        banks = {bank: i for i, bank in enumerate(b for b in self.scores if b != ROM)}
        if len(banks) != len(self.blocks):
            raise ValueError("number of banks does not match the file")
        for bank, i in banks.items():
            n, s = self.scores[bank]
            if n > 1 and s[i] != max(s):
                raise ValueError(f"bank {bank:#x} does not fit block {i}")
        return banks

    def helpers(self):
        """Keil library routines that read constants placed after the call."""
        c = self.blocks[0][: self.window]
        kind = {}
        for m in re.finditer(rb"\xd0\x83\xd0\x82", c):
            a, tail = m.start(), c[m.start() + 4 : m.start() + 8]
            if tail[:3] == b"\xf8\xe4\x93":
                two_byte = b"\xb5\xf0" in c[a : a + 0x24]
                kind[a] = "case2" if two_byte else "case1"
            elif tail[0] == 0x12:
                kind[a] = "long"
            elif tail[:3] == b"\xe4\x93\x70":
                kind[a] = "case4"
        # LSTKONST: earlier entry points that reach the inline-long routines by LJMP
        longs = {a for a, k in kind.items() if k == "long"}
        for a in list(longs):
            if c[a - 5 : a] and c[a - 5] == 0xA8:
                kind[a - 5] = "long"
                longs.add(a - 5)
        for m in re.finditer(rb"\xbb\x01[\x07\x0d]", c):
            for off in (7, 13):
                p = m.start() + off
                if c[p] == 0x02 and (c[p + 1] << 8 | c[p + 2]) in longs:
                    kind[m.start()] = "long"
        return kind

    def norm(self, bank, address):
        return (COMMON if address < self.window else bank), address

    def trace(self):
        helpers = self.helper_kinds = self.helpers()
        self.code = {}                                   # (bank, address) -> instruction length
        self.calls = collections.defaultdict(set)        # target -> call sites
        self.unmapped = set()                            # targets in erased flash
        self.sfr = collections.Counter()
        self.sfr_sites = collections.defaultdict(list)
        self.dptr = collections.defaultdict(list)
        work = [(COMMON, v) for v in VECTORS]
        # Slots are 6 bytes apart from 0x106 on and all end in LJMP
        a = TABLE
        while self.blocks[0][a] == 0x90 and self.blocks[0][a + 3] == 0x02:
            work.append((COMMON, a))
            a += 6
        self.table_end = a
        self.table_slots = range(TABLE, a, 6)
        work += [(COMMON, s) for s in self.stubs]
        while work:
            bank, pc = work.pop()
            while True:
                bank, pc = self.norm(bank, pc)
                if (bank, pc) in self.code:
                    break
                here = (bank, pc)
                if bank == COMMON and pc in self.stubs:
                    to_bank, target = self.stubs[pc]
                    self.code[here] = 6
                    if to_bank == ROM:
                        self.calls[(ROM, target)].add(here)
                    else:
                        n = self.norm(to_bank, target)
                        self.calls[n].add(here)
                        work.append(n)
                    break
                if bank != COMMON and pc > 0xFFFC:
                    break
                blk = self.blocks[0 if bank == COMMON else self.banks[bank]]
                text, n = dis(blk, pc, pc)
                op = blk[pc]
                if op == 0xFF and blk[pc : pc + 8] == b"\xff" * 8:
                    self.unmapped.add(here)
                    break
                self.code[here] = n
                self.note(here, blk, op, n)
                nxt = pc + n
                target = None
                if op & 0x1F in (0x01, 0x11) or op in (0x02, 0x12) or "," in text and re.match(r"J|CJNE|DJNZ", text) or re.match(r"J[CNZ]+ |SJMP", text):
                    target = int(text.split()[-1].split(",")[-1], 16)
                if target is not None:
                    t = self.norm(bank, target)
                    is_call = op == 0x12 or op & 0x1F == 0x11
                    if is_call or op == 0x02 or op & 0x1F == 0x01:
                        self.calls[t].add(here)
                    work.append(t)
                    k = helpers.get(target) if t[0] == COMMON else None
                    if is_call and k == "long":
                        nxt += 4
                    if k and k.startswith("case"):
                        width = int(k[4])
                        p = nxt
                        for _ in range(300):
                            to = blk[p] << 8 | blk[p + 1]
                            if to == 0:
                                work.append(self.norm(bank, blk[p + 2] << 8 | blk[p + 3]))
                                break
                            work.append(self.norm(bank, to))
                            p += 2 + width
                        break
                if op in (0x22, 0x32, 0x73, 0x02, 0x80) or op & 0x1F == 0x01:
                    break
                pc = nxt

    def note(self, here, blk, op, n):
        """Collect direct SFR uses and constant DPTR loads."""
        a = here[1]
        lo = op & 0x0F
        direct = []
        if op in (0x05, 0x15, 0x25, 0x35, 0x45, 0x55, 0x65, 0x95, 0xC5, 0xE5, 0xC0, 0xB5, 0x42, 0x43, 0x52, 0x53, 0x62, 0x63):
            direct = [(blk[a + 1], "rw" if op in (0x05, 0x15, 0xC5, 0x42, 0x43, 0x52, 0x53, 0x62, 0x63) else "r")]
        elif op in (0x75, 0xF5, 0xD0):
            direct = [(blk[a + 1], "w")]
        elif op == 0xD5:
            direct = [(blk[a + 1], "rw")]
        elif op == 0x85:
            direct = [(blk[a + 1], "r"), (blk[a + 2], "w")]
        elif lo >= 6 and op >> 4 == 8:
            direct = [(blk[a + 1], "w")]
        elif lo >= 6 and op >> 4 == 0xA:
            direct = [(blk[a + 1], "r")]
        elif op in (0x10, 0x20, 0x30, 0x72, 0x82, 0x92, 0xA0, 0xA2, 0xB0, 0xB2, 0xC2, 0xD2) and blk[a + 1] >= 0x80:
            direct = [(blk[a + 1] & 0xF8, "bit")]
        for d, how in direct:
            if d >= 0x80:
                self.sfr[(d, how)] += 1
                self.sfr_sites[d].append(here)
        # Skip offsets for Keil's XDATA stack helpers, which start MOV A,23 / ADD A,DPL / MOV DPL,A
        to = blk[a + 4] << 8 | blk[a + 5] if op == 0x90 and blk[a + 3] == 0x12 else None
        if op == 0x90 and (to is None or blk[to : to + 6] != b"\xe5\x23\x25\x82\xf5\x82"):
            self.dptr[blk[a + 1] << 8 | blk[a + 2]].append(here)


def show(site):
    return f"{site[0]}:{site[1]:04x}" if site[0] == COMMON else f"{site[0]:02x}:{site[1]:04x}"


def address(text):
    return int(text, 16)


def main():
    p = argparse.ArgumentParser(
        description=__doc__.split("\n\n")[0], epilog=__doc__.split("\n\n")[2], formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("file")
    p.add_argument("--rom", action="store_true", help="list every mask ROM entry with its callers")
    p.add_argument("--sfr", action="store_true", help="list SFRs used by reached code")
    p.add_argument("--xdata", action="store_true", help="list constant XDATA addresses at 0xff00 and up")
    p.add_argument("--calls", type=address, metavar="ADDR", help="list who calls this address (hex)")
    a = p.parse_args()
    try:
        with open(a.file, "rb") as f:
            im = Image(f.read())
    except (OSError, ValueError) as e:
        sys.exit(f"gs108e_map: {e}")
    print(f"{len(im.blocks)} blocks of 64 KB, common area 0x0000-{im.window - 1:#06x}")
    print("P1   targets  starts after a RET/jump, per block")
    for bank, (n, s) in im.scores.items():
        name = "mask ROM?" if bank == ROM else f"block {im.banks[bank]}"
        print(f"{bank:02x}   {n:4}     {' '.join(f'{x:3}' for x in s)}   {name}")
    print("inline-constant helpers:", {f"{k:04x}": v for k, v in sorted(im.helper_kinds.items())})
    per_block = collections.Counter()
    for (bank, _), n in im.code.items():
        per_block[bank] += n
    print("bytes of code reached:", {k if k == COMMON else f"{k:02x}": v for k, v in per_block.items()})
    rom = {t: s for t, s in im.calls.items() if t[0] == ROM}
    slots = {s: im.stubs[s][1] for s in im.table_slots if s in im.stubs and im.stubs[s][0] == ROM}
    print(f"jump table {TABLE:#x}-{im.table_end - 1:#x}: {len(im.table_slots)} slots, {len(slots)} go to the ROM")
    used = {s: im.calls.get((COMMON, s), set()) for s in slots}
    print(f"ROM entries: {len(rom)}, called by reached code: {sum(bool(v) for v in used.values())}, call sites: {sum(map(len, used.values()))}")
    print("code reached in erased flash:", sorted(map(show, im.unmapped)))
    if a.rom:
        for s, t in slots.items():
            print(f"slot {s:03x} -> ROM {t:04x}  {len(used[s]):3} sites  {' '.join(sorted(map(show, used[s]))[:8])}")
    if a.sfr:
        for d in sorted({k[0] for k in im.sfr}):
            print(f"{d:02x}", {h: im.sfr[(d, h)] for h in ("r", "w", "rw", "bit") if im.sfr[(d, h)]}, " ".join(map(show, im.sfr_sites[d][:8])))
    if a.xdata:
        for d in sorted(x for x in im.dptr if x >= 0xFF00):
            print(f"{d:04x} {len(im.dptr[d]):4}", " ".join(map(show, im.dptr[d][:8])))
    if a.calls is not None:
        for t in im.calls:
            if t[1] == a.calls:
                print(show(t), "<-", " ".join(sorted(map(show, im.calls[t]))))


if __name__ == "__main__":
    main()
