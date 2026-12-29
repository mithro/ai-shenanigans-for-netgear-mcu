# GS110EMX firmware V1.0.2.8: what is inside

This note describes the contents of `GS110EMX_V1.0.2.8/GS110EMX_V1.0.2.8.image`,
the newest firmware in this folder. The image was unpacked on a Linux PC,
outside this repository. Nothing from it was run: it was only read with
file-format tools and a few small Python scripts using only the standard
library.

In short: the image is a 64-byte NETGEAR header followed by a U-Boot FIT. The
FIT holds an ARM Linux 3.10.70 zImage and a device tree for a Marvell Armada
382. The root filesystem is a Buildroot initramfs (a cpio archive) built into
the kernel. Almost all switch functions, including the web server, the SNMP
agent and NSDP, live in one program, `/root/iss.exe`, which is Aricent's
"Intelligent Switch Solution" (ISS).

## Tools

Installed tools used: `unzip`, `xxd`, `file`, `xz`, `cpio`, `strings`,
`binwalk`, `readelf`, `md5sum` and Python 3 (standard library only).

The usual U-Boot and device-tree tools (`dumpimage`, `mkimage`, `dtc`,
`fdtdump`) were not installed. The FIT and the device tree were therefore read
with a short Python script that walks the flattened-device-tree structure
block, prints every node and property, and writes each `data` property to a
file. Those two scripts (`fit.py` and `dtb.py` below) are not in this
repository.

## Commands

```sh
mkdir zip && unzip GS110EMX_V1.0.2.8.zip -d zip
IMG=zip/GS110EMX_V1.0.2.8.image
xxd -l 128 "$IMG"                       # the 64-byte header, then the FIT magic

# Python: read the header, walk the FIT (FDT) after byte 64, save each image's data
python3 -I fit.py "$IMG" parts          # writes parts/images_kernel@1.bin, parts/images_fdt@1.bin
md5sum parts/*.bin                      # compare with the md5 hash nodes in the FIT
file parts/*.bin

binwalk parts/images_kernel@1.bin       # zImage with an xz payload at 0x55C1
tail -c +$((21953+1)) parts/images_kernel@1.bin | xz -dc --single-stream > Image
strings -n 6 Image | grep 'Linux version'
binwalk Image                           # finds the "newc" cpio archive at 0x36D1E0

tail -c +$((0x36D1E0+1)) Image > initramfs.cpio
cpio -it < initramfs.cpio               # list first, to check for absolute or ../ paths
mkdir rootfs && cd rootfs && cpio -idm --no-absolute-filenames < ../initramfs.cpio

readelf -d rootfs/root/iss.exe          # shared libraries it needs
strings -n 5 rootfs/root/iss.exe        # then searched for HTTP, SNMP, NSDP, licence text
python3 -I dtb.py parts/images_fdt@1.bin  # prints the device tree as text
```

The `cpio` extraction ran as a normal user, so the device nodes under `/dev`
could not be created. That makes no difference to the analysis.

## The 64-byte header

All values are big-endian.

| Offset | Size | Contents in V1.0.2.8 |
|--------|------|----------------------|
| 0x00 | 32 | all zero |
| 0x20 | 16 | model name `GS110EMX`, padded with zeros |
| 0x30 | 4 | `0x5f08fae9`, a checksum (see below) |
| 0x34 | 4 | `0x00538718` = 5,474,072, the size of the whole file, header included |
| 0x38 | 8 | firmware version `1.0.2.8`, padded with zeros |

The FIT starts at byte 64 (magic `d0 0d fe ed`). Its own size field is
5,474,008, which is the file size less the 64-byte header, so nothing follows
the FIT.

The word at 0x30 is a CRC-32 (the zlib polynomial) without the usual final
inversion. It covers the whole file with all 64 header bytes read as zero. In
Python, with `d` holding the file:

```python
(~zlib.crc32(bytes(64) + d[64:])) & 0xffffffff
```

All nine versions in this folder were checked. Each has this header layout, a
length field equal to its file size and a matching checksum, and each FIT
describes its kernel as `Kernel-3.10.70`.

## Build dates

| Version | FIT timestamp (UTC) |
|---------|---------------------|
| 1.0.0.2 | 2017-09-08 04:23:55 |
| 1.0.0.6 | 2017-12-11 06:52:18 |
| 1.0.0.7 | 2018-02-02 07:27:10 |
| 1.0.0.9 | 2018-06-14 08:12:43 |
| 1.0.1.4 | 2019-09-16 03:43:06 |
| 1.0.1.7 | 2020-08-18 02:09:52 |
| 1.0.2.3 | 2022-01-21 02:50:58 |
| 1.0.2.7 | 2022-11-14 08:15:13 |
| 1.0.2.8 | 2023-06-19 03:25:53 |

