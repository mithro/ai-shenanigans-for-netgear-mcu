"""Compare renode/Mcs51.cs with the reference model in mcs51_model.py.

Robot library for tests/mcs51.robot.  write_random_cases() makes seeded random
programs and machine states; Renode runs them (Mcs51TestCpu.RunTrace) and writes
the state after every instruction; check_random_cases() replays them on the model.
The scenario functions do the same with small interrupt and timer programs whose
results are worked out by hand, so they do not depend on the model.
"""
import random
import struct
from collections import Counter

from mcs51_model import *  # noqa: F403  (SFR addresses)
from mcs51_model import SFR, VECTORS, Model, name, operands

ROBOT_LIBRARY_SCOPE = "SUITE"

STEPS = 40
RECORD = 2 + 4 + 128 + 256
SFR_NAMES = {v: k for k, v in SFR.items()}
TIMER_SFRS = {TCON, TMOD, TL0, TL1, TH0, TH1, T2CON, TL2, TH2}
EDGE = [0x00, 0x01, 0x07, 0x08, 0x0F, 0x10, 0x7F, 0x80, 0x99, 0x9A, 0xFE, 0xFF]


def _byte(rng):
    return rng.choice(EDGE) if rng.random() < 0.4 else rng.randrange(256)


def _random_code(rng):
    """A full code memory of random instructions, all opcodes equally likely."""
    core = list(SFR.values())
    code = bytearray()
    while len(code) < 0x10000:
        op = rng.randrange(256)
        code.append(op)
        for kind in operands(op):
            sfr = rng.random() < 0.5
            if kind == "a":
                code.append(rng.choice(core) if sfr else rng.randrange(256))
            elif kind == "b":
                code.append(rng.choice([r for r in core if r % 8 == 0]) + rng.randrange(8) if sfr else rng.randrange(256))
            else:
                code.append(_byte(rng))
    # A5 is reserved: never run it, not even by jumping into an operand
    return bytes(0xA4 if b == 0xA5 else b for b in code[:0x10000])


