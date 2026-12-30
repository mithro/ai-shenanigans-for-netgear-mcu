"""More tests for a firmware that answers ping.  See network_peer.py."""
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from network_peer import BROADCAST, PEER_MAC, BuiltIn, checksum, ip_bytes, network_peer  # noqa: E402

GROUP_MAC = bytes.fromhex("01005e000001")


def mac_bytes(text):
    return bytes.fromhex(text.replace(":", ""))


def ping_frame(dst_mac, src, dst, size=56, src_mac=PEER_MAC, first=0x45, total=None, fragment=0, protocol=1,
               kind=8, code=0, header_error=0):
    """A complete echo request.  The arguments with a default make a valid one."""
    options = b"\1" * ((first & 15) * 4 - 20) if first & 15 > 5 else b""
    icmp = struct.pack(">BBHHH", kind, code, 0, 0x4321, 1) + bytes(i & 0xFF for i in range(size))
    icmp = icmp[:2] + struct.pack(">H", checksum(icmp)) + icmp[4:]
    total = 20 + len(options) + len(icmp) if total is None else total
    header = struct.pack(">BBHHHBBH", first, 0, total, 1, fragment, 64, protocol, 0) + src + dst + options
    value = (checksum(header[: (first & 15) * 4]) + header_error) & 0xFFFF
    header = header[:10] + struct.pack(">H", value) + header[12:]
    return (dst_mac + src_mac + b"\x08\x00" + header + icmp).ljust(60, b"\0")


def arp_frame(src, dst, src_mac=PEER_MAC, hardware=1, operation=1):
    body = struct.pack(">HHBBH", hardware, 0x0800, 6, 4, operation) + PEER_MAC + src + bytes(6) + dst
    return (BROADCAST + src_mac + b"\x08\x06" + body).ljust(60, b"\0")


