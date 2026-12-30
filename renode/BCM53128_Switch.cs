//
// Broadcom BCM53128 switch core: registers, PHYs, ports, address table and forwarding.
//
// Register numbers and bits are those of Linux's drivers/net/dsa/b53/b53_regs.h.
// VLANs, port states, mirroring and flood masks are stored but do not affect forwarding.
//
using System;
using System.Collections.Generic;
using System.Linq;

using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Network;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.Network
{
    // One RJ45 port.  The link is up while something is attached to the port.
    // Registered on the system bus only so that Renode can find it.
    public class BCM53128_Port : IMACInterface, IBytePeripheral, IKnownSize
    {
        public void Reset()
        {
        }

        public void ReceiveFrame(EthernetFrame frame) => Received?.Invoke(frame.Bytes);

        public void Send(byte[] data)
        {
            // Ethernet's minimum is 60 bytes plus checksum
            if(data.Length < 60)
            {
                Array.Resize(ref data, 60);
            }
            EthernetFrame frame;
            try
            {
                if(!EthernetFrame.TryCreateEthernetFrame(data, false, out frame))
                {
                    this.Log(LogLevel.Warning, "Could not send a frame of {0} bytes", data.Length);
                    return;
                }
            }
            catch(Exception e)
            {
                // Renode's packet library throws, for example, for a wrong IP header length.  An
                // exception here would end Renode, because this runs on the CPU's thread.
                this.Log(LogLevel.Warning, "Could not send a frame of {0} bytes: {1}", data.Length, e.Message);
                return;
            }
            FrameReady?.Invoke(frame);
        }

        public byte ReadByte(long offset) => 0;

        public void WriteByte(long offset, byte value)
        {
        }

        public long Size => 1;

        // Ports of a switch have no address of their own
        public MACAddress MAC { get; set; }

        public bool LinkUp => FrameReady != null;

        public Action<byte[]> Received { get; set; }

        public event Action<EthernetFrame> FrameReady;
    }
}

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Switch registers, addressed by page and register as in Linux's b53 driver.
    // On the system bus, byte n of a page is at page * 0x100 + n, low byte first.
    public class BCM53128_Switch : IBytePeripheral, IKnownSize
    {
        public BCM53128_Switch(Network.BCM53128_Port port1, Network.BCM53128_Port port2, Network.BCM53128_Port port3,
            Network.BCM53128_Port port4, Network.BCM53128_Port port5, Network.BCM53128_Port port6,
            Network.BCM53128_Port port7, Network.BCM53128_Port port8)
        {
            ports = new[] { port1, port2, port3, port4, port5, port6, port7, port8 };
            for(var i = 0; i < ports.Length; i++)
            {
                var port = i;
                ports[i].Received = frame => ReceiveFromPort(port, frame);
            }
            Reset();
        }

        public void Reset()
        {
            Array.Clear(data, 0, data.Length);
            Array.Clear(vlans, 0, vlans.Length);
            lock(addresses)
            {
                addresses.Clear();
            }
            lock(waiting)
            {
                waiting.Clear();
            }
            seen.Clear();
            ResetButtonPressed = resetButtonPressed;
        }

        // The firmware restores factory defaults after ten reads 200 ms apart with this bit clear
        public bool ResetButtonPressed
        {
            get => resetButtonPressed;
            set
            {
                resetButtonPressed = value;
                data[0x0180] = (byte)((data[0x0180] & ~0x10) | (value ? 0 : 0x10));
            }
        }

        public byte ReadByte(long offset) => data[offset];

        public void WriteByte(long offset, byte value) => data[offset] = value;

        public long Size => data.Length;

        public byte ReadByte(int page, int register) => data[(page << 8) | register];

        // Values are most significant byte first, the way the firmware keeps them
        public byte[] Read(int page, int register, int length)
        {
            if(page == 0x01)
            {
                UpdateLinkRegisters();
            }
            var result = new byte[length];
            for(var i = 0; i < length; i++)
            {
                result[length - 1 - i] = data[(page << 8) | ((register + i) & 0xff)];
            }
            this.Log(seen.Add((page << 8) | register) ? LogLevel.Debug : LogLevel.Noisy, "Read page {0:x2} register {1:x2} = {2}", page, register, BitConverter.ToString(result));
            return result;
        }

        public void Write(int page, int register, byte[] value)
        {
            this.Log(LogLevel.Debug, "Write page {0:x2} register {1:x2} = {2}", page, register, BitConverter.ToString(value));
            for(var i = 0; i < value.Length; i++)
            {
                data[(page << 8) | ((register + i) & 0xff)] = value[value.Length - 1 - i];
            }
            Execute(page, register);
        }

        // Registers that start an operation.  Linux waits for these bits to clear.
        private void Execute(int page, int register)
        {
            var offset = (page << 8) | register;
            switch(offset)
            {
            case 0x0580:    // VLAN table: index at 81, entry at 83
                if((data[offset] & 0x80) == 0)
                {
                    return;
                }
                var entry = (data[0x0581] | (data[0x0582] << 8)) & 0xfff;
                switch(data[offset] & 3)
                {
                case 0: Array.Copy(data, 0x0583, vlans, entry * 4, 4); break;
                case 1: Array.Copy(vlans, entry * 4, data, 0x0583, 4); break;
                case 2: Array.Clear(vlans, 0, vlans.Length); break;
                }
                data[offset] &= 0x7f;
                break;
            case 0x0500:    // address table: bit 0 selects reading
                if((data[offset] & 0x80) != 0)
                {
                    AccessAddressTable((data[offset] & 1) != 0);
                    data[offset] &= 0x7f;
                }
                break;
            case 0x0550:    // address table search: ends at once
                data[offset] = 0;
                break;
            case 0x0088:    // age out addresses
                data[offset] &= 0x7f;
                break;
            }
        }

        // PHY registers are 16 bits wide, at page 10 + port, register 2 * n (Linux b53)
        public ushort ReadPhy(int port, int register)
        {
            if(!IsPhyRegister(port, register, "read"))
            {
                return 0xffff;
            }
            switch(register)
            {
            case 0x01:      // IEEE 802.3 status: abilities, and link with negotiation done
                return (ushort)(0x7949 | (HasLink(port) ? 0x0024 : 0));
            case 0x19:      // Broadcom's status summary (Linux: MII_TG3_AUX_STAT): 1000 full, link
                return (ushort)(HasLink(port) ? 0x8704 : 0);
            }
            var offset = ((0x10 + port) << 8) | (register * 2);
            return (ushort)(data[offset] | (data[offset + 1] << 8));
        }

        public void WritePhy(int port, int register, ushort value)
        {
            if(!IsPhyRegister(port, register, "write"))
            {
                return;
            }
            this.Log(LogLevel.Debug, "Write PHY {0} register {1:x2} = {2:x4}", port, register, value);
            var offset = ((0x10 + port) << 8) | (register * 2);
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
        }

        private bool IsPhyRegister(int port, int register, string access)
        {
            if(port < ports.Length && register < 0x20)
            {
                return true;
            }
            this.Log(LogLevel.Warning, "Ignored {0} of PHY {1} register {2:x}: there is no such register", access, port, register);
            return false;
        }

        private readonly byte[] data = new byte[0x10000];
        private bool resetButtonPressed;
        private readonly byte[] vlans = new byte[4 * 4096];
        private readonly HashSet<int> seen = new HashSet<int>();

        // The port that leads to the 8051 ("IMP" in Broadcom's documents)
        public const int CpuPort = 8;

        public bool HasLink(int port) => port < ports.Length && ports[port].LinkUp;

        // The oldest frame waiting for the 8051, or null
        public byte[] TakeFrame(out int port)
        {
            lock(waiting)
            {
                if(waiting.Count == 0)
                {
                    port = 0;
                    return null;
                }
                var next = waiting.Dequeue();
                port = next.Item1;
                return next.Item2;
            }
        }

        // From the 8051.  portMask 0: use the address table
        public void Transmit(byte[] frame, int portMask)
        {
            this.Log(LogLevel.Debug, "8051 sends {0} bytes, ports {1:x2}", frame.Length, portMask);
            Forward(frame, portMask == 0 ? Lookup(frame, CpuPort) : portMask);
        }

        private void ReceiveFromPort(int port, byte[] frame)
        {
            if(frame.Length < 14)
            {
                return;
            }
            lock(addresses)
            {
                var source = Address(frame, 6);
                if((source & Multicast) == 0 && (!addresses.TryGetValue(source, out var entry) || (entry & EntryStatic) == 0))
                {
                    addresses[source] = EntryValid | EntryAge | (uint)port;
                }
            }
            var destinations = Lookup(frame, port);
            Forward(frame, destinations);
            if((destinations & (1 << CpuPort)) != 0)
            {
                lock(waiting)
                {
                    if(waiting.Count < MaximumWaiting)
                    {
                        waiting.Enqueue(Tuple.Create(port, frame));
                    }
                }
            }
        }

        private void Forward(byte[] frame, int portMask)
        {
            for(var i = 0; i < ports.Length; i++)
            {
                if((portMask & (1 << i)) != 0 && ports[i].LinkUp)
                {
                    ports[i].Send(frame);
                }
            }
        }

        private int Lookup(byte[] frame, int source)
        {
            var destination = Address(frame, 0);
            var mask = 0x1ff;
            lock(addresses)
            {
                if(addresses.TryGetValue(destination, out var entry))
                {
                    mask = (destination & Multicast) != 0 ? (int)(entry & 0x1ff) : 1 << (int)(entry & 0xf);
                }
            }
            return mask & ~(1 << source);
        }

        private static ulong Address(byte[] frame, int offset) => frame.Skip(offset).Take(6).Aggregate(0ul, (a, b) => (a << 8) | b);

        // Page 05: MAC address at 02, VLAN at 08, four entries at 10 + 10 * n (address, VLAN, then
        // port and flags at 18 + 10 * n).  The table is not split by VLAN here.
        private void AccessAddressTable(bool read)
        {
            var address = Number(0x0502, 6);
            lock(addresses)
            {
                if(read)
                {
                    Array.Clear(data, 0x0510, 0x40);
                    if(addresses.TryGetValue(address, out var found))
                    {
                        SetNumber(0x0510, 8, address | (Number(0x0508, 2) << 48));
                        SetNumber(0x0518, 4, found);
                    }
                    return;
                }
                for(var i = 0; i < 4; i++)
                {
                    var key = Number(0x0510 + i * 0x10, 6);
                    var entry = (uint)Number(0x0518 + i * 0x10, 4);
                    if((entry & EntryValid) != 0)
                    {
                        addresses[key] = entry;
                        this.Log(LogLevel.Debug, "Address table: {0:x12} = {1:x8}", key, entry);
                    }
                    else if(key == address)
                    {
                        addresses.Remove(key);
                    }
                }
            }
        }

        // Every port with a link runs at 1000 Mbit/s full duplex
        private void UpdateLinkRegisters()
        {
            var links = Enumerable.Range(0, ports.Length).Where(HasLink).Aggregate(0ul, (a, i) => a | (1ul << i));
            SetNumber(0x0100, 2, links);
            SetNumber(0x0104, 4, Enumerable.Range(0, ports.Length).Where(HasLink).Aggregate(0ul, (a, i) => a | (2ul << (2 * i))));
            SetNumber(0x0108, 2, links);
        }

        private ulong Number(int offset, int length) =>
            Enumerable.Range(0, length).Aggregate(0ul, (a, i) => a | ((ulong)data[offset + i] << (8 * i)));

        private void SetNumber(int offset, int length, ulong value)
        {
            for(var i = 0; i < length; i++)
            {
                data[offset + i] = (byte)(value >> (8 * i));
            }
        }

        private readonly Network.BCM53128_Port[] ports;
        private readonly Dictionary<ulong, uint> addresses = new Dictionary<ulong, uint>();
        private readonly Queue<Tuple<int, byte[]>> waiting = new Queue<Tuple<int, byte[]>>();

        private const ulong Multicast = 1ul << 40;
        private const uint EntryAge = 1 << 14, EntryStatic = 1 << 15, EntryValid = 1 << 16;
        private const int MaximumWaiting = 16;
    }
}
