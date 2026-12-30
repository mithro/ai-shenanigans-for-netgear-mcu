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
| florolf also reports that this ROM contains an RTOS and a complete command line interface for working with the chip. That fits v2, which adds commands to a console that is not in its image. | P, I |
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
0x4000-0x4FFF and flash code share addresses. Probably the common area, whose size
is set in FF35, always wins: the v3 slots that point at ROM 0x4000 and 0x4E77 are
never called by the firmware (I).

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
banks 0 and 1 end below 0xD000 in both images and the later ones do not. florolf
describes the same for the GS108v4: when code in a new region starts to run, the
chip copies a piece of flash to an internal buffer that software cannot see, and
runs it from there (P). The table also places the image in flash:

| | v2 | v3 | Source |
|---|---|---|---|
| Start of the image in flash | 0x10000 | 0x30000 | I |
| Later banks | flash 64 KB block = P1 | same | I |
| Factory data: `FACT`, MAC address (6 bytes), 4 bytes not known, serial number (20 bytes) | 0x02000 | 0x02000 | F |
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

The serial port is 9600 8N1 on pins 69 and 70 of the BCM53128 (P). florolf notes
that the speed seems to change to about 16000 baud when no port has a link (P);
the model does not do this. The image has
no code to set its speed, and never writes timer 1 or 2; the ROM must do that.

## Peripherals in XDATA

| Address | Use | Source |
|---|---|---|
| FF00 | SPI master control: bit 7 busy, bit 6 ready for a byte; 86 starts a transfer | F |
| FF01 | Written with 8 | F |
| FF02, FF03 | Number of bits to send after the command byte, number of bits to receive | F |
| FF04 | SPI data | F |
| FF12 | Interrupt status: the INT0 handler writes 1, the interrupt 11 handler tests and writes bit 2 | F |
| FF34-FF3F, FF60-FF6B | Memory layout and flash copy, see above | F, I |
| FF80 | Start and busy (bit 7) of a block engine: C0 checksum, A0 copy, 80 fill (the last two only in v3) | F |
| FF82, FF88 | Block engine: source address, length | F |
| FF8C-FF8F | Internet checksum: 32-bit start value; the result is in FF8E-FF8F and is inverted. The firmware inverts it to continue a sum, and IP checksums only come out right this way | F, I |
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

Two more were found while writing the model (F for the access, P for the meaning):

- Page 01 register 80: bit 4 is the reset button, 0 when pressed. Ten reads in a
  row, 200 ms apart, with the bit clear restore factory defaults (F). Linux does not list this register.
- Page 02 register 10: the lower 4 bits are the mirror destination port, as in Linux.

## Renode model

`renode/gs108e.resc` runs both firmware versions. `renode/BCM53128.cs` holds the
8051 side and the ROM stand-in, `renode/BCM53128_Switch.cs` the switch registers,
ports and address table. Build a flash image and start it:

```sh
python3 tools/mkflash_gs108e.py firmware/GS108Ev3/GS108Ev3_V2.06.24EN/GS108Ev3_V2.06.24EN.bin flash.bin
renode -e '$flash=@flash.bin; include @renode/gs108e.resc; cpu SkipUnknownRom true; showAnalyzer uart; start'
```

**The ROM is replaced by a stand-in written from the firmware's own behaviour.** No
ROM code was available or used. When the CPU reaches a ROM entry, a C# handler
does what the callers show it must do. An entry without a handler stops the CPU
and logs its address, its caller and the registers. The arguments stay in place,
and a machine reset starts the CPU again.

**The model assumes that user port 1 is chip port 0, and so on up to 8 and 7.** The
real map is in the ROM and is not known. If it is different, the port numbers seen
in the model, for example for a VLAN or a mirror port, do not fit a real switch.

What works with Netgear's firmware (`tests/gs108e.robot`):

| | GS108Ev3 V2.06.24EN | GS108Ev2 V1.00.12 |
|---|---|---|
| Banner on the serial port | yes | yes |
| Main loop, with timers driven by the firmware's tick | yes | yes; the loop itself is ROM entry CAB1, so it is part of the stand-in |
| DHCP, ARP, ping, NSDP discovery | yes | yes |
| Web page | yes | this version has no web server |
| Settings saved to flash and valid after a reset | yes | not tested |

**All of this needs `SkipUnknownRom`.** Without it both versions stop at 7A46 with
nothing printed. With it, 10 entries in v3 and 15 in v2 do nothing and log a
warning. One of them, B8B3, returns a status, and the stand-in reports success. So
the firmware's own switch setup runs, but what the ROM adds to it is missing, and
the absence of "Switch init failed!" proves nothing about B8B3.

### ROM entries in the stand-in

The meaning is always inferred (I), from the code that calls the entry.
Arguments follow the Keil C51 convention: R1-R7, then a stack in XDATA. A
"status" is 0 for success.

