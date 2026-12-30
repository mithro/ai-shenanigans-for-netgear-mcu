# Wiring a Raspberry Pi to the GS105PE and GS108E

**This is a plan. Nothing here has been wired, powered or measured.** It covers
the GS105PE (Realtek RTL8367N) and the GS108Ev2/GS108Ev3 (Broadcom BCM53128).

Every fact is marked:

- **[F]** seen in firmware, with bank:address. Loader = V1.4.0.5, runtime = V1.6.0.17.
- **[P]** public source, listed under [Sources](#sources).
- **[I]** inferred.
- **[M]** to be measured on the board.

Resistor values, the 5 V limit for capacitors and the 60 V relay rating are engineering
judgement [I], also where they are not marked.

**OWNER** marks a step that needs the owner's explicit yes: any power change, every flash
read or write, any soldering, holding or pulsing reset, and any signal sent into the switch.

**Discharged** means: PoE and input capacitors below 5 V **and** the 3.3 V rail below about 0.3 V.

## Read this first

1. **Never join the GS105PE's ground to the Pi.** It is powered only by PoE and its ground may sit
   tens of volts from the Pi's. Always use isolators, whatever the
   [isolation check](#48-v-and-grounding) shows.
2. **GS105PE pin 54 has three jobs: serial input, reset button, and PoE type input.**
   A Pi that is off or booting can hold it low, which the firmware reads as a long
   button press: **settings erased and switch restarted**. Connect the switch's serial
   output only, until transmit is really needed.
3. **Never drive a pin on an unpowered board.** The RTL8367N allows at most its own
   I/O supply + 0.3 V on an input [P: R p.44], so with the board off, 3.3 V is too much. The same
   applies to the Pi: nothing may drive its pins while it is off.
4. **Pi GPIO is 3.3 V only and not 5 V tolerant** [P: Pi].
5. **Which chip is fitted is not known yet.** All RTL8367N pin numbers here are from the
   **RTL8367N-VB** (QFN-88) datasheet. They are not confirmed for a plain RTL8367N or an
   RTL8367B, and must not be used for the RTL8367S or RTL8370N. Netgear ships two loaders, one of
   them "-VB", and warns that the wrong one makes the switch inoperable
   [P: V1.5.0.4 release notes]. Read the chip marking first. [M]

## 48 V and grounding

- The GS105PE cannot use a power adapter [P: FAQ]. Port 5 takes power in, ports 1 and 2
  pass it on; below 45 V DC on port 5 the pass-through is off [P: IG]. PoE is nominally
  48 V DC [P: TI].
- A powered device with no other external connections may use a **non-isolated**
  converter [P: TI p.1]. The GS105PE may be one [I]. Adding a Pi adds exactly such a
  connection, and may put PoE voltage across the Pi, its monitor and its Ethernet shield.

**What does not prove isolation:** a high resistance, or 0 V to earth. The PoE controller's series
MOSFET is off without power, and its body diode conducts one way only (example: TPS23750 [P: PD p.17]).
A floating injector can read 0 V to earth on a non-isolated board.

Isolation check. PoE+ and PoE- are the two conductors after the bridge rectifier.

1. Unplug everything. Measure each large capacitor and the 3.3 V rail; if not discharged, use a 1 kΩ, 5 W
   resistor with insulated clips, never a short circuit. Measure again.
2. Measure resistance **and** diode mode, in **both polarities**, from board ground to PoE+ and PoE-, and
   from the 3.3 V rail to PoE+ and PoE-. Any conduction means not isolated.
3. Find the barrier by eye: a transformer with separate windings, isolated feedback (optocoupler), and a
   continuous copper gap. Trace every PoE controller signal, such as T2P, that crosses it.
4. **OWNER** Live test, battery-powered meter on DC volts, nothing else connected. Fit every clip with the board
   unplugged and discharged; then power on, read, power off and discharge before moving a clip:
   - meter alone, PoE+ to PoE-: must read 44 to 57 V, or the test proves nothing
   - meter **and** 100 kΩ (0.25 W, 100 V) together, board ground to PoE+
   - the same, board ground to PoE-

   This is the only exception to the "keep clips away" rule below. **Never let a clip bridge PoE+ and PoE-.**

The board counts as isolated only if steps 2 and 3 agree **and both** readings to board ground are below
about 2 V [I]. If either is higher, or anything is unclear, it is not isolated. The isolators stay in either case.

Rules while working:

- **Never hold a probe on a chip pin with power on.** The pins are 0.40 mm apart, and pin 53, next to pin 54, is a
  1.1 V supply [P: R]: one slip can destroy the board. Use a test pad, or a wire attached while the board is unplugged.
- Ethernet between the Pi and switch is transformer coupled. Use unshielded cable, so that
  the shield does not join the grounds.
- Keep probes and clips away from the PoE section, the jacks' centre taps and ports 1, 2 and 5.
  Before touching a board, unplug it and check that it is discharged.
- An earthed scope or bench supply also joins grounds. Use battery-powered or isolated equipment.
- Never open or switch the mains side of an adapter or injector.
- The GS108Ev3 comes with a power adapter [P: IG8]. Voltage, polarity and isolation: [M]. Use the
  isolated harness here too. If the owner ever agrees to join grounds: both sides unpowered, ground
  connected first and removed last. Double-insulated adapters float at AC, so measure AC volts first.

## Isolated harness

One design serves both switches. The **RAIL lead takes 3.3 V from the switch** to run the switch side of the
isolators. With the switch off, the harness therefore cannot drive it. **Never connect the Pi's 3.3 V or a bench
supply to a RAIL lead that is attached to a switch** (method C is the one, last-resort exception).

```
Pi 3.3 V -> [side 1 | isolator | side 2] <- RAIL lead <- switch's 3.3 V rail
                                 EN2: 10 kΩ to SWITCH GROUND, toggle to RAIL
```

| Group, one keyed connector each | Switch-side leads | Parts | Toggle |
|---|---|---|---|
| RESET | GROUND, reset, button | Toggle across the reset optocoupler; one optocoupler each | RESET: on = held low |
| SERIAL | RAIL, GROUND, TX, RX | ISO7741 | TX |
| FLASH | The clip: VCC as RAIL, GROUND, CS, CLK, DI, DO | ISO7741 | FLASH |
| CONTROL | RAIL, GROUND, MDC, MDIO; or RAIL, GROUND and the four SPI lines | ISO7741, plus ISO1640 for MDIO | CONTROL |

Build and test in stages: RESET and serial receive; FLASH; TX; CONTROL only for its own step. Plug in only the
group in use. A meter shows whether the switch is on.

| Line | Pi off, switch on | Switch off, Pi on |
|---|---|---|
| Into the switch, through ISO7741 | Toggle off: released. On: high | No supply, cannot drive |
| Out of the switch, through ISO7741 | No supply, cannot drive | Pi sees high |
| MDIO, through ISO1640 | Released | Released |
| Reset, button | Released, unless the RESET toggle is on | Released |

- **ISO7741, not the F version:** three channels from the Pi, one back. EN2 (switch side) has the 10 kΩ pull-down,
  because an open enable pin counts as **on** [P: ISO p.5, p.29]. Tie EN1 to the Pi's 3.3 V. Tie unused inputs to
  their own side's supply.
- **Isolation:** at least 3 kV RMS for every part [I], and a clear gap of 5 mm or more [I] between the sides of each
  breakout board: no copper, wire or shared ground across it.
- **0.1 µF** on both supplies of every isolator, close to the pins [P: ISO p.34].
- **Serial pull-ups, 4.7 kΩ, fitted on the harness:** Pi TX to side 1 supply, so that the line idles high with the Pi's
  TX lead unplugged; switch TX to RAIL. **GS108E: leave out the one on pin 69** until it is proven to be a serial output.
- **Series resistors:** 1 kΩ into the switch's serial input, so that it cannot fight the button or T2P; 1 kΩ at the Pi for
  each line it receives; 33-100 Ω in flash and control lines.
- **MDC** only ever goes to the switch, so it uses the ISO7741 channel of SPI SCK, chosen by a jumper on the Pi side,
  with 4.7 kΩ to side 1 supply. With CONTROL off it puts no resistor on GS105PE pin 81, which is also the EN_EEE
  strap: a 4.7 kΩ pull-up against a 4.7 kΩ strap to ground would give an undefined level.
- **MDIO:** ISO1640 side 1 to the Pi through 100 Ω, side 2 to the switch, 4.7 kΩ to each side's supply; pull up its unused
  channel too. It releases its lines when either supply is missing [P: ISO2 p.34]. Its low level on side 1 can be
  0.71 V [P: ISO2 p.14], close to the Pi's 0.8 V limit: **test it on the bench first.**
- **MDIO speed:** MDIO rises slowly through its pull-up while MDC is driven hard, so the clock can overtake the data. Linux's
  bit-bang drivers wait only 10 to 250 ns and may fail or turn a read into a write [I]. Start with a userspace
  program at 50 kHz or less, and check both lines on a scope before attaching the switch. 2.2 kΩ on MDIO also helps.
- **Optocouplers:** SFH617A-4, 5.3 kV [P: OC p.1], transistor side on the switch, 330 Ω from the GPIO to the LED (about
  6 mA). Check that each holds 820 Ω to 3.3 V (about 4 mA) below 0.4 V.
- **Rail current:** 30 mA for everything at once has no margin; one group needs about 10-15 mA [I, from P: ISO p.16].
  Check the spare current: regulator rating minus measured load, or fit 100 Ω (0.25 W) from rail to ground before
  power-on (33 mA) and see less than 50 mV droop [I]. **If the rail cannot supply it, stop and redesign.**
- The switch side is at PoE potential. Insulate it, and use insulated toggles rated for 100 V.

## GS105PE (Realtek RTL8367N)

### Pins (RTL8367N-VB, QFN-88)

| Pin | Name | Use | Source |
|---|---|---|---|
| 54 | GPIO01 / UART_RX | Serial into the switch, button, PoE type | P: R p.13-14; F below |
| 55 | GPIO02 / UART_TX | Serial out of the switch | P: R p.13 |
| 56, 57, 58, 59 | SPIF_CLK, D0, D1, CS | SPI flash | P: R p.13 |
| 63 | DVDDIO | 3.3 V I/O supply for LED, SMI, nRESET | P: R p.15, p.44 |
| 68 | EN_SPIF / P3LED0 | Strap | P: R p.12 |
| 69 | DIS_8051 | Strap | P: R p.12 |
| 70 | DISAUTOLOAD / P2LED0 | Strap | P: R p.12 |
| 75 | SMI_SEL / P0LED0 | Strap: high = Realtek SMI, low = MDIO | P: R p.13 |
| 80 | nRESET | Active low, internal pull-up, low for at least 10 ms | P: R p.14, p.50 |
| 81, 82 | SCK/MDC, SDA/MDIO | Management bus; 81 is also the EN_EEE strap | P: R p.13 |

Header or test pads for any of these: [M].

### Serial console

8 data bits, no parity, 1 stop bit, 3.3 V expected [I], idle level [M].

**The firmware aims for 57600 baud, but the calculated rate is about 59200.**

- Loader 1:47fd sets T2CON (C8) = 34: timer 2 clocks both directions. SCON (98) = 50. [F]
- Bits 4-6 of register 0x1336 choose the clock (1:4808-486c) [F]. Realtek's header calls
  this field DW8051_RATE [P: H].
- Reload CB:CA = 65536 - clock / 1843200 (1:4878-48b8). 1843200 is 57600 x 32, and the
  division rounds down (S:06c3). [F]

Running the loader's own bytes in a small 8051 interpreter gives:

| Field | Clock | Reload | Actual baud | Against 57600 |
|---|---|---|---|---|
| 0 | 200 MHz | FF94 | 57870 | +0.5% |
| 1 | 125 MHz | FFBD | 58302 | +1.2% |
| 2 | 100 MHz | FFCA | 57870 | +0.5% |
| **4** | **62.5 MHz** | **FFDF** | **59186** | **+2.7%** |
| 5, others | 20.8 MHz | FFF5 | 59091 | +2.6% |

**Field 4 is the one used.** The loader writes 0x0041 to 0x1336 (call at 1:4a7e, write at
2:4949) before serial set-up at 1:4aaa. The runtime also selects 4 (3:6147, 4:e218) and then
repeats the serial set-up (4:e2c8). The "-VB" loader does the same (1:4e2a, 1:4c0f). [F]
The baud rates assume that the chip's clocks match the firmware's constants and that timer 2
divides by 32 as on a standard 8052. [I]

- Try 57600 first, then 59200 (custom rate). A 2.7% error should work but uses about half the margin. [I]
- **Do not use 56000**: 5.7% off. That figure comes from a GS308E v4 with an RTL8370N [P: OW1],
  a different chip.
- Confirm by measuring one bit: 16.9 µs at 59186, 17.4 µs at 57600. [M]

At start the loader offers `v` for a flash viewer and ESC for download mode (1:cbe0). The viewer
can read flash (`r <addr> <len>`), and **also erase it (`e`, `ev`)** (1:61ec). [F]

### Reset button

**The conflict is real.** Public notes for the similar GS105Ev2 say the button pulls pin 54 low
[P: G]. The GS105PE firmware agrees, and adds a third use:

- Loader 1:4ab3-4ac1 enables GPIO 1 (0x1350 = 0x0002), makes it an input (SFR 93 bit 1 = 0),
  reads it (SFR 95 bit 1) and saves it in 0x13a5. [F]
- Runtime 5:49f3 reads 0x13a5 and prints it as `LLDP read T2P value`. T2P looks like the PoE
  controller's "Type 2 (802.3at) source" signal. [F, meaning I]
- Runtime 4:6341 later reads GPIO 1 repeatedly. After 100 ticks from start, 20 ticks low calls
  the settings reset (8:ad98) and then a chip reset (9:6b82, 0x1322 = 1). [F]
  A tick is 100 ms (S:2ecf, assuming the 5 ms timer), so: **from about 10 s after start,
  about 2 s low erases the settings and restarts.** [I]

All 10 published runtimes contain this button routine at the same place. [F]

Consequences:

- Ordinary typing cannot trigger it, as serial idles high. A held-low line can: Pi off, Pi booting
  (GPIO14 defaults to pull-down [P: B p.79]), a serial break, or a floating isolator input.
- A Pi holding the line high at power-on can change the PoE type the switch detects, and
  so how much power it offers on ports 1 and 2. [I]
- Keep the harness's TX switch off by default. Turn it on only after start, and off before the Pi
  shuts down. To catch the loader's prompt it must be on earlier: then leave ports 1 and 2 empty.
- The loader expects key presses after GPIO 1 is enabled, so both uses seem to work together. [I]
- How the button, the PoE signal and pin 54 are joined on the board: [M].

### Straps

Read at power-on or reset; each uses a 4.7 kΩ resistor [P: R p.12-13].

| DISAUTOLOAD | DIS_8051 | EN_SPIF | Result |
|---|---|---|---|
| 0 | 0 | 1 | 8051 runs from SPI flash: **expected on the GS105PE** [I] |
| 0 | 0 | 0 | 8051 runs from EEPROM |
| 0 | 1 | 0 | EEPROM sets registers, no 8051 |
| 1 | any | any | Nothing is loaded |

- Two of these pins also drive LEDs, so moving a strap changes the LED polarity too.
- A Linux host should control the chip with the 8051 disabled: pin 69 high at reset.
  **OWNER**: this moves a resistor. Do it only after the flash is backed up.
- Do not drive straps directly from the Pi. Fit a resistor and jumper.

### Management bus and Linux

- Pins 81/82 carry Realtek SMI (device address 4 [P: R p.35]) or MDIO, chosen by SMI_SEL.
  Strap position: [M].
- Linux `realtek-smi` drives this bus from two GPIOs [P: L1]; `realtek-mdio` is the MDIO version.
- **The RTL8367N is not supported by mainline Linux.**
  - `rtl8365mb` accepts only RTL8365MB-VC, RTL8367S, RTL8367SB and RTL8367RB-VB. It compares chip ID
    and version, and stops with "unrecognized switch" otherwise [P: L2]. The device tree document
    does not list the RTL8367N either [P: L3].
  - `rtl8366rb` is for an older chip family [P: L3]. Do not use it.
  - Support means adding a chip entry with the measured ID (registers 0x1300, 0x1301). [M]
- **No obvious CPU port.** The datasheet describes five ports with built-in PHYs and no MII pins
  [P: R p.8-9]. A Pi would have to use an ordinary port as the CPU port, which this driver may
  not handle. [I]
- Reading the ID is not purely a read: the driver first writes 0x0249 to 0x13c2 [P: L2].
- With the 8051 running, two masters change the same registers. Expect conflicts. [I]

## GS108Ev2 and GS108Ev3 (Broadcom BCM53128)

Both firmwares name the 53128 in their PHY driver text [F]. Pin numbers are from the BCM53128
datasheet (256-pin eLQFP). Check the marking, which may be under a heat sink. Chip versions
differ between Netgear boards: newer "GS108v4" units use an RTL8370N instead [P: N].

### Pins

| Pin | Name | Use | Source |
|---|---|---|---|
| 17 | RESET | Active low | P: C p.125, p.140 |
| 18 | CPU_EEPROM_SEL | Strap: high = SPI slave, low = EEPROM | P: C p.129, p.140 |
| 9 | HW_FWDG_EN | Strap: low = no forwarding at power-on | P: C p.129 |
| 47 | EN_8051_TxRx | Strap: 8051 may send and receive packets | P: C p.132 |
| 61, 62 | MDIO, MDC | Management bus | P: C p.128, p.140 |
| 64, 65, 66, 67 | FSO, FCSB, FSCLK, FSI | SPI flash (chip is master) | P: C p.136, p.140 |
| 160, 161, 163, 164 | SS, MISO, SCK, MOSI | SPI control (chip is slave) | P: C p.135, p.140 |
| 69, 70 | "NC" or TX, RX | Serial, see below | conflict |

I/O supply OVDD2 is 3.3 V [P: C p.136]. Input high is at least 2.0 V, low at most 0.8 V [P: C p.297].

**The flash bus and the control bus are separate pins.** `gs105pe.md` says they are shared; the
datasheet does not support that for this chip.

### Serial console

- Florolf reports pins **69 = TX, 70 = RX**, 9600 8N1, changing to about 16000 baud when no port
  has link [P: N]. This was a GS108v4, with pins taken from a reference design.
- **The datasheet marks 69 and 70 as NC, "do not connect"** [P: C p.137, p.140].
- So: listen only at first. Look for activity with a high-impedance probe, then measure
  level and baud. [M] Leave a port linked, as the rate may depend on it.
- Both images call the chip's ROM to set up the serial port **with 9600** [F, see [gs108e-hardware.md](gs108e-hardware.md)]. The
  ROM is not in the update files, so the real rate is still [M].

### Reset

- Pull pin 17 low through the harness's optocoupler or reset switch for **at least 100 ms**. The datasheet disagrees with
  itself: 1 ms (p.75) or 80 ms minimum (p.299).
- Factory-reset button: position, chip pin and hold time are unknown. [M]

### Straps, management bus and Linux

- SPI: idle-high clock, data sampled on the rising edge [P: C p.96], which is **SPI mode 3**.
  Maximum clock is 25 MHz (p.96) or 2 MHz (p.135): stay at or below 1 MHz.
- MDIO reaches all registers through pseudo-PHY address 30 [P: C p.117]. Both SPI and MDIO need
  CPU_EEPROM_SEL high [P: C p.129]. It has an internal pull-up; check the board. [M]
- **Supported by mainline Linux:** `b53` has a BCM53128 entry, and both `b53_spi` and `b53_mdio` list
  `brcm,bcm53128` [P: L4]. Raspberry Pi's 6.12 Pi 4 configuration does not enable B53 or the
  Realtek drivers, so modules must be built [P: L5].
- A similar GS108v3 (BCM53118) was read over SPI after removing the resistor on pin 18 and the
  EEPROM; its author had not got a normal network port bound to it [P: S]. Treat that as proof of
  register access, not of a working DSA set-up.
- Broadcom tags work only on ports 5, 7 and 8 [P: L4]. Port 8 is the chip's external MII, probably
  not wired [I]. Port 7, if it is a jack, could go to the Pi's Ethernet with a cable. [I]
- Set HW_FWDG_EN low (**OWNER**, board change) if ports must not forward before Linux is ready.

## Reading and writing the SPI flash

GS105PE: 1 MB or 2 MB, not known which [M]. The firmware uses 0x1fc000 for its MAC address and
0x1ff000 for settings [F], but a GS105Ev2 uses the same addresses with a 1 MB part, where the data
ends up at 0xfc000 and 0xff000. Read the whole part. See [gs105pe-hardware.md](gs105pe-hardware.md). The GS108Ev3 image is 704 KB,
and probably starts at flash 0x30000, so expect at least 1 MB there. The GS108Ev2 image is 256 KB and probably starts
at 0x10000, so expect at least 512 KB [I, from [gs108e-hardware.md](gs108e-hardware.md)]. Part number, supply and package for
all boards: [M]. A 1.8 V part must not be connected to the Pi.

The switch chip is a bus master and will fight the Pi unless it is stopped. **Every method needs OWNER approval.**

| Method | Good | Bad |
|---|---|---|
| **A. GS105PE serial viewer** | No flash wiring | Not available before serial transmit is proven (step 10). Slow. A typing error (`e` for `r`) can erase |
| **B. Board powered normally, chip held in reset** | No back-powering | Only if the reset test (step 5) shows that the bus is released. PoE is live on the GS105PE |
| **C. Board off, clip powers the flash** | No PoE present | Back-powers the whole 3.3 V rail; the chip may start and use the bus |
| **D. Flash removed, read in a socket** | No conflict at all | Soldering |

**B if the reset test passes, otherwise D.** Use D also whenever two reads differ. C is a last resort.

**Method D** needs no harness: the removed chip connects straight to the Pi's SPI1 pins, 3.3 V and ground,
with /WP and /HOLD tied to 3.3 V. The Pi must be off while the chip is fitted or removed.

**Method B.** The clip's VCC pin is the FLASH group's RAIL lead: it **takes** 3.3 V from the switch to run the isolator.
Never feed it. RESET is a hand toggle, because software could
release it in the middle of a read.

**FLASH on while the switch runs fights the chip and may crash it. RESET on first, RESET off last.**

| Step | Switch | RESET | FLASH | TX | CONTROL |
|---|---|---|---|---|---|
| 1. Start the Pi. Plug in the RESET and FLASH connectors, unplug SERIAL and CONTROL | Off, discharged | off | off | off | off |
| 2. Hold reset | Off | **on** | off | off | off |
| 3. Fit the clip. /WP and /HOLD keep their on-board pull-ups [M] | Off | on | off | off | off |
| 4. **OWNER** Power on. Rail 3.3 V, reset low? | **On** | on | off | off | off |
| 5. Identify and read, as below | On | on | **on** | off | off |
| 6. Finish | On | on | **off** | off | off |
| 7. Power off, discharge, remove the clip | **Off** | on | off | off | off |
| 8. Release reset | Off | **off** | off | off | off |

Do all eight steps again for the second read. Clip wires under 15 cm, 1 MHz or less.

**Method C** was done on a GS108v4, with the switch unplugged [P: N2]. Measure the rail's resistance first. Hold RESET on. Feed the
flash's VCC pin from a bench supply set to 3.3 V and limited to about 100 mA, never from the Pi. Stop if
the limit is reached or the clock pin moves before the Pi reads. On a GS105PE **the supply's negative must
not be earthed**, unless isolation is proven. flashrom warns that a board can partly start this way [P: FR].

Read only:

```
P=linux_spi:dev=/dev/spidev1.0,spispeed=1000
# Identify. Stop if the part is not recognised.
flashrom -p $P
flashrom -p $P -r a.bin
```

Finish all eight steps, refit the clip and read again:

```
flashrom -p $P -r b.bin
cmp a.bin b.bin && sha256sum a.bin
```

If flashrom says that several chip definitions match, choose the one printed on the part and add
`-c "<name>"`, the same for both reads.

Two equal reads can still be equally wrong. Also check that the file is not all 00 or FF, and:

- GS105PE: starts with `00 40` and has `12 34 56 78` at 0x1d000.
- GS105PE loader: a plain compare with the published file fails even on a good dump, because flash
  0x1002-0x3fff holds the runtime's shared part. Compare the two loader areas only. They match only if the
  switch has loader V1.4.0.5:

```
L=GS105PE_loader_V1.4.0.5.bin     # or the -VB file
cmp -n 4098 a.bin $L                                  # 0x0000-0x1001
cmp -i 16384 -n $(($(stat -c %s $L) - 16384)) a.bin $L   # 0x4000 to the loader's end
```

- GS108E: contains `UMHD` and the model name.

Dumps hold the MAC address, settings and perhaps the password: **keep them out of this repository.**

**OWNER** Writing uses the same wiring with `-w`. Do it only with two stored backups and after a full
read-back test on a spare flash chip.

## Power

| Switch | How to switch it |
|---|---|
| GS105PE | **Preferred:** turn off the port on a managed PoE switch. Otherwise a relay in the DC input of an isolated injector |
| GS108E | Relay or high-side MOSFET in the adapter's DC lead |

- The relay must default to off, with a flyback diode or a module that has one. Its contacts must be rated for
  **at least 60 V DC at the load current**; an AC rating does not count. Never put mains on it.
- Do not power either switch from the Pi, or the Pi from the switch.
- Order on: Pi, then switch, then the harness's TX and CONTROL switches. Order off: the reverse.
  Method B has its own order.

## Ethernet for traffic tests

- Pi's own port: management. USB Ethernet adapters: two test ports, in separate network namespaces
  so that traffic really crosses the switch.
- GS105PE: use **ports 3 and 4**. Ports 1 and 2 can supply PoE, port 5 receives it. More than two
  test ports needs PoE switched off on ports 1 and 2.
- Use an isolated test network. The default address is 192.168.0.239 with no DHCP server [P: IG].
- Do not connect two switch ports to the same network; that makes a loop.
- Web page: runtime V1.5.0.4 and later can ask for a loader upgrade after login [P: V1.5.0.4 release notes].
  **Do not accept it, and do not press "Enter Loader Mode" or "Apply".**

## Pi GPIO table

For a Pi 4 (40-pin header). Wire **one switch at a time**, with separate labelled leads for each. Every line goes
through the [isolated harness](#isolated-harness), never straight to the switch.
Boot defaults: GPIO 0-8 pull up, the ones used here from 9 to 27 pull down [P: B p.79].

| GPIO | Pin | Function | GS105PE | GS108E | Safe state at boot |
|---|---|---|---|---|---|
| 14 | 8 | Serial TX | 54, **optional** | 70, not at first | TX switch off |
| 15 | 10 | Serial RX | 55 | 69 | Input |
| 18 | 12 | SPI1 CS: flash | Flash CS | Flash CS | FLASH switch off |
| 19 | 35 | SPI1 MISO: flash | Flash DO | Flash DO | Input |
| 20 | 38 | SPI1 MOSI: flash | Flash DI | Flash DI | FLASH switch off |
| 21 | 40 | SPI1 SCLK: flash | Flash CLK | Flash CLK | FLASH switch off |
| 8 | 24 | SPI0 CS: control | - | 160 | CONTROL switch off |
| 9 | 21 | SPI0 MISO: control | - | 161 | Input |
| 10 | 19 | SPI0 MOSI: control | - | 164 | CONTROL switch off |
| 11 | 23 | SPI0 SCLK: control | - | 163 | CONTROL switch off |
| 23 | 16 | MDC / SMI clock | 81 | 62 | CONTROL switch off |
| 24 | 18 | MDIO / SMI data | 82 | 61 | Input |
| 17 | 11 | Reset, via optocoupler | 80 | 17 | Low = released |
| 27 | 13 | Button, via optocoupler | 54 | [M] | Low = released |
| 22 | 15 | Power relay | yes | yes | Low = off |
| 3.3 V | 1, 17 | Isolators, Pi side only | - | - | - |
| GND | 6, 9, 14, 20, 25, 30, 34, 39 | Isolators, Pi side only | - | - | - |

Why it is arranged this way:

- **Flash on SPI1, control on SPI0.** The Pi's SPI1 driver has no clock-phase option [P: L6], so it cannot
  do mode 3, which the BCM53128 needs. Flash works in mode 0.
- Use either SPI0 or MDC/MDIO for the GS108E, not both. They share one isolator.
- Put external 10 kΩ pull-downs on GPIO 17, 22 and 27, so that reset, button and relay stay off.
- Do not wire the Pi's 3.3 V or 5 V pins to either board. A removed flash chip (method D) is the only exception.

Boot settings:

```
enable_uart=1
# PL011 on GPIO 14/15, for accurate custom baud rates
dtoverlay=disable-bt
dtparam=spi=on
# Flash on GPIO 18-21
dtoverlay=spi1-1cs
```

Comments must be on their own lines in `config.txt` [P: CFG]. The serial device is then `/dev/ttyAMA0` [P: Pi].
Two things would type into the switch, so remove both and reboot before connecting transmit:

- the kernel console: delete `console=serial0,115200` (or `console=ttyAMA0,...`) from `cmdline.txt`
- the login service: `sudo systemctl disable --now serial-getty@ttyAMA0.service`

On a Pi 5 the overlays, serial and SPI hardware differ: check again before using this table.

## Parts

- Raspberry Pi 4, its own supply, SD card
- Three ISO7741 (not ISO7741F) and one ISO1640 on breakout boards with a clear gap; 0.1 µF capacitors, two per part
- Two SFH617A-4 optocouplers; four insulated toggles; four different keyed connectors; insulated box
- Resistors: 33-100 Ω, 100 Ω 0.25 W, 330 Ω, 820 Ω, 1 kΩ, 4.7 kΩ, 10 kΩ, 100 kΩ (0.25 W, 100 V), 1 kΩ 5 W; jumpers
- SOIC-8 clip, and a socket that fits the flash; two spare flash chips of the same type
- Relay with contacts rated at least 60 V DC; 3.3 V bench supply with floating output and current limit
- Isolated 802.3at injector or managed PoE switch for the GS105PE
- Two USB Ethernet adapters, unshielded cables
- Multimeter rated above 60 V DC, scope or logic analyser (isolated or battery powered for the GS105PE),
  magnifier, fine enamelled wire

## Measure before connecting anything

**Board off, no cables**

- [ ] Photos of both sides; markings of switch chip, flash, PoE controller and regulators
- [ ] Hardware version; which RTL8367 is fitted; continuity from the pins above to known points
      (ground, flash pads, 25 MHz crystal) to prove the pin table fits
- [ ] Flash part, voltage, package, and its pull-ups
- [ ] Strap resistors: pins 68, 69, 70, 75, 81 (GS105PE); 9, 18, 47 (GS108E)
- [ ] What connects to GS105PE pin 54: button, PoE controller, resistors
- [ ] Where the GS108E button and pins 69/70 go
- [ ] Test pads or headers for serial, reset and the management bus
- [ ] Isolation check, steps 1-3
- [ ] Resistance of the 3.3 V rail to ground; ground to case
- [ ] GS108E adapter: voltage, polarity, current

**Board on, nothing else connected (OWNER)**

- [ ] GS105PE: isolation check, step 4
- [ ] 3.3 V rail and its spare current (see [harness](#isolated-harness)), on large parts only
- [ ] Normal supply current, for choosing the relay and limits

**Board on, leads attached in step 4 (OWNER)**

- [ ] After step 4: idle voltage of serial TX, RX and reset
- [ ] After step 4: GS105PE pin 54 at start and while running, on 802.3af and 802.3at sources
- [ ] Step 5: flash CS, CLK and DI, on the clip
- [ ] Step 7: serial bit time, both during the loader and the runtime
- [ ] Step 12: management pins

## Bring-up order

Stop at the first unexpected result. Connect and disconnect leads only with the switch **unplugged and
discharged**. From step 3 on, every power-up needs the owner's yes.

1. Board off: inspect and measure.
2. Test each harness group alone, **not attached to a switch**, with a bench supply on its RAIL lead. Check every line with the Pi
   booting, running, shut down and unplugged, and with RAIL on and off. Toggles off: every switch-side line
   released, apart from MDIO's pull-up. RAIL off: no switch-side line shows a voltage. TX must never go low by itself.
3. **OWNER** Power the switch from its normal source and do the first group of live measurements. Ports 1 and 2 empty.
4. **OWNER** Switch unplugged and discharged: attach the RAIL, SWITCH GROUND, RESET and serial leads, soldering if needed.
   The clip brings its own. Check for shorts between RAIL, GROUND and each neighbour. Leave the SERIAL connector unplugged.
   Then power on and measure the serial, reset and pin 54 voltages on these leads.
5. **OWNER** Reset test. Each letter is a separate power cycle, with everything fitted before power-on. Reach
   CS, CLK and DI with the flash clip, its connector unplugged from the harness and brought out to terminals:
   - (a) RESET connector and scope only. One pulse of 100 ms or more: the switch restarts normally.
   - (b) RESET on, then power on: flash CS and CLK stay still.
   - (c) As (b), with 10 kΩ from each of CS, CLK and DI to ground. Note the voltages.
   - (d) As (b), with the same resistors to the rail. Note the voltages.

   Pass if **each** line differs by more than about 0.5 V between (c) and (d) [I]; a driven line moves only tens of mV. A
   board pull-up makes the swing smaller: 4.7 kΩ leaves about 1 V, and below about 1.8 kΩ even a released line fails. Neither
   datasheet promises release. If it fails, or to avoid this test, use method D.
6. **OWNER** **Back up the flash twice and compare**, with method B or D. Keep two copies.
7. **OWNER** Serial receive only, TX off. Save a full start-up log.
8. **OWNER** Ethernet on ports 3 and 4: link, web page, traffic. Read settings only.
9. **OWNER** Reset from the Pi: one pulse through the optocoupler.
10. **OWNER** Serial transmit. On the GS105PE, turn TX on after start and watch for an unwanted reset.
    On the GS108E, only if pin 70 is proven to be a serial input.
    Flash method A becomes possible only now. Never type `e` or `ev` in the viewer.
11. **OWNER** Power control from the Pi.
12. **OWNER** Management bus: GS108E first, as Linux supports it. On the GS105PE, check the pin 81 strap and turn CONTROL
    on only after start. Read the chip ID only, slowly: see MDIO speed under [harness](#isolated-harness).
13. **OWNER** Strap changes, then DSA tests.
14. **OWNER** Flash writing: first on a spare chip, then the unmodified backup, then changed images.

## Recovery from a bad flash

1. Leave power off. Do not retry updates over the network.
2. GS105PE, loader still working: serial shows its prompt. **OWNER** Send ESC over serial transmit to enter download
   mode, which serves an upload page [F: 1:cc30, 2:b544]. **OWNER** Upload a published runtime image.
3. No loader output: **OWNER** use method B or D. Read the damaged contents once for study.
   **OWNER** Write **that unit's own backup**, read back and compare, then start.
4. **OWNER** Swap in a spare flash chip holding the backup if the original does not verify.
5. No backup (GS105PE): `tools/mkflash.py` can build an image from the published loader and runtime. Pick the
   loader that matches the chip ("-VB" or not) and pass the MAC address from the label with `--mac`; it is stored at 0x1fc000. The
   image is 2 MB and does not fit a 1 MB part: check the fitted part first. Settings return to defaults. **OWNER** Writing it. [I]
6. No backup (GS108E): **the update file is not a full flash image.** It probably belongs at 0x10000 (v2) or 0x30000 (v3), below
   which are a loader that Netgear does not publish and factory data [I, [gs108e-hardware.md](gs108e-hardware.md)]. Never write to a
   GS108E without a verified backup.

## Sources that disagree

| Subject | Claims | Used here |
|---|---|---|
| GS105PE baud | Posts: 56000; the Renode model reports 57600; firmware calculates 59186 | 57600, then 59200; measure |
| GS105PE pin 54 | Datasheet: serial RX; GS105Ev2 notes: button; firmware: button and PoE type | All three |
| RTL8367N package | Datasheet: pin 75 is SMI_SEL, but p.13 text says "pin 89"; GPIO46 is pin 71 on p.9 but 70 on p.15 | 75 and 71; check |
| BCM53128 pins 69/70 | Florolf: TX/RX; datasheet: do not connect | Listen only |
| BCM53128 reset time | 1 ms or 80 ms | 100 ms or more |
| BCM53128 SPI clock | 25 MHz or 2 MHz | 1 MHz or less |
| GS105PE chip | `gs105pe.md` body: Broadcom; its correction and the firmware: Realtek | Realtek; check marking |

## Sources

- **F**: `firmware/` files, disassembled with `tools/dis8051.py`. Addresses are bank:address, S = shared window.
- **R**: Realtek RTL8367N-VB-CG datasheet, Rev. 1.0, JATR-8275-15 (printed page numbers). Marked confidential, so not linked
- **H**: [Realtek rtl8367c_reg.h, in OpenWrt 21.02](https://github.com/openwrt/openwrt/blob/openwrt-21.02/target/linux/mediatek/files-5.4/drivers/net/phy/rtk/rtl8367c/include/rtl8367c_reg.h)
- **G**: [GS105Ev2 conversion notes](https://github.com/libc0607/Realtek_switch_hacking/blob/master/RTL8367N-GS105Ev2.md) (Chinese)
- **C**: Broadcom BCM53128 datasheet, 53128-DS07-R. Marked confidential, so not linked
- **N**, **N2**: [florolf's GS108 article](https://blog.n621.de/2019/04/vlans-on-the-netgear-gs108-switch/), [neatgear](https://github.com/florolf/neatgear)
- **S**: [Switcher, GS108v3](https://github.com/hvegh/Switcher/blob/HEAD/vendor/Netgear/GS108-v3/README.md)
- **OW1**: [OpenWrt forum, GS308E v4](https://forum.openwrt.org/t/netgear-gs308e-v4-adding-support-for-rtl8370n-based-switches/221816)
- **IG**: [GS105PE installation guide](https://cdn.shopify.com/s/files/1/0592/9775/9408/files/GS105PE_IG_EN.pdf); **IG8**: [GS108Ev3 installation guide](https://cdn.shopify.com/s/files/1/0164/7175/2758/files/GS108Ev3_IG_EN.pdf); **FAQ**: [GS105PE FAQs](https://kb.netgear.com/24423/GS105PE-FAQs)
- **TI**: [SLUA469](https://www.ti.com/lit/pdf/slua469), isolated and non-isolated PoE devices
- **PD**: [TPS23750](https://www.ti.com/lit/gpn/tps23750), an example PoE controller. The GS105PE's part is not known
- **ISO**: [ISO7741](https://www.ti.com/lit/gpn/iso7741); **ISO2**: [ISO1640](https://www.ti.com/lit/gpn/iso1640);
  **OC**: [SFH617A](https://www.vishay.com/docs/83740/sfh617a.pdf)
- **FR**: [flashrom, in-system programming](https://www.flashrom.org/user_docs/in_system.html)
- **Pi**: [Raspberry Pi hardware](https://www.raspberrypi.com/documentation/computers/raspberry-pi.html); overlays: [README](https://github.com/raspberrypi/firmware/blob/master/boot/overlays/README)
- **CFG**: [config.txt format](https://www.raspberrypi.com/documentation/computers/config_txt.html)
- **B**: [BCM2711 peripherals](https://datasheets.raspberrypi.com/bcm2711/bcm2711-peripherals.pdf), section 5.3 (PDF page number)
- Linux: **L1** [realtek-smi.c](https://github.com/torvalds/linux/blob/master/drivers/net/dsa/realtek/realtek-smi.c),
  **L2** [rtl8365mb_main.c](https://github.com/torvalds/linux/blob/master/drivers/net/dsa/realtek/rtl8365mb_main.c),
  **L3** [realtek.yaml](https://github.com/torvalds/linux/blob/master/Documentation/devicetree/bindings/net/dsa/realtek.yaml),
  **L4** [b53](https://github.com/torvalds/linux/tree/master/drivers/net/dsa/b53),
  **L5** [bcm2711_defconfig](https://github.com/raspberrypi/linux/blob/rpi-6.12.y/arch/arm64/configs/bcm2711_defconfig),
  **L6** [spi-bcm2835aux.c](https://github.com/torvalds/linux/blob/master/drivers/spi/spi-bcm2835aux.c)
