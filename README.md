# ai-shenanigans-for-netgear-mcu

Notes and firmware for cheap Netgear "Plus" switches that are managed by a small
microcontroller, such as an 8051, instead of a processor that can run Linux.

The aim is to understand the hardware and Netgear's firmware well enough to
simulate these switches and write open firmware for them. The GS105PE firmware runs in a
[simulation](#simulation), and so does the first [open firmware](firmware-open/). It has not
run on a real switch yet.

Much of the text was written with AI help, and the documents do not record any
checks this project made on real hardware. Check anything important against the
firmware files or the linked sources.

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
| [docs/gs105pe-hardware.md](docs/gs105pe-hardware.md) | GS105PE memory map, flash layout, registers and packet handling, with sources. |
| [docs/gs108e-hardware.md](docs/gs108e-hardware.md) | GS108Ev2 and GS108Ev3 memory banks, registers, mask ROM and Renode model. |
| [renode/](renode/), [tests/](tests/), [tools/](tools/) | The simulation, its tests, a flash image builder and a small 8051 disassembler. |
| [firmware-open/](firmware-open/) | Open code for the GS105PE: hardware test programs and a minimal firmware. |
| [PLAN.md](PLAN.md) | What is done and what comes next. |
| [resources.md](resources.md) | Links to teardowns, reverse engineering, datasheets, security advisories and tools. |
| [claude-analysis-2026-02-11.md](claude-analysis-2026-02-11.md) | AI-written overview of the hardware generations and firmware of the Plus range. |
| [LICENSE](LICENSE) | Apache License 2.0. |

## Known mistake: the GS105PE chip

[gs105pe.md](gs105pe.md) was written assuming a Broadcom BCM53125. The firmware points to
Realtek instead; the [comparison](firmware-comparison-gs105pe-vs-gs108e.md) has the evidence.
Do not follow its Broadcom-specific steps (chip pins, serial console, registers, the Linux
`b53` driver) on a GS105PE.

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

Load it at address 0x1000, not 0, or every jump target will be wrong. Only the first
0x2ffe bytes (about 12 KB) are continuous there. The result is larger than the 64 KB an
8051 can address, so the rest is split into 48 KB banks that each appear at 0x4000. The
GS108E files have no separate header and are also banked.

The loader files supplied with GS105PE V1.5.0.4 do not have the 20-byte header.
There are two different ones, and the wrong one makes a switch inoperable. Read
[the warning](docs/gs105pe-hardware.md#two-loaders-do-not-mix-them-up) before using them on a
real switch.

## Simulation

[renode/](renode/) adds an 8051 core and a model of the RTL8367N to
[Renode](https://renode.io/), so Netgear's original GS105PE firmware runs without a switch.
You need Renode 1.16.1 or later and Python 3:

```sh
V=V1.6.0.17
python3 tools/mkflash.py firmware/GS105PE/GS105PE_V1.5.0.4/GS105PE_loader_V1.4.0.5.bin \
    firmware/GS105PE/GS105PE_$V/GS105PE_$V.bin flash.bin
renode -e '$flash=@flash.bin; include @renode/gs105pe.resc; showAnalyzer uart; start'
```

This opens a window with the switch's serial console, so it needs a graphical desktop. After a
few seconds the console prints `RunTime Kernel Starting` and a list of `sal_..._restore()...OK`
lines. Nothing is connected to the switch ports here;
[tests/gs105pe-network.robot](tests/gs105pe-network.robot) shows how to talk to the firmware
over the simulated network.

What works, for all 10 GS105PE versions:

- The firmware starts.
- It gets an address by DHCP and answers ARP, ping and Netgear's discovery protocol (NSDP).
- It serves its web login page.

Also checked, with V1.4.0.2, V1.5.0.5 and V1.6.0.17 but not every version for every item:

- Logging in to the web pages and changing the name, address and password.
- Restarting, with the settings kept, and restoring the factory settings.
- Updating from one version to another by TFTP.
- Switching between ports as set in the web pages: address learning, port-based and 802.1Q
  VLANs, statistics, mirroring, port settings, rate and storm limits.

Settings and updates are lost when you quit Renode, because nothing writes them back to
`flash.bin`.

The GS108Ev2 and GS108Ev3 firmware also starts and answers DHCP, ARP, ping and NSDP, but only
with `cpu SkipUnknownRom true`. It needs a ROM inside the Broadcom chip that is not available,
so a stand-in that includes guesses replaces it. That setting skips the ROM functions whose
effect is not known, 10 for the GS108Ev3 and 15 for the GS108Ev2; without it the simulation
stops at the first one, before anything is printed. On the GS108Ev2 the main loop itself is part
of the stand-in. See [docs/gs108e-hardware.md](docs/gs108e-hardware.md#renode-model).

What does not work yet:

- Most of the pages behind the GS105PE login, and logging in on the GS108E, have not been tested.
- The GS108Ev2 simulation stops when asked for the port status over NSDP.
- VLANs and address learning work on the GS105PE, but have no effect on forwarding on the GS108E.
- Loop detection, IGMP snooping and priorities are missing.

The simulation has not been compared with a real switch.
[docs/gs105pe-hardware.md](docs/gs105pe-hardware.md) says which parts are inferred.

Run the tests with `renode-test tests/*.robot`. They need the SDCC compiler and make as well.
They also run on every pull request.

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
