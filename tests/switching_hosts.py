"""Hosts on several switch ports that send each other marked frames.

Host N is plugged into port N and has the MAC address 02:00:00:00:01:0N.  Every frame
carries a new number, so that a check only counts the frame it sent itself.  Nothing
here forwards or answers: a frame reaches another host only through the switch.
"""
import re
import struct

from robot.api import logger
from robot.libraries.BuiltIn import BuiltIn

ETHERTYPE = 0x88B5      # for local experiments (IEEE 802)
C_TAG = 0x8100


class switching_hosts:
    ROBOT_LIBRARY_SCOPE = "TEST"

    def __init__(self):
        self.testers = {}
        self.number = 0

    @property
    def peer(self):
        return BuiltIn().get_library_instance("network_peer")

    def connect_hosts(self, *ports):
        for port in ports:
            self.testers[int(port)] = BuiltIn().run_keyword("Create Network Interface Tester", f"sysbus.port{port}")

    @staticmethod
    def host_address(host):
        return bytes([2, 0, 0, 0, 1, int(host)])

    def address(self, name):
        """A host's number, 'broadcast', or a MAC address."""
        if name == "broadcast":
            return b"\xff" * 6
        return bytes.fromhex(name.replace(":", "")) if ":" in name else self.host_address(name)

    def send_marked_frame(self, host, to, vlan=None, size=60, source=None):
        """Send one frame and return what identifies it.  vlan is 'ID' or 'ID/priority'; size excludes the checksum."""
        self.number += 1
        tag = b""
        if vlan is not None:
            number, _, priority = str(vlan).partition("/")
            tag = struct.pack(">HH", C_TAG, int(priority or 0) << 13 | int(number))
        mark = struct.pack(">HI", ETHERTYPE, 0xC0DE0000 + self.number)
        data = self.address(to) + self.address(source or str(host)) + tag + mark
        data = data.ljust(int(size), b"\x5a")
        BuiltIn().run_keyword("Send Frame", data.hex(), f"testerId={self.testers[int(host)]}")
        return data[:12], data[12 + len(tag):]

    def _collect(self, sent, wait=0.02):
        """Return who received the frame, as a sorted list of 'port' or 'port:VLAN/priority'."""
        received = []
        for port, tester in self.testers.items():
            for _ in range(500):
                try:
                    packet = BuiltIn().run_keyword("Wait For Outgoing Packet", str(wait), f"testerId={tester}")
                except Exception:   # nothing more on this port
                    break
                data, tag = packet["Bytes"], ""
                body = data[12:]
                if body[:2] == b"\x81\x00":
                    tci = struct.unpack(">H", body[2:4])[0]
                    tag = f":{tci & 0xFFF}/{tci >> 13}"
                    body = body[4:]
                # The switch's own LLDP frames start like those of a host, but come from another address
                if body[:6] != sent[1][:6] or data[6:12] != sent[0][6:]:
                    continue
                size = min(len(body), len(sent[1]))
                assert data[:12] == sent[0] and body[:size] == sent[1][:size], f"frame changed on port {port}: {data.hex()}"
                received.append(f"{port}{tag}")
        return sorted(received)

    def frame_should_reach(self, host, to, *expected, vlan=None, size=60, source=None):
        """Send a frame from a host and check exactly which hosts get it, and with which tag.

        Expected values look like '2' (no tag) or '3:10/0' (VLAN 10, priority 0).
        """
        received = self._collect(self.send_marked_frame(host, to, vlan, size, source))
        logger.info(f"host {host} to {to}, VLAN {vlan}: received by {received}")
        assert received == sorted(expected), f"frame from {host} to {to} (VLAN {vlan}) reached {received}, not {sorted(expected)}"

    def send_lldp(self, host):
        """Send an LLDP frame that announces chassis, port and lifetime of the host."""
        address = self.host_address(host)
        tlvs = [(1, b"\x04" + address), (2, b"\x03" + address), (3, struct.pack(">H", 120)), (0, b"")]
        body = b"".join(struct.pack(">H", kind << 9 | len(value)) + value for kind, value in tlvs)
        data = bytes.fromhex("0180c200000e") + address + b"\x88\xcc" + body
        data = data.ljust(60, b"\0")
        BuiltIn().run_keyword("Send Frame", data.hex(), f"testerId={self.testers[int(host)]}")
        return data[:12], data[12:]

    def lldp_should_reach_no_host(self, host):
        received = self._collect(self.send_lldp(host))
        assert not received, f"LLDP frame from {host} reached {received}"

    def offer_power(self, watts):
        """The peer announces by LLDP that it supplies this much power over the cable (IEEE 802.3at)."""
        value = bytes.fromhex("00120f 02 07 01 05 11 0064") + struct.pack(">H", int(watts) * 10)
        body = bytes.fromhex("0207040200000001 05 0403020105 06020078") + struct.pack(">H", 127 << 9 | len(value)) + value
        self.peer.send(bytes.fromhex("0180c200000e"), 0x88CC, body + b"\0\0")

    def switch_should_accept_power(self, watts):
        """Wait until the switch's own LLDP frames on the peer's port name this as the allocated power."""

        def accept(frame):
            place = frame.body.find(bytes.fromhex("fe0c00120f02"))
            return frame.type == 0x88CC and place >= 0 and frame.body[place + 12 : place + 14] == struct.pack(">H", int(watts) * 10)

        self.peer.receive(accept, 5, f"LLDP frame with {watts} W")

    # Bursts

    def burst_should_be_limited(self, host, to, receivers, kbits, count=40):
        """Send frames of 1000 bytes at two moments, 0.1 simulated seconds apart, and check what every receiver gets.

        The model lets 16000 bytes through before a limit works, and then what the rate allows
        in 0.1 seconds.  Sending while the simulation is paused makes this independent of the
        speed of the computer.  With a rate of 0, everything has to arrive.
        """
        self.number += 1
        body = struct.pack(">HI", ETHERTYPE, 0xC0DE0000 + self.number).ljust(984, b"\x5a")
        data = (self.address(to) + self.host_address(host) + body).hex()
        run = BuiltIn().run_keyword
        run("Execute Command", "pause")
        for _ in range(2):
            for _ in range(int(count) // 2):
                run("Send Frame", data, f"testerId={self.testers[int(host)]}")
            run("Execute Command", 'emulation RunFor "0.1"')
        run("Start Emulation")
        rate = float(kbits) * 125
        # The second half finds what 0.1 seconds have added to the empty bucket
        allowed = 16 + rate * 0.1 / 1000 if rate else int(count)
        assert allowed < 0.8 * int(count) or not rate, "the burst is too short to see the limit"
        for receiver in receivers.split():
            got = 0
            while True:
                try:
                    packet = run("Wait For Outgoing Packet", "0.05", f"testerId={self.testers[int(receiver)]}")
                except Exception:
                    break
                got += body[:6] in packet["Bytes"]
            logger.info(f"port {receiver}: {got} of {count} frames, allowed {allowed}")
            assert abs(got - allowed) <= (1.5 if rate else 0), f"port {receiver} got {got} of {count} frames, not {allowed}"

    # Chip tables

    def l2_entry(self, mac, vlan):
        """Read an L2 entry of a VLAN the way the firmware does and return its 6 words, or none.

        The simulation is paused, so that this does not get between the firmware's own accesses.
        """
        data = self.address(mac)
        key = [data[4] << 8 | data[5], data[2] << 8 | data[3], data[0] << 8 | data[1], 0x2000 | int(vlan)]
        command = lambda text: BuiltIn().run_keyword("Execute Command", f"sysbus.switchCore {text}")
        BuiltIn().run_keyword("Execute Command", "pause")
        # Command, status, key and result: the firmware may be between two of its own accesses
        used = [0x500, 0x502, *range(0x510, 0x514), *range(0x520, 0x526)]
        saved = [int(command(f"GetRegister {register}"), 0) for register in used]
        for i, word in enumerate(key):
            command(f"SetRegister {0x510 + i} {word}")
        command("Write 0x0500 0x0004 0")
        found = int(command("GetRegister 0x0502"), 0) & 0x1000
        words = [int(command(f"GetRegister {0x520 + i}"), 0) for i in range(6)]
        for register, word in zip(used, saved):
            command(f"SetRegister {register} {word}")
        BuiltIn().run_keyword("Start Emulation")
        return words if found else []

    # Settings pages

    def port_should_be(self, ip, mac, port, *expected):
        """Check link state and speed of a port on the status page, for example 'Up' and '1000M'."""
        page = self.peer.get_web_page(ip, mac, "/status.cgi")
        row = re.search(rf'<tr class="portID"[^>]*>(?:(?!</tr>).)*?name="port{port}".*?</tr>', page, re.S)
        assert row, f"no row for port {port} in {page}"
        cells = [value.strip() for value in re.findall(r'sel="[a-z]+">([^<]*)', row[0])]
        assert all(value in cells for value in expected), f"port {port}: {cells}, not {expected}"

    def read_statistics(self, ip, mac, port):
        """Return bytes received, bytes sent and checksum errors of a port from the statistics page."""
        page = self.peer.get_web_page(ip, mac, "/portStatistics.cgi")
        row = re.search(rf'<tr class="portID"[^>]*>\s*<td[^>]*>{port}</td>(.*?)(?=<tr class="portID"|</table>)', page, re.S)
        assert row, f"no row for port {port} in {page}"
        # V1.6.0.17 has two 32-bit halves for each number, which the page's script joins
        halves = [int(value) for value in re.findall(r'type="hidden" value="(\d+)"', row[1])]
        if not halves:
            return [int(value) for value in re.findall(r'sel="text">(\d+)', row[1])]
        assert len(halves) == 6, f"unexpected row {row[1]}"
        return [high << 32 | low for high, low in zip(halves[::2], halves[1::2])]

    def configure(self, ip, mac, path, *steps):
        """Open a page, submit its form once for every step, and wait until the firmware serves the page again.

        A step is a string of fields separated by spaces.  Like in a browser, the second
        step continues on the page that answers the first one: V1.6.0.17 forgets which VLAN
        was chosen when the page is opened again.
        """
        page = self.peer.get_web_page(ip, mac, path)
        number = re.search(r"name=['\"]?hash['\"]? id=['\"]hash['\"] value=['\"](\d+)", page)
        for step in steps:
            fields = step.split() + ([f"hash={number[1]}"] if number else [])
            answer = self.peer.post_web_form(ip, mac, path, *fields, timeout=30)
            problem = re.search(r"id='err_msg' value='([^']+)'", answer)
            assert not problem, f"{path} {step}: {problem[1]}"
        return self.peer.get_web_page(ip, mac, path, timeout=30)
