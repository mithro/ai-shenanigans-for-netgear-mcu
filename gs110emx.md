# GS110EMX

The Netgear GS110EMX is a fanless 10-port "Plus" switch: eight 1 GbE copper ports and two 10GBASE-T multi-gigabit copper ports.
Unlike the 8051-based Plus switches in this repository, it has a separate ARM management CPU with 128 MB of RAM and 16 MB of flash, and Netgear's own firmware is built on Linux.

**At a glance**

- **Inside:** Marvell 88F6811 (Armada 381) CPU, 88E6390X switch, two 88X3310P 10G PHYs, 128 MB DDR3L, 16 MB SPI NOR flash.[^dts-commit][^photos]
- **Console:** populated 4-pin header `J1`, 3.3 V, 115200 8N1.[^tid][^owrt28090]
- **Managed by:** a plain-HTTP web page and NSDP.[^sth][^lib-model] It does not offer SNMP.[^lib-model]
- **Stock firmware:** Linux 3.10.70 and BusyBox, with one large program, Aricent ISS, doing the switching, web and NSDP work.[^analysis]
- **Latest firmware:** 1.0.2.8. Netgear's support page marks the product end-of-life.[^support]
- **Custom firmware:** two OpenWrt pull requests are open (checked 30 Dec 2026), and both report all ten ports working.[^owrt27213][^owrt28090]

## How to read this page

Facts in the tables have a **Basis** column, or a line under the table that says the same thing:

| Basis | Meaning |
|---|---|
| Netgear | Stated in a Netgear document |
| Measured | Measured on this repository owner's own switches, or read off photos of his board |
| Firmware file | Read out of Netgear's firmware images in this repository, without running them |
| Third party | Reported by someone else, not checked here |
| Inferred | Our conclusion, with the reasoning given |

The measured units ran firmware 1.0.2.8 unless a row says otherwise.

## Netgear's documents

| Document | Edition | Link |
|---|---|---|
| Product support page | — | [netgear.com][support-page] |
| Data sheet | `DS-GS110EMX/GS110MX -30Jun22`[^ds2022] | [Copy here](docs/GS110EMX/GS110EMX_GS110MX_DS_2022-06-30.pdf) · [Netgear][ds-new] |
| Data sheet, older | Copyright 2017[^ds2017] | [Copy here](docs/GS110EMX/GS110EMX_GS110MX_DS_2017.pdf) · [Netgear][ds-old] |
| User manual | 202-11810-05, November 2021[^um] | [Copy here](docs/GS110EMX/GS110EMX_UM_EN.pdf) · [Netgear][um] |
| Installation guide | November 2018[^ig] | [Copy here](docs/GS110EMX/GS110EMX_IG_EN.pdf) · [Netgear][ig] |

We found no separate hardware installation guide. The mounting instructions and technical specifications are appendices of the user manual.[^um]

## Specifications

| Item | Value | Basis |
|---|---|---|
| Ports 1–8 | RJ-45, 10M/100M/1G | Netgear[^ds2022] |
| Ports 9–10 | RJ-45, 100M/1G/2.5G/5G/10G | Netgear[^ds2022] |
| Bandwidth | 56 Gbps | Netgear[^ds2017] |
| Packet buffer | 128 KB | Netgear[^ds2022] |
| MAC table | 16K entries | Netgear[^ds2022] |
| VLANs | 64, port-based or 802.1Q | Netgear[^ds2022] |
| Link aggregation | 5 static LAGs of up to 9 ports, or LACP | Netgear[^ds2022] |
| Jumbo frames | Up to 10,240 bytes | Netgear[^ds2022] |
| Power input | 12 V DC, 2.5 A external adapter | Netgear[^ds2022] |
| Barrel connector | 5.5 mm outer, 2.1 mm inner | Third party[^tid] |
| Power, maximum | 15.6 W (53.35 BTU/hr) | Netgear[^ds2017] |
| Power, link-down standby | 6.6 W (22.57 BTU/hr) | Netgear[^ds2017] |
| Power, idle / highest seen | 5.3 W / 13.3 W at 120 V | Third party[^sth] |
| Cooling | Fanless, 0 dBA | Netgear[^ds2017] |
| Operating temperature | 0–40 °C | Netgear[^ds2017] |
| MTBF | 1,572,337 hours at 25 °C | Netgear[^ds2022] |
| Size | 236 × 102 × 27 mm | Netgear[^ds2022] |
| Weight | 0.75 kg | Netgear[^ds2022] |