def _random_case(rng):
    sfr = bytearray(rng.randrange(256) for _ in range(128))
    for reg in (ACC, B, TL0, TH0, TL1, TH1, TL2, TH2, DPL):
        sfr[reg - 0x80] = _byte(rng)
    sfr[IP - 0x80] |= 0x80
    if rng.random() < 0.5:
        sfr[IE - 0x80] = 0
    if rng.random() < 0.5:
        sfr[TCON - 0x80] &= 0x55            # no timer overflow or external request yet
        sfr[T2CON - 0x80] &= 0x3F
    if rng.random() < 0.8:
        sfr[T2CON - 0x80] &= 0xCD           # timer 2 running from the clock
    events = [(s, rng.randrange(3), rng.randrange(2)) for s in range(STEPS) if rng.random() < 0.1]
    if rng.random() < 0.03:
        events.append((STEPS // 2, 3, 0))
        events.sort(key=lambda e: e[0])
    return dict(steps=STEPS, pc=rng.randrange(0x10000), iram=bytes(rng.randrange(256) for _ in range(256)),
                sfr=bytes(sfr), events=events)


def _write(path, code, xdata, cases):
    with open(path, "wb") as f:
        f.write(code + xdata + struct.pack("<i", len(cases)))
        for c in cases:
            f.write(struct.pack("<iH?", c["steps"], c["pc"], "iram" in c))
            if "iram" in c:
                f.write(c["iram"] + c["sfr"])
            f.write(struct.pack("<i", len(c["events"])))
            for step, kind, value in c["events"]:
                f.write(struct.pack("<iBB", step, kind, value))


def _generate(seed, count):
    rng = random.Random(int(seed))
    code = _random_code(rng)
    xdata = bytes(rng.randrange(256) for _ in range(0x10000))
    return code, xdata, [_random_case(rng) for _ in range(int(count))]


def write_random_cases(path, seed, count):
    _write(path, *_generate(seed, count))


def _state(model):
    sfr = bytearray(model.sfr)
    sfr[PSW - 0x80] = model.get(PSW)
    return struct.pack("<HBHB", model.pc, *model.bus) + sfr + model.iram


def _differences(got, want):
    out = []
    g, w = struct.unpack_from("<HBHB", got), struct.unpack_from("<HBHB", want)
    for what, x, y in (("next PC", g[0], w[0]), ("XDATA access (1 = read, 2 = write)", g[1], w[1]),
                       ("XDATA address", g[2], w[2]), ("XDATA value", g[3], w[3])):
        if x != y:
            out.append(f"{what} {x:x} should be {y:x}")
    for i in range(6, RECORD):
        if got[i] != want[i]:
            n = i - 6
            what = SFR_NAMES.get(n + 0x80, f"SFR {n + 0x80:02x}") if n < 128 else f"IRAM {n - 128:02x}"
            out.append(f"{what} {got[i]:02x} should be {want[i]:02x}")
    return ", ".join(out[:6]) + (f" and {len(out) - 6} more" if len(out) > 6 else "")


def check_random_cases(trace, seed, count):
    """Fails with one line per opcode that differs; returns a coverage summary."""
    code, initial, cases = _generate(seed, count)
    with open(trace, "rb") as f:
        data = f.read()
    expected_size = RECORD * STEPS * len(cases)
    if len(data) != expected_size:
        raise AssertionError(f"trace has {len(data)} bytes, expected {expected_size}")
    failures, first, seen, entered, nested = Counter(), {}, Counter(), Counter(), 0
    pos = 0
    for index, case in enumerate(cases):
        model = Model(code, bytearray(initial))
        model.iram[:] = case["iram"]
        model.sfr[:] = case["sfr"]
        model.put(TCON, case["sfr"][TCON - 0x80])
        model.pc = case["pc"]
        events = list(case["events"])
        for step in range(STEPS):
            while events and events[0][0] == step:
                _, kind, value = events.pop(0)
                if kind < 2:
                    model.set_pin(kind, bool(value))
                elif kind == 2:
                    model.serial = bool(value)
                else:
                    model.reset()
            before = _state(model)
            op = model.step()
            got, want = data[pos + step * RECORD : pos + (step + 1) * RECORD], _state(model)
            if got != want:
                changed = {i - 6 + 0x80 for i in range(6, RECORD) if got[i] != want[i]}
                timers = got[:6] == want[:6] and changed <= TIMER_SFRS
                key = "timers or interrupt flags" if timers else f"opcode {op:02x} {name(op)}"
                failures[key] += 1
                if key not in first:
                    entry = f" after entering the {VECTORS[model.entered]} interrupt" if model.entered else ""
                    regs = " ".join(f"{r}={before[6 + SFR[r] - 0x80]:02x}" for r in ("ACC", "B", "PSW", "SP", "TCON", "TMOD", "IE"))
                    code_bytes = " ".join(f"{code[model.at + i & 0xFFFF]:02x}" for i in range(3))
                    first[key] = (f"case {index} step {step} at {model.at:04x} ({code_bytes}){entry}: "
                                  f"{_differences(got, want)}; before: {regs}")
                break                       # the rest of this case would only repeat the difference
            seen[op] += 1
            if model.entered:
                entered[model.entered, model.entered_level] += 1
                nested += len(model.in_service) == 2
        pos += STEPS * RECORD
    if failures:
        lines = [f"{sum(failures.values())} of {len(cases)} cases differ from the reference model"]
        lines += [f"{k}: {n} times; first in {first[k]}" for k, n in failures.most_common(40)]
        raise AssertionError("\n".join(lines))
    missing = [f"{op:02x} {name(op)}" for op in range(256) if op != 0xA5 and not seen[op]]
    missing += [f"{VECTORS[v]} interrupt at level {lv}" for v in VECTORS for lv in (0, 1) if not entered[v, lv]]
    if missing or not nested:
        raise AssertionError("not covered, use another seed or more cases: " + (", ".join(missing) or "nested interrupts"))
    return (f"{sum(seen.values())} instructions agree; each of {len(seen)} opcodes ran at least "
            f"{min(seen.values())} times; {sum(entered.values())} interrupts, {nested} nested")


# -- Interrupt and timer scenarios ---------------------------------------------
# Each starts from reset, with the program at 0100 and a clock of 12 per
# instruction, so timers count once per instruction, starting with the one that
# sets TRx.  A handler that is not given is a lone RETI.
#   (name, program, {vector: handler}, events, steps, expected)
# Events are (step, what, value).  Expected keys: "pc", an SFR name, or an IRAM address.
# An expected value may be (value, mask) if the documents leave some bits open.

INT0_, INT1_, SERIAL_, RESET_ = 0, 1, 2, 3
SELF = [0x80, 0xFE]                             # SJMP $


def _mov(addr, value):
    return [0x75, addr, value]


# Handler: INC dir ; RETI
def _count_at(addr):
    return [0x05, addr, 0x32]


SCENARIOS = [
    ("reset values", SELF, {}, [], 1,
     dict(SP=0x07, IP=0x80, CKCON=0x01, IE=0, TCON=0, TMOD=0, T2CON=0, PSW=0, ACC=0, B=0, DPL=0, DPH=0)),

    # Reset with an interrupt input.  DW8051 databook, tables 3-3 and SFR reset values: reset clears IT0,
    # and with IT0 = 0, "IE0 is set when the int0_n pin is low and cleared when the int0_n pin is high".
    # Intel's MCS-51 manual agrees: the external source controls the flag of a level-activated interrupt.
    # Not confirmed on hardware: that the RTL8367N has a DW8051, or behaves like one here, is an inference.
    ("reset: an input still held is a level request", _mov(TCON, 0x01) + SELF, {},
     [(1, INT0_, 1), (3, RESET_, 0)], 4, dict(TCON=0x02)),
    ("reset clears a latched edge", _mov(TCON, 0x01) + SELF, {},
     [(1, INT0_, 1), (2, INT0_, 0), (3, RESET_, 0)], 4, dict(TCON=0)),
    # The program runs again after the reset and turns on edge mode and the interrupt
    ("reset: an old edge does not interrupt later", _mov(TCON, 0x01) + _mov(0x31, 0) * 4 + _mov(IE, 0x81) + SELF,
     {0x03: _count_at(0x30)}, [(1, INT0_, 1), (2, INT0_, 0), (3, RESET_, 0)], 20, {0x30: 0, "TCON": 0x01}),
    # Not tested: what an input that is still held does when the program selects edge mode.  The
    # documents do not say, see mcs51_model.py.
    # Databook, "Reset": "The internal RAM is not affected".  INC 30 runs once before and once after.
    ("reset keeps the internal RAM", [0x05, 0x30] + SELF, {}, [(3, RESET_, 0)], 6, {0x30: 2}),

    # External interrupts
    ("edge: one request per falling edge", _mov(TCON, 0x01) + _mov(IE, 0x81) + SELF, {0x03: _count_at(0x30)},
     [(4, INT0_, 1), (20, INT0_, 0), (24, INT0_, 1)], 40, {0x30: 2, "TCON": 0x01}),
    ("edge: repeating the asserted level is not an edge", _mov(TCON, 0x01) + _mov(IE, 0x81) + SELF,
     {0x03: _count_at(0x30)}, [(4, INT0_, 1), (20, INT0_, 1)], 40, {0x30: 1}),
    ("edge: request stays latched until enabled", _mov(TCON, 0x04) + _mov(0x31, 0) * 4 + _mov(IE, 0x84) + SELF,
     {0x13: _count_at(0x30)}, [(2, INT1_, 1), (3, INT1_, 0)], 20, {0x30: 1}),
    ("edge: IE0 reads 1 while pending", _mov(TCON, 0x01) + [0x00, 0x00, 0x85, TCON, 0x30] + SELF, {},
     [(2, INT0_, 1)], 5, {0x30: 0x03, "TCON": 0x03}),
    ("edge: software can clear IE0", _mov(TCON, 0x01) + [0x00, 0x00, 0xC2, 0x89] + _mov(IE, 0x81) + SELF,
     {0x03: _count_at(0x30)}, [(2, INT0_, 1)], 20, {0x30: 0, "TCON": 0x01}),
    ("edge: software can set IE1", _mov(TCON, 0x04) + _mov(IE, 0x84) + [0xD2, 0x8B] + SELF,
     {0x13: _count_at(0x30)}, [], 20, {0x30: 1, "TCON": 0x04}),
    ("level: requests again while the pin is held", _mov(IE, 0x81) + SELF, {0x03: _count_at(0x30)},
     [(2, INT0_, 1), (8, INT0_, 0)], 20, {0x30: 2}),     # entries at 2 and 5: INC, RETI, SJMP
    ("level: not remembered", _mov(0x31, 0) * 4 + _mov(IE, 0x81) + SELF, {0x03: _count_at(0x30)},
     [(1, INT0_, 1), (3, INT0_, 0)], 20, {0x30: 0}),
    ("level: IE1 follows the pin", SELF, {}, [(1, INT1_, 1)], 3, dict(TCON=0x08)),
    ("level: software cannot set IE0", _mov(IE, 0x81) + [0xD2, 0x89] + SELF, {0x03: _count_at(0x30)}, [], 10,
     {0x30: 0, "TCON": 0}),
    ("level: an old edge is not kept for edge mode", [0x00] * 4 + _mov(TCON, 0x01) + _mov(IE, 0x81) + SELF,
     {0x03: _count_at(0x30)}, [(1, INT0_, 1), (2, INT0_, 0)], 20, {0x30: 0}),

    # Priority, nesting, RETI
    ("high priority interrupts low", _mov(IP, 0x01) + _mov(IE, 0x91) + SELF,
     {0x23: [0x00] * 8 + [0x85, 0x30, 0x31, 0x32], 0x03: _count_at(0x30)},
     [(3, SERIAL_, 1), (4, SERIAL_, 0), (5, INT0_, 1), (6, INT0_, 0)], 30, {0x30: 1, 0x31: 1}),
    ("low priority waits for high", _mov(IP, 0x10) + _mov(TCON, 0x01) + _mov(IE, 0x91) + SELF,
     {0x23: [0x00] * 6 + [0x85, 0x30, 0x31, 0x32], 0x03: _count_at(0x30)},
     [(4, SERIAL_, 1), (5, SERIAL_, 0), (5, INT0_, 1)], 30, {0x30: 1, 0x31: 0}),
    ("same priority does not nest", _mov(TCON, 0x01) + _mov(IE, 0x91) + SELF,
     {0x23: [0x00] * 6 + [0x85, 0x30, 0x31, 0x32], 0x03: _count_at(0x30)},
     [(4, SERIAL_, 1), (5, SERIAL_, 0), (5, INT0_, 1)], 30, {0x30: 1, 0x31: 0}),
    ("natural order: INT0 before timer 0", _mov(IE, 0x83) + _mov(TCON, 0x23) + SELF,
     {0x03: [0x85, TCON, 0x30, 0x32]}, [(1, INT0_, 1)], 3, {0x30: 0x21}),
    ("IP overrides natural order", _mov(IP, 0x08) + _mov(IE, 0x8A) + _mov(TCON, 0xA0) + SELF,
     {0x1B: [0x85, TCON, 0x30, 0x32]}, [], 4, {0x30: 0x20}),
    ("RETI: one instruction runs before the next entry", _mov(IE, 0x81) + [0x04] * 20, {0x03: [0x32]},
     [(1, INT0_, 1)], 9, dict(ACC=4)),            # RETI, INC, RETI, INC ...
    ("write to IE: one more instruction runs", [0x00, 0x00] + _mov(IE, 0x81) + [0x04, 0x04], {0x03: SELF},
     [(1, INT0_, 1)], 6, dict(ACC=1)),
    ("write to IP: one more instruction runs", _mov(IE, 0x81) + _mov(IP, 0x01) + [0x04, 0x04], {0x03: SELF},
     [(2, INT0_, 1)], 6, dict(ACC=1)),
    ("RET does not end the interrupt", _mov(IE, 0x81) + SELF, {0x03: [0x05, 0x30, 0x22]},
     [(1, INT0_, 1)], 20, {0x30: 1}),
    ("serial request is not cleared by entry", _mov(IE, 0x90) + SELF, {0x23: _count_at(0x30)},
     [(2, SERIAL_, 1), (8, SERIAL_, 0)], 20, {0x30: 2}),
    ("EA masks everything", _mov(IE, 0x3F) + _mov(TCON, 0xA0) + _mov(T2CON, 0x80) + SELF, {},
     [(0, INT0_, 1), (0, SERIAL_, 1)], 20, dict(pc=0x109, SP=0x07)),
    ("entry pushes PC low byte first", _mov(IE, 0x82) + _mov(TCON, 0x20) + SELF, {0x0B: SELF}, [], 3,
     {"pc": 0x0B, "SP": 0x09, 0x08: 0x06, 0x09: 0x01, "TCON": 0}),
    ("software sets TF2, entry keeps it", _mov(IE, 0xA0) + _mov(T2CON, 0x80) + SELF, {0x2B: SELF}, [], 6,
     dict(pc=0x2B, T2CON=0x80)),
    ("EXF2 requests the timer 2 interrupt", _mov(IE, 0xA0) + _mov(T2CON, 0x40) + SELF, {0x2B: SELF}, [], 6,
     dict(pc=0x2B)),

    # Timers.  TRx is set in the last instruction before SELF.
    ("timer 0 mode 0: 13 bits", _mov(TH0, 0xFF) + _mov(TL0, 0x1E) + _mov(TCON, 0x10) + SELF, {}, [], 4,
     dict(TCON=0x30, TH0=0, TL0=(0, 0x1F))),
    ("timer 0 mode 0: TL0 carries at 5 bits", _mov(TH0, 0x12) + _mov(TL0, 0x1F) + _mov(TCON, 0x10) + SELF, {}, [], 3,
     dict(TCON=0x10, TH0=0x13, TL0=(0, 0x1F))),
    ("timer 1 mode 1: 16 bits", _mov(TMOD, 0x10) + _mov(TH1, 0xFF) + _mov(TL1, 0xFE) + _mov(TCON, 0x40) + SELF, {}, [], 6,
     dict(TCON=0xC0, TH1=0, TL1=1)),
    ("timer 1 mode 2: reload", _mov(TMOD, 0x20) + _mov(TH1, 0xF0) + _mov(TL1, 0xFF) + _mov(TCON, 0x40) + SELF, {}, [], 6,
     dict(TCON=0xC0, TH1=0xF0, TL1=0xF2)),
    ("timer 0 mode 3: two timers", _mov(TMOD, 0x03) + _mov(TH0, 0xFF) + _mov(TL0, 0x10) + _mov(TCON, 0x50) + SELF,
     {}, [], 5, dict(TCON=0xD0, TH0=0x01, TL0=0x12)),
    ("timer 0 mode 3: timer 1 runs without TR1 or TF1", _mov(TL1, 0xFE) + _mov(TH1, 0x40) + _mov(TMOD, 0x23) + SELF,
     {}, [], 5, dict(TCON=0, TH1=0x40, TL1=0x41)),
    ("timer 1 mode 3: stopped", _mov(TMOD, 0x30) + _mov(TL1, 0x55) + _mov(TCON, 0x40) + SELF, {}, [], 9,
     dict(TCON=0x40, TL1=0x55)),
    ("GATE: counts only while INT0 is high", _mov(TMOD, 0x09) + _mov(TCON, 0x10) + SELF, {},
     [(4, INT0_, 1), (10, INT0_, 0)], 12, dict(TL0=5)),  # steps 1-3 and 10-11
    ("C/T: does not count the clock", _mov(TMOD, 0x55) + _mov(TCON, 0x50) + SELF, {}, [], 12, dict(TL0=0, TL1=0)),
    ("CKCON: clock / 4", _mov(TMOD, 0x11) + _mov(CKCON, 0x08) + _mov(TCON, 0x50) + SELF, {}, [], 12, dict(TL0=30, TL1=10)),
    ("timer 0 interrupt clears TF0", _mov(TMOD, 0x02) + _mov(TH0, 0xF6) + _mov(TL0, 0xF6) + _mov(IE, 0x82)
     + _mov(TCON, 0x10) + SELF, {0x0B: _count_at(0x30)}, [], 38, {0x30: 3, "TCON": 0x10}),
    ("timer 2: auto-reload", _mov(RCAP2H, 0x12) + _mov(RCAP2L, 0x34) + _mov(TH2, 0xFF) + _mov(TL2, 0xFF)
     + _mov(T2CON, 0x04) + SELF, {}, [], 7, dict(T2CON=0x84, TH2=0x12, TL2=0x36)),
    ("timer 2: capture mode does not reload", _mov(RCAP2H, 0x12) + _mov(TH2, 0xFF) + _mov(TL2, 0xFF)
     + _mov(T2CON, 0x05) + SELF, {}, [], 6, dict(T2CON=0x85, TH2=0, TL2=2)),

    # DA A, from Intel's description of the instruction
    ("DA A: 56 + 67 + carry = 124", _mov(ACC, 0x56) + _mov(PSW, 0x80) + [0x34, 0x67, 0xD4] + SELF, {}, [], 4,
     dict(ACC=0x24, PSW=0x84)),
    ("DA A: the first step carries into the second", _mov(ACC, 0x9A) + [0xD4] + SELF, {}, [], 2, dict(ACC=0x00, PSW=0x80)),
    ("DA A: a carry stays set", _mov(PSW, 0x80) + [0xD4] + SELF, {}, [], 2, dict(ACC=0x60, PSW=0x80)),
    ("DA A: uses the auxiliary carry", _mov(ACC, 0x12) + _mov(PSW, 0x40) + [0xD4] + SELF, {}, [], 3,
     dict(ACC=0x18, PSW=0x40)),

    # Instructions with an order that matters
    ("DJNZ PSW: jumps on the result, not on the parity bit", _mov(PSW, 0x00) + _mov(ACC, 0x01) + [0xD5, PSW, 0xFD] + SELF,
     {}, [], 3, dict(pc=0x109)),                  # reads 01 with the parity of ACC, writes 00
    ("PUSH SP stores the incremented SP", _mov(SP, 0x40) + [0xC0, SP] + SELF, {}, [], 2, {"SP": 0x41, 0x41: 0x41}),
    ("POP SP leaves the value popped", _mov(0x32, 0x20) + _mov(SP, 0x32) + [0xD0, SP] + SELF, {}, [], 3, dict(SP=0x20)),
    ("stack wraps from FF to 00", _mov(SP, 0xFE) + [0x12, 0x01, 0x10] + [0x00] * 10 + SELF, {}, [], 2,
     {"SP": 0x00, 0xFF: 0x06, 0x00: 0x01}),
]


def write_scenarios(directory):
    """One input file per scenario: they need different code."""
    for i, (title, program, handlers, events, steps, _) in enumerate(SCENARIOS):
        code = bytearray(0x10000)
        code[0:3] = [0x02, 0x01, 0x00]
        for vector in VECTORS:
            handler = handlers.get(vector, [0x32])
            if len(handler) > 8:                # does not fit between vectors
                far = 0x200 + vector * 8
                code[far : far + len(handler)] = handler
                handler = [0x02, far >> 8, far & 0xFF]
            code[vector : vector + len(handler)] = handler
        code[0x100 : 0x100 + len(program)] = program
        _write(f"{directory}/{i}.in", bytes(code), bytes(0x10000),
               [dict(steps=steps, pc=0x100, events=events)])
    return len(SCENARIOS)


def check_scenarios(directory):
    bad = []
    for i, (title, _, _, _, steps, expected) in enumerate(SCENARIOS):
        with open(f"{directory}/{i}.out", "rb") as f:
            last = f.read()[(steps - 1) * RECORD :]
        got = {k: struct.unpack_from("<H", last)[0] if k == "pc" else last[6 + SFR[k] - 0x80] if isinstance(k, str)
               else last[6 + 128 + k] for k in expected}
        masks = {k: v[1] if isinstance(v, tuple) else 0xFFFF for k, v in expected.items()}
        expected = {k: v[0] if isinstance(v, tuple) else v for k, v in expected.items()}
        got = {k: v & masks[k] for k, v in got.items()}
        wrong = [f"{k if isinstance(k, str) else f'IRAM {k:02x}'} is {got[k]:02x}, expected {expected[k]:02x}"
                 for k in expected if got[k] != expected[k]]
        if wrong:
            bad.append(f"{title}: " + ", ".join(wrong))
    if bad:
        raise AssertionError(f"{len(bad)} of {len(SCENARIOS)} scenarios failed\n" + "\n".join(bad))
