"""Small 8051 programs that call entries of the BCM53128 ROM stand-in.

They test the model itself.  The expected values follow from what
docs/gs108e-hardware.md says about each entry, so they check that the stand-in does
what the document says, not that a real ROM does the same.

Each program appends result bytes to XDATA from 0x100 on; their number is in IRAM 31.
"""

RESULTS, COUNT = 0x100, 0x31
MAIN, HANDLERS, SENT, LOG, INTERRUPT = 0x400, 0x200, 0x250, 0x280, 0x300
STACK = 0x1000          # Keil's stack in XDATA; its pointer is in IRAM 22/23
BUFFER, PACKET, FRAME = 0x3000, 0x2000, 0x2100
TARGET_MAC = bytes.fromhex("020000000055")
SENT_FRAME = bytes.fromhex("ffffffffffff02000012345688b5") + bytes(range(46))
BAD_FRAME = (bytes.fromhex("ffffffffffff0200001234560800" "4f00002e000100004006" "0000" "c0a80101c0a80102")
             + bytes(26))       # IP header length 60 in a frame that is too short for it


def store(address, data):
    code = []
    for i, value in enumerate(data):
        code += [0x90, (address + i) >> 8, (address + i) & 255, 0x74, value, 0xF0]      # MOVX @DPTR,#value
    return code


def pointer(address, kind=1):
    return [kind, address >> 8, address & 255]


def argument(address, kind=1):
    return [0x7B, kind, 0x7A, address >> 8, 0x79, address & 255]    # generic pointer in R3, R2, R1


def r(**registers):
    """r(r7=1) is MOV R7,#1."""
    return [x for name, value in registers.items() for x in (0x78 + int(name[1]), value)]


def call(entry, stack=()):
    """Call a ROM entry with these bytes on the XDATA stack."""
    return store(STACK, stack) + [0x75, 0x22, STACK >> 8, 0x75, 0x23, STACK & 255, 0x12, entry >> 8, entry & 255]


LOG_A = [0x12, LOG >> 8, LOG & 255]
LOG_R7 = [0xEF] + LOG_A


def log_xdata(address):
    return [0x90, address >> 8, address & 255, 0xE0] + LOG_A


def write_switch(page, register, value):
    return store(BUFFER, value) + r(r5=page, r3=register) + call(
        0xC731, pointer(BUFFER) + [len(value)])


def read_switch(page, register, length):
    code = r(r5=page, r3=register) + call(0xC602, pointer(BUFFER) + [length])
    return code + [x for i in range(length) for x in log_xdata(BUFFER + i)]


def handler(number):
    return HANDLERS + 0x10 * number


def add_handler(number, priority):
    return argument(handler(number), 0xFF) + r(r5=priority) + call(0xA138, pointer(0) + [0, 0])


def send(frame, callback, ports=0):
    packet = pointer(FRAME) + [0, len(frame)] + [0] * 12 + [ports]
    return store(PACKET, packet) + store(FRAME, frame) + argument(PACKET) + call(
        0xD47B, pointer(callback, 0xFF) if callback else [0, 0, 0])


def phy(entry, port, register, value=None):
    code = r(r7=port, r4=register >> 8, r5=register & 255)
    return code + (argument(BUFFER) if value is None else r(r2=value >> 8, r3=value & 255)) + call(entry)


def map_port(port):
    return r(r6=0, r7=port) + argument(BUFFER) + call(0xF186, pointer(BUFFER + 1)) + LOG_R7 + log_xdata(BUFFER + 1)


def bitmap(entry, port=0, stack=()):
    """Call an entry with the bitmap at BUFFER and a port in R4, R5."""
    return r(r4=0, r5=port) + argument(BUFFER) + call(entry, stack)


