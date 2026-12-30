# GS108Ev2 and GS108Ev3: what the firmware shows about the hardware

Images: GS108Ev2 V1.00.12 and GS108Ev3 V2.06.24EN.

Sources: **F** = seen in Netgear's firmware, **P** = public
([florolf's article](https://blog.n621.de/2019/04/vlans-on-the-netgear-gs108-switch/)
on the GS108v4, Linux `drivers/net/dsa/b53`), **I** = inferred. Nothing here has
been measured on a switch. Unless a line says otherwise, addresses are for v2.

`tools/gs108e_map.py` produces the counts below:
`python3 tools/gs108e_map.py IMAGE --rom --sfr --xdata`

## The mask ROM is required

**The update files are not complete programs. Both call a ROM inside the
BCM53128, and neither gets through the first function called by `main` without it.**

| Evidence | Source |
|---|---|
| Keil's bank switch has one entry that sets the bank register to 0xFF. No 64 KB block in the files matches that bank: 127 of its target addresses lie above the v3 common area, and at most 6 of them follow a RET or jump in any one block. For the real banks with more than one target 87-100% do. | F |
| v2 has 135 entry points in that bank, v3 has 129, and all 129 are also in v2. The files were released ten years apart. | F |
| The first 0x320 bytes of a GS108v4 flash dump, printed in florolf's article, show the same table at the same place. It covers 59 of these entries. 58 match v2 and 56 match v3; the others are slots where one firmware points to its own routine instead. | F, P |
| florolf reports that the GS108v4 firmware calls a ROM extensively, and dumped it from a real chip. The article does not publish the contents. | P |
| Run in Renode with a throwaway model (not in this repository) that has no ROM, both images fetch from ROM address 0xF5B5: v2 after 8,087 instructions, v3 after 12,214. The call is at 0x25A4 in v2, inside the first function `main` calls. | Own test, cannot be repeated from this repository |

How far each part depends on it:

| Verdict | What |
|---|---|
| Needs the ROM | Clock detection, serial port setup, every switch register access, sending packets, the INT0 and interrupt 11 handlers, the main loop. Starting from the vectors, every jump table slot and every cross-bank stub, the code has 526 call sites for 61 entries in v2, and 432 for 52 in v3. |
| Stays in the image | Startup and variable initialisation, the Keil library, the timer 0 interrupt, printing a character, the SPI flash commands, the checksum engine. |
| Not determined | Calls through function pointers, which the tool does not follow, so there may be more calls. Some stubs may be unused, so there may also be fewer. Whether the ROM's other entries (74 in v2, 77 in v3) are used only by the ROM itself. Whether anything reads ROM as data: no such read was found. |

## ROM jump table

From 0x106 there is a table of 6-byte slots, `MOV DPTR,#target; LJMP switch`:
183 slots in v2 (to 0x54F), 168 in v3 (to 0x4F5). Some slots lead to the ROM, the
rest to Netgear's code. ROM routines probably call each other through the same
table, so a firmware can replace one by changing its slot (I). v3 does this for
0x166 and 0x16C. Slots from 0x472 on moved between v2 and v3.

The most used entries. The addresses are F; the purposes are I, from the arguments:

| Slot | ROM | Call sites v2 / v3 | Purpose |
|---|---|---|---|
| 2e0 | c731 | 89 / 94 | Write switch register: R7 unit, R5 page, R3 register, then buffer and length |
| 2da | c602 | 70 / 71 | Read switch register, same arguments |
| 166 | eab5 | 124 / replaced | memcpy |
| 16c | f1f9 | 37 / replaced | memset |
| 388 | e085 | 25 / 35 | Write PHY register |
| 358 | fa71 | 1 / 1 | Set up the serial port, called with 9600 and the clock rate |
| 226 | d47b | 4 / 4 | Send a packet |
| 322 | fca5 | 2 / 2 | Interrupt work, called by both INT0 and interrupt 11 |
| 1d2 | b6bf | 7 / 12 | Register a callback |
| 1c6 | e634 | 2 / 3 | One pass of background work; v3 calls it in an endless loop |
| 4c0 | cab1 | 1 / none | Main loop; v2 jumps here at the end of `main` and does not return |
| 2ce | f5b5 | 4 / 4 | First ROM call. Fills a buffer; the caller tests the top 4 bits of the first byte |

## Code memory

| Range | Contents | Source |
|---|---|---|
| 0x0000-0x3FFF (v2), 0x0000-0x4FFF (v3) | Common area, repeated in every 64 KB block apart from the header | F |
| from there to 0xFFFF | Bank chosen by **P1 (SFR 90)** | F |
| 0x4000-0xFFFF with P1 = FF | ROM. The lowest entry is exactly 0x4000 | F, I |

The common area has to stay visible with P1 = FF, because ROM routines return to
the bank switch code at 0x13xx (I). In v3 this means that ROM code at
0x4000-0x4FFF and flash code share addresses. How the chip separates them is not known.

| | P1 value for each 64 KB block of the file, in order |
|---|---|
| v2 | 0, 1, 3, 4 |
| v3 | 0, 1, 5, 6, 7, 8, 9, A, B, C, D |

This was checked by counting how many call targets land straight after a RET or
jump: for example 40 of 43 for v2 bank 1, with 0 in every other block, and 99 of
100 for v3 bank B. v3 banks 8, 9 and A hold web pages and have one routine each,
which is nearly the same code in all three. Its addresses (F981, E6CD, FF5A) hold that
routine only in blocks 5, 6 and 7, which settles their order.

Calls between banks go through Keil's standard `L51_BANK` code. The stub loads
DPTR with the target and jumps to a switch entry. That pushes the caller's bank
entry (kept in IRAM 1F) and the target, sets P1 and executes RET. The return
address is on the normal stack, so unlike the GS105PE no special hardware is needed.

**IRAM 22/23 is not a bank register or an SFR.** It is Keil's pointer to the stack
in XDATA (`?C_XBP`), which starts at 0xA000 in v2 and 0xB000 in v3. The library
routine at 0x0D24 (v2) adjusts it with interrupts disabled.

### Code is copied to RAM (I)

The first function in `main` writes these XDATA registers (F):

| Register | v2 | v3 | Likely meaning (I) |
|---|---|---|---|
| FF61-FF63 | 02 40 00 | 04 50 00 | Flash source address |
| FF64-FF66 | 00 D0 00 | 00 D0 00 | Destination |
| FF67-FF69 | 00 90 00 | 00 80 00 | Length |
| FF6A-FF6B | 1F FF | 1F FF | Not known |
| FF60 | 80, then wait for bit 7 to clear | same | Start and busy |
| FF35 | 10 | 14 | Common area in KB (16, 20) |
| FF36 | 04 | 04 | Not known |
| FF38 | 34 | 34 | Start of the second copied bank in KB (52 = 0xD000) |
| FF3F | 58 | 54 | End of the copied code in KB (88 = 0xD000 + 0x9000, 84 = 0xD000 + 0x8000) |
| FF34 | A2 | A2 | Not known |

This reads as: the common area and bank 0 are already in RAM, the firmware copies
bank 1 behind them, and later banks run from flash through a cache. It fits that
banks 0 and 1 end below 0xD000 in both images and the later ones do not. It also
places the image in flash:

| | v2 | v3 | Source |
|---|---|---|---|
| Start of the image in flash | 0x10000 | 0x30000 | I |
| Later banks | flash 64 KB block = P1 | same | I |
| Factory data, marked `FACT` | 0x02000 | 0x02000 | I |
| Below the image | A loader that Netgear does not publish. A command named `go loader` exists | same | F, I |

A flash dump from a switch would confirm or refute this table.

## Update file header

The header occupies the gaps between interrupt vectors, 0x06-0x5A.

| Offset | v2 | v3 | Meaning | Source |
|---|---|---|---|---|
| 0x00, 0x03, 0x0B | LJMP | LJMP | Reset, INT0 and timer 0 vectors | F |
| 0x06 | 01 00 5E | 01 00 5E | Not known; 0x5E is where the header ends | F |
| 0x0E | `UMHD` | `UMHD` | Magic | F |
| 0x12 | `00040000` | `000B0000` | File length in hexadecimal text; matches both files | F |
| 0x1A | `00008068` | `00009C6B` | Probably a checksum in hexadecimal text | I |
| 0x22 | `GS108Ev2` | `GS108Ev3` | Model | F |
| 0x42 | 01 00 0C | 02 06 18 | Version, one binary byte per part: 1.0.12, 2.6.24 | F |
| 0x5B | LJMP 3C6B | LJMP 4CAD | Vector for interrupt 11 | F |

The other blocks carry an unfilled copy: no length, `0000` as the
checksum, version 2.0.0 and the model `GS108PEv2` or `GS108PEv3`.

**The checksum formula was not found.** 8-bit and 16-bit sums, one's complement
sums and seven common CRC-16 polynomials were tried over many ranges, with the
length, checksum, name and version fields filled, blank or zero. None matches both
files. No code that checks `UMHD` was found in the images, so the loader probably does it.

## Special function registers

| SFR | Use | Source |
|---|---|---|
| 90 (P1) | Code bank | F |
| 88, 89, 8A, 8C | Timer 0, mode 1, reloaded by software: the system tick, probably 1 ms (I) | F |
| 98, 99 | Serial port, standard 8051. Printing honours XON/XOFF | F |
| A8 | Interrupt enable | F |
| B9 | Bit 1 is set once after serial setup; perhaps enables interrupt 11 (I) | F |
| 80 (P0) | Bit 1 is cleared in one place, meaning not known | F |

The serial port is 9600 8N1 on pins 69 and 70 of the BCM53128 (P). The image has
no code to set its speed, and never writes timer 1 or 2; the ROM must do that.

## Peripherals in XDATA

| Address | Use | Source |
|---|---|---|
| FF00 | SPI master control: bit 7 busy, bit 6 ready for a byte; 86 starts a transfer | F |
| FF01 | Written with 8 | F |
| FF02, FF03 | Number of bits to send, number of bits to receive | F |
| FF04 | SPI data | F |
| FF12 | Interrupt status: the INT0 handler writes 1, the interrupt 11 handler tests and writes bit 2 | F |
| FF34-FF3F, FF60-FF6B | Memory layout and flash copy, see above | F, I |
| FF80 | Block engine: start (C0 checksum, A0 copy, 80 fill; the last two only in v3) and busy (bit 7) | F |
| FF82, FF88, FF8C, FF8E | Block engine: source address, length, initial sum, 16-bit result. Used for checksums | F, I |
| FF85 | Block engine: destination. v3 uses it for memcpy and memset | F, I |
| FF87 | Block engine: fill value for memset (v3) | F |

SPI flash commands used: 02, 03, 05, 06 and 20, all standard. Most XDATA variables
are at about 0x7800-0x86FF in v2 and 0x8800-0xACFF in v3, with some below 0x4000;
the firmware does not show how large the RAM is.

## Switch registers and packets

Netgear's code never touches switch registers directly. It passes a page and
register number to the ROM. These agree with Linux's `b53_regs.h`: page 05
registers 80, 81 and 83 (VLAN table access, index, entry), page 34 (802.1Q
control), page 00 registers 34 and 36 (multicast flooding) and 79 (software
reset), page 05 registers 00, 02 and 08 (address table). How the ROM reaches the
registers cannot be seen from the image. The same goes for packets: Netgear's IP
code hands buffers to ROM D47B, and the packet hardware is hidden behind it.

## What a Renode model needs

`Mcs51.cs` runs the start of both images unchanged. A chip model would add: P1
banking, the XDATA registers above, SPI flash behind FF00-FF04, and interrupt 11
at 0x5B, which `Mcs51.cs` does not have. Without the ROM it stops after about
10,000 instructions with nothing printed, so no model has been added yet.

**Option 1: read the ROM from a switch.** It needs a small program in the SPI
flash that runs from the common area, sets P1 to FF, reads 0x4000-0xFFFF with MOVC
and sends the bytes out of the serial port. That MOVC follows P1 is inferred.
florolf did this on a GS108v4, sending the data over GPIO pins. It means
rewriting the flash of a real switch, so keep a full dump first and get approval.
The same dump would settle the flash layout. The ROM is Broadcom's code and should not be
added to this repository.

**Option 2: write a stand-in.** It would have to provide, at the same addresses:

1. 0xF5B5, 0xFA71 and 0x7A46 plus register reads, to get through the first function.
2. The other calls in `main`: 0xFD8D, 0xF4EF, 0xE2C2, 0x80FF, 0xF553 and 0xE378.
3. Register and PHY access: 0xC602, 0xC731, 0xE085, with a register model behind them.
4. memcpy, memset and string routines, and callback registration (0xB6BF).
5. A main loop that runs the callbacks (0xCAB1 for v2, 0xE634 for v3), the
   interrupt work (0xFCA5), and packets in and out.

Following direct calls from `main` reaches 33 entries in v2 and 24 in v3. This
would run Netgear's code, but behaviour that depends on the ROM would be a guess.
