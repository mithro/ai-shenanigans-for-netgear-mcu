"""Frames that a switch should survive: too short, too long, broken or simply unusual."""
import random
import struct

from robot.libraries.BuiltIn import BuiltIn

from network_peer import checksum, ip_bytes

SOURCE = bytes.fromhex("0200000000aa")
GROUP, GROUP_MAC = ip_bytes("239.1.2.3"), bytes.fromhex("01005e010203")


def ip_packet(dst_mac, dst, protocol, body, options=b""):
    header = struct.pack(">BBHHHBBH", 0x45 + len(options) // 4, 0, 20 + len(options) + len(body), 1, 0,
                         1 if protocol == 2 else 64, protocol, 0) + ip_bytes("192.168.77.9") + dst + options
    header = header[:10] + struct.pack(">H", checksum(header)) + header[12:]
    return dst_mac + SOURCE + b"\x08\0" + header + body


def igmp(kind, group, response=0):
    body = struct.pack(">BBH", kind, response, 0) + group
    return body[:2] + struct.pack(">H", checksum(body)) + body[4:]


def frames(ip, mac, count, seed=1):
    r = random.Random(seed)
    mac, ip = bytes.fromhex(mac.replace(":", "")), ip_bytes(ip)
    result = []
    for kind in (0x16, 0x12, 0x11, 0x17):       # IGMP reports, query, leave
        result.append(ip_packet(GROUP_MAC, GROUP, 2, igmp(kind, GROUP), b"\x94\x04\0\0"))
        result.append(ip_packet(GROUP_MAC, GROUP, 2, igmp(kind, GROUP)))
    result.append(ip_packet(bytes.fromhex("01005e000001"), ip_bytes("224.0.0.1"), 2, igmp(0x11, bytes(4), 100)))
    result.append(mac + SOURCE + b"\x08\0\x4f")                             # IP header of one byte
    result.append(mac + SOURCE + b"\x08\0\x45\0\xff\xff" + bytes(30))       # IP length far too large
    result += [(mac + SOURCE + b"\x08\0").ljust(n, b"\x45") for n in (1514, 1518, 1522, 1523, 2000)]
    result.append(b"\xff" * 6 + SOURCE + b"\x81\0\0\1\x08\x06" + bytes(46))                     # tagged
    result.append(bytes.fromhex("0180c2000000") + SOURCE + b"\0\x26\x42\x42\3" + bytes(43))     # spanning tree
    result.append(bytes(6) + b"\xff" * 6 + bytes(50))                                           # odd addresses
    base = list(result)
    for _ in range(count):
        choice = r.randrange(3)
        if choice == 0:
            frame = bytearray(r.choice(base))
            for _ in range(r.randrange(1, 6)):
                frame[r.randrange(len(frame))] = r.randrange(256)
            result.append(bytes(frame))
        elif choice == 1:
            start = r.choice([b"\x08\0\x45", b"\x08\x06", b"\x88\xcc", b"\x81\0"])
            result.append(mac + SOURCE + start + r.randbytes(r.randrange(1500)))
        else:
            result.append(ip_packet(mac, ip, r.choice([1, 2, 6, 17]), r.randbytes(r.randrange(60))))
    return result


def send_odd_frames(tester, ip, mac, count=100):
    """Send them all, a few milliseconds apart, and return how many Renode could not even parse."""
    refused = 0
    for frame in frames(ip, mac, int(count)):
        status = BuiltIn().run_keyword_and_return_status("Send Frame", frame.hex(), f"testerId={tester}")
        refused += not status
        BuiltIn().run_keyword("Execute Command", 'emulation RunFor "0.005"')
    return refused