## Hardware

### Chips

The board photos show one of the repository owner's switches and were taken on 30 Dec 2026. Its newest readable date code is `2203`, which we read as week 3 of 2022. All 46 photos are in [photos/GS110EMX](photos/GS110EMX/), and these are the most useful:

| Shows | Photo |
|---|---|
| Top of the board, left and middle | [42](photos/GS110EMX/42_2026-12-30_073402.jpg), [46](photos/GS110EMX/46_2026-12-30_073430.jpg) |
| Top of the board, middle and right | [44](photos/GS110EMX/44_2026-12-30_073413.jpg) |
| Underside | [32](photos/GS110EMX/32_2026-12-30_073215.jpg), [36](photos/GS110EMX/36_2026-12-30_073239.jpg), [38](photos/GS110EMX/38_2026-12-30_073256.jpg) |
| Switch chip `U3` | [04](photos/GS110EMX/04_2026-12-30_072842.jpg) |
| Main flash `U5` | [05](photos/GS110EMX/05_2026-12-30_072849.jpg) |
| RAM `U7` | [08](photos/GS110EMX/08_2026-12-30_072906.jpg) |
| CPU heatsink on `U4` | [19](photos/GS110EMX/19_2026-12-30_073034.jpg) |
| 10G PHYs `U1`, `U2` and their flash | [02](photos/GS110EMX/02_2026-12-30_072815.jpg), [30](photos/GS110EMX/30_2026-12-30_073140.jpg) |
| Serial header `J1` | [12](photos/GS110EMX/12_2026-12-30_072929.jpg), [16](photos/GS110EMX/16_2026-12-30_073016.jpg) |