SHOW = log_xdata(BUFFER)
OTHER = BUFFER + 1
BITMAPS = (
    store(BUFFER, [0xFF]) + bitmap(0xF8A3) + SHOW                               # clear: 00
    + bitmap(0xF7EF) + LOG_R7                                                   # any port? 0
    + bitmap(0xF677, 0) + bitmap(0xF677, 5) + SHOW                              # add 0 and 5: 21
    + bitmap(0xF7EF) + LOG_R7                                                   # any port? 1
    + bitmap(0xF349, 5) + LOG_R7 + bitmap(0xF349, 4) + LOG_R7                   # has 5: 1, has 4: 0
    + bitmap(0xF617, 0) + SHOW                                                  # remove 0: 20
    + store(OTHER, [0x03]) + bitmap(0xCF3C, 0, pointer(OTHER) + [1]) + SHOW     # OR 03: 23
    + bitmap(0xCF3C, 0, pointer(OTHER) + [1]) + SHOW                            # OR 03 again: still 23
    + bitmap(0xCF3C, 0, pointer(OTHER) + [0]) + SHOW                            # copy: 03
)
MAPS = (
    store(BUFFER, [0x21]) + bitmap(0xF792, 0, pointer(OTHER)) + log_xdata(OTHER)    # user to chip bitmap: 21
    + bitmap(0xF9A0, 0x42) + SHOW                                                   # chip to user bitmap: 42
    + bitmap(0xF8F9, 6) + LOG_R7 + SHOW + log_xdata(OTHER)                          # port 6: 0, unit 0, 6
)

FOREVER = [0x80, 0xFE]
# INC XDATA 10 ; SJMP back
COUNT_UP = [0x90, 0x00, 0x10, 0xE0, 0x04, 0xF0, 0x80, 0xF8]
STEP = COUNT_UP[:6]
BACKGROUND = [0x12, 0xE6, 0x34, 0x80, 0xFB]        # LCALL E634 ; SJMP back

PROGRAMS = {
    "phy": phy(0xE085, 3, 4, 0x1234) + phy(0xDEF7, 3, 4) + log_xdata(BUFFER) + log_xdata(BUFFER + 1)
    + phy(0xDEF7, 4, 4) + log_xdata(BUFFER) + log_xdata(BUFFER + 1),
    "port map": store(BUFFER + 1, [0xEE]) + map_port(0) + map_port(5) + map_port(7) + map_port(8),
    "revision": argument(BUFFER) + call(0xF5B5) + log_xdata(BUFFER),
    "timer": argument(handler(1), 0xFF) + call(0xB6BF, pointer(0) + [0, 0, 0x07, 0xD0]) + LOG_R7
    + (argument(handler(1), 0xFF) + call(0xBFA6) + LOG_R7) * 2,
    "send": send(SENT_FRAME, SENT) + LOG_R7,
    "send to port 3": send(SENT_FRAME, None, 0x04) + LOG_R7,
    "receive": add_handler(1, 1) + add_handler(2, 2) + argument(PACKET) + call(0xE378) + BACKGROUND,
    "receive after removal": add_handler(1, 1) + add_handler(2, 2) + argument(handler(2), 0xFF) + call(0xD274)
    + argument(PACKET) + call(0xE378) + BACKGROUND,
    # Handler 3 returns 2: it has used the packet
    "receive and use": add_handler(1, 1) + add_handler(3, 3) + argument(PACKET) + call(0xE378) + BACKGROUND,
    "links": bitmap(0xF6D6, 3) + LOG_R7 + SHOW + bitmap(0xF6D6, 4) + LOG_R7 + SHOW,
    # Write entry 5 of the VLAN table, read entry 6, then entry 5
    "VLAN table": write_switch(5, 0x81, [0, 5]) + write_switch(5, 0x83, [0, 0, 0x12, 0x34]) + write_switch(5, 0x80, [0x80])
    + write_switch(5, 0x81, [0, 6]) + write_switch(5, 0x80, [0x81]) + read_switch(5, 0x83, 4)
    + write_switch(5, 0x81, [0, 5]) + write_switch(5, 0x80, [0x81]) + read_switch(5, 0x83, 4),
    "bitmaps": BITMAPS,
    "more port maps": MAPS,
    "address": write_switch(5, 0x10, bytes(2) + TARGET_MAC) + write_switch(5, 0x18, [0, 1, 0x80, 2])
    + write_switch(5, 0x00, [0x80]),
    "interrupt on": [0x75, 0xB9, 0x02, 0x75, 0xA8, 0x80] + COUNT_UP,
    "interrupt off": [0x75, 0xB9, 0x00, 0x75, 0xA8, 0x80] + COUNT_UP,
    # Things that must stop the CPU or be ignored with a warning
    "unknown operation": argument(BUFFER) + call(0xCF3C, pointer(BUFFER + 1) + [2] + pointer(BUFFER + 1) + [0]) + STEP,
    "two stops": call(0x7A46) + STEP + call(0xFCA5) + STEP,
    # Jump to FCA5 with a return address of 0020, where write_rom_program puts a jump to before 0
    "bad stack": [0x75, 0x41, 0x20, 0x75, 0x42, 0, 0x75, 0x81, 0x42, 0x02, 0xFC, 0xA5],
    "bad pointer": argument(BUFFER, 2) + call(0xF8A3) + STEP,
    "bad buffer": argument(0xFC00) + call(0xE378) + STEP,
    "bad PHY port": phy(0xDEF7, 0xFF, 2) + log_xdata(BUFFER) + log_xdata(BUFFER + 1),
    "bad PHY register": phy(0xE085, 0, 0xFFFF, 0) + phy(0xDEF7, 0, 0x20) + log_xdata(BUFFER) + log_xdata(BUFFER + 1),
    "bad frame": send(BAD_FRAME, None) + LOG_R7,
    "no image": [],
}