class open_firmware_peer(network_peer):
    ROBOT_LIBRARY_SCOPE = "TEST"

    def send_raw(self, frame):
        BuiltIn().run_keyword("Send Frame", frame.hex(), f"testerId={self.tester}")

    def inject(self, frame, flags=0, length=0):
        """Put a frame directly into the receive ring."""
        run = BuiltIn().run_keyword
        run("Execute Command", "pause")
        run("Execute Command", f'nic_inject "{frame.hex()}" {flags} {length}')
        run("Start Emulation")

    def expect_nothing(self, what):
        """No frame of any kind may come from the switch."""
        try:
            frame = self.receive(lambda f: True, 0.3, "frame")
        except AssertionError as e:
            assert "no frame" in str(e), f"{what}: {e}"
            return
        raise AssertionError(f"{what} was answered with {frame.data.hex()}")

    def ping_with_size(self, ip, mac, size, **changes):
        """The whole reply must have the same data.  Frame checks its checksums."""
        request = ping_frame(mac_bytes(mac), self.ip, ip_bytes(ip), int(size), **changes)
        start = 14 + (request[14] & 15) * 4 + 4         # after the ICMP checksum
        expected = request[start : start + 4 + int(size)]
        self.send_raw(request)
        reply = self.receive(lambda f: f.protocol == 1 and f.ip_src == ip_bytes(ip), 5, f"reply to {size} bytes")
        assert reply.body[:2] == b"\0\0" and reply.body[4:] == expected, f"wrong reply to {size} bytes"
        assert reply.dst == PEER_MAC and reply.src == mac_bytes(mac), "wrong Ethernet addresses"

    def ping_with_ip_options(self, ip, mac):
        self.ping_with_size(ip, mac, 40, first=0x47)

    def fill_ring_up_to_last_slot(self):
        """Send frames that the firmware ignores, so that the next header is in slot 2ff.

        A frame takes one 8-byte slot and its length in slots.  The ring has 768 slots and
        must be unused.
        """
        slots = [190, 190, 190, 100, 97]
        assert sum(slots) == 767
        for count in slots:
            self.send_raw((BROADCAST + PEER_MAC + b"\x88\xb5").ljust((count - 1) * 8, b"\0"))
            BuiltIn().run_keyword("Expect Nothing", "a frame of an unknown type")

    def ignores_bad_frames(self, ip, mac):
        """Send frames that must not be answered.  A good ping after each must be."""
        ip, mac, other = ip_bytes(ip), mac_bytes(mac), ip_bytes("192.168.0.240")

        def ping(**changes):
            return ping_frame(changes.pop("dst_mac", mac), changes.pop("src", self.ip), changes.pop("dst", ip), **changes)

        wrong = {
            "ping to another MAC address": ping(dst_mac=mac[:5] + bytes([mac[5] ^ 1])),
            "ping to the broadcast MAC address": ping(dst_mac=BROADCAST),
            "ping to another IP address": ping(dst=other),
            "ping with a wrong IP header checksum": ping(header_error=1),
            "first fragment": ping(fragment=0x2000),
            "later fragment": ping(fragment=1),
            "last fragment far away": ping(fragment=0x0100),
            "IP length larger than the frame": ping(total=200),
            "IP length much larger than the buffer": ping(total=0xFFFF),
            "IP header length below 20": ping(first=0x44),
            "IP version 6": ping(first=0x65),
            "protocol UDP": ping(protocol=17),
            "ICMP echo reply": ping(kind=0),
            "ICMP echo request with a code": ping(code=1),
            "multicast source MAC address": ping(src_mac=GROUP_MAC),
            "broadcast source MAC address": ping(src_mac=BROADCAST),
            "multicast source IP address": ping(src=ip_bytes("224.0.0.1")),
            "broadcast source IP address": ping(src=ip_bytes("255.255.255.255")),
            "ARP for another address": arp_frame(self.ip, other),
            "ARP reply": arp_frame(self.ip, ip, operation=2),
            "ARP for other hardware": arp_frame(self.ip, ip, hardware=6),
            "ARP from the broadcast MAC address": arp_frame(self.ip, ip, src_mac=BROADCAST),
        }
        for what, frame in wrong.items():
            self.send_raw(frame)
            self.expect_nothing(what)
            self.ping_with_size(".".join(map(str, ip)), mac.hex(), 56)

    def ignores_damaged_frames(self, ip, mac):
        """The same for frames that the chip should not deliver, or marks as bad.

        Returns how many frames the firmware should count as received.
        """
        good = ping_frame(mac_bytes(mac), self.ip, ip_bytes(ip))
        filler = (BROADCAST + PEER_MAC + b"\x88\xb5").ljust(1522, b"\0")
        self.inject(good)
        self.receive(lambda f: f.protocol == 1, 5, "reply to a good injected frame")
        for what, frame, flags, length in (
                ("frame marked as bad", good, 1, 0),
                # Renode refuses to send the next two through a port.  In the first one the
                # sender 8.0.0.1 looks like an echo request if the header length is believed.
                ("IP header length of 12", ping_frame(mac_bytes(mac), bytes([8, 0, 0, 1]), ip_bytes(ip), first=0x43), 0, 0),
                ("IP length without an ICMP header", ping_frame(mac_bytes(mac), self.ip, ip_bytes(ip), total=27), 0, 0),
                ("ping larger than the buffer", ping_frame(mac_bytes(mac), self.ip, ip_bytes(ip), 1700), 0, 0),
                ("frame with an impossible length", good, 0, 0xFFFF),
                ("frame of 1523 bytes", filler + b"\0", 0, 0),
                ("frame of 13 bytes", good[:13], 0, 0),
                ("frame of length 0", good, 0, 0x10000),
        ):
            self.inject(frame, flags, length)
            self.expect_nothing(what)
        self.inject(filler)
        self.expect_nothing("frame of 1522 bytes")
        self.inject(filler[:14])
        self.expect_nothing("frame of 14 bytes")
        return 5

    def should_forward_broadcast_to(self, port):
        """Send a broadcast from the peer and expect it on another port."""
        other = BuiltIn().run_keyword("Create Network Interface Tester", port)
        payload = b"forward me".ljust(46, b"\0")
        self.send(BROADCAST, 0x88B5, payload)
        packet = BuiltIn().run_keyword("Wait For Outgoing Packet", "5", f"testerId={other}")
        assert packet["Bytes"][:60] == BROADCAST + PEER_MAC + b"\x88\xb5" + payload, "the frame was changed"
