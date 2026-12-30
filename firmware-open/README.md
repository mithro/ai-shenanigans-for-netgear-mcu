# Open firmware for the GS105PE

Two things for the 8051 inside the switch chip (Realtek RTL8367N), written in C for
[SDCC](https://sdcc.sourceforge.net/):

- [hwtest/](hwtest/): small programs that measure how the chip behaves and print the result.
- [switch/](switch/): a minimal firmware with a serial console, link status, ARP and ping.

**Nothing here has run on a real switch.** It is only tested in the simulation, which is
partly guesswork. Try it on hardware only if you have a full copy of the flash and can write
it back with an external programmer. Writing one of these images removes Netgear's loader.

## Build

You need SDCC (tested with 4.5.0; CI uses Ubuntu's package), make and Python 3:

```sh
make -C firmware-open
```

The images are in `firmware-open/build/`. They start at flash address 0 and hold everything the
chip needs to start. All code fits in the shared window (code 0x0000-0x3fff); the banks hold only
markers for the tests.

## Hardware tests

`hwtest-all.bin` runs every test, `hwtest-NAME.bin` runs one. The output is text at 57600 baud, 8N1.

```sh
python3 tools/hwtest.py firmware-open/build/hwtest-all.bin                        # simulate
python3 tools/hwtest.py firmware-open/build/hwtest-all.bin --compare capture.txt  # compare
```

The tool needs Renode in the `PATH`, or its path in `RENODE`. `capture.txt` is what the same image
printed on a real switch. There is no such capture yet. To compare the clock too, put
the time in seconds before each line, for example with `ts -s '%.s'` from moreutils.

Lines are `test.key = value` (must match), `~` (measured, 5% tolerance) or `?` (information only).

| Test | Question | What the simulation answers |
|---|---|---|
| sfr | Special function registers after reset | **Guess**, except the standard 8051 ones, 96 and 97 |
| bankstack | Is SFR BB a stack? How deep? What does an empty one give? | A stack is inferred from Netgear's code. Unlimited depth, 8 bits and the value when empty are **guesses** |
| psbank | What does PSBANK 0 select? Which bits count? | 0 is bank 1 according to RTLPlayground. Ignoring bits 6 and 7, and `shared_end`, are **guesses** |
| regs | Switch registers after reset | **Guess**: almost all are 0 because they are not modelled |
| ids | Chip number (0x1300) and PHY numbers | **Guess**: chip number 0, placeholder PHY values |
| clock | Clock selection, timer speed, instruction speed | Timer speed is from Netgear's clock table. The selection at reset and `loops_in_10ms` are **guesses** |
| xdata | Which KB of XDATA are RAM? | **Guess**: all 64 |
| flash | JEDEC ID, status, size | **Guess**: a 2 MB Winbond W25Q16. Reading past the end gives ff, but real chips usually start again at 0 |
| mapflash | What does SFR 97 = 1 put in XDATA? | **Known gap**: nothing. RTLPlayground says that it shows the flash |

A difference in a guess means that the model must be corrected, not that the switch is faulty.

`clock.mark_0000` and `clock.mark_01f4` are 500 timer periods of 10 ms apart, so 5 seconds if the clock is
62.5 MHz. If the clock is something else the baud rate is wrong by the same factor, and the text may be unreadable.

### Safety

The programs do not contain a flash write or erase command, change no GPIO setting and
write no PHY register. They do not turn on the serial receiver. They do write:

- 0x130c, 0x1336 and SFRs 97, 8E, B9 and BA, with the values that Netgear's loader uses.
- ids: 0x13c2 (unlocks the chip number, as in Linux's `rtl8365mb.c`), then back to 0.
- xdata, mapflash: a few bytes of XDATA, then the old values. If something other than RAM is
  there, this could disturb it until the next power cycle.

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
- Port 7 is added to the flooding masks (0x0890, 0x0892), which Netgear's firmware does not do. It uses
  access rules and a table entry instead.
- Frames are sent without a CPU tag and with flags 0, because the checksums are made in software. Netgear's
  firmware always sends a tag and flags 7.

## Origin

The code was written for this repository from [docs/gs105pe-hardware.md](../docs/gs105pe-hardware.md)
and the public sources named there. It contains no code from Netgear, RTLPlayground or Linux.
The register numbers, values and their order were partly found by reading and running Netgear's firmware.
