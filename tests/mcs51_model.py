"""Reference model of the 8051 for checking renode/Mcs51.cs.

Written from the MCS-51 instruction set description and the Synopsys DW8051
databook (timers, interrupts, SFR reset values).  Its author had reviewed
Mcs51.cs first, but took behaviour from the documents.  It favours being
obviously right over speed.  One step() is one instruction, preceded by an
interrupt entry if one is due, and followed by one instruction's worth of clocks.

Agreements with Mcs51.cs, not checks of it.  Where the documentation leaves a result
open, the model picks the same one:
  * DIV by zero leaves A and B alone;
  * timer mode 0 clears the unused top three bits of TLx when it counts;
  * timers count after the instruction, using the SFR values it left behind;
  * writing 1 to ITx while the pin is held: IEx becomes what the instruction writes to it.
    So MOV TCON,#01 clears IE0, but SETB IT0 reads IE0 = 1, writes it back, and an
    interrupt follows.  The databook only says that software cannot write IE0 in level
    mode.  A program on a real chip that does both with the pin held would settle it.
Simplifications, where the documentation says or implies something else:
  * every instruction takes 12 clocks, and entering an interrupt takes none;
  * timer 2 as baud rate generator does not count;
  * the serial request comes from outside the core, so a reset of the core alone leaves
    it.  The databook clears SCON; the chip models reset their serial port as well.
"""

SFR = dict(SP=0x81, DPL=0x82, DPH=0x83, TCON=0x88, TMOD=0x89, TL0=0x8A, TL1=0x8B, TH0=0x8C, TH1=0x8D,
           CKCON=0x8E, MPAGE=0x92, IE=0xA8, IP=0xB8, T2CON=0xC8, RCAP2L=0xCA, RCAP2H=0xCB, TL2=0xCC,
           TH2=0xCD, PSW=0xD0, ACC=0xE0, B=0xF0)
globals().update(SFR)

VECTORS = {0x03: "INT0", 0x0B: "timer 0", 0x13: "INT1", 0x1B: "timer 1", 0x23: "serial", 0x2B: "timer 2"}

# Operand forms by low nibble, for the opcode rows that take them
_FORMS = {4: "#", 5: "dir", 6: "@R0", 7: "@R1", **{8 + n: f"R{n}" for n in range(8)}}
_COLUMNS = {0x0: "INC {}", 0x1: "DEC {}", 0x2: "ADD A,{}", 0x3: "ADDC A,{}", 0x4: "ORL A,{}", 0x5: "ANL A,{}",
            0x6: "XRL A,{}", 0x7: "MOV {},#", 0x8: "MOV dir,{}", 0x9: "SUBB A,{}", 0xA: "MOV {},dir",
            0xB: "CJNE {},#,rel", 0xC: "XCH A,{}", 0xD: "DJNZ {},rel", 0xE: "MOV A,{}", 0xF: "MOV {},A"}
_SINGLE = {
    0x00: "NOP", 0x02: "LJMP", 0x03: "RR A", 0x04: "INC A", 0x10: "JBC bit,rel", 0x12: "LCALL", 0x13: "RRC A",
    0x14: "DEC A", 0x20: "JB bit,rel", 0x22: "RET", 0x23: "RL A", 0x30: "JNB bit,rel", 0x32: "RETI",
    0x33: "RLC A", 0x40: "JC rel", 0x42: "ORL dir,A", 0x43: "ORL dir,#", 0x50: "JNC rel", 0x52: "ANL dir,A",
    0x53: "ANL dir,#", 0x60: "JZ rel", 0x62: "XRL dir,A", 0x63: "XRL dir,#", 0x70: "JNZ rel", 0x72: "ORL C,bit",
    0x73: "JMP @A+DPTR", 0x74: "MOV A,#", 0x80: "SJMP rel", 0x82: "ANL C,bit", 0x83: "MOVC A,@A+PC",
    0x84: "DIV AB", 0x90: "MOV DPTR,#", 0x92: "MOV bit,C", 0x93: "MOVC A,@A+DPTR", 0xA0: "ORL C,/bit",
    0xA2: "MOV C,bit", 0xA3: "INC DPTR", 0xA4: "MUL AB", 0xA5: "reserved", 0xB0: "ANL C,/bit", 0xB2: "CPL bit",
    0xB3: "CPL C", 0xB4: "CJNE A,#,rel", 0xB5: "CJNE A,dir,rel", 0xC0: "PUSH dir", 0xC2: "CLR bit",
    0xC3: "CLR C", 0xC4: "SWAP A", 0xD0: "POP dir", 0xD2: "SETB bit", 0xD3: "SETB C", 0xD4: "DA A",
    0xD6: "XCHD A,@R0", 0xD7: "XCHD A,@R1", 0xE0: "MOVX A,@DPTR", 0xE2: "MOVX A,@R0", 0xE3: "MOVX A,@R1",
    0xE4: "CLR A", 0xF0: "MOVX @DPTR,A", 0xF2: "MOVX @R0,A", 0xF3: "MOVX @R1,A", 0xF4: "CPL A"}


