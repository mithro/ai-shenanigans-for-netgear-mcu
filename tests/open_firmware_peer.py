"""More tests for a firmware that answers ping.  See network_peer.py."""
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from network_peer import BROADCAST, PEER_MAC, BuiltIn, checksum, ip_bytes, network_peer  # noqa: E402


class open_firmware_peer(network_peer):
    ROBOT_LIBRARY_SCOPE = "TEST"

    def echo(self, ip, mac, size, sequence=1):
        """Send an echo request and return its ICMP part."""
        data = bytes((i * 7 + sequence) & 0xFF for i in range(int(size)))
        body = struct.pack(">BBHHH", 8, 0, 0, 0x4321, int(sequence)) + data
        body = body[:2] + struct.pack(">H", checksum(body)) + body[4:]
        self.send_ip(bytes.fromhex(mac.replace(":", "")), ip_bytes(ip), 1, body)
        return body

    def ping_with_size(self, ip, mac, size, sequence=1):
        """The whole reply must have the same data.  Frame checks its checksums."""
        body = self.echo(ip, mac, size, sequence)
        reply = self.receive(lambda f: f.protocol == 1 and f.ip_src == ip_bytes(ip), 5, f"reply to {size} bytes")
        assert reply.body[:2] == b"\0\0" and reply.body[4:] == body[4:], f"wrong reply to {size} bytes"

    def should_not_answer_ping(self, ip, mac):
        self.echo(ip, mac, 56)
        try:
            self.receive(lambda f: f.protocol == 1, 1, "ping reply")
        except AssertionError as e:
            assert "no ping reply" in str(e), e
            return
        raise AssertionError(f"{ip} at {mac} answered")

    def should_forward_broadcast_to(self, port):
        """Send a broadcast from the peer and expect it on another port."""
        other = BuiltIn().run_keyword("Create Network Interface Tester", port)
        payload = b"forward me".ljust(46, b"\0")
        self.send(BROADCAST, 0x88B5, payload)
        packet = BuiltIn().run_keyword("Wait For Outgoing Packet", "5", f"testerId={other}")
        assert packet["Bytes"][:60] == BROADCAST + PEER_MAC + b"\x88\xb5" + payload, "the frame was changed"