| Ref. | Marking on the photographed board | Role | Basis |
|---|---|---|---|
| `U4` | Hidden under a glued heatsink | CPU: Marvell 88F6811, Armada 381 | Third party[^dts-commit] |
| `U3` | `88E6390X-BUK2`, `2149 A0P` | Switch chip, with the 1G PHYs for ports 1–8 | Measured[^photos] |
| `U1`, `U2` | `88X3310P-BUS4`, `2144 A1E` (`U1`; `U2` is covered in paste) | 10G PHYs for ports 9 and 10 | Measured[^photos] |
| `U7` | Nanya `NT5CC64M16GP-DI` | 128 MB DDR3L RAM | Measured[^photos] |
| `U5` | Macronix `MX25L12835F` (OpenWrt #27213 names it `MX25L12805D`) | 16 MB SPI NOR, the main flash | Measured[^photos] |
| `U10`, `U11` | Macronix `25V2006E` | 256 KB SPI NOR, one beside each 10G PHY | Measured[^photos] |
| `U13`, `U22` | MPS `8632` | Step-down converter | Measured[^photos] |
| `U12`, `U16`, `U20` | MPS `MP1482DS` | Step-down converter | Measured[^photos] |
| `U6` | AME `A9172M` | DDR termination regulator | Measured[^photos] |
| `U21` | AME `A8827` | LDO regulator | Measured[^photos] |
| `U8`, `U18` | `LVC125A` | Quad bus buffer | Measured[^photos] |
| `T1`–`T4` | U&T `UTH40C01` | Transformers beside the 1G jacks | Measured[^photos] |
| `TF1`, `TF2` | Delta `LFTC1401` | Transformers beside the 10G jacks | Measured[^photos] |

Markings are as read from the photos. The board itself is marked `2976942602` on top, and `ASKPCB` with date code `2203` underneath. The roles of the power and logic parts come from TechInfoDepot's list for this model, which names the same parts.[^tid]

**The two small flash chips are not the main flash.** Each sits next to one 88X3310P, so we infer that they hold the PHYs' own firmware. Earlier notes in this repository gave "2× 256 KB SPI" as the switch's flash size, which missed `U5`.

### How the chips connect

| From | To | Link | Basis |
|---|---|---|---|
| CPU `eth0` | Switch port 0 | RGMII, 1 Gbit/s | Third party[^dts] |
| Switch ports 1–8 | RJ-45 ports 1–8 | Internal 1G PHYs | Third party[^dts] |
| Switch port 9 | 88X3310P at MDIO address `0xb` | RXAUI | Third party[^owrt27213] |
| Switch port 10 | 88X3310P at MDIO address `0xc` | RXAUI | Third party[^owrt27213] |
| CPU GPIO 38 | Factory Defaults button (`S2`) | Active low | Third party[^dts] |
| CPU GPIO 39 | Switch interrupt | Active low | Third party[^dts] |
| CPU GPIO 28, 29 | 10G PHY resets | Active low | Third party[^owrt28090] |

Mainline Linux describes the port 9 and 10 links as XAUI.[^dts] Both OpenWrt pull requests use RXAUI instead, and one says the PHYs "are strapped for RXAUI, not XAUI as in the upstream DTS".[^owrt27213]

On the board, `U1` sits beside `TF1` and jack `J2`, and `U2` beside `TF2` and jack `J3`.[^photos] `J2` is the 10G jack nearer the 1G ports. We have not matched either one to a port number or an MDIO address.

The CPU sees traffic only through its 1 Gbit/s link. Port-to-port traffic stays inside the 88E6390X, so we infer that software routing would be limited to 1 Gbit/s while switching would not.

### Serial console

`J1` is a populated 4-pin header beside `U12`. A white dot on the board marks pin 1.[^photos]

| Pin | Signal |
|---|---|
| 1 | VCC, leave unconnected |
| 2 | TX |
| 3 | RX |
| 4 | GND |

Settings: 3.3 V TTL, 115200 baud, 8N1.[^tid] The stock firmware uses the same speed on `ttyS0`.[^analysis] The pinout is third party, and both OpenWrt pull requests give the same one.[^owrt27213][^owrt28090] They do not say whether TX is named from the switch's side, so swap the two wires if nothing appears.

Any key interrupts U-Boot at power-on.[^owrt27213]

**Netgear's firmware has a way to a shell on this header.** At boot it prints "Press ctrl+c to cancel the auto-init...(1s)".[^analysis] From the start-up scripts we infer that pressing Ctrl+C in that second opens a shell with no password. Left alone, the switch program keeps running and that shell should never start. This has not been tried on a switch.

## Flash layout

The 16 MB main flash is divided like this in mainline Linux, and the newer OpenWrt pull request uses the same map.[^dts][^owrt28090] Netgear's own firmware passes the same sizes and names to its kernel.[^analysis]

| Offset | Size | Name | Contents |
|---|---|---|---|
| `0x000000` | 1 MB | `boot` | U-Boot |
| `0x100000` | 64 KB | `env` | U-Boot environment, including the MAC address as `ethaddr` |
| `0x110000` | 64 KB | `rsv` | — |
| `0x120000` | 9 MB | `image0` | Firmware image, header included |
| `0xa20000` | 3 MB | `config` | JFFS2, mounted on `/config`: the switch's settings |
| `0xd20000` | 2.875 MB | `debug` | JFFS2, mounted on `/tmp/debug` |

Basis: the layout, the JFFS2 mounts and `ethaddr` are in the firmware file.[^analysis] The rest of the contents come from the OpenWrt work.[^owrt27213]

There is a single firmware slot. The stock firmware "recreates its config/debug partitions on first boot", so writing a stock image back to `0x120000` is enough to return to it.[^owrt27213]

## Firmware

### Releases

Netgear lists nine versions.[^support] Every zip, unpacked image and release note is in [firmware/GS110EMX](firmware/GS110EMX/). Netgear gives no release dates, so the date here is when the image was built, from the timestamp inside it.

| Version | Built | What changed | Files |
|---|---|---|---|
| 1.0.2.8 | 19 Jun 2023 | LLDP packets are dropped instead of forwarded | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.2.8.zip) · [Netgear notes][n1028] · [Netgear zip][f1028] |
| 1.0.2.7 | 14 Nov 2022 | Supports a new CPU version; IGMP snooping now off by default | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.2.7.zip) · [Netgear notes][n1027] · [Netgear zip][f1027] |
| 1.0.2.3 | 21 Jan 2022 | TFTP file transfer can be turned on or off, off by default; security fixes | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.2.3.zip) · [Netgear notes][n1023] · [Netgear zip][f1023] |
| 1.0.1.7 | 18 Aug 2020 | Security fixes | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.1.7.zip) · [Netgear notes][n1017] · [Netgear zip][f1017] |
| 1.0.1.4 | 16 Sep 2019 | Forced password change at first login; NSDP split into Discovery (on) and Management (off); loop-prevention and stored-password fixes; security fixes PSV-2018-0542 and PSV-2018-0612 | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.1.4.zip) · [Netgear notes][n1014] · [Netgear zip][f1014] |
| 1.0.0.9 | 14 Jun 2018 | LACP fix for Windows Server 2016; admin cookie and malicious-packet reboot fixes | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.0.9.zip) · [Netgear notes][n1009] · [Netgear zip][f1009] |
| 1.0.0.7 | 2 Feb 2018 | Static router port no longer erased on the IGMP page | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.0.7.zip) · [Netgear notes][n1007] · [Netgear zip][f1007] |
| 1.0.0.6 | 11 Dec 2017 | Adds LACP; fixes discovery | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.0.6.zip) · [Netgear notes][n1006] · [Netgear zip][f1006] |
| 1.0.0.2 | 8 Sep 2017 | First listed version | [Zip here](firmware/GS110EMX/GS110EMX_V1.0.0.2.zip) · [Netgear notes][n1002] · [Netgear zip][f1002] |

