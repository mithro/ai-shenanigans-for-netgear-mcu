# ai-shenanigans-for-netgear-mcu

Notes and firmware for cheap Netgear "Plus" switches that are managed by a small
microcontroller, such as an 8051, instead of a processor that can run Linux.

The aim is to understand the hardware and Netgear's firmware well enough to
simulate these switches and, eventually, write open firmware for them. Today the
repository holds documents and firmware files only. There is no code to install.

Much of the text was written with AI help, and the documents do not record any
checks this project made on real hardware. Check anything important against the firmware files or
the linked sources.

## Switches covered

| Switch | Ports | Switch chip | Microcontroller | Firmware here |
|---|---|---|---|---|
| GS105PE | 5 | Realtek RTL8367N or RTL8367B | 8051 | 10 versions, V1.4.0.2 to V1.6.0.17 |
| GS108Ev2 | 8 | Broadcom BCM53128 | 8051 | V1.00.12 |
| GS108Ev3 | 8 | Broadcom BCM53128 | 8051 | V2.06.24EN |

The chips are inferred from text inside the firmware, not read off a circuit board.
Every GS105PE version contains both `RTL8367N` and `RTL8367B`, so the exact Realtek
part is not settled. The GS108E files contain `53128 Gigabit PHY Driver`.

The general documents also mention other models, such as the GS308E and GS110EMX.
There is no firmware for those here.

## Contents

| Path | What it is |
|---|---|
| [firmware/](firmware/) | Netgear's original downloads, plus the unpacked files and release notes. [firmware/README.md](firmware/README.md) lists versions, dates and source pages. |
| [firmware-comparison-gs105pe-vs-gs108e.md](firmware-comparison-gs105pe-vs-gs108e.md) | What the firmware files show: chips, file formats, features and security findings. Start here. |
| [gs105pe.md](gs105pe.md) | Ways to read the MAC address table of a GS105PE. Assumes the wrong chip, see below. |
| [resources.md](resources.md) | Links to teardowns, reverse engineering, datasheets, security advisories and tools. |
| [claude-analysis-2026-02-11.md](claude-analysis-2026-02-11.md) | AI-written overview of the hardware generations and firmware of the Plus range. |
| [LICENSE](LICENSE) | Apache License 2.0. |

## Known mistakes in the documents

- **GS105PE chip.** [gs105pe.md](gs105pe.md) assumes a Broadcom BCM53125, and
  [claude-analysis-2026-02-11.md](claude-analysis-2026-02-11.md) says "likely" BCM53128.
  The firmware points to Realtek instead; the
  [comparison](firmware-comparison-gs105pe-vs-gs108e.md) has the evidence. Do not follow
  the Broadcom-specific steps in gs105pe.md (chip pins, serial console, registers, the
  Linux `b53` driver) on a GS105PE.
- **GS105PE debug page.** The comparison says `/register_debug.cgi` was removed in
  V1.6.0.17. The name is in the files up to V1.6.0.3 and already gone in V1.6.0.4.

## Using the firmware files

Look for text in a firmware file:

```sh
strings firmware/GS105PE/GS105PE_V1.6.0.17/GS105PE_V1.6.0.17.bin | grep RTL8367
strings firmware/GS108Ev3/GS108Ev3_V2.06.24EN/GS108Ev3_V2.06.24EN.bin | grep 'PHY Driver'
```

GS105PE update files start with a 20-byte header. Remove it before loading the
code into an 8051 disassembler:

```sh
tail -c +21 firmware/GS105PE/GS105PE_V1.6.0.17/GS105PE_V1.6.0.17.bin > gs105pe-code.bin
```

The result is larger than the 64 KB an 8051 can address, so the code is split into
banks and will not disassemble correctly as one continuous block. The GS108E files
have no separate header and are also banked.

The loader files supplied with GS105PE V1.5.0.4 do not have the 20-byte header.

## Simulation

There is no simulator on the main branch yet. Work on an unmerged branch, not yet
published, adds an 8051 core and an RTL8367N model to [Renode](https://renode.io/).

- All 10 GS105PE versions boot in it and reach their idle loop.
- It has no network yet, so ping, the web pages and Netgear's discovery protocol
  (NSDP) do not work.
- The GS108Ev2 and GS108Ev3 have not been started.

It has not been compared with a real switch.

## Related libraries

To manage a working switch, use one of these instead. Both are in early development
and talk to Netgear switches over the network; neither changes the firmware.

| Library | Command | GS105PE | GS108Ev2, GS108Ev3 |
|---|---|---|---|
| [python-netgear-switch-library](https://github.com/mithro/python-netgear-switch-library) | `ngsw` | Yes, over NSDP and the web interface | Not listed as supported |
| [go-netgear-switch-library](https://github.com/mithro/go-netgear-switch-library), a Go port of the Python one | `gngsw` | Yes, over NSDP and the web interface | Not listed as supported |

The Python library also includes mock switches for testing other tools. They imitate
a switch's network interfaces and do not run Netgear's firmware. Its
[support tables](https://python-netgear-switch-library.readthedocs.io/en/latest/models/support.html)
show what works on each model.

## Licence

The repository's own content is under the [Apache License 2.0](LICENSE).

That does not cover Netgear's files in [firmware/](firmware/). The firmware and
release notes belong to Netgear and were collected from its public support site.
The Apache licence gives you no rights to them.