| Entry | Meaning | Evidence | Confidence |
|---|---|---|---|
| F5B5 | Read the chip revision | Unit and pointer to one byte. Callers compare it with 4 and test the top 4 bits. | High for the meaning. The value, 0, is a guess |
| C602, C731 | Read, write switch register | Unit, page, register, buffer, length. Pages and registers match Linux's b53. | High |
| FA71 | Set up the serial port | Called once with 9600 and the clock rate | High |
| B6BF | Add a periodic timer: function, argument, microseconds | 200000 for the reset button; a counter that removes itself after 2 hours | High |
| BFA6 | Remove a timer | Given the function of a timer added earlier; one timer removes itself this way | High |
| DE29 | Add a background task | Function and argument; the function handles queued packets, so it must be called again and again | Medium |
| E634 | One pass of background work | v3 calls it in an endless loop, and in the delay function | High |
| CAB1 | Endless main loop (v2) | `main` ends with a jump to it where v3 has its loop | High |
| E378 | Add a receive buffer | Four 1600-byte areas, once each | High |
| A138, D274 | Add, remove a receive handler | Function, priority, argument, flags. That a higher number goes first is a guess | High; order low |
| D47B | Send a packet, then call a function with the packet and a status | Four senders and the function, which frees the packet | High |
| E085, DEF7 | Write, read PHY register | Port, register, value or pointer. Registers match IEEE 802.3 and Linux's `brcmphy.h` | High |
| FA30, FC53 | Begin, end PHY access | No arguments; they always enclose PHY accesses. Nothing to do in the model | Medium |
| F6D6 | Read a port's link state | `main` polls all ports with it for up to 2.5 seconds | High |
| F186, F8F9 | User port to chip port, and back | Port numbers of 0-7; the result goes to register accesses. The web page shows the user port plus 1 | High for the meaning. **The map, one to one, is a guess** |
| F792, F9A0 | The same for port bitmaps | Used around VLAN and port group registers | Medium; same guess |
| F8A3, F677, F617, F349, F7EF | Port bitmap: clear, add, remove, test one port, test for any | Bitmap pointer, port; how the results are used | High |
| CF3C | Combine two port bitmaps: 0 copy, 1 OR | How callers use the result. Operation 2 is not known and stops the CPU | Medium |
| EAB5, F1F9 | memcpy, memset (v2) | v3 has its own versions in the same slots with the same arguments | High |
| D37B | Add a serial console command (v2) | A letter, and a function that returns help text, a title, or runs. Stored only: the console is in the ROM | High |
| 7A46, 96CA, FCE9 | **Effect unknown.** Chip setup | No arguments, no result used | None |
| FD8D, F4EF | **Effect unknown.** Timer module setup | The same; next to the timer entries in the jump table | None |
| E2C2, 80FF, F553 | **Effect unknown.** Packet module setup | The same; next to the packet entries | None |
| B8B3 | **Effect unknown.** Switch setup | A negative result prints "Switch init failed!" | None |
| C988 | **Effect unknown.** Last step of switch setup | No arguments, no result used | None |
| F84A, 701E, 704A, 62FE, 5B8D | **Effect unknown.** Console setup (v2) | Called in a row with the D37B calls | None |

Firmware calls 15 other entries that have no handler. BA99 is one: v2 reaches it
when asked for the port status over NSDP (tag 0C00), and stops. v3 answers the same
request with error 0F; why is not known. FCA5, the interrupt work, is
one: the stand-in fetches packets itself, so no packet interrupt is raised.
The model can raise interrupt 11 on request, and v3 then runs its handler up to FCA5.

Packets, as the firmware's code shows them (offsets in the structure):

| Offset | Field |
|---|---|
| 00 | Pointer to the frame, starting at the destination address |
| 03 | Length, without checksum (I) |
| 07 | Flags. 0200 is set together with the bitmap at 12, meaning not known |
| 0B | Port the frame came from |
| 11 | Bitmap of ports to send to; empty for normal traffic, so the switch must decide (I) |
| 12 | Second bitmap, meaning not known |

A receive handler returns 1 for a frame that is not for it and 2 for one it has used.

### What is not modelled

- VLAN membership, port states, mirroring and flood masks do not affect forwarding.
- The GS108Ev2 simulation stops when asked for port status over NSDP (tag 0C00): that needs ROM entry BA99.
- Every link is 1000 Mbit/s. Slot 346, which polls the PHYs, is called only by the ROM, so it never runs.
- Frames to the switch's own address go to every port. The firmware does not write its
  address to the address table; perhaps the ROM or the chip does.
- Frames reach the 8051 without a VLAN tag; the firmware accepts both.
- The serial console of v2, the login and the settings pages have not been tried.
- When the firmware restarts itself, for example after a factory reset, the rest of the model keeps its state.
- Nothing has been compared with a real switch.

### What no test checks

`tests/gs108e-model.robot` calls the ROM entries from small 8051 programs. It checks
that they do what the table above says, not that a real ROM does the same: the port
map, the handler order and the chip revision are tested as assumptions. No test covers:

- FA30 and FC53. They only count, and log a warning if they do not pair up.
- D37B. The console commands are stored and never run.
- EAB5 and F1F9 on their own. Only v2's normal operation uses them.
- C731 and C602 for registers that the firmware sets but the model gives no effect.
- The order in which timers and background tasks run within one pass.
- Address ageing, address table search, clearing the VLAN table and the reset button when pressed.
- A frame that arrives while 16 others are waiting for the 8051: it is dropped.
- The locks around state that other threads change.
- For the 10 (v3) or 15 (v2) skipped entries: that skipping them is harmless. The tests only
  show that the firmware prints "Switch init failed!" when B8B3 returns an error.

A ROM dump would replace the guesses. It needs a small program in the flash of a
real switch that runs from the common area, sets P1 to FF and reads 0x4000-0xFFFF
with MOVC; that MOVC follows P1 is inferred. florolf did this on a GS108v4 over
GPIO pins. Keep a full flash dump first and get approval. The ROM is Broadcom's
code and should not be added to this repository.
