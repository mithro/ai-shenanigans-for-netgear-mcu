# Netgear Smart Switch Firmware Collection

All firmware files downloaded from Netgear's official support site (kb.netgear.com / downloads.netgear.com).

## GS105PE - 5-Port Gigabit Ethernet Smart Managed Plus Switch (PoE Pass-Thru)

All 10 published firmware versions:

| Version | Date | Size (bin) | KB Article |
|---------|------|-----------|------------|
| V1.4.0.2 | 2015-06-10 | 699,788 | [KB 29728](https://kb.netgear.com/29728/GS105PE-Firmware-Version-1-4-0-2) |
| V1.4.0.6 | 2015-12-28 | 706,668 | [KB 30222](https://kb.netgear.com/app/answers/detail/a_id/30222) |
| V1.4.0.9 | 2016-05-30 | 726,456 | [KB 30939](https://kb.netgear.com/app/answers/detail/a_id/30939) |
| V1.5.0.4 | 2017-02-09 | 745,128 | [KB 38422](https://kb.netgear.com/000038422/GS105PE-Firmware-Version-1-5-0-4) |
| V1.5.0.5 | 2017-12-22 | 744,180 | [KB 53860](https://kb.netgear.com/000053860/GS105PE-Firmware-Version-1-5-0-5) |
| V1.6.0.3 | 2018-09-12 | 809,220 | [KB 60281](https://kb.netgear.com/000060281/GS105PE-Firmware-Version-1-6-0-3) |
| V1.6.0.4 | 2019-02-18 | 817,728 | [KB 60850](https://kb.netgear.com/000060850/GS105PE-Firmware-Version-1-6-0-4) |
| V1.6.0.6 | 2021-09-03 | 819,464 | [KB 61257](https://kb.netgear.com/000061257/GS105PE-Firmware-Version-1-6-0-6) |
| V1.6.0.10 | 2021-09-03 | 878,924 | [KB 63990](https://kb.netgear.com/000063990/GS105PE-Firmware-Version-1-6-0-10) |
| V1.6.0.17 | 2023-04-18 | 676,288 | [KB 65637](https://kb.netgear.com/000065637/GS105PE-Firmware-Version-1-6-0-17) |

V1.5.0.4 also includes bootloader binaries (`GS105PE_loader_V1.4.0.5.bin` and `GS105PE_loader_V1.4.0.5-VB.bin`).

## GS108Ev2 - 8-Port Gigabit Ethernet Smart Managed Plus Switch (for comparison)

| Version | Date | Size (bin) | KB Article |
|---------|------|-----------|------------|
| V1.00.12 | 2013-06-11 | 262,144 | [KB 23769](https://kb.netgear.com/23769/GS108Ev2-Firmware-Version-1-00-12) |

## GS108Ev3 - 8-Port Gigabit Ethernet Smart Managed Plus Switch (for comparison)

| Version | Date | Size (bin) | KB Article |
|---------|------|-----------|------------|
| V2.06.24EN | 2023-04-18 | 720,896 | [KB 65636](https://kb.netgear.com/000065636/GS108Ev3-Firmware-Version-2-06-24) |

## GS110EMX - 8-Port Gigabit Ethernet Smart Managed Plus Switch with 2-Port 10G/Multi-Gig Uplinks

All nine published firmware versions. The date is the build timestamp inside each image, because Netgear gives no release date. What each version changed is in [gs110emx.md](../gs110emx.md#releases), and [ANALYSIS.md](GS110EMX/ANALYSIS.md) covers what is inside.

| Version | Built (UTC) | Size (image) | KB Article |
|---------|------|-----------|------------|
| V1.0.0.2 | 2017-09-08 | 5,527,504 | [KB 49342](https://kb.netgear.com/000049342) |
| V1.0.0.6 | 2017-12-11 | 5,522,944 | [KB 53132](https://kb.netgear.com/000053132) |
| V1.0.0.7 | 2018-02-02 | 5,463,424 | [KB 55589](https://kb.netgear.com/000055589) |
| V1.0.0.9 | 2018-06-14 | 5,550,904 | [KB 59540](https://kb.netgear.com/000059540/GS110EMX-Firmware-Version-1-0-0-9) |
| V1.0.1.4 | 2019-09-16 | 5,477,000 | [KB 61329](https://kb.netgear.com/000061329/GS110EMX-Firmware-Version-1-0-1-4) |
| V1.0.1.7 | 2020-08-18 | 5,476,816 | [KB 62279](https://kb.netgear.com/000062279) |
| V1.0.2.3 | 2022-01-21 | 5,478,264 | [KB 64717](https://kb.netgear.com/000064717/GS110EMX-Firmware-Version-1-0-2-3) |
| V1.0.2.7 | 2022-11-14 | 5,479,376 | [KB 65546](https://kb.netgear.com/000065546/GS110EMX-Firmware-Version-1-0-2-7) |
| V1.0.2.8 | 2023-06-19 | 5,474,072 | [KB 65940](https://kb.netgear.com/000065940) |

## Directory Structure

```
firmware/
├── GS105PE/
│   ├── GS105PE_V1.4.0.2/          # Extracted firmware + release notes
│   ├── GS105PE_V1.4.0.2.zip       # Original download
│   ├── ...                         # (10 versions total)
│   └── GS105PE_V1.6.0.17/
├── GS108Ev2/
│   ├── GS108EV2_V1.00.12/
│   └── GS108EV2_V1.00.12.zip
├── GS108Ev3/
│   ├── GS108Ev3_V2.06.24EN/
│   └── GS108Ev3_V2.06.24EN.zip
├── GS110EMX/
│   ├── ANALYSIS.md                # What is inside V1.0.2.8
│   ├── GS110EMX_V1.0.0.2/
│   ├── GS110EMX_V1.0.0.2.zip
│   ├── ...                         # (9 versions total)
│   └── GS110EMX_V1.0.2.8.zip
└── README.md
```