def name(op):
    if op in _SINGLE:
        return _SINGLE[op]
    if op & 0x0F == 1:
        return "ACALL" if op & 0x10 else "AJMP"
    return _COLUMNS[op >> 4].format(_FORMS[op & 0x0F])


# Operand bytes after the opcode: a = direct address, b = bit address, i = anything else
def operands(op):
    row, col = op >> 4, op & 0x0F
    special = {0x02: "ii", 0x12: "ii", 0x10: "bi", 0x20: "bi", 0x30: "bi", 0x90: "ii", 0x74: "i", 0x75: "ai",
               0x85: "aa", 0xB4: "ii", 0xB5: "ai", 0xC0: "a", 0xD0: "a", 0xD5: "ai"}
    if op in special:
        return special[op]
    if col == 1 or op in (0x40, 0x50, 0x60, 0x70, 0x80):
        return "i"
    if col == 2:
        return "a" if row in (4, 5, 6) else "b" if row in (7, 8, 9, 0xA, 0xB, 0xC, 0xD) else ""
    if col == 3:
        return "ai" if row in (4, 5, 6) else ""
    if op in (0xA0, 0xB0):
        return "b"
    if col == 4:
        return "i" if row in (2, 3, 4, 5, 6, 9) else ""
    if col == 5:
        return "" if row == 0xA else "a"
    if col >= 6:
        return {7: "i", 8: "a", 0xA: "a", 0xB: "ii"}.get(row, "i" if row == 0xD and col >= 8 else "")
    return ""