Each is within a minute of the build time in that version's kernel banner,
which is given in China Standard Time (UTC+08:00).

## The FIT

The FIT timestamp is `0x648fcac1`, which is 2023-06-19 03:25:53 UTC. Its
description is "Various kernels, ramdisks and FDT blobs". It has one
configuration, `config@0` ("GS110EMX"), which pairs `kernel@1` with `fdt@1`.
There is no separate ramdisk image, and the FIT has no signature nodes.

| Image | Type | Arch / OS | Compression | Load | Entry | Size | Hash |
|-------|------|-----------|-------------|------|-------|------|------|
| `kernel@1` ("Kernel-3.10.70") | kernel | arm / linux | none | 0x00008000 | 0x00008000 | 5,458,824 bytes | md5, matches |
| `fdt@1` ("dtb1") | flat_dt | arm | none | 0x01000000 | n/a | 13,948 bytes | md5, matches |

"Compression: none" refers to the FIT only. The kernel image is a
self-decompressing ARM zImage.

## Kernel

The kernel is a little-endian ARM zImage. Its payload is xz-compressed and
starts 21,953 bytes into the image. Binwalk also reports a possible xz header
at 21,619 bytes, but that does not decompress. The payload unpacks to an
18.7 MB `Image` whose banner reads:

> Linux version 3.10.70 (…) (gcc version 4.7.3 (Buildroot 2014.05-git-02122-g1136273) ) #3 SMP Mon Jun 19 11:25:36 CST 2023

So the kernel is Linux 3.10.70, built with GCC 4.7.3 from Buildroot 2014.05,
SMP, on 2023-06-19. The only loadable module shipped is
`lib/modules/3.10.70/kernel/drivers/char/hw_random/rng-core.ko`.

## Root filesystem

There is no separate root filesystem image. The root filesystem is an
uncompressed initramfs ("newc" cpio archive) linked into the kernel. It starts
at offset 0x36D1E0 of the decompressed `Image`, holds 777 entries (29,138
blocks of 512 bytes, about 15 MB unpacked), and the kernel unpacks it into RAM
at boot ("Unpacking initramfs…").

What it contains:

- Buildroot 2014.05-git (from `/etc/os-release`), uClibc 0.9.33.2 and BusyBox
  1.21.1. `/init` links to `sbin/init`.
- `/etc/hostname` is `NETGEAR-GS110EMX`, and `/etc/issue` says "Welcome to
  Delta-Network". The ISS program also reports the manufacturer as
  "Delta-Network", which suggests Delta Networks made the switch for NETGEAR.
- Persistent storage is not in the image. The init scripts mount JFFS2
  partitions of the SPI flash: `S08confdev` mounts the `config` partition on
  `/config`, and `S09debugdev` mounts the `debug` partition on `/tmp/debug`.
  If a partition has no `.ready` file, the script erases it and starts it
  afresh.
- `S10issnvram` reads the MAC address from the U-Boot environment and checks
  `/config/issnvram.txt` and its backup against it.
- `S55iss` sets up GPIOs 18 and 26–47 as inputs, brings `eth0` up in
  promiscuous mode, turns on core dumps to `/tmp/dump`, and runs
  `cd /root && ./iss.exe`. When `iss.exe` stops, it runs
  `/root/dumppackup`, which waits for a crash dump in `/tmp/dump` and packs it
  into `/tmp/debug`. Only then does the script reboot the switch.
- `/etc/inittab` runs the start-up scripts on the serial console `ttyS0` and
  lists `/bin/sh` there after them, with no login. BusyBox starts that shell
  only once the scripts have finished, and they normally do not finish,
  because `iss.exe` keeps running. `/etc/init.d/rcS` first prints "Press
  ctrl+c to cancel the auto-init...(1s)" and exits if it is pressed, which
  should lead to the shell. That is our reading of the scripts and has not
  been tried on a switch.
- In `/etc/shadow`, the `root` and `default` accounts have an empty password
  field.
- Many debugging and manufacturing tools are included, for example
  `tcpdump`, `iperf`, `netperf`/`netserver`, `memtester`, `flashbench`,
  `i2c-tools`, `devmem`, `mtd-utils`, e2fsprogs, `gdisk`/`parted` and
  `onie-syseeprom`, as well as BusyBox `telnetd`, `inetd` and `tftp`.

## Device tree

A device tree is present, as `fdt@1` in the FIT.

- `model`: "Marvell Armada 382 Development Board"
- top-level `compatible`: "marvell,a382-db", "marvell,armada382",
  "marvell,armada38x"
