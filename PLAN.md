# Plan: simulate, document and drive the small Netgear switches

Goal: run the original firmware of the 8051-based switches in Renode, closely
enough that the simulation can stand in for real hardware, then use it to
document the hardware and develop replacement firmware.

These switches cannot run Linux. "Drivers" here means two things: open 8051
firmware running on the switch, and the Linux DSA drivers used from an external
host (a Raspberry Pi) that controls the switch chip over its management bus.

| Device | Switch chip | Firmware here | State |
|---|---|---|---|
| GS105PE | Realtek RTL8367N/B | 10 versions + loader | network, web login, settings, firmware update and switching work in Renode |
| GS108Ev2, GS108Ev3 | Broadcom BCM53128 | 1 version each | both boot and answer DHCP, ping and NSDP in Renode, with a stand-in for the mask ROM |

## Steps

1. **8051 core for Renode**: done. Renode 1.16.1 has no 8051, so
   `renode/Mcs51.cs` adds one. It is loaded at run time; Renode is not modified.
   `tests/mcs51.robot` checks it against a separate reference model with random programs, and
   checks interrupts, timers and debugger hooks against the DW8051 databook.
2. **GS105PE boots its original firmware**: done for all 10 versions
   (`tests/gs105pe.robot`).
3. **GS105PE network**: done for all 10 versions (`tests/gs105pe-network.robot`):
   link, DHCP, ARP, ping, NSDP discovery and the web login page.
4. **GS105PE settings and firmware update**: done (`tests/gs105pe-settings.robot`):
   login, settings kept over a reboot, factory reset from the web page and with the
   button, and TFTP updates between versions. V1.6.0.17 is tested for all of these,
   V1.4.0.2 for kept settings and an update, V1.5.0.5 for login and updates. Not tested: the loader's own web page for updates, damaged update files.
   **Switching**: done (`tests/gs105pe-switching.robot`): address learning, port-based and
   802.1Q VLANs, statistics, mirroring, port settings, rate and storm limits, all set
   through the web pages of V1.6.0.17; learning, VLANs and statistics also with V1.4.0.2.
   Not done: loop detection, IGMP snooping, priorities.
5. **GS105PE hardware document**: registers, GPIOs, LEDs, reset button, PoE
   pass-through, flash, serial port. Mark each fact as seen in firmware, taken
   from a public source, or measured on hardware.
6. **GS108E**: both versions run with a stand-in for Broadcom's mask ROM
   (`tests/gs108e*.robot`, `docs/gs108e-hardware.md`). Some ROM entries have an
   unknown effect and are skipped. Next: port status over NSDP (ROM entry BA99 in
   v2), link polling (slot 346), VLANs, the web login, and a decision on reading
   the ROM from a real switch to check the guesses.
7. **Hardware comparison tests**: written, waiting for hardware. Nine small 8051
   programs in `firmware-open/hwtest/` print results over the serial port, and
   `tools/hwtest.py` compares them with the simulation (`tests/hwtest.robot`).
   Next: run them on a real switch and correct the model.
8. **Open firmware**: started in `firmware-open/switch/`, built with SDCC. In Renode
   it has a serial console, link status and register access, and answers ARP and ping
   (`tests/open-firmware.robot`). Next: PHY set-up, LEDs, reset button, DHCP,
   VLANs, and a safe way to load it without removing Netgear's loader.
9. **Raspberry Pi wiring**: serial, SPI flash (with the switch held in reset),
   reset, power control, and the management bus. Preparation only for now.

## Rules

- Nothing is flashed, changed or power cycled on a real switch without Tim's yes.
- Behaviour that is inferred rather than documented is marked in the code and docs.
- Tests run on every pull request, and locally with
  `renode-test tests/*.robot` (about 10 minutes). They need SDCC.
