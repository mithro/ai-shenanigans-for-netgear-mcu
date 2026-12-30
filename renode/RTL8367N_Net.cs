//
// Realtek RTL8367N network side: the ports, the access control list (ACL) that
// picks frames for the 8051, and the packet DMA between the switch and the 8051.
//
// Register numbers and table formats that OpenWrt's rtl8367b.c, Linux's
// rtl8365mb.c and tag_rtl8_4.c do not cover were worked out from what the GS105PE
// firmware reads and writes; those are marked "inferred".  The packet DMA is close
// to the one of the RTL837x described by RTLPlayground (doc/CpuPort.md).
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
    public class RTL8367N_Port : IMACInterface, IBytePeripheral, IKnownSize
    {
        public void Reset()
        {
        }

        public void ReceiveFrame(EthernetFrame frame)
        {
            byte[] data;
            try
            {
                data = frame.Bytes;
            }
            catch(Exception e)
            {
                // Renode's packet library also throws here for some frames with broken contents
                this.Log(LogLevel.Warning, "Could not read a received frame: {0}", e.Message);
                return;
            }
            Received?.Invoke(data);
        }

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

        public bool LinkUp => FrameReady != null && !Unplugged;

        // Pulls the cable while the simulation runs
        public bool Unplugged
        {
            get => unplugged;
            set
            {
                unplugged = value;
                LinkChanged?.Invoke();
            }
        }

        public Action LinkChanged { get; set; }

        public Action<byte[]> Received { get; set; }

        public event Action<EthernetFrame> FrameReady;

        private bool unplugged;
    }
}

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // ACL as used by the GS105PE firmware.  Rule and action layouts are inferred from
    // the 17 rules it installs (ARP, DHCP, NSDP, broadcast, ...).
    public class RTL8367N_Acl
    {
        public enum Forward
        {
            Copy = 0,
            Redirect = 1,
            Mirror = 2,
            Trap = 3,
            None,
        }

        public RTL8367N_Acl(ushort[] registers, Dictionary<int, ushort[]> tables)
        {
            this.registers = registers;
            this.tables = tables;
        }

        // The lowest numbered matching rule that has a forwarding action decides
        public Forward Match(int port, byte[] frame, out int portMask)
        {
            portMask = 0;
            if((registers[Enable] & (1 << port)) == 0)
            {
                return Forward.None;
            }
            for(var rule = 0; rule < RuleCount; rule++)
            {
                var control = registers[RuleControl + rule / 2] >> (8 * (rule & 1));
                if((control & ForwardAction) == 0 || !Matches(rule, port, frame))
                {
                    continue;
                }
                if(!tables.TryGetValue((ActionTable << 16) | rule, out var action))
                {
                    continue;
                }
                portMask = (action[1] >> 6) & 0xff;
                return (Forward)(action[1] >> 14);
            }
            return Forward.None;
        }

        // Each rule has two entries: bits that must be 0 (at N) and bits that must be 1 (at N + 64)
        private bool Matches(int rule, int port, byte[] frame)
        {
            if(!tables.TryGetValue((RuleTable << 16) | rule | RuleCount, out var ones) || (ones[9] & 1) == 0
                || !tables.TryGetValue((RuleTable << 16) | rule, out var zeros))
            {
                return false;
            }
            // First word: port mask, tag bits (only bit 3, C-tag present, is known), template number
            var tagged = Word(frame, 12) == CTag;
            var info = tagged ? 8 : 0;
            if((ones[0] & (0x100 << port)) == 0 || (info & zeros[0] & 0xf8) != 0 || (~info & ones[0] & 0xf8) != 0)
            {
                return false;
            }
            var template = ones[0] & 7;
            if(template >= TemplateCount)
            {
                return false;
            }
            for(var i = 0; i < 8; i++)
            {
                if((ones[1 + i] | zeros[1 + i]) == 0)
                {
                    continue;
                }
                var type = (registers[Templates + template * 4 + i / 2] >> (8 * (i & 1))) & 0xff;
                var value = Field(type, frame, tagged);
                if((value & zeros[1 + i]) != 0 || (~value & ones[1 + i]) != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private int Field(int type, byte[] frame, bool tagged)
        {
            var l3 = tagged ? 18 : 14;
            var isIp = Word(frame, l3 - 2) == 0x0800;
            var l4 = l3 + (isIp ? (Byte(frame, l3) & 0xf) * 4 : 0);
            switch(type)
            {
            case 1: case 2: case 3:         // destination MAC, last two bytes first
                return Word(frame, 6 - 2 * type);
            case 4: case 5: case 6:         // source MAC
                return Word(frame, 18 - 2 * type);
            case 7:
                return Word(frame, l3 - 2);
            case 9:
                return tagged ? Word(frame, 14) : 0;
            case 0x10: case 0x11:           // IPv4 source
                return isIp ? Word(frame, l3 + 14 - 2 * (type - 0x10)) : 0;
            case 0x12: case 0x13:           // IPv4 destination
                return isIp ? Word(frame, l3 + 18 - 2 * (type - 0x12)) : 0;
            }
            if(type < 0x40 || type > 0x4f || !isIp)
            {
                return 0;
            }
            // Field selectors: format << 8 | offset
            var selector = registers[Selectors + type - 0x40];
            var offset = selector & 0xff;
            var hasPorts = Byte(frame, l3 + 9) == 6 || Byte(frame, l3 + 9) == 17;
            switch(selector >> 8)
            {
            case 0:     // the first two are the TCP/UDP source and destination port
                return hasPorts && type <= 0x41 ? Word(frame, l4 + 2 * (type - 0x40)) : 0;
            case 3:
                return Word(frame, l3 + offset);
            case 6:
                return Word(frame, l4 + offset);
            default:
                return 0;
            }
        }

        private static int Byte(byte[] data, int offset) => offset < data.Length ? data[offset] : 0;

        private static int Word(byte[] data, int offset)
        {
            return offset + 1 < data.Length ? (data[offset] << 8) | data[offset + 1] : 0;
        }

        private readonly ushort[] registers;
        private readonly Dictionary<int, ushort[]> tables;

        private const int RuleTable = 1, ActionTable = 2, RuleCount = 64, TemplateCount = 5, ForwardAction = 0x10, CTag = 0x8100;
        private const int Templates = 0x0600, RuleControl = 0x0614, Enable = 0x06d5, Selectors = 0x12e7;
    }

    // Packet DMA between the switch and the 8051's XDATA.  Frames sit in 8 KB of buffer
    // memory addressed in 8-byte slots: the receive ring from 0, then the transmit ring.
    // All registers are 8 bits wide.
    public class RTL8367N_Nic : IEmulationElement
    {
        public void Reset()
        {
            Array.Clear(buffer, 0, buffer.Length);
            Array.Clear(registers, 0, registers.Length);
            frames.Clear();
            readSlot = writeSlot = usedSlots = 0;
            transmitSlot = -1;
            sequence = 0;
            UpdateInterrupt();
        }

        public ushort Read(ushort address)
        {
            switch(address)
            {
            case RxAvailable: return (byte)usedSlots;
            case RxAvailable + 1: return (byte)(usedSlots >> 8);
            // Transmission is instantaneous, so the whole ring is always free
            case TxFree: return (byte)TxSlots;
            case TxFree + 1: return (byte)(TxSlots >> 8);
            case RxPointer: return (byte)readSlot;
            case RxPointer + 1: return (byte)(readSlot >> 8);
            case TxPointer: return (byte)TxSlot;
            case TxPointer + 1: return (byte)(TxSlot >> 8);
            default: return registers[address - Base];
            }
        }

        public void Write(ushort address, ushort value)
        {
            switch(address)
            {
            case RxDone:
                if((value & 1) != 0 && frames.Count > 0)
                {
                    var slots = frames.Dequeue();
                    readSlot = (readSlot + slots) % RxSlots;
                    usedSlots -= slots;
                }
                break;
            case TxStart:
                if((value & 1) != 0)
                {
                    Transmit();
                }
                break;
            case InterruptStatus:   // write 1 to clear
                registers[address - Base] &= (ushort)~value;
                break;
            default:
                registers[address - Base] = value;
                if(address >= TxLast && address <= RxLast + 1)
                {
                    transmitSlot = -1;  // the ring has moved
                }
                break;
            }
            UpdateInterrupt();
        }

        // SFRs B3-B7.  Bit 15 of the buffer address selects the direction.
        public void Transfer(byte[] xdata, ushort address, ushort bufferAddress, int words)
        {
            var toSwitch = (bufferAddress & 0x8000) != 0;
            var first = toSwitch ? RxSlots * 8 : 0;
            var size = (toSwitch ? TxSlots : RxSlots) * 8;
            var offset = (bufferAddress & 0x7fff) - first;
            if(offset < 0 || size <= 0)
            {
                this.Log(LogLevel.Warning, "Transfer outside the ring: {0:x4}", bufferAddress);
                return;
            }
            for(var i = 0; i < words * 8; i++)
            {
                var inBuffer = first + (offset + i) % size;
                var inXdata = (ushort)(address + i);
                if(toSwitch)
                {
                    buffer[inBuffer] = xdata[inXdata];
                }
                else
                {
                    xdata[inXdata] = buffer[inBuffer];
                }
            }
        }

        // Header: sequence number, flags (bit 0 = bad frame), 4 unknown bytes, length (big endian)
        public void Receive(byte[] frame)
        {
            var slots = 1 + (frame.Length + 7) / 8;
            if((registers[RxControl - Base] & 1) == 0 || usedSlots + slots > RxSlots)
            {
                this.Log(LogLevel.Debug, "Frame for the 8051 dropped: receiver off or full");
                return;
            }
            var data = new byte[slots * 8];
            data[0] = sequence++;
            data[6] = (byte)(frame.Length >> 8);
            data[7] = (byte)frame.Length;
            Array.Copy(frame, 0, data, 8, frame.Length);
            for(var i = 0; i < data.Length; i++)
            {
                buffer[(writeSlot * 8 + i) % (RxSlots * 8)] = data[i];
            }
            writeSlot = (writeSlot + slots) % RxSlots;
            usedSlots += slots;
            frames.Enqueue(slots);
            registers[InterruptStatus - Base] |= RxInterrupt;
            UpdateInterrupt();
        }

        public static bool Contains(ushort address) => address >= Base && address < Base + Count;

        public Action<bool> InterruptChanged { get; set; }

        public Action<byte[]> Transmitted { get; set; }

        private void Transmit()
        {
            var first = RxSlots * 8;
            var size = TxSlots * 8;
            if(size <= 0)
            {
                this.Log(LogLevel.Warning, "Transmit without a transmit ring");
                return;
            }
            var start = TxSlot * 8 - first;
            Func<int, byte> at = i => buffer[first + (start + i) % size];
            var length = (at(6) << 8) | at(7);
            if(length < 14 || length + 8 > size)
            {
                this.Log(LogLevel.Warning, "Transmit length {0} is not possible", length);
                return;
            }
            var frame = Enumerable.Range(8, length).Select(at).ToArray();
            // Inferred: the firmware always sets these three bits and leaves the IP, ICMP,
            // TCP and UDP checksums at 0, so the chip has to fill them in.  Which bit is which is not known.
            if((at(1) & 7) == 7)
            {
                FillChecksums(frame);
            }
            transmitSlot = RxSlots + (TxSlot - RxSlots + 1 + (length + 7) / 8) % TxSlots;
            Transmitted?.Invoke(frame);
        }

        private static void FillChecksums(byte[] frame)
        {
            var l3 = 14;
            if(frame.Length > 22 && frame[12] == 0x88 && frame[13] == 0x99)     // CPU tag
            {
                l3 += 8;
            }
            if(frame.Length > l3 + 4 && frame[l3 - 2] == 0x81 && frame[l3 - 1] == 0)
            {
                l3 += 4;
            }
            if(frame.Length < l3 + 20 || frame[l3 - 2] != 0x08 || frame[l3 - 1] != 0)
            {
                return;
            }
            var headerLength = (frame[l3] & 0xf) * 4;
            var length = (frame[l3 + 2] << 8) | frame[l3 + 3];
            if(headerLength < 20 || length < headerLength || l3 + length > frame.Length)
            {
                return;
            }
            SetChecksum(frame, l3, headerLength, l3 + 10, 0);
            var protocol = frame[l3 + 9];
            var isFragment = ((frame[l3 + 6] & 0x3f) | frame[l3 + 7]) != 0;
            var body = length - headerLength;
            if(isFragment || !((protocol == 1 && body >= 4) || (protocol == 6 && body >= 20) || (protocol == 17 && body >= 8)))
            {
                return;
            }
            var l4 = l3 + headerLength;
            if(protocol == 1)
            {
                SetChecksum(frame, l4, body, l4 + 2, 0);
                return;
            }
            var pseudoHeader = (uint)(protocol + body);
            for(var i = 12; i < 20; i += 2)
            {
                pseudoHeader += (uint)((frame[l3 + i] << 8) | frame[l3 + i + 1]);
            }
            SetChecksum(frame, l4, body, l4 + (protocol == 6 ? 16 : 6), pseudoHeader);
        }

        private static void SetChecksum(byte[] data, int start, int length, int position, uint sum)
        {
            data[position] = data[position + 1] = 0;
            for(var i = 0; i < length; i++)
            {
                sum += (uint)(data[start + i] << ((i & 1) == 0 ? 8 : 0));
            }
            while(sum >> 16 != 0)
            {
                sum = (sum & 0xffff) + (sum >> 16);
            }
            data[position] = (byte)(~sum >> 8);
            data[position + 1] = (byte)~sum;
        }

        private void UpdateInterrupt()
        {
            InterruptChanged?.Invoke((registers[InterruptStatus - Base] & registers[InterruptMask - Base]) != 0);
        }

        // The limits are the numbers of the last slots
        private int RxSlots => (((registers[RxLast + 1 - Base] & 0xff) << 8) | (registers[RxLast - Base] & 0xff)) + 1;

        private int TxSlots => (((registers[TxLast + 1 - Base] & 0xff) << 8) | (registers[TxLast - Base] & 0xff)) + 1 - RxSlots;

        private int TxSlot => transmitSlot < 0 ? RxSlots : transmitSlot;

        private int readSlot;
        private int writeSlot;
        private int usedSlots;
        private int transmitSlot = -1;
        private byte sequence;
        private readonly byte[] buffer = new byte[0x80000];
        private readonly ushort[] registers = new ushort[Count];
        private readonly Queue<int> frames = new Queue<int>();

        // Inferred from the firmware's receive, transmit and interrupt routines
        private const int Base = 0x1a00, Count = 0x100, RxInterrupt = 0x80;
        private const int RxAvailable = 0x1a04, TxFree = 0x1a08, RxDone = 0x1a0c, TxStart = 0x1a0d;
        private const int InterruptStatus = 0x1a0e, InterruptMask = 0x1a0f, RxControl = 0x1a15;
        private const int TxLast = 0x1a44, RxLast = 0x1a46, RxPointer = 0x1a50, TxPointer = 0x1a52;
    }
}