Basis: the changes are Netgear's, paraphrased from each version's release notes. The build dates are from the firmware files, in UTC.

**Going from below 1.0.1.4 to 1.0.1.4 or later resets the admin password to the default.**[^n1028]

"A new CPU version" in 1.0.2.7 suggests that later boards may not boot older firmware. That is inferred, and Netgear does not say so.

### Image format

An upgrade file is a 64-byte Netgear header followed by a U-Boot FIT image. The header fields come from the code that builds OpenWrt's factory image,[^owrt28090] and all nine Netgear images match them, checksum included.[^analysis]

| Offset | Size | Field |
|---|---|---|
| 0 | 32 | Zero |
| 32 | 16 | Model name, `GS110EMX` |
| 48 | 4 | CRC-32, big-endian, without the final XOR |
| 52 | 4 | Total length including the header, big-endian |
| 56 | 8 | Version string |

The CRC covers 64 zero bytes (the header's place) and then the rest of the file.[^owrt28090] The 1.0.2.8 image carries no signature.[^analysis] One author installed an image built this way through the stock web page, so we infer that the firmware does not check for one.[^owrt27213]

### What the stock firmware is

**It is Linux.** We unpacked version 1.0.2.8 without running it:[^analysis]

| Part | What it is |
|---|---|
| Kernel | Linux 3.10.70, built on 19 Jun 2023 with GCC 4.7.3 |
| Userland | Buildroot 2014.05, uClibc 0.9.33.2 and BusyBox 1.21.1, unpacked into RAM at each boot |
| Switch program | `/root/iss.exe`, 5.2 MB, "Aricent Intelligent Switch Solution" (ISS) |
| Device tree | "Marvell Armada 382 Development Board" |
| Likely manufacturer | Delta Networks, inferred from "Welcome to Delta-Network" in `/etc/issue` |

Basis: firmware file. All nine images carry the same kernel version. The full findings and the commands are in [ANALYSIS.md](firmware/GS110EMX/ANALYSIS.md).

`iss.exe` holds the web server, its pages, the NSDP code and the switching logic. If it crashes, the start-up scripts save the crash dump to the `debug` partition and reboot. Its page `/iss/specific/GPL.html` is an incomplete copy of the GNU GPL version 2. Sections 1 to 12 are missing, including the one on source code, and we found no offer of source code elsewhere in the firmware.

**Code that is present is not always switched on.** The program also contains SNMP and Telnet code, neither of which is mentioned in Netgear's manual or data sheets for this model. For HTTPS we found only settings and credits, not the encryption code itself. We have not checked whether any of it can be reached.

## Web interface

The web interface is plain HTTP with a password and no user name.[^sth] With no DHCP server the switch uses `192.168.0.239`, and the default password is `password`.[^um]

### Login and sessions

| Behaviour | Basis |
|---|---|
| The page at `/` carries a one-time `rand` value, and the client posts an MD5 of the password merged with it to `/redirect.html` | Measured[^lib-gambit] |
| The session is a `Gambit` token sent with every request, not a cookie | Measured[^lib-gambit] |
| A sixth login was refused while five sessions were held; five may not be the exact limit | Measured[^pr18] |
| An abandoned session takes about ten minutes to expire | Measured[^pr18] |
| `/iss/specific/logout.html` frees the session at once | Measured[^pr18] |

### Pages

The firmware's own menu file, `/frame.js`, lists 37 pages.[^lib-sweep] These have been captured or exercised:

| Page under `/iss/specific/` | Use |
|---|---|
| `sysInfo.html` | Name, firmware version, management address |
| `port_settings.html` | Port status, speed, enable/disable, flow control, description |
| `interface_stats.html` | Port counters |
| `Cf8021q.html` | VLAN list. It also has Add and Delete buttons, not yet tried by script |
| `vlanMembership.html` | Tagged, untagged or excluded, per port |
| `vlan_pvidsetting.html` | Port PVIDs |
| `sys_reload.html` | Reboot |
| `logout.html` | End the session |

Basis: measured.[^lib-endpoints]

### Traps for scripts

- **Port numbers need a semicolon.** Posting `PORT_NO=5` to `port_settings.html` answers `SUCCESS` and changes nothing, but `PORT_NO=5;` works.[^lib-endpoints]
- **Selecting a VLAN can return an empty page.** On `vlanMembership.html`, `vlanIdSel` must be the VLAN that the page was *showing*. Setting it to the VLAN you want is the page's Apply.[^pr17]
- **VLAN moves have a fixed order.** Add the port to the new VLAN, change its PVID, then remove it from the old one. The switch refuses any other order.[^pr19]
- **Port names come back HTML-encoded**, so decode entities such as `&#39;`.[^i23]

All four are measured.

## NSDP

NSDP is Netgear's own discovery and management protocol on UDP ports 63321 and 63322.[^lib-nsdp][^analysis] Netgear publishes no description of it.

- **Reads need no password.** They keep working even while writes are locked out.[^lib-auth]
- **Writes use the "v2" scheme.** Read a 4-byte salt from tag `0x0017`, then send an 8-byte token in tag `0x001A` as the *first* item of the write.[^lib-auth]
- **Wrong passwords lock writes.** The switch answers error 13, then error 14, then goes silent to writes for more than ten minutes.[^lib-auth]
- **Send one request at a time.** The switch stops answering when several are in flight.[^go-findings]

All four are measured. The token calculation is written out in [`auth.py`][lib-auth-src].

### NSDP or the web page?

| Task | NSDP | Web page |
|---|---|---|
| Port status and counters | Yes | Yes |
| Read VLANs and PVIDs | Yes | Yes |
| Change VLAN membership and PVID | Yes | Yes |
| Create or delete a VLAN | Yes | The page has the buttons; not scripted yet |
| Enable or disable a port | Not proven | Yes |
| Set a port description | Not tested | The page has the field; not tried by script |
| MAC address table | No | No |
| LLDP neighbours | No | No |
| Temperature or fan | No | No |

Basis: measured. The three "No" rows rest on a sweep of the whole NSDP tag space and on the page list, which agree.[^lib-sweep]

## Known bugs and limits

| Problem | Affects | Basis |
|---|---|---|
| Authentication bypass, PSV-2020-0305 (CVSS 8.3) | Before 1.0.1.7 | Netgear[^psv] |
| CVE-2019-20676, missing access control | Before 1.0.1.4 | Third party[^cves] |
| CVE-2019-20658, information disclosure | Before 1.0.1.4 | Third party[^cves] |
| CVE-2018-21122, denial of service | Before 1.0.0.9 | Third party[^cves] |
| Cable test wrong on ports 9–10 with no cable, or one under 5 m | 1.0.0.2; no later notes mention a fix | Netgear[^n1002] |
| No HTTPS seen | Reviewed unit, January 2020 | Third party[^sth] |
| NSDP shows a port tagged where the web page shows it untagged | 1.0.2.8, cause unknown | Measured[^i20] |
| Management over IPv6 sometimes stops answering | Switch or network, not settled | Measured[^i22] |

CVE-2020-26921 names the same four models and fixed versions as PSV-2020-0305, so we read them as the same bug.[^cves][^psv]

### Where the manual is out of date or contradicts itself

- **NSDP:** the manual says it is on by default.[^um] Since 1.0.1.4 only NSDP Discovery is on, and NSDP Management is off.[^n1014]
- **IGMP snooping:** the manual says on by default.[^um] Since 1.0.2.7 it is off.[^n1027]
- **Power input:** the manual's back-panel section says "12V, 12.5A", but its specifications table and the data sheet say 2.5 A.[^um][^ds2022]
- **Loop prevention:** the manual's defaults table says enabled, but its instructions say the Disable button is selected by default.[^um]

**A lead on [issue 21][i21].** Two of three switches on the same firmware do not answer NSDP. The 1.0.1.4 split gives a possible cause: a discovery or management setting that differs between them. That is inferred and unchecked.

## Running Linux on it

### Mainline Linux

A device tree by Marcel Ziswiler was written in October 2021 and merged for Linux 5.16.[^dts-merge] The commit lists ports 1–8, the console, RAM and flash as tested. The two 10G PHYs "seem neither to detect any link nor pass any traffic".[^dts-commit]

### OpenWrt

Neither pull request is merged (checked 30 Dec 2026).

| | [#27213][p27213] | [#28090][p28090] |
|---|---|---|
| Opened | 5 Dec 2026 | 29 Dec 2026 |
| 10G ports tested at | 100M, 1G, 10G | 1G, 2.5G, 5G, 10G |
| Flash use | Merges `image0`, `config` and `debug` | Keeps Netgear's layout |
| Install | Web page (tested) or serial | Web page or serial |
| Back to stock | Yes, tested | Steps given; the `mtd` command shown is missing the word `write` |
| Known problem | — | Under 0.02% packet loss between ports 9 and 10 below 10G |

Basis: third party, from each author's commit message.[^owrt27213][^owrt28090] We could not read the discussion on either page.

Pull request 27213 lists what it had to change from mainline:[^owrt27213]

- **10G link type:** the PHYs are strapped for RXAUI, and mainline says XAUI.
- **10G PHY sleep:** the PHYs run firmware 0.2.8.0, and Linux's driver never wakes that version from low-power mode.
- **Speed changes:** a 10G port can stay deaf after its speed changes, until the switch chip is reset.
- **CPU link:** mainline sets the RGMII delays so that "no delay is applied at all, every frame has a bad CRC". That differs from the 2021 commit, which lists ports 1–8 as working to the CPU.

### Before trying it

We suggest saving the whole 16 MB flash first. `env` holds the switch's MAC address, and we found no published copy of U-Boot to recover from.

## Open questions

- **Stock boot log.** Capture one on `J1`. It needs one reboot and writes nothing, and a second boot with Ctrl+C pressed would show whether the shell opens.
- **Hidden services.** Check from another machine whether TCP 22, 23 and 443 and UDP 161 answer. This only looks for an answer and logs in to nothing.
- **U-Boot version and environment.** Run `version`, `printenv` and `sf probe 0` at the U-Boot prompt. All three only read.
- **NSDP settings.** Compare **System > Management > Discovery and Management** on a switch that answers NSDP and one that does not. Look, but do not press Apply.
- **CPU marking.** `U4` is under a glued heatsink. Do not remove it for this, because U-Boot's banner should name the chip.
- **"New CPU version".** Compare `U4`'s revision, as U-Boot prints it, on an older and a newer switch.
- **Source code.** We found no GPL release for this model, but the list on Netgear's site was cut off before the end when we read it.[^gpl] The firmware's own GPL page says nothing about how to get it.
- **Which of `J2` and `J3` is port 9**, and what `rsv` is for.

<!-- links -->
[support-page]: https://www.netgear.com/support/product/gs110emx
[ds-new]: https://www.netgear.com/images/datasheet/switches/webmanagedswitches/gs110emx_gs110mx.pdf
[ds-old]: https://www.netgear.com/images/datasheet/switches/GS110EMX_GS110MX_DS.pdf
[um]: https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_UM_EN.pdf
[ig]: https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_IG_EN.pdf
[n1028]: https://kb.netgear.com/000065940
[n1027]: https://kb.netgear.com/000065546/GS110EMX-Firmware-Version-1-0-2-7
[n1023]: https://kb.netgear.com/000064717/GS110EMX-Firmware-Version-1-0-2-3
[n1017]: https://kb.netgear.com/000062279
[n1014]: https://kb.netgear.com/000061329/GS110EMX-Firmware-Version-1-0-1-4
[n1009]: https://kb.netgear.com/000059540/GS110EMX-Firmware-Version-1-0-0-9
[n1007]: https://kb.netgear.com/000055589
[n1006]: https://kb.netgear.com/000053132
[n1002]: https://kb.netgear.com/000049342
[f1028]: https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.2.8.zip
[f1027]: https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.2.7.zip
[f1023]: https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.2.3.zip
[f1017]: https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.1.7.zip
[f1014]: http://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.1.4.zip
[f1009]: http://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.0.9.zip
[f1007]: https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.0.7.zip
[f1006]: http://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.0.6.zip
[f1002]: http://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_V1.0.0.2.zip
[lib-auth-src]: https://github.com/mithro/python-netgear-switch-library/blob/main/src/netgear_switch/protocols/nsdp/auth.py
[i21]: https://github.com/mithro/python-netgear-switch-library/issues/21
[p27213]: https://github.com/openwrt/openwrt/pull/27213
[p28090]: https://github.com/openwrt/openwrt/pull/28090

<!-- footnotes -->
[^photos]: Photos of one GS110EMX board, taken by the repository owner on 30 Dec 2026: [photos/GS110EMX](photos/GS110EMX/). Camera and location data were removed, and some photos were cropped.
[^analysis]: Read from the firmware images in this repository: [firmware/GS110EMX/ANALYSIS.md](firmware/GS110EMX/ANALYSIS.md).
[^support]: Netgear, GS110EMX support page, read 30 Dec 2026. <https://www.netgear.com/support/product/gs110emx>
[^ds2022]: Netgear, GS110EMX/GS110MX data sheet, `DS-GS110EMX/GS110MX -30Jun22`. <https://www.netgear.com/images/datasheet/switches/webmanagedswitches/gs110emx_gs110mx.pdf>
[^ds2017]: Netgear, GS110EMX/GS110MX data sheet, copyright 2017. <https://www.netgear.com/images/datasheet/switches/GS110EMX_GS110MX_DS.pdf>
[^um]: Netgear, GS110EMX User Manual, 202-11810-05, November 2021. <https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_UM_EN.pdf>
[^ig]: Netgear, GS110EMX Installation Guide, November 2018. <https://www.downloads.netgear.com/files/GDC/GS110EMX/GS110EMX_IG_EN.pdf>
[^n1028]: Netgear, GS110EMX Firmware Version 1.0.2.8. <https://kb.netgear.com/000065940>
[^n1027]: Netgear, GS110EMX Firmware Version 1.0.2.7. <https://kb.netgear.com/000065546/GS110EMX-Firmware-Version-1-0-2-7>
[^n1014]: Netgear, GS110EMX Firmware Version 1.0.1.4. <https://kb.netgear.com/000061329/GS110EMX-Firmware-Version-1-0-1-4>
[^n1002]: Netgear, GS110EMX Firmware Version 1.0.0.2. <https://kb.netgear.com/000049342>
[^psv]: Netgear, Security Advisory PSV-2020-0305, published 2020-09-17. <https://kb.netgear.com/000062332/Security-Advisory-for-Authentication-Bypass-on-Some-Smart-Managed-Plus-Switches-PSV-2020-0305>
[^cves]: OpenCVE, list for Netgear GS110EMX firmware, read 30 Dec 2026. <https://app.opencve.io/cve/?product=gs110emx_firmware&vendor=netgear>
[^gpl]: Netgear, Open Source Code for Programmers (GPL), read 30 Dec 2026. <https://www.downloads.netgear.com/files/GDC/2649_GPLv1.html>
[^sth]: Rohit Kumar, ServeTheHome, "Netgear GS110EMX Review: A Managed GS110MX Switch", 23 Jan 2020. <https://www.servethehome.com/netgear-gs110emx-review-a-managed-gs110mx-switch/>
[^tid]: TechInfoDepot, "Netgear GS110EMX", read 30 Dec 2026. <https://techinfodepot.shoutwiki.com/wiki/Netgear_GS110EMX>
[^dts]: Linux, `armada-381-netgear-gs110emx.dts`, read 30 Dec 2026. <https://github.com/torvalds/linux/blob/master/arch/arm/boot/dts/marvell/armada-381-netgear-gs110emx.dts>
[^dts-commit]: Marcel Ziswiler, "ARM: dts: mvebu: add device tree for netgear gs110emx switch", Linux commit `bf05b706a6ea`, 7 Oct 2021. <https://github.com/torvalds/linux/commit/bf05b706a6eaf769b7a99c475ac702b7e29fc25a>
[^dts-merge]: Arnd Bergmann, merge of `mvebu-dt-5.16-1`, Linux commit `9b9a7ea8ec88`, 20 Oct 2021. <https://github.com/torvalds/linux/commit/9b9a7ea8ec880ccc48dca18d269d44c34e644c99>
[^owrt27213]: Pierre S, OpenWrt pull request 27213, commit messages read 30 Dec 2026. <https://github.com/openwrt/openwrt/pull/27213>
[^owrt28090]: Nick Brackley, OpenWrt pull request 28090, commit `46b9065` read 30 Dec 2026. <https://github.com/openwrt/openwrt/pull/28090>
[^lib-model]: python-netgear-switch-library, GS110EMX page. <https://github.com/mithro/python-netgear-switch-library/blob/main/docs/models/gs110emx.rst>
[^lib-nsdp]: python-netgear-switch-library, NSDP page. <https://github.com/mithro/python-netgear-switch-library/blob/main/docs/protocols/nsdp.rst>
[^lib-gambit]: python-netgear-switch-library, GAMBIT login page. <https://github.com/mithro/python-netgear-switch-library/blob/main/docs/protocols/http/gambit.rst>
[^lib-auth]: python-netgear-switch-library, notes in `auth.py`. <https://github.com/mithro/python-netgear-switch-library/blob/main/src/netgear_switch/protocols/nsdp/auth.py>
[^lib-sweep]: python-netgear-switch-library, tag inventory in `nsdp_read.py`. <https://github.com/mithro/python-netgear-switch-library/blob/main/src/netgear_switch/nsdp_read.py>
[^lib-endpoints]: python-netgear-switch-library, notes in `endpoints.py`. <https://github.com/mithro/python-netgear-switch-library/blob/main/src/netgear_switch/protocols/http/endpoints.py>
[^go-findings]: go-netgear-switch-library, hardware findings. <https://github.com/mithro/go-netgear-switch-library/blob/main/docs/hardware-findings.md>
[^pr17]: python-netgear-switch-library, pull request 17. <https://github.com/mithro/python-netgear-switch-library/pull/17>
[^pr18]: python-netgear-switch-library, pull request 18. <https://github.com/mithro/python-netgear-switch-library/pull/18>
[^pr19]: python-netgear-switch-library, pull request 19. <https://github.com/mithro/python-netgear-switch-library/pull/19>
[^i20]: python-netgear-switch-library, issue 20. <https://github.com/mithro/python-netgear-switch-library/issues/20>
[^i22]: python-netgear-switch-library, issue 22. <https://github.com/mithro/python-netgear-switch-library/issues/22>
[^i23]: python-netgear-switch-library, issue 23. <https://github.com/mithro/python-netgear-switch-library/issues/23>