- `chosen/bootargs`:
  `console=ttyS0,115200 quiet mtdparts=spi0.0:1m(boot),64k(env),64k(rsv),9m(image0),3m(config),-(debug)`.
  This gives the SPI flash layout: 1 MB boot loader, 64 kB U-Boot environment,
  64 kB reserved, 9 MB firmware image, 3 MB `config`, and the rest `debug`.
- The SPI flash node is `compatible = "w25q128"` (16 MB).
- Other nodes describe the usual Armada 38x blocks (`marvell,neta` Ethernet,
  `marvell,orion-mdio`, `marvell,armada-380-spi`, `marvell,mv64xxx-i2c`,
  `marvell,armada-cesa`, `marvell,armada-prestera`, …). A
  `marvell,mv_switch` node is present but has `status = "disabled"`.

The photos in `photos/GS110EMX/` show a Marvell 88E6390X switch chip, two
Marvell 88X3310P 10G PHYs, Nanya DDR3 memory and a Macronix 25L12835F SPI
flash. The device tree's "w25q128" is a Winbond part of the same 16 MB size.

## Web server, SNMP and NSDP

There is no separate web server, SNMP daemon or NSDP daemon in the root
filesystem. All three are built into `/root/iss.exe`:

- `/root/iss.exe`: 5,216,300 bytes, 32-bit ARM ELF, dynamically linked
  against uClibc (`libc.so.0`, `libpthread.so.0`, `libm.so.0`, `libnsl.so.0`),
  stripped. Its strings identify it as "Aricent Intelligent Switch Solution".
- **Web server**: ISS's own HTTP server. The web pages are compiled into the
  program and served under `/iss/specific/*.html` (148 strings name such
  paths, for example `/iss/specific/httpdownload.html` for firmware upload).
  The program has HTTP and HTTPS settings (`issHttpStatus`,
  `nvram:sslpem-server`), and OpenSSL and OpenSSH credits. We did not find the
  TLS code itself: there are no `SSL_` or `X509` strings and no SSL library, so
  HTTPS may not be built in. Many page names begin with `bcm_`, although the
  hardware is Marvell.
- **SNMP**: Aricent's SNMP agent, also in `iss.exe`, with an AgentX
  sub-agent ("Aricent Agentx SubAgent") that can be used instead of the agent.
  Hundreds of SNMP strings and ISS MIB object names (`issL2FilterTable`,
  `dot1qFuture…`) are present. This shows that the code is there, not that the
  switch answers SNMP: NETGEAR does not offer it for this model, and nothing
  here was tested on a switch.
- **NSDP**: an ISS module named `fsnsdp` (task name `NSDPM`) in the same
  program, with functions such as `NsdpProcessGetRequest` and
  `NsdpProcessSetRequest`. The web page "Discovery and Management" turns "NSDP
  Discovery" (for NETGEAR Insight and the Plus Utility) and "NSDP Management"
  (for the Plus Utility) on and off. UDP ports 63322 and 63321 are in the
  code, as 16-bit values in network byte order loaded at file offsets 0x2986C0
  (63322) and 0x298F14 and 0x299654 (63321). The same search did not find
  63323 or 63324.

## Licence and GPL text

- An incomplete copy of the **GNU General Public License, version 2** is inside
  `iss.exe` as a web page, `/iss/specific/GPL.html`, and the web menu links to
  it. It has the preamble, section 0 and the "How to Apply These Terms"
  appendix. Sections 1 to 12 are missing, including section 3 on source code.
- No written offer of source code was found in the kernel or the root
  filesystem.
- `iss.exe` also carries third-party notices: OpenSSH ("All copyrights listed
  at http://www.openssh.org apply"), OpenSSL / Eric A. Young and Tim J. Hudson
  (the usual export-law warning), a maths library from Sun Microsystems, and
  the treeview.net scripts (`ftiens4.js`, `ua.js`). There is also "Copyright
  2000~2017, Marvell Semiconductor Ltd." and "Copyright © NETGEAR, Inc. All
  rights reserved".
- The kernel module `rng-core.ko` declares `license=GPL`.
- The root filesystem has no separate `LICENSE`, `COPYING` or GPL files.

## Keys, certificates and passwords

No PEM blocks (`-----BEGIN …`) were found in the root filesystem or in
`iss.exe`. Binwalk reports a few possible DER certificate signatures inside
the `iss.exe` code and inside the kernel `Image`. These were not examined and
may be false matches. `/etc/shadow` holds no password hashes: the `root` and
`default` fields are empty, and all other accounts are locked. A default MAC
address is hard-coded in `/etc/init.d/S10issnvram`, used only when the U-Boot
environment has none.
