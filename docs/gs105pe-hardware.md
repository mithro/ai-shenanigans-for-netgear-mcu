# GS105PE: what the firmware shows about the hardware

Sources: **F** = seen in Netgear's firmware, **D** = checked against a flash dump
of a real GS105Ev2 published in
[libc0607/Realtek_switch_hacking](https://github.com/libc0607/Realtek_switch_hacking),
**P** = public notes on related Realtek chips
([RTLPlayground](https://github.com/logicog/RTLPlayground), OpenWrt's
`rtl8367b.c`), **I** = inferred. Nothing here has been measured on a GS105PE yet.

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

## Flash layout (1 MB)

| Flash | Contents | Source |
|---|---|---|
| 0x00000-0x01001 | Loader, shared part | F, D |
| 0x01002-0x03fff | Runtime, shared part (code 0x1000-0x3ffd) | F, D |
| 0x04000-0x1bfff | Loader, banks 1 and 2 | F, D |
| 0x1c000- | Runtime, banks 3 and up | F, D |
| 0x1d000 | Copy of the update file's header, inside bank 3 | F, D |
| 0xfc000 | MAC address | D, P |
| 0xff000 | Settings, starting with `NG` | D |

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
| b3-b7 | Packet DMA | F, P |
| bb | Return bank, see below | F, I |
| 91, 93, 95, b9, ba, e8 | Used, meaning not known | F |

**BB behaves as a stack (I).** Calls between banks do `MOV BB,96`, switch bank,
call, then `MOV 96,BB`. These calls nest and nothing else saves BB. With a plain
register the loader returns into the wrong bank and restarts; with a stack every
firmware version boots. Its depth is unknown. Worth confirming on real hardware.

## Switch registers

Reached through SFRs a0-a7, 16 bits wide. The numbering matches OpenWrt's
`rtl8367b.c`. PHY registers are also readable at `0x2000 | phy << 5 | register` (F).

## Limits of the simulation

- No packets and no link: every port reads as down.
- Unmodelled registers read back whatever was last written, and start at zero.
  That includes the chip ID, and the PHY identification values are placeholders.
- Instruction timing is an average (15 MIPS at an assumed 125 MHz clock), not
  cycle accurate. The 5 ms system tick is derived from that clock.
- The L2 table has no lookup by MAC address.
- The loader is always V1.4.0.5, the only one Netgear published.