class Model:
    def __init__(self, code, xdata):
        self.code, self.xdata = code, xdata
        self.pins = [False, False]      # INT0, INT1: True = asserted (pin low)
        self.serial = False             # RI or TI
        self.iram = bytearray(256)      # not changed by a reset
        self.reset()

    def reset(self):
        self.sfr = bytearray(128)
        self.sfr[SP - 0x80] = 0x07
        self.sfr[CKCON - 0x80] = 0x01
        self.sfr[IP - 0x80] = 0x80
        self.pc = 0
        self.in_service = []            # levels of the interrupts being serviced, innermost last
        self.hold_off = False
        self.bus = (0, 0, 0)            # last XDATA access: kind (1 read, 2 write), address, value
        self.entered = None
        self.follow_pins()

    # -- SFRs --------------------------------------------------------------
    def follow_pins(self):
        """In level mode IEx is the state of the pin, whatever software writes."""
        for n in (0, 1):
            if not self.sfr[TCON - 0x80] >> (2 * n) & 1:
                self.set_flag(TCON, 2 * n + 1, self.pins[n])

    def set_pin(self, n, asserted):
        if asserted and not self.pins[n] and self.sfr[TCON - 0x80] >> (2 * n) & 1:
            self.set_flag(TCON, 2 * n + 1, True)
        self.pins[n] = asserted
        self.follow_pins()

    def set_flag(self, reg, bit, value):
        self.sfr[reg - 0x80] = self.sfr[reg - 0x80] & ~(1 << bit) & 0xFF | (int(value) << bit)

    def get(self, addr):
        if addr < 0x80:
            return self.iram[addr]
        value = self.sfr[addr - 0x80]
        if addr == PSW:
            value = value & 0xFE | bin(self.sfr[ACC - 0x80]).count("1") & 1
        return value

    def put(self, addr, value):
        value &= 0xFF
        if addr < 0x80:
            self.iram[addr] = value
            return
        self.sfr[addr - 0x80] = value | 0x80 if addr == IP else value
        if addr == TCON:
            self.follow_pins()
        if addr in (IE, IP):
            self.hold_off = True

    def get_bit(self, bit):
        addr = bit & 0xF8 if bit & 0x80 else 0x20 + bit // 8
        return self.get(addr) >> (bit % 8) & 1

    def put_bit(self, bit, value):
        addr = bit & 0xF8 if bit & 0x80 else 0x20 + bit // 8
        self.put(addr, self.get(addr) & ~(1 << bit % 8) | value << bit % 8)

    # -- Small helpers -----------------------------------------------------
    def fetch(self):
        value = self.code[self.pc]
        self.pc = self.pc + 1 & 0xFFFF
        return value

    def jump(self, rel, condition=True):
        if condition:
            self.pc = self.pc + (rel - 256 if rel > 127 else rel) & 0xFFFF

    def push(self, value):
        self.put(SP, self.get(SP) + 1)
        self.iram[self.get(SP)] = value

    def pop(self):
        value = self.iram[self.get(SP)]
        self.put(SP, self.get(SP) - 1)
        return value

    def call(self, target):
        self.push(self.pc & 0xFF)
        self.push(self.pc >> 8)
        self.pc = target

    def flags(self, c=None, ac=None, ov=None):
        for bit, value in ((7, c), (6, ac), (2, ov)):
            if value is not None:
                self.set_flag(PSW, bit, value)

    def dptr(self):
        return self.get(DPH) << 8 | self.get(DPL)

    def set_dptr(self, value):
        self.put(DPH, value >> 8)
        self.put(DPL, value)

    def movx(self, addr, value=None):
        if value is None:
            self.bus = (1, addr, self.xdata[addr])
        else:
            self.xdata[addr] = value
            self.bus = (2, addr, value)
        return self.bus[2]

    # -- Interrupts and timers ---------------------------------------------
    def interrupt(self):
        ie, ip, tcon = self.get(IE), self.get(IP), self.get(TCON)
        if not ie & 0x80:
            return
        # Natural order; each entry is (requested, vector, flag cleared on entry)
        requests = [(tcon & 0x02, 0x03, 1 if tcon & 1 else None), (tcon & 0x20, 0x0B, 5),
                    (tcon & 0x08, 0x13, 3 if tcon & 4 else None), (tcon & 0x80, 0x1B, 7),
                    (self.serial, 0x23, None), (self.get(T2CON) & 0xC0, 0x2B, None)]
        due = [(-(ip >> n & 1), n) for n, r in enumerate(requests) if r[0] and ie >> n & 1]
        if not due:
            return
        level, n = min(due)
        if self.in_service and -level <= max(self.in_service):
            return
        _, vector, flag = requests[n]
        if flag is not None:
            self.set_flag(TCON, flag, False)
        self.in_service.append(-level)
        self.call(vector)
        self.entered = vector
        self.entered_level = self.in_service[-1]

    def count(self, low, high, mode):
        """Add one to a timer 0/1 pair; True on overflow."""
        tl, th = self.get(low), self.get(high)
        if mode == 3:
            self.put(low, tl + 1)
            return tl == 0xFF
        if mode == 2:
            self.put(low, th if tl == 0xFF else tl + 1)
            return tl == 0xFF
        bits = 5 if mode == 0 else 8
        total = (th << bits | tl & (1 << bits) - 1) + 1
        self.put(high, total >> bits)
        self.put(low, total & (1 << bits) - 1)
        return total >> bits > 0xFF

    def tick(self, clocks=12):
        tmod, ckcon, tcon = self.get(TMOD), self.get(CKCON), self.get(TCON)
        # GATE needs a high (deasserted) pin.  C/T counts edges of T0/T1, which are not connected.
        counting = [not tmod >> s & 4 and not (tmod >> s & 8 and self.pins[n]) for n, s in ((0, 0), (1, 4))]
        mode0, mode1 = tmod & 3, tmod >> 4 & 3
        split = mode0 == 3
        for _ in range(clocks // (4 if ckcon & 8 else 12)):
            if tcon & 0x10 and counting[0] and self.count(TL0, TH0, mode0):
                self.set_flag(TCON, 5, True)
            if split and tcon & 0x40:
                self.put(TH0, self.get(TH0) + 1)
                if self.get(TH0) == 0:
                    self.set_flag(TCON, 7, True)
        for _ in range(clocks // (4 if ckcon & 16 else 12)):
            if (split or tcon & 0x40) and counting[1] and mode1 != 3 and self.count(TL1, TH1, mode1) and not split:
                self.set_flag(TCON, 7, True)
        t2con = self.get(T2CON)
        if t2con & 0x04 and not t2con & 0x32:
            for _ in range(clocks // (4 if ckcon & 32 else 12)):
                total = (self.get(TH2) << 8 | self.get(TL2)) + 1
                if total > 0xFFFF:
                    self.set_flag(T2CON, 7, True)
                    total = 0 if t2con & 1 else self.get(RCAP2H) << 8 | self.get(RCAP2L)
                self.put(TH2, total >> 8)
                self.put(TL2, total)

    # -- Instructions ------------------------------------------------------
    def step(self):
        """Run one instruction; returns its opcode."""
        self.bus, self.entered = (0, 0, 0), None
        held, self.hold_off = self.hold_off, False
        if not held:
            self.interrupt()
        self.at = self.pc
        op = self.fetch()
        self.execute(op)
        self.tick()
        return op

    def execute(self, op):
        row, col = op >> 4, op & 0x0F
        a = self.get(ACC)
        carry = self.get(PSW) >> 7
        bank = self.get(PSW) & 0x18

        if col == 1:
            target = (op >> 5) << 8 | self.fetch()
            target |= self.pc & 0xF800
            if row & 1:
                self.call(target)
            else:
                self.pc = target
        elif op == 0x00 or op == 0xA5:
            pass
        elif op in (0x02, 0x12):
            target = self.fetch() << 8
            target |= self.fetch()
            if op == 0x12:
                self.call(target)
            else:
                self.pc = target
        elif op in (0x22, 0x32):
            high = self.pop()
            self.pc = high << 8 | self.pop()
            if op == 0x32:
                self.hold_off = True
                if self.in_service:
                    self.in_service.pop()
        elif op in (0x03, 0x13):
            self.put(ACC, a >> 1 | ((a & 1) if op == 0x03 else carry) << 7)
            if op == 0x13:
                self.flags(c=a & 1)
        elif op in (0x23, 0x33):
            self.put(ACC, a << 1 | (a >> 7 if op == 0x23 else carry))
            if op == 0x33:
                self.flags(c=a >> 7)
        elif op in (0x10, 0x20, 0x30):
            bit, rel = self.fetch(), self.fetch()
            value = self.get_bit(bit)
            if op == 0x10 and value:
                self.put_bit(bit, 0)
            self.jump(rel, value == (op != 0x30))
        elif op in (0x40, 0x50, 0x60, 0x70, 0x80):
            self.jump(self.fetch(), {0x40: carry, 0x50: not carry, 0x60: a == 0, 0x70: a != 0, 0x80: True}[op])
        elif op in (0x42, 0x43, 0x52, 0x53, 0x62, 0x63):
            addr = self.fetch()
            other = a if col == 2 else self.fetch()
            old = self.get(addr)
            self.put(addr, old | other if row == 4 else old & other if row == 5 else old ^ other)
        elif op in (0x72, 0x82, 0xA0, 0xB0, 0xA2):
            value = self.get_bit(self.fetch())
            self.flags(c={0x72: carry | value, 0x82: carry & value, 0xA0: carry | 1 - value,
                          0xB0: carry & 1 - value, 0xA2: value}[op])
        elif op == 0x73:
            self.pc = self.dptr() + a & 0xFFFF
        elif op == 0x83:
            self.put(ACC, self.code[self.pc + a & 0xFFFF])
        elif op == 0x93:
            self.put(ACC, self.code[self.dptr() + a & 0xFFFF])
        elif op == 0x90:
            high = self.fetch()
            self.set_dptr(high << 8 | self.fetch())
        elif op == 0xA3:
            self.set_dptr(self.dptr() + 1 & 0xFFFF)
        elif op in (0x92, 0xB2, 0xC2, 0xD2):
            bit = self.fetch()
            self.put_bit(bit, {0x92: carry, 0xB2: 1 - self.get_bit(bit), 0xC2: 0, 0xD2: 1}[op])
        elif op in (0xB3, 0xC3, 0xD3):
            self.flags(c={0xB3: not carry, 0xC3: 0, 0xD3: 1}[op])
        elif op == 0xC0:
            # SP is incremented first, so PUSH SP stores the new value
            addr = self.fetch()
            self.put(SP, self.get(SP) + 1)
            self.iram[self.get(SP)] = self.get(addr)
        elif op == 0xD0:
            # SP is decremented first, so POP SP leaves the value popped
            addr = self.fetch()
            self.put(addr, self.pop())
        elif op == 0xE0:
            self.put(ACC, self.movx(self.dptr()))
        elif op == 0xF0:
            self.movx(self.dptr(), a)
        elif op in (0xE2, 0xE3, 0xF2, 0xF3):
            addr = self.get(MPAGE) << 8 | self.iram[bank + (op & 1)]
            if row == 0xE:
                self.put(ACC, self.movx(addr))
            else:
                self.movx(addr, a)
        elif op == 0x84:
            b = self.get(B)
            self.flags(c=0, ov=b == 0)
            if b:
                self.put(ACC, a // b)
                self.put(B, a % b)
        elif op == 0xA4:
            product = a * self.get(B)
            self.put(ACC, product)
            self.put(B, product >> 8)
            self.flags(c=0, ov=product > 255)
        elif op == 0xC4:
            self.put(ACC, a << 4 | a >> 4)
        elif op == 0xD4:
            total = a
            if a % 16 > 9 or self.get(PSW) & 0x40:
                total += 0x06
            if total >> 4 > 9 or carry:         # total >> 4 includes the carry out of the first step
                total += 0x60
            self.put(ACC, total)
            self.flags(c=carry or total > 255)
        elif op == 0xE4:
            self.put(ACC, 0)
        elif op == 0xF4:
            self.put(ACC, a ^ 0xFF)
        else:
            self.operand_instruction(row, col, a, carry, bank)

    def operand_instruction(self, row, col, a, carry, bank):
        """The rows whose low nibble picks A or immediate, direct, @Ri or Rn."""
        if col >= 8:
            place = ("ram", bank + col - 8)
        elif col >= 6:
            place = ("ram", self.iram[bank + col - 6])
        elif col == 5:
            place = ("dir", self.fetch())
        elif row in (0x0, 0x1, 0x7, 0xB):
            place = ("dir", ACC)
        else:
            place = ("imm", self.fetch())

        def load():
            kind, where = place
            return where if kind == "imm" else self.iram[where] if kind == "ram" else self.get(where)

        def store(value):
            if place[0] == "ram":
                self.iram[place[1]] = value & 0xFF
            else:
                self.put(place[1], value)

        def signed(value):
            return value - 256 if value > 127 else value

        if row in (0x0, 0x1):
            store(load() + (1 if row == 0 else -1))
        elif row in (0x2, 0x3, 0x9):
            m = load()
            c = 0 if row == 2 else carry
            sign = -1 if row == 9 else 1
            self.put(ACC, a + sign * (m + c))
            self.flags(c=not 0 <= a + sign * (m + c) <= 255,
                       ac=not 0 <= a % 16 + sign * (m % 16 + c) <= 15,
                       ov=not -128 <= signed(a) + sign * (signed(m) + c) <= 127)
        elif row == 0x4:
            self.put(ACC, a | load())
        elif row == 0x5:
            self.put(ACC, a & load())
        elif row == 0x6:
            self.put(ACC, a ^ load())
        elif row == 0x7:
            store(self.fetch())
        elif row == 0x8:                # MOV dir,...: with two addresses the source comes first
            value_from = load
            target = self.fetch()
            self.put(target, value_from())
        elif row == 0xA:
            store(self.get(self.fetch()))
        elif row == 0xB:
            if col == 5:
                left, right = a, load()
            else:
                left, right = load(), self.fetch()
            rel = self.fetch()
            self.flags(c=left < right)
            self.jump(rel, left != right)
        elif row == 0xC:
            other = load()
            store(a)
            self.put(ACC, other)
        elif row == 0xD and col in (6, 7):
            other = load()
            store(other & 0xF0 | a & 0x0F)
            self.put(ACC, a & 0xF0 | other & 0x0F)
        elif row == 0xD:
            rel = self.fetch()
            value = load() - 1 & 0xFF
            store(value)
            self.jump(rel, value != 0)      # not read back: for DJNZ PSW the parity bit differs
        elif row == 0xE:
            self.put(ACC, load())
        elif row == 0xF:
            store(a)
