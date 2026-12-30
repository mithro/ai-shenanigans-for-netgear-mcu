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
                if body[:6] != sent[1][:6]:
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

    # Bursts

    @staticmethod
    def simulated_time():
        """Simulated seconds since the start."""
        text = BuiltIn().run_keyword("Execute Command", "machine ElapsedVirtualTime")
        hours, minutes, seconds = re.search(r"(\d+):(\d+):([\d.]+)", text).groups()
        return int(hours) * 3600 + int(minutes) * 60 + float(seconds)

    def burst_should_be_limited(self, host, to, receiver, kbits, count=100, size=996):
        """Send a burst and check that the receiver gets as much as the rate allows, or everything if kbits is 0.

        The model lets 16000 bytes through before the limit works.
        """
        self.number += 1
        body = struct.pack(">HI", ETHERTYPE, 0xC0DE0000 + self.number).ljust(int(size) - 12, b"\x5a")
        data = (self.address(to) + self.host_address(host) + body).hex()
        start = self.simulated_time()
        for _ in range(int(count)):
            BuiltIn().run_keyword("Send Frame", data, f"testerId={self.testers[int(host)]}")
        elapsed = self.simulated_time() - start
        got = 0
        while True:
            try:
                packet = BuiltIn().run_keyword("Wait For Outgoing Packet", "0.05", f"testerId={self.testers[int(receiver)]}")
            except Exception:
                break
            got += body[:6] in packet["Bytes"]
        allowed = min(int(count), (16000 + float(kbits) * 125 * elapsed) / (int(size) + 4)) if float(kbits) else int(count)
        logger.info(f"{got} of {count} frames in {elapsed} s, allowed {allowed}")
        assert abs(got - allowed) <= (3 if float(kbits) else 0), f"{got} of {count} frames in {elapsed} s, not {allowed}"
        assert allowed < 0.8 * int(count) or not float(kbits), "the burst is too short to see the limit"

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