def write_rom_program(path, name):
    flash = bytearray(b"\xff" * 0x100000)

    def place(address, code):
        assert set(flash[address : address + len(code)]) <= {0xFF}, f"overlap at {address:x}"
        flash[address : address + len(code)] = bytes(code)

    place(0, [0x02, MAIN >> 8, MAIN & 255])
    if name != "no image":
        place(0x0E, b"UMHD")
    if name == "bad stack":
        place(0x20, [0x80, 0xA0])
    place(0x5B, [0x02, INTERRUPT >> 8, INTERRUPT & 255])
    # Tick counter, called by the stand-in: R4-R7 = 0, 0, 0, ++IRAM 30
    place(0x148, r(r4=0, r5=0, r6=0) + [0x05, 0x30, 0xAF, 0x30, 0x22])
    for number, result in ((1, 1), (2, 1), (3, 2)):
        # Log the number, drop the 3-byte argument, return 1 (not my packet) or 2 (used)
        place(handler(number), [0x74, number] + LOG_A + [0xE5, 0x23, 0x24, 3, 0xF5, 0x23, 0x7F, result, 0x22])
    # Called after a packet is sent: log the status in R5, then 63
    place(SENT, [0xED] + LOG_A + [0x74, 0x63] + LOG_A + [0x22])
    # XDATA[100 + IRAM 31++] = A
    place(LOG, [0x75, 0x83, RESULTS >> 8, 0x85, COUNT, 0x82, 0xF0, 0x05, COUNT, 0x22])
    # Interrupt 11: save registers, clear the request in FF12, log 5b, RETI
    saved = [0xE0, 0x82, 0x83, 0xD0]
    place(INTERRUPT, [x for s in saved for x in (0xC0, s)] + store(0xFF12, [4]) + [0x74, 0x5B] + LOG_A
          + [x for s in reversed(saved) for x in (0xD0, s)] + [0x32])
    start = [0x75, 0x81, 0x40, 0x75, 0x30, 0, 0x75, COUNT, 0, 0x75, 0x90, 0xFF]   # SP, tick, count, P1 = ROM
    place(MAIN, start + PROGRAMS[name] + FOREVER)
    with open(path, "wb") as f:
        f.write(flash)


def frame_to(destination, source, kind="88b5"):
    """A 60-byte frame in hexadecimal."""
    return (bytes.fromhex((destination + source).replace(":", "") + kind)).ljust(60, b"\x11").hex()


def sent_frame():
    return SENT_FRAME.hex()
