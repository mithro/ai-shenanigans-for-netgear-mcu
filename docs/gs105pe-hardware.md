# GS105PE: what the firmware shows about the hardware

Sources: **F** = seen in Netgear's firmware, **D** = checked against a flash dump
of a real GS105Ev2 published in
[libc0607/Realtek_switch_hacking](https://github.com/libc0607/Realtek_switch_hacking),
**P** = public notes on related Realtek chips
([RTLPlayground](https://github.com/logicog/RTLPlayground), OpenWrt's
`rtl8367b.c`, Linux's `rtl8365mb.c` and `tag_rtl8_4.c`, and Realtek's rtl8367b API in
[the rt-n56u firmware sources](https://github.com/hanwckf/rt-n56u/tree/master/trunk/linux-3.4.x/drivers/net/rtl8367/api_8367b)),
**I** = inferred. Nothing here has been measured on a GS105PE yet.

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

## Flash layout

**The size of the GS105PE's flash is not known: 1 MB or 2 MB.** The firmware cannot tell
them apart:

- Every version keeps the MAC address at 0x1fc000 and the settings at 0x1ff000, and the
  loader's flash routine refuses addresses above 0x200000 (F). That looks like 2 MB.
- The GS105Ev2 firmware in the published dump has the same addresses in its code, but the
  dump is 1 MB with this data at 0xfc000 and 0xff000 (D). So that flash seems to ignore the
  address bit it does not have, when reading and when writing (I). The dump's author
  describes a switch converted with a 1 MB 25Q80, so Netgear's own part may differ.
- All 10 versions end below 0xf0000, so they fit in 1 MB. No read of the flash ID was found.

The simulation uses 2 MB and wraps addresses at the size of the part. V1.6.0.17 also boots
and keeps its settings with a 1 MB flash (`mkflash.py --size 1`). The flash ID in the
model is a placeholder for a 2 MB part.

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
The GS105Ev2 dump has the magic number 0x21436587 instead (D).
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

Writing bit 0 of 0x1322 restarts the chip (P). The simulation resets the 8051, its RAM and
all switch registers, and keeps the flash. The 8051 stops at once (I). Bit 5 is pulsed before the packet DMA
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

SFR 9A is the mode and 9D the number of dummy cycles (P). The firmware reads the status with command 05 and
9E = 0x11. It reads data with command BB (two data lines), 9A = 0x18 and 9D = 4. Before a write it sets 9A and 9D
to 0 (F). RTLPlayground uses two more reads on the related RTL837x: data with command 0B, 9A = 0 and 9D = 8,
and the JEDEC ID with command 9F, 9E = 0x13 and both at 0 (P).

## Reset button

The firmware restores the factory settings and restarts the chip when GPIO 1 reads
low for some seconds (F). It is the reset button on the GS105Ev2 according to
Realtek_switch_hacking, so probably here too (I).

## Restart, loader mode and firmware update

Seen in the simulation (F):

- Rebooting and restoring the factory settings, from the web page or with the reset button,
  end with a chip reset. The loader then checks the image and starts it.
- Loader mode is entered without a chip reset. The runtime writes 5555, 1234, 5678, aaaa to
  registers 0x172e-0x1731 and its IP address, netmask and gateway to 0x1723-0x1728, and
  jumps to the loader, which then waits for an update.
- The loader has a routine that clears the four numbers (bank 1, 0xdc75), but nothing was
  found that calls it. The loader resets the chip after an update, so a chip reset must clear
  them, or the new firmware would never start (I).
- Loader mode is requested by the web page `/fwug.cgi`, or by an NSDP write of 01 to tag 0x0010.
- The loader takes the update file by TFTP on port 69, in 512-byte blocks. It then resets
  the chip and the new version starts.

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

## Switching

What the firmware writes when a feature is set on its web pages, traced with V1.6.0.17.
"F, P" means that the firmware writes the register as the public source describes it.
Ports are numbered 0-4 here, and 7 is the 8051.

**Tables.** Register 0x0500 starts an access: bits 0-2 table (1 ACL rules, 2 ACL actions,
3 VLANs, 4 L2), bit 3 write, bits 4-6 how to find an L2 entry (F, P). The firmware only used
method 0, find by address. "Next entry" reads were not seen, also not with IGMP
snooping, and are not modelled.

**Address learning.**

| Register or field | Meaning | Source |
|---|---|---|
| L2 words 0-2 | MAC address, last two bytes first | F, P |
| L2 word 3 | VLAN if bit 13 is set, else filtering ID | F, P |
| L2 word 4 | Unicast: port in bits 8-10, filtering ID in 3-6, age in 11-13. Multicast: port mask | F, P |
| L2 word 5 | Bit 5: static | F, P |
| 0x0a30 | Bits 0-2 number of ageing steps, 8-9 speed, 5 keep addresses when a link goes down. The firmware writes 0x0107 | F, P |
| 0x0a31 | Ports without ageing | P |
| 0x0a20-27 | Most addresses that a port may learn. Never written, assumed to be 0x840 after reset | P, I |
| 0x0890-92 | Ports that get unknown unicast, unknown multicast and broadcast frames | F, P |
| 0x0a00 + 2 * n | Port states of filtering ID (spanning tree instance) n, 2 bits per port, port 7 in bits 14-15: 0 disabled, 1 blocking, 2 learning, 3 forwarding. The firmware reads each register, sets ports 0-4 to forwarding one at a time, and does not touch port 7 | F, P |
| | The simulation starts with port 7 forwarding and the others disabled, because the 8051's port works without a setting | I |
| 0x08a2 + port | Ports that this port may send to | F, P |
| 0x1219 | Mask of CPU ports, 0x80 | F, P |

Ageing takes about 6 minutes with these settings: the public table of times gives 44, 59 and 65
seconds per step for speeds 0, 2 and 3, and speed 1 is interpolated (I).

**Port-based VLANs** do not use the VLAN table. The firmware leaves 0x07a8 at 0 and writes the
ports that each port may send to into 0x08a2-0x08a6 (F, P).

**802.1Q VLANs.**

| Register or field | Meaning | Source |
|---|---|---|
| 0x07a8 | Bit 0: VLANs on | F, P |
| VLAN word 0 | Members in the low byte, untagged ports in the high byte | F, P |
| VLAN word 1 | Bits 0-3 filtering ID, 14 learn addresses for each VLAN. The firmware sets bit 14 | F, P |
| 0x0700-03 | Per port, the number of a member configuration | F, P |
| 0x0728 + 4 * n | Member configuration n; its fourth word is the VLAN ID (the PVID of its ports) | F, P |
| 0x07a9 | Ports that drop frames of VLANs they are not in. The firmware writes 0x1f | F, P |
| 0x07aa | Per port, 2 bits: 0 all frames, 1 tagged only, 2 untagged only. The firmware only writes 0 | P |
| 0x000e + 0x20 * port | Bits 4-5: 0 tag by the untagged set, 1 and 3 keep the frame as it is, 2 priority tag. The firmware writes 0 with 802.1Q on | F, P |

With 802.1Q on, the firmware sends its own frames with a VLAN tag and without a CPU tag, so
the chip has to remove the tag for untagged ports (F).

**Reserved multicast.** Registers 0x0800-0x0822 decide about frames to 01:80:c2:00:00:00 to 2f (P):

| Bits | Meaning | Source |
|---|---|---|
| 7-8 | 0 forward, 1 give to the 8051 only, 2 drop, 3 forward but not to the 8051 | P |
| 0, 1 | Ignore port isolation, ignore VLANs | P |
| 2 | Keep the VLAN tag as it is | P |
| 3-5 | Priority of the frames for the 8051, one setting for all (not modelled) | P |
| 6 | Called "discard storm filter"; what it does is not known (not modelled) | P |

The register number is 0x0800 plus the last address byte, except that 05-07, 09-0c and 0f share
0x0804, 14-17, 19 and 1b-1f share 0x0813, and 23-2f share 0x0822 (P). The firmware writes 0x0083 to
0x080e, so LLDP frames go to the 8051 only, and 0 to 0x0800 (F). When a neighbour on
port 5, the powered port, offers power by LLDP, the firmware repeats the offered
value in its own LLDP frames (F, seen with V1.6.0.17). Only the setting of 0x080e has been
seen to matter in a test; the operations 2 and 3 rest on the public source.
The other registers start at 0 in the simulation, so it forwards such frames, for example
pause frames (01:80:c2:00:00:01). Their real reset values are not known (I).

Not known, and assumed in the simulation: the order of this and the ACL (this comes first), that such frames
reach the 8051 in every port state and count for the storm limits, and that no address is learned from them (I).

**Statistics.** Writing 0x1004 selects 4 words of counters, which appear in 0x1000-0x1003. Each
port has 124 words; bytes received start at 0, checksum errors at 4, bytes sent at 60 (F, P).
"Clear Counters" sets bits 2 to 7 of 0x1005 one after the other, one for each of the ports
0-5 (F, P). Byte counts include the checksum (P).

**Mirroring.** 0x121c: bits 4-6 monitor port, 9 mirror received frames, 10 mirror sent frames;
0x12fb: source ports (F, P). The firmware sets both directions.

**Port settings.** Disabling a port sets the power-down bit in PHY register 0. Fixed speeds
are set there and in PHY registers 4 and 9 (F). 0x1352 + port is the status: bits 0-1 speed,
2 full duplex, 4 link, 7 negotiated (P). The status page shows the speed from there (F).

**Rates** count in 8 kbit/s, with 17 bits in two registers; all ones is "no limit" (F, P).

| Register | Meaning | Source |
|---|---|---|
| 0x000f + 0x20 * port | Received from the port | F, P |
| 0x038c + 2 * port | Sent to the port | F, P |
| 0x0a40-43 | Ports with a limit for broadcast, multicast, unknown unicast, unknown multicast | F, P |
| 0x0a44, 4c, 54, 5c up | Meter for each port and kind. Port p uses meters 12 + 4p to 15 + 4p | F, P |
| 0x1400 + 2 * n | Rate of meter n | F, P |

When the storm limits are switched on without choosing a rate, the firmware sets the rates to 0 (F).
The simulation then blocks these frames after the first burst, also on the way to the 8051;
what the chip does with a rate of 0 is not known.

**Loop detection.** The firmware switches on the chip's own detection in 0x18e0 (0x400d), with
the switch's MAC address in 0x18e8-ea and 2000 ms in 0x18e2 and 0x18e3 (F, P). In the simulation it then
neither sends detection frames nor reads the result registers 0x18eb-0x18f1. The format of
the chip's detection frames, and how the firmware learns of a loop, are not known.

## Network behaviour of the firmware

Seen in the simulation with every version:

- DHCP is on by default.
- NSDP and the web login page (`/login.cgi`) answer without further setup.

Seen with V1.4.0.2, V1.5.0.5 or V1.6.0.17:

- The default password is `password`, as Netgear documents. Up to V1.6.0.3 the login page
  sends the password as it is. From V1.6.0.4 it sends the MD5 of the password mixed with a
  number from the page.
- V1.6.0.17 sends web requests without a `Referer` header back to the start page.
- When the IP address is changed on the web page, the answer comes from the new address.
- In V1.6.0.17 the web page shows management by the Plus Utility and its TFTP transfer as
  disabled by default. Discovery by NSDP still works.

Seen with V1.6.0.17, not checked with the others:

- One ARP request with sender address 192.168.0.239 goes out before the first DHCP
  request.
- ARP requests that arrive within about 1 ms after the DHCP acknowledgement are ignored.
- LLDP frames go out every 2 seconds on ports with a link.

## Limits of the simulation

- [firmware-open/README.md](../firmware-open/README.md#hardware-tests) lists programs that
  check many of these guesses on a real switch.
- A port has a link while something is attached to it and its PHY is on. The other end can
  do every speed. The speed is reported, but frames are not slowed down to it. Pull a cable
  with `sysbus.port1 Unplugged true`.
- The order of the checks on a frame is inferred: rate limit, storm limit, VLAN, port state, address
  lookup. So is that ACL copies and traps ignore VLANs.
- Frames over a rate limit are dropped after a burst of 16000 bytes. The real burst size is not
  known, and the real chip may queue frames or send pause frames instead.
- A mirrored frame reaches the monitor port only once, even if both directions apply, and the
  monitor port never gets back a frame that it sent, because a switch does not normally return a
  frame to the port it came from (I).
- Not modelled: loop detection, IGMP snooping, blocking of unknown multicast, priorities and queues, flow control,
  priority tags, frames with checksum errors (their counter stays 0).
- Addresses age by simulated time. `sysbus.switchCore SkipAgeingTime 200` moves only that clock.
- Transmission takes no time.
- A chip reset takes no time and does not take the links down. RAM is cleared; whether the
  real chip does that is not known.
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
