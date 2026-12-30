"""A small network host for testing the switch firmware.

It talks through a Renode network interface tester attached to a switch port.
Every request is built here, and every reply comes from the firmware: nothing else
in the simulation answers for it.  The checksums of the replies are checked, but the
chip model fills them in, so that is a test of the model.
"""
import struct

from robot.api import logger
from robot.libraries.BuiltIn import BuiltIn

BROADCAST = b"\xff" * 6
PEER_MAC = bytes.fromhex("020000000099")
FIN, SYN, PSH, ACK = 1, 2, 8, 16


def ip_bytes(text):
    return bytes(int(x) for x in text.split("."))


def ip_text(data):
    return ".".join(str(x) for x in data)


def checksum(data):
    if len(data) % 2:
        data += b"\0"
    total = sum(struct.unpack(f">{len(data) // 2}H", data))
    while total >> 16:
        total = (total & 0xFFFF) + (total >> 16)
    return total ^ 0xFFFF


def pseudo_header(src, dst, protocol, length):
    return src + dst + struct.pack(">BBH", 0, protocol, length)


class Frame:
    """A received frame.  Raises AssertionError if a checksum is wrong."""

    def __init__(self, data):
        self.data = data
        self.dst, self.src = data[:6], data[6:12]
        self.type = struct.unpack(">H", data[12:14])[0]
        self.protocol = None
        self.body = data[14:]
        if self.type != 0x0800:
            return
        header = (data[14] & 15) * 4
        length = struct.unpack(">H", data[16:18])[0]
        packet = data[14 : 14 + length]
        assert len(packet) == length, "IP packet is cut short"
        assert checksum(packet[:header]) == 0, "bad IP header checksum"
        self.protocol = packet[9]
        self.ip_src, self.ip_dst = packet[12:16], packet[16:20]
        self.body = packet[header:]
        if self.protocol == 1:
            assert checksum(self.body) == 0, "bad ICMP checksum"
        elif self.protocol in (6, 17):
            is_unchecked = self.protocol == 17 and self.body[6:8] == b"\0\0"
            pseudo = pseudo_header(self.ip_src, self.ip_dst, self.protocol, len(self.body))
            assert is_unchecked or checksum(pseudo + self.body) == 0, "bad TCP or UDP checksum"
            self.sport, self.dport = struct.unpack(">HH", self.body[:4])
            if self.protocol == 17:
                self.payload = self.body[8:]
            else:
                self.seq, self.ack = struct.unpack(">II", self.body[4:12])
                self.payload = self.body[(self.body[12] >> 4) * 4 :]
                self.flags = self.body[13]


