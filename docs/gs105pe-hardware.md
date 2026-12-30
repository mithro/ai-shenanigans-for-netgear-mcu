# GS105PE: what the firmware shows about the hardware

Sources: **F** = seen in Netgear's firmware, **D** = checked against a flash dump
of a real GS105Ev2 published in
[libc0607/Realtek_switch_hacking](https://github.com/libc0607/Realtek_switch_hacking),
**P** = public notes on related Realtek chips
([RTLPlayground](https://github.com/logicog/RTLPlayground), OpenWrt's
`rtl8367b.c`, Linux's `rtl8365mb.c` and `tag_rtl8_4.c`), **I** = inferred. Nothing here has been measured on a GS105PE yet.

## Memory

| Space | Range | Contents | Source |
|---|---|---|---|
| Code | 0x0000-0x3fff | Shared window, visible in every bank | F, P |
| Code | 0x4000-0xffff | 48 KB bank chosen by SFR 96 (PSBANK) | F, P |
| Internal RAM | 256 bytes | Stack starts at 0x80 | F |
| XDATA | up to 64 KB | Real size not known | |

Flash address of a code address:

- shared window: `flash = address + 2`
- banks: `flash = address + (PSBANK - 1) * 0xC000`

The first two flash bytes (`00 40`) are the size of the shared window that the
chip loads at power-on (P).

## Flash layout (2 MB)

The size is inferred: every version keeps its data at 0x1fc000 and 0x1ff000. The
GS105Ev2 has the same data at 0xfc000 and 0xff000 of a 1 MB flash. A 1 MB flash
that ignores the top address bit would look the same to the firmware.

| Flash | Contents | Source |
|---|---|---|
| 0x00000-0x01001 | Loader, shared part | F, D |
| 0x01002-0x03fff | Runtime, shared part (code 0x1000-0x3ffd) | F, D |
| 0x04000-0x1bfff | Loader, banks 1 and 2 | F, D |
| 0x1c000- | Runtime, banks 3 and up | F, D |
| 0x1d000 | Copy of the update file's header, inside bank 3 | F, D |
| 0x1fc000 | MAC address | F, D (at 0xfc000), P |
| 0x1ff000 | Settings, starting with `NG` | F, D (at 0xff000) |

The loader file has a hole of zeros at 0x1002-0x3fff for the runtime's shared
part. `tools/mkflash.py` builds a complete image from the loader and an update file.

## Update file header (20 bytes, big endian)

| Offset | Field |
|---|---|
| 0x00 | Magic 0x12345678 |
| 0x04 | Payload length |
| 0x08 | Header checksum: sum of the other 16 header bytes |
| 0x0c | Payload checksum: sum of the payload bytes, plus the sum of `0xff - byte` over all 20 header bytes |
| 0x10 | Reserved, `33 22 55 ff` |

Both formulas match all 10 published files, and the payload one also matches the
GS105Ev2 dump. They are plain sums, so they detect damage, not tampering.
The first 0x2ffe payload bytes are the shared part, the rest starts at bank 3.

## Special function registers

| SFR | Use | Source |
|---|---|---|
| 80 | Flash command start (bit 2), busy (bit 0) | F, P |
| 96 | PSBANK | F, P |
| 97 | Maps flash into XDATA (cleared by the loader) | F, P |
| 98, 99 | Serial port, standard 8051 | F |
| 9a-9e, bc | Flash timing and transfer setup | F, P |
| a0, a1 | Switch register command (1 = read, 3 = write) and status | F, P |
| a2, a3 | Switch register address | F, P |
| a4, a5 | Data to write | F |
| a6, a7 | Data read | F |
| a9-af | Flash address and data | F, P |
| b1, b2 | Flash read command, other command | F, P |
| b3-b7 | Packet DMA, see below | F, P |
| 93 | GPIO 0-7 direction, 1 = output | F, I |
| 95 | GPIO 0-7 input | F, I |
| bb | Return bank, see below | F, P |
| 91, b9, ba, e8 | Used, meaning not known | F |

**BB behaves as a stack (I).** Calls between banks do `MOV BB,96`, switch bank,
call, then `MOV 96,BB`. These calls nest and nothing else saves BB. With a plain
register the loader returns into the wrong bank and restarts; with a stack every
firmware version boots. Its depth is unknown. Worth confirming on real hardware.

## Switch registers

Reached through SFRs a0-a7, 16 bits wide. The numbering matches OpenWrt's
`rtl8367b.c`. PHY registers are also readable at `0x2000 | phy << 5 | register` (F).

Register 0x1300 is the chip number. The firmware has separate code for the numbers
0x0276, 0x0597 and 0x6367; the simulation returns 0 and so takes the other path (F).
Which number a real GS105PE returns is not known.

Writing bit 0 of 0x1322 restarts the chip (P). Bit 5 is pulsed before the packet DMA
is set up, so it probably resets that block (I).

**Clock.** Bits 4-6 of register 0x1336 select the 8051 clock: 0 = 200 MHz,
1 = 125 MHz, 2 = 100 MHz, 4 = 62.5 MHz, others 20.8 MHz (the runtime's table, F). The
loader writes 0x41, so the firmware runs at 62.5 MHz. It reads the field back to set
timer 0 to a 5 ms tick.

**Serial port.** 8N1 on the standard 8051 port with timer 2 as baud rate generator: T2CON is 0x34 and
the reload value (CB:CA) is 65536 - clock / (32 * 57600). The loader rounds this to 0xffdf, which is
59186 baud at 62.5 MHz (F).

**First writes of the loader (F).** SFR B9 = 0 and BA = 0x80, PSBANK = 1, register 0x130c = 0x1470, 0x1336 =
0x0041, SFR 8E (CKCON) = 0, SFR 97 = 0, then the serial port. What B9, BA and 0x130c do is not known.

**PHY access.** Besides the direct way there is an indirect one: address (`0x2000 | phy << 5 | register`)
in 0x1f02, then 1 to 0x1f00, wait until 0x1f01 is 0, result in 0x1f04 (P: `rtl8365mb.c`).

## Reading the flash

1. Wait until bit 0 of SFR 80 is 0.
2. Put the flash command in B1, the address in AB, AA, A9 (high byte first) and the number of data bytes (up to 4)
   in 9E. Bit 4 of 9E leaves out the address. Bit 3 selects a write command from B2 instead.
3. Set bit 2 of SFR 80, wait for bit 0 again, and read AC to AF.

The firmware reads the status with command 05 and 9E = 0x11. It reads data with command BB (two data lines),
9A = 0x18 and 9D = 4. Before a write it sets 9A and 9D to 0 (F). So command 03 with both at 0 should be
a plain read, and command 9F with 9E = 0x13 should give the JEDEC ID (I); the firmware does neither.

## Reset button

The firmware restores the factory settings and restarts the chip when GPIO 1 reads
low for some seconds (F). It is the reset button on the GS105Ev2 according to
Realtek_switch_hacking, so probably here too (I).

## Packets to and from the 8051

The 8051 is switch port 7. The user ports are 0-4 (printed 1-5).

**Which frames reach it.** Unknown and broadcast frames are flooded to the user ports
only (0x0890-0x0892). The 8051 gets the rest in two ways:

- An L2 table entry sends frames for the switch's own MAC address to port 7 (F).
- ACL rules pick out ARP, other broadcasts, UDP 67 to 68 (DHCP) and UDP 63321 to
  63322 (NSDP). Each is either trapped or copied to port 7 (F).

**ACL layout (I, from the installed rules).** Table 1 holds 64 rules in two halves:
entry N lists the bits that must be 0, entry N + 64 the bits that must be 1. Word 0 is
port mask << 8, tag bits, template number; words 1-8 are the fields; word 9 bit 0 is
"valid". Registers 0x0600-0x0613 say what each field of the 5 templates contains.
Table 2 holds the actions: word 1 is type << 14 (0 copy, 1 redirect, 3 trap) and
port mask << 6. Registers 0x0614 up enable the actions per rule; 0x10 is forwarding.

**CPU tag.** Frames sent by the 8051 carry the 8-byte tag of Linux's `tag_rtl8_4.c`
with the target ports. Register 0x121a is set to 0xbb: tag only trapped frames (P).
Whether the chip counts an ACL copy as trapped is not known; the simulation does not,
and the firmware accepts both.

**DMA registers.** All are 8 bits wide, a second register holds the high byte. Ring
positions and sizes count 8-byte slots. The registers match the RTL837x block in
RTLPlayground, at other addresses.

| Register | Use | Source |
|---|---|---|
| 0x1a04, 05 | Received data waiting, not 0 if any (unit is I) | F |
| 0x1a08, 09 | Free transmit space | F |
| 0x1a0c | Write 1: received frame is done | F, P |
| 0x1a0d | Write 1: transmit | F, P |
| 0x1a0e, 0f | Interrupt status (write 1 to clear) and mask, bit 7 = received | F, I |
| 0x1a15 | Bit 0: receiver on. The firmware writes 3 | I |
| 0x1a16, 17, 48, 5c | Set to 1, 0, 4 and 1 before 0x1a15. Meaning not known | F |
| 0x1a44, 45 | Last slot of the transmit ring (0x3fe) | I |
| 0x1a46, 47 | Last slot of the receive ring (0x2ff, so 0x1800 bytes) | F, P |
| 0x1a50, 51 | Slot of the next received frame | F |
| 0x1a52, 53 | Slot for the next frame to send | F |

The receive interrupt is the 8051's INT1 (F). A transfer is started by writing the
number of 8-byte words to SFR B7, which reads 0 when done. B3/B4 are the XDATA address
and B5/B6 the ring address, low byte first; bit 15 is set to transmit (F, P).

Each frame has an 8-byte header: sequence number, flags, 4 bytes, length (big
endian here, little endian in RTLPlayground's notes) (F). Received: flag bit 0 marks a bad frame (F). Sent: the flags are always 7 and
the firmware leaves the IP, ICMP, TCP and UDP checksums at 0, so the chip must fill
them in. RTLPlayground says that flags of 7 enable "header and TCP checksum offloading" (P);
for ICMP and UDP it is inferred (I). Whether the received length includes the Ethernet checksum is not known.

## Network behaviour of the firmware

Seen in the simulation with every version:

- DHCP is on by default.
- NSDP and the web login page (`/login.cgi`) answer without further setup.

Seen with V1.6.0.17, not checked with the others:

- One ARP request with sender address 192.168.0.239 goes out before the first DHCP
  request.
- ARP requests that arrive within about 1 ms after the DHCP acknowledgement are ignored.
- LLDP frames go out every 2 seconds on ports with a link.

## Switching

| Register | Use | Source |
|---|---|---|
| 0x0890, 91, 92 | Ports that get unknown unicast, unknown multicast and broadcast frames | F, I |
| 0x08a2 + port | Ports that this port may send to | F, P |
| 0x0a00 | Spanning tree state, 2 bits per port, 3 = forwarding | F, P |
| 0x1219 | Mask of CPU ports, 0x80 | F, P |
| 0x1352 + port | Link status: bits 0-1 speed (0 = 10, 1 = 100, 2 = 1000), bit 2 full duplex, bit 4 link | F, P |

## Limits of the simulation

- [firmware-open/README.md](../firmware-open/README.md#hardware-tests) lists programs that
  check many of these guesses on a real switch.

- A port has a link, always 1000 Mbit/s full duplex, while something is attached to it.
- Switching is minimal: no VLANs, spanning tree, mirroring, address learning or
  counters. L2 table reads for "next entry" are not modelled.
- Transmission takes no time.
- A chip reset request only logs a warning.
- Hold the reset button with `cpu ResetButton true`.
- Unmodelled registers read back whatever was last written, and start at zero.
  That includes the chip ID, and the PHY identification values are placeholders.
- Instruction timing is an average (8 MIPS), not cycle accurate. Timers follow the
  clock that the firmware selects.
- Transmitted serial data takes no time. Received bytes arrive 174 us apart.
- SFR 97 does nothing. It maps flash into XDATA 0x4000-0xbfff when it is 1 (P), which
  is the value after reset, and the firmware clears it early.
- The loader is always `GS105PE_loader_V1.4.0.5.bin`. Netgear also published
  `GS105PE_loader_V1.4.0.5-VB.bin`, which has not been run here.

## Two loaders: do not mix them up

Netgear published two different V1.4.0.5 loaders, one with `-VB` in its name. The
V1.5.0.5 release notes say that the wrong one makes the switch inoperable. The name
suggests that `-VB` belongs to the RTL8367N-VB chip (I); which switches have that chip
is not known. According to the same notes, the web page of V1.5.0.4 and later names the
loader that the switch needs. Do not write a loader to a real switch without that.
