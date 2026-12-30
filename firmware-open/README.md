# Open firmware for the GS105PE

Two things for the 8051 inside the switch chip (Realtek RTL8367N), written in C for
[SDCC](https://sdcc.sourceforge.net/):

- [hwtest/](hwtest/): small programs that measure how the chip behaves and print the result.
- [switch/](switch/): a minimal firmware with a serial console, link status, ARP and ping.

**Nothing here has run on a real switch.** It is only tested in the simulation, which is
partly guesswork. Try it on hardware only if you have a full copy of the flash and can write
it back with an external programmer. These images replace Netgear's loader.
See [making an image for a real switch](#making-an-image-for-a-real-switch).

## Build

You need SDCC (tested with 4.5.0 and the version in Ubuntu 24.04), make and Python 3:

```sh
make -C firmware-open
```

The images are in `firmware-open/build/`. They start at flash address 0 and hold everything the
chip needs to start. All code fits in the shared window (code 0x0000-0x3fff); the banks hold only
markers for the tests.

## Making an image for a real switch

Put the program into a copy of the switch's own flash:

```sh
python3 tools/mkopen.py --overlay my-dump.bin firmware-open/build/hwtest-all.ihx new-flash.bin
```

This changes only flash 0x0000-0x3fff and 6 bytes at each of 0x4000, 0x10000, 0x1c000 and 0x28000. The
rest stays, including the MAC address and the settings. Keep `my-dump.bin`: writing it back restores
the switch.

**Do not write the `.bin` files from the build directory, or an image made with `--size`, to a switch.**
Padded to the size of the flash they erase the MAC address and the settings.

## Hardware tests

`hwtest-all.bin` runs every test, `hwtest-NAME.bin` runs one. The output is text, 8N1, at
57445 baud if the clock is 62.5 MHz, so set the terminal to 57600. If the text is unreadable, the clock may be
different: try 115200 (125 MHz), 19200 (20.8 MHz), 92000 (100 MHz) and 184000 (200 MHz).

```sh
python3 tools/hwtest.py firmware-open/build/hwtest-all.bin                        # simulate
python3 tools/hwtest.py firmware-open/build/hwtest-all.bin --compare capture.txt  # compare
```

The tool needs Renode in the `PATH`, or its path in `RENODE`. `capture.txt` is what the same image
printed on a real switch. There is no such capture yet. For an overlay, give the tool the overlay image, so that
it simulates the same flash contents. The first line names the program and its build id, a checksum of the code. The tool refuses
a capture from another program or build. To compare the clock too, put
the time in seconds before each line, for example with `ts -s '%.s'` from moreutils.

Lines are `test.key = value` (must match), `~` (measured, 5% tolerance) or `?` (information only). `(timeout)` after
a value means that the chip did not finish in time. The last line has the number of timeouts.

| Test | Question | What the simulation answers |
|---|---|---|
| sfr | Special function registers after reset | **Guess**, except the standard 8051 ones, 96 and 97 |
| bankstack | Is SFR BB a stack? How deep? What does an empty one give? | A stack is inferred from Netgear's code. Unlimited depth, 8 bits and the value when empty are **guesses** |
| psbank | What does PSBANK 0 select? Which bits count? | 0 is bank 1 according to RTLPlayground. Ignoring bits 6 and 7, and `shared_end`, are **guesses** |
| regs | Switch registers after reset | **Guess**: almost all are 0 because they are not modelled |
| ids | Chip number (0x1300) and PHY numbers | **Guess**: chip number 0, placeholder PHY values |
| clock | Clock selection, timer speed, instruction speed | Timer speed is from Netgear's clock table. The selection at reset and `loops_in_1ms` are **guesses** |
| xdata | Which KB of XDATA are RAM? | **Guess**: all 64 |
| flash | JEDEC ID, status, size | **Guess**: a 2 MB Winbond W25Q16. Addresses past the end start again at 0, as on the usual chips |
| mapflash | What does SFR 97 = 1 put in XDATA? | **Known gap**: nothing. RTLPlayground says that it shows the flash |

A difference in a guess means that the model must be corrected, not that the switch is faulty.

`clock.mark_0000` and `clock.mark_01f4` are 500 timer periods of 10 ms apart, so 5 seconds if the clock is
62.5 MHz. If the clock is something else the baud rate is wrong by the same factor, and the text may be unreadable.

### Safety

The programs contain no command that writes or erases the flash, do not write the GPIO registers (SFRs 93 and
95, register 0x1350) or a PHY register, and leave the serial receiver off. `tests/hwtest.robot` checks this. They write:

| What | Which |
|---|---|
| All: 8051 | CPU, timer and serial SFRs (88-8E, 98, 99, C8, CA-CD), page register 92, PSBANK (96), SFR 97, B9, BA |
| All: switch registers | 0x130c = 0x1470 and 0x1336 = 0x0041, as Netgear's loader does |
| All: XDATA | Variables from address 0, and saved SFRs at 0x3f00-0x3f24 |
| bankstack | BB, up to 32 times without reading it back; PSBANK = 2 and 3 |
| psbank | PSBANK = 0-5, 3F, 40, 41, 80 and 82. The meaning of bits 6 and 7 is not known |
| ids | 0x13c2 = 0x0249 (unlocks the chip number, as in Linux's `rtl8365mb.c`), then 0. 0x1f02 and 0x1f00, to read PHY registers |
| flash | The flash controller, SFRs 80, 9A, 9D, 9E, A9-AB and B1, for commands 9F, 05 and 0B |
| mapflash | SFR 97 = 1, PSBANK = 2, XDATA 0x4000-0x4005 |
| xdata | One byte in each of the 64 KB of XDATA: 0x03f5, 0x07f5, ... 0xfff5. The old values are put back |

**The xdata test is the least safe one.** How much of XDATA is RAM is not known. If chip registers are mapped
there, it writes meaningless values to them for a moment. `hwtest-all.bin` runs it last. It is better to run
`hwtest-xdata.bin` separately, after all other results are saved, and to cycle the power afterwards.

## Minimal firmware

`gs105pe-open.bin` does the following:

- Forwards frames between the five ports.
- Prints link changes on the serial console, which has the commands `l` (links), `s` (status),
  `r ADDRESS` and `w ADDRESS VALUE` (switch registers, hexadecimal).
- Answers ARP and ping at 192.168.0.239, the default address of Netgear's firmware. There is no DHCP.
- Uses the MAC address at 0x1fc000 in the flash. Without one it uses 02:00:00:10:50:ee.

`w` changes any switch register at once, so it can do harm. The console's input pin is also the reset
button (GPIO 1). This firmware only receives on it and has no reset button function.

To try it in the simulation:

```sh
python3 tools/mkopen.py --size 0x200000 firmware-open/build/gs105pe-open.ihx flash.bin
renode -e '$flash=@flash.bin; include @renode/gs105pe.resc; showAnalyzer uart; start'
```

What may fail on hardware:

- Netgear's firmware also adjusts the PHYs, LEDs, power saving and VLANs. This one does not, so links
  may not come up.
- Port 7 is set to forwarding in the spanning tree register (0x0a00). Netgear's firmware leaves it at its reset
  value, which is not known.
- Port 7 is added to the flooding masks (0x0890, 0x0892), which Netgear's firmware does not do. It uses
  access rules and a table entry instead.
- Frames are sent without a CPU tag and with flags 0, because the checksums are made in software. Netgear's
  firmware always sends a tag and flags 7.

## Origin

The code was written for this repository and contains no code from Netgear, RTLPlayground or Linux.

**It is not a clean-room design with two separate teams.** The same author first disassembled parts of Netgear's loader
and logged the registers that Netgear's firmware writes, to learn facts: register numbers, values and their
order. Those facts are in [docs/gs105pe-hardware.md](../docs/gs105pe-hardware.md), and the code was then written
from them and from the public sources named there.

## What the tests cannot show

- The simulation does nothing for SFR 97 = 1, so the reading of mapped flash in `mapflash` is not tested.
- The chip model is never busy, so the timeouts are not tested.
- The model takes the flash settings (mode and dummy cycles) without checking them.