class network_peer:
    ROBOT_LIBRARY_SCOPE = "TEST"

    def __init__(self):
        self.ip = ip_bytes("0.0.0.0")
        self.next_port = 40000

    # Link layer

    def connect_peer(self, port, ip="0.0.0.0"):
        """Plug the peer into a switch port, for example sysbus.port1."""
        self.tester = BuiltIn().run_keyword("Create Network Interface Tester", port)
        self.ip = ip_bytes(ip)

    def send(self, dst, ethertype, payload):
        data = (dst + PEER_MAC + struct.pack(">H", ethertype) + payload).ljust(60, b"\0")
        logger.debug(f"sent {data.hex()}")
        BuiltIn().run_keyword("Send Frame", data.hex(), f"testerId={self.tester}")

    def receive(self, accept, timeout, what):
        """Return the first frame for which accept(frame) is true.  Others are ignored."""
        for _ in range(200):
            try:
                packet = BuiltIn().run_keyword("Wait For Outgoing Packet", str(timeout), f"testerId={self.tester}")
            except Exception as e:
                raise AssertionError(f"no {what}: {e}") from None
            logger.debug(f"received {packet['Bytes'].hex()}")
            frame = Frame(packet["Bytes"])
            assert frame.src != PEER_MAC, "the peer's own frame came back"
            if accept(frame):
                return frame
        raise AssertionError(f"no {what} in 200 frames")

    def send_ip(self, dst_mac, dst, protocol, body, src=None):
        src = self.ip if src is None else src
        header = struct.pack(">BBHHHBBH", 0x45, 0, 20 + len(body), 1, 0, 64, protocol, 0) + src + dst
        header = header[:10] + struct.pack(">H", checksum(header)) + header[12:]
        self.send(dst_mac, 0x0800, header + body)

    def send_udp(self, dst_mac, dst, sport, dport, payload):
        body = struct.pack(">HHHH", sport, dport, 8 + len(payload), 0) + payload
        value = checksum(pseudo_header(self.ip, dst, 17, len(body)) + body) or 0xFFFF
        self.send_ip(dst_mac, dst, 17, body[:6] + struct.pack(">H", value) + body[8:])

    # ARP and ping

    def resolve_address(self, ip, tries=5):
        """ARP for ip and return the MAC address.

        Asks once a second like a normal host: the firmware ignores requests that
        arrive in the millisecond before it starts using a new address.
        """
        target = ip_bytes(ip)
        request = struct.pack(">HHBBH", 1, 0x0800, 6, 4, 1) + PEER_MAC + self.ip + bytes(6) + target
        for attempt in range(tries):
            self.send(BROADCAST, 0x0806, request)
            try:
                reply = self.receive(
                    lambda f: f.type == 0x0806 and f.body[6:8] == b"\0\2" and f.body[14:18] == target,
                    1, f"ARP reply from {ip}")
                break
            except AssertionError:
                if attempt == tries - 1:
                    raise
        assert reply.dst == PEER_MAC and reply.body[18:28] == PEER_MAC + self.ip, "ARP reply is not for the peer"
        assert reply.src == reply.body[8:14], "ARP reply names another sender"
        return reply.src.hex(":")

    def ping(self, ip, mac, timeout=5):
        """Send an echo request and check that the same data comes back."""
        data = bytes(range(0x20, 0x58))
        body = struct.pack(">BBHHH", 8, 0, 0, 0x1234, 1) + data
        body = body[:2] + struct.pack(">H", checksum(body)) + body[4:]
        self.send_ip(bytes.fromhex(mac.replace(":", "")), ip_bytes(ip), 1, body)
        reply = self.receive(lambda f: f.protocol == 1 and f.ip_src == ip_bytes(ip), timeout, f"ping reply from {ip}")
        assert reply.body[:2] == b"\0\0" and reply.body[4:] == body[4:], f"wrong ping reply {reply.body.hex()}"
        assert reply.dst == PEER_MAC and reply.ip_dst == self.ip, "ping reply is not for the peer"

    # LLDP

    def wait_for_port_description(self, timeout=5):
        """Return the port description from the switch's next LLDP frame."""
        body = self.receive(lambda f: f.type == 0x88CC, timeout, "LLDP frame").body
        while True:
            kind, length = body[0] >> 1, (body[0] & 1) << 8 | body[1]
            if kind == 4:
                return body[2 : 2 + length].decode("ascii")
            assert kind != 0, "LLDP frame has no port description"
            body = body[2 + length :]

    # DHCP

    def serve_address(self, ip, timeout=10):
        """Act as DHCP server for one client.  Return the client's MAC address."""
        discover, options = self.receive_dhcp(1, timeout, "DHCP discover")
        self.send_dhcp(discover, 2, ip)
        request, options = self.receive_dhcp(3, timeout, "DHCP request")
        assert options.get(50) == ip_bytes(ip), f"client asked for {options.get(50)}, not for the offered address"
        assert options.get(54) == self.ip, "client did not name this server"
        assert request[4:8] == discover[4:8], "client changed the transaction number"
        self.send_dhcp(request, 5, ip)
        return request[28:34].hex(":")

    def receive_dhcp(self, kind, timeout, what):
        def accept(frame):
            return (frame.protocol == 17 and (frame.sport, frame.dport) == (68, 67)
                    and self.dhcp_options(frame.payload).get(53) == bytes([kind]))

        message = self.receive(accept, timeout, what).payload
        return message, self.dhcp_options(message)

    @staticmethod
    def dhcp_options(message):
        assert message[236:240] == b"\x63\x82\x53\x63", "DHCP magic number missing"
        options, pos = {}, 240
        while message[pos] != 255:
            if message[pos] == 0:
                pos += 1
                continue
            length = message[pos + 1]
            options[message[pos]] = message[pos + 2 : pos + 2 + length]
            pos += 2 + length
        return options

    def send_dhcp(self, request, kind, ip):
        message = b"\2" + request[1:4] + request[4:8] + bytes(8) + ip_bytes(ip) + self.ip + bytes(4) + request[28:236]
        message += b"\x63\x82\x53\x63"
        for code, value in ((53, bytes([kind])), (54, self.ip), (51, struct.pack(">I", 3600)),
                            (1, ip_bytes("255.255.255.0")), (3, self.ip)):
            message += bytes([code, len(value)]) + value
        self.send_udp(BROADCAST, BROADCAST[:4], 67, 68, message + b"\xff")

    # NSDP, Netgear's discovery protocol

    def discover_switch(self, timeout=5):
        """Broadcast an NSDP read request and return the answers as a dictionary."""
        names = {1: "model", 3: "name", 4: "mac", 6: "ip", 7: "netmask", 13: "firmware"}
        request = struct.pack(">BBHI", 1, 1, 0, 0) + PEER_MAC + bytes(6) + struct.pack(">HH4sI", 0, 1, b"NSDP", 0)
        request += b"".join(struct.pack(">HH", x, 0) for x in names) + b"\xff\xff\0\0"
        self.send_udp(BROADCAST, BROADCAST[:4], 63321, 63322, request)
        reply = self.receive(
            lambda f: f.protocol == 17 and (f.sport, f.dport) == (63322, 63321), timeout, "NSDP reply").payload
        assert reply[:4] == b"\1\2\0\0", f"NSDP reply reports an error: {reply[:8].hex()}"
        assert reply[8:14] == PEER_MAC and reply[22:28] == b"\0\1NSDP", "NSDP reply is not for this request"
        result, pos = {}, 32
        while True:
            tag, length = struct.unpack(">HH", reply[pos : pos + 4])
            value = reply[pos + 4 : pos + 4 + length]
            pos += 4 + length
            if tag == 0xFFFF:
                return result
            if tag == 4:
                value = value.hex(":")
            elif tag in (6, 7):
                value = ip_text(value)
            else:
                value = value.rstrip(b"\0").decode("ascii")
            result[names.get(tag, tag)] = value

    # HTTP

    def get_web_page(self, ip, mac, path="/", timeout=5):
        """Fetch a page over a hand-made TCP connection and return the whole response."""
        address, hardware = ip_bytes(ip), bytes.fromhex(mac.replace(":", ""))
        port = self.next_port
        self.next_port += 1
        seq = 1000

        def send(flags, ack, payload=b"", options=b""):
            body = struct.pack(">HHIIBBHHH", port, 80, seq, ack, (20 + len(options)) << 2, flags, 5840, 0, 0)
            body += options + payload
            value = checksum(pseudo_header(self.ip, address, 6, len(body)) + body)
            self.send_ip(hardware, address, 6, body[:16] + struct.pack(">H", value) + body[18:])

        def receive(what):
            return self.receive(
                lambda f: f.protocol == 6 and f.ip_src == address and (f.sport, f.dport) == (80, port), timeout, what)

        send(SYN, 0, options=b"\2\4\x05\xb4")
        reply = receive("TCP connection")
        assert reply.flags & (SYN | ACK) == SYN | ACK and reply.ack == seq + 1, "TCP connection refused"
        seq += 1
        expected = (reply.seq + 1) & 0xFFFFFFFF
        send(ACK, expected)
        request = f"GET {path} HTTP/1.1\r\nHost: {ip}\r\nConnection: close\r\n\r\n".encode()
        send(PSH | ACK, expected, request)
        seq += len(request)
        response = b""
        while True:
            segment = receive(f"more of the page after {len(response)} bytes")
            assert not segment.flags & 4, f"connection reset after {len(response)} bytes"
            if segment.seq == expected:
                response += segment.payload
                expected = (expected + len(segment.payload)) & 0xFFFFFFFF
                if segment.flags & FIN:
                    send(FIN | ACK, (expected + 1) & 0xFFFFFFFF)
                    return response.decode("latin-1")
            if segment.payload:
                send(ACK, expected)
