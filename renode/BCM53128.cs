//
// Broadcom BCM53128: the 8051 inside the switch chip, its SPI master, block
// engine, serial port and switch registers, plus a stand-in for the mask ROM.
//
// The chip's ROM is not available and none of its code was used here.  When the
// CPU reaches a ROM entry, a C# handler does what the firmware's own code shows
// that entry must do.  docs/gs108e-hardware.md lists every entry with its evidence.
// An entry without a handler stops the CPU and says who called it.
//
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.Memory;
using Antmicro.Renode.Peripherals.UART;

namespace Antmicro.Renode.Peripherals.CPU
{
    public partial class BCM53128 : Mcs51
    {
        public BCM53128(IMachine machine, MappedMemory flash, Miscellaneous.BCM53128_Xdata xdata,
            Miscellaneous.BCM53128_Switch switchCore, UART.BCM53128_UART uart,
            string cpuType = "bcm53128") : base(machine, cpuType)
        {
            this.flash = flash;
            this.xdata = xdata.Data;
            this.switchCore = switchCore;
            this.uart = uart;
            uart.StatusChanged = value => SerialPending = value;
            RegisterRomEntries();
        }

        public override void Reset()
        {
            base.Reset();
            if(stoppedByModel)
            {
                stoppedByModel = false;
                IsHalted = false;
            }
            ClockKhz = InitialClockKhz;
            flashData = null;
            spiState = SpiIdle;
            writeEnabled = false;
            Interlocked.Exchange(ref interruptStatus, 0);
            Array.Clear(control, 0, control.Length);
            reported.Clear();
            ResetRom();
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override byte FetchCode(ushort address)
        {
            if(flashData == null && !LoadCode())
            {
                return 0;
            }
            var bank = sfr[P1];
            // The common area is visible whatever the bank is: ROM code returns through it
            if(bank == 0 || address < commonEnd)
            {
                return codeRam[address];
            }
            if(bank == RomBank)
            {
                return ReservedOpcodeByte;
            }
            int offset;
            if(bank == 1)
            {
                offset = secondBank + address - commonEnd;
                return offset < codeEnd ? codeRam[offset] : (byte)0xff;
            }
            offset = (bank << 16) | address;
            return offset < flashData.Length ? flashData[offset] : (byte)0xff;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override byte ReadXdata(ushort address) => address < 0xff00 ? xdata[address] : ReadControl((byte)address);

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override void WriteXdata(ushort address, byte value)
        {
            if(address < 0xff00)
            {
                xdata[address] = value;
                return;
            }
            WriteControl((byte)address, value);
        }

        protected override uint CodeBank(ushort address) => address < commonEnd ? 0u : sfr[P1];

        // Inferred: bit 1 of SFR B9 is set once, right after the serial port is set up.
        // It is the only candidate in the firmware for the enable bit of interrupt 11.
        protected override ushort PendingChipInterrupt =>
            (sfr[ENABLE2] & 0x02) != 0 && (Volatile.Read(ref interruptStatus) & 0x04) != 0 ? (ushort)0x5b : (ushort)0;

        // Nothing in this model raises interrupt 11, because the ROM stand-in fetches packets itself
        public void RaiseInterrupt11() => Interlocked.Or(ref interruptStatus, 0x04);

        protected override byte ReadChipSfr(byte address)
        {
            switch(address)
            {
            case SCON: return uart.Control;
            case SBUF: return uart.Data;
            case P0: case P1: case ENABLE2:
                return sfr[address];
            default:
                Report(address, $"read of SFR {address:x2}");
                return sfr[address];
            }
        }

        protected override void WriteChipSfr(byte address, byte value)
        {
            sfr[address] = value;
            switch(address)
            {
            case SCON: uart.Control = value; break;
            case SBUF: uart.Data = value; break;
            case P0: case P1: case ENABLE2:
                break;
            default:
                Report(address, $"write of SFR {address:x2} = {value:x2}");
                break;
            }
        }

        // What the boot loader leaves behind: the common area and bank 0 in RAM
        private bool LoadCode()
        {
            var contents = flash.ReadBytes(0, (int)flash.Size);
            Array.Clear(codeRam, 0, codeRam.Length);
            // Netgear's loader is not published.  Do its last step: find the image, whose
            // header has UMHD at 0E, and copy its first 64 KB block to RAM.
            var start = Enumerable.Range(0, contents.Length >> 16).Select(i => i << 16)
                .Where(i => contents.AsSpan(i + 0x0e, 4).SequenceEqual(ImageMagic)).DefaultIfEmpty(-1).First();
            if(start < 0)
            {
                this.Log(LogLevel.Error, "No GS108E firmware image in the flash: load one, then reset the machine");
                Stop();
                return false;
            }
            flashData = contents;
            this.Log(LogLevel.Info, "Firmware image at flash {0:x6}", start);
            Array.Copy(flashData, start, codeRam, 0, 0x10000);
            commonEnd = InitialCommonEnd;
            secondBank = 0;
            codeEnd = 0;
            return true;
        }

        private void Stop()
        {
            stoppedByModel = true;
            HaltNow();
        }

        private byte ReadControl(byte address)
        {
            switch(address)
            {
            case SPI_CONTROL:
                // Transfers finish at once: never busy, always ready for a byte
                return (byte)((control[SPI_CONTROL] & 0x3f) | 0x40);
            case SPI_DATA:
                return spiState == SpiReceive && spiReply.Count > 0 ? spiReply.Dequeue() : (byte)0xff;
            case INTERRUPT_STATUS:
                return (byte)Volatile.Read(ref interruptStatus);
            case COPY_START: case ENGINE_START:
                return (byte)(control[address] & 0x7f);     // done at once
            case 0x8e: case 0x8f:
                return control[address];
            default:
                Report(0x100 | address, $"read of XDATA ff{address:x2}");
                return control[address];
            }
        }

        private void WriteControl(byte address, byte value)
        {
            control[address] = value;
            switch(address)
            {
            case SPI_CONTROL:
                if((value & 0x80) != 0)
                {
                    spiState = SpiCommand;
                    spiBytes.Clear();
                    spiReply.Clear();
                }
                break;
            case SPI_DATA:
                SpiWrite(value);
                break;
            case INTERRUPT_STATUS:
                Interlocked.And(ref interruptStatus, ~value);
                break;
            case COPY_START:
                if((value & 0x80) != 0)
                {
                    CopyCode();
                }
                break;
            case COMMON_SIZE:
                commonEnd = value << 10;
                break;
            case SECOND_BANK:
                secondBank = value << 10;
                break;
            case CODE_END:
                codeEnd = Math.Min(value << 10, codeRam.Length);
                break;
            case ENGINE_START:
                if((value & 0x80) != 0)
                {
                    RunEngine(value);
                }
                break;
            case 0x01: case 0x02: case 0x03:                            // SPI: 8, bits out, bits in
            case 0x61: case 0x62: case 0x63: case 0x64: case 0x65:      // flash copy arguments
            case 0x66: case 0x67: case 0x68: case 0x69: case 0x6a: case 0x6b:
            case 0x82: case 0x83: case 0x85: case 0x86: case 0x87:      // block engine arguments
            case 0x88: case 0x89: case 0x8c: case 0x8d: case 0x8e: case 0x8f:
                break;
            default:
                Report(0x300 | address, $"write of XDATA ff{address:x2} = {value:x2}");
                break;
            }
        }

        private void CopyCode()
        {
            var source = (control[0x61] << 16) | (control[0x62] << 8) | control[0x63];
            var destination = (control[0x64] << 16) | (control[0x65] << 8) | control[0x66];
            var length = (control[0x67] << 16) | (control[0x68] << 8) | control[0x69];
            this.Log(LogLevel.Info, "Copy flash {0:x6} to code RAM {1:x5}, {2:x} bytes", source, destination, length);
            for(var i = 0; i < length && source + i < flashData.Length && destination + i < codeRam.Length; i++)
            {
                codeRam[destination + i] = flashData[source + i];
            }
        }

        // Block engine: A0 copies, 80 fills, C0 makes an Internet checksum
        private void RunEngine(byte command)
        {
            var source = (control[0x82] << 8) | control[0x83];
            var destination = (control[0x85] << 8) | control[0x86];
            var length = (control[0x88] << 8) | control[0x89];
            switch(command)
            {
            case 0xa0:
                for(var i = 0; i < length; i++)
                {
                    WriteXdata((ushort)(destination + i), ReadXdata((ushort)(source + i)));
                }
                break;
            case 0x80:
                for(var i = 0; i < length; i++)
                {
                    WriteXdata((ushort)(destination + i), control[0x87]);
                }
                break;
            case 0xc0:
                // FF8C-FF8F: 32-bit start value.  FF8E-FF8F: result, inverted: the firmware inverts
                // it back to continue a sum, and only then do the IP checksums come out right.
                var sum = ((control[0x8c] << 8) | control[0x8d]) + ((control[0x8e] << 8) | control[0x8f]);
                for(var i = 0; i < length; i++)
                {
                    sum += ReadXdata((ushort)(source + i)) << ((i & 1) == 0 ? 8 : 0);
                    sum = (sum & 0xffff) + (sum >> 16);
                }
                sum = (sum & 0xffff) + (sum >> 16);
                control[0x8e] = (byte)~(sum >> 8);
                control[0x8f] = (byte)~sum;
                break;
            default:
                this.Log(LogLevel.Error, "Unknown block engine command {0:x2} at {1:x6}", command, CodeAddress);
                break;
            }
        }

        private void SpiWrite(byte value)
        {
            if(spiState == SpiIdle || spiState == SpiReceive)
            {
                this.Log(LogLevel.Warning, "SPI data {0:x2} written outside a transfer at {1:x6}", value, CodeAddress);
                return;
            }
            spiBytes.Add(value);
            // The command byte is not counted in the number of bits to send
            if(spiBytes.Count == 1 + control[0x02] / 8)
            {
                spiState = SpiReceive;
                ExecuteFlashCommand();
            }
        }

        private void ExecuteFlashCommand()
        {
            var command = spiBytes[0];
            var receive = control[0x03] / 8;
            var address = spiBytes.Count >= 4 ? (spiBytes[1] << 16) | (spiBytes[2] << 8) | spiBytes[3] : 0;
            this.Log(LogLevel.Debug, "Flash command {0}, {1} bytes to read", BitConverter.ToString(spiBytes.ToArray()), receive);
            switch(command)
            {
            case 0x02:
                if(CheckWriteEnabled(command))
                {
                    for(var i = 4; i < spiBytes.Count; i++)
                    {
                        Program(address + i - 4, spiBytes[i]);
                    }
                }
                break;
            case 0x03:
                for(var i = 0; i < receive; i++)
                {
                    spiReply.Enqueue(address + i < flashData.Length ? flashData[address + i] : (byte)0xff);
                }
                break;
            case 0x04:
                writeEnabled = false;
                break;
            case 0x05:
                spiReply.Enqueue((byte)(writeEnabled ? 2 : 0));
                break;
            case 0x06:
                writeEnabled = true;
                break;
            case 0x20:
                if(CheckWriteEnabled(command))
                {
                    this.Log(LogLevel.Info, "Flash erase {0:x6}", address & ~0xfff);
                    for(var i = 0; i < 0x1000; i++)
                    {
                        Program((address & ~0xfff) + i, 0xff, true);
                    }
                }
                break;
            default:
                this.Log(LogLevel.Error, "Unknown flash command {0:x2} at {1:x6}", command, CodeAddress);
                break;
            }
        }

        private bool CheckWriteEnabled(byte command)
        {
            if(!writeEnabled)
            {
                this.Log(LogLevel.Warning, "Flash command {0:x2} ignored: write enable not set", command);
                return false;
            }
            writeEnabled = false;
            return true;
        }

        private void Program(int address, byte value, bool erase = false)
        {
            if(address < flashData.Length)
            {
                flashData[address] = erase ? value : (byte)(flashData[address] & value);
                flash.WriteByte(address, flashData[address]);
            }
        }

        private void Report(int key, string what)
        {
            if(reported.Add(key))
            {
                this.Log(LogLevel.Warning, "Unmodelled {0} at {1:x6}", what, CodeAddress);
            }
        }

        private byte[] flashData;
        private int commonEnd;
        private int secondBank;
        private int codeEnd;
        private int spiState;
        private bool writeEnabled;
        private int interruptStatus;     // set from other threads
        private bool stoppedByModel;
        private readonly byte[] codeRam = new byte[0x20000];
        private readonly byte[] control = new byte[256];
        private readonly List<byte> spiBytes = new List<byte>();
        private readonly Queue<byte> spiReply = new Queue<byte>();
        private readonly HashSet<int> reported = new HashSet<int>();
        private readonly MappedMemory flash;
        private readonly byte[] xdata;
        private readonly Miscellaneous.BCM53128_Switch switchCore;
        private readonly UART.BCM53128_UART uart;

        private static readonly byte[] ImageMagic = { (byte)'U', (byte)'M', (byte)'H', (byte)'D' };
        private const int InitialCommonEnd = 0x4000;
        private const uint InitialClockKhz = 125000;    // until the firmware sets up the serial port
        private const byte RomBank = 0xff, ReservedOpcodeByte = 0xa5;
        private const byte P0 = 0x80, P1 = 0x90, SCON = 0x98, SBUF = 0x99, ENABLE2 = 0xb9;
        private const byte SPI_CONTROL = 0x00, SPI_DATA = 0x04, INTERRUPT_STATUS = 0x12;
        private const byte COMMON_SIZE = 0x35, SECOND_BANK = 0x38, CODE_END = 0x3f, COPY_START = 0x60, ENGINE_START = 0x80;
        private const int SpiIdle = 0, SpiCommand = 1, SpiReceive = 2;
    }

    // The stand-in for the mask ROM
    public partial class BCM53128
    {
        // The CPU stops at an entry whose effect is not known.  Set this to experiment with what
        // comes after it: the entry then returns without doing anything, with a warning.
        public bool SkipUnknownRom { get; set; }

        // Every ROM entry used so far, with the number of calls
        public string RomTrace => string.Join("\n", romCalls.OrderBy(x => x.Key).Select(x => $"{x.Key:x4} {romEntries[x.Key].Name}: {x.Value}"));

        protected override void ReservedOpcode()
        {
            var entry = (ushort)((uint)PC.RawValue - 1);
            if(sfr[P1] != RomBank || entry < commonEnd)
            {
                base.ReservedOpcode();
                return;
            }
            if(IsHalted)
            {
                SetPc(entry);
                return;
            }
            stoppedByModel = false;
            // A stopped entry can be tried again, so it must find its arguments where they were
            var argumentsHigh = ReadIram(0x22);
            var argumentsLow = ReadIram(0x23);
            try
            {
                RunRomEntry(entry);
            }
            catch(RomStopException e)
            {
                WriteIram(0x22, argumentsHigh);
                WriteIram(0x23, argumentsLow);
                StopInRom(entry, e.Message);
            }
        }

        private void RunRomEntry(ushort entry)
        {
            bool finished;
            if(entry == RomResume)
            {
                if(romFrames.Count == 0 || romFrames.Peek().StackPointer != sfr[SP])
                {
                    throw new RomStopException("ROM code resumed with the wrong stack pointer");
                }
                finished = romFrames.Pop().Continue();
            }
            else if(romEntries.TryGetValue(entry, out var handler))
            {
                romCalls.TryGetValue(entry, out var count);
                romCalls[entry] = count + 1;
                this.Log(LogLevel.Noisy, "ROM {0:x4} {1} from {2}", entry, handler.Name, RomCaller());
                finished = handler.Run();
            }
            else
            {
                throw new RomStopException($"ROM entry {entry:x4} has no stand-in");
            }
            if(finished)
            {
                RomReturn();
            }
        }

        private void StopInRom(ushort entry, string reason)
        {
            SetPc(entry);
            this.Log(LogLevel.Error, "{0}; called from {1}; {2}", reason, RomCaller(), DumpState());
            Stop();
        }

        // At a ROM entry the stack holds the caller's address, then what the bank switch pushed
        private string RomCaller()
        {
            var sp = sfr[SP];
            var restore = (ReadIram(sp) << 8) | ReadIram(sp - 1);
            var caller = ((ReadIram(sp - 2) << 8) | ReadIram(sp - 3)) - 3;
            // The jumps may go round in circles if this is not a bank switch
            for(var i = 0; i < 4 && restore < commonEnd && (codeRam[restore] == 0x80 || codeRam[restore] == 0x02); i++)   // SJMP, LJMP
            {
                restore = codeRam[restore] == 0x02 ? (codeRam[restore + 1] << 8) | codeRam[restore + 2]
                    : (restore + 2 + (sbyte)codeRam[restore + 1]) & 0xffff;
            }
            // The restore entry is MOV 1F,#n / MOV P1,#bank / RET
            var bank = restore < commonEnd && codeRam[restore] == 0x75 && codeRam[restore + 4] == P1 ? codeRam[restore + 5] : 0;
            return caller < commonEnd ? $"common:{caller:x4}" : $"{bank:x}:{caller:x4}";
        }

        private void RomReturn()
        {
            var high = ReadIram(sfr[SP]--);
            SetPc((ushort)((high << 8) | ReadIram(sfr[SP]--)));
        }

        // Calls a function in the common area, or a bank switch stub there, from ROM code
        private bool CallFirmware(ushort address, Func<bool> then)
        {
            romFrames.Push(new RomFrame { StackPointer = sfr[SP], Continue = then });
            WriteIram(++sfr[SP], unchecked((byte)RomResume));
            WriteIram(++sfr[SP], RomResume >> 8);
            SetPc(address);
            return false;
        }

        private void SetPc(ushort address) => PC = address;

        // Keil C51 calling convention.  R1-R7 of the current register bank; further arguments
        // are on the XDATA stack whose pointer is in IRAM 22/23, removed by the called function.
        private byte R(int n) => ReadIram((sfr[PSW] & 0x18) + n);

        private void SetR(int n, int value) => WriteIram((sfr[PSW] & 0x18) + n, (byte)value);

        private int IntArgument2 => (R(4) << 8) | R(5);

        private uint LongArgument1 => (uint)((R(4) << 24) | (R(5) << 16) | (R(6) << 8) | R(7));

        private GenericPointer PointerArgument => new GenericPointer { Type = R(3), Address = (ushort)((R(2) << 8) | R(1)) };

        private uint PopArgument(int size)
        {
            var sp = (ushort)((ReadIram(0x22) << 8) | ReadIram(0x23));
            var value = 0u;
            for(var i = 0; i < size; i++)
            {
                value = (value << 8) | ReadXdata(sp++);
            }
            WriteIram(0x22, (byte)(sp >> 8));
            WriteIram(0x23, (byte)sp);
            return value;
        }

        private GenericPointer PopPointer()
        {
            var v = PopArgument(3);
            return new GenericPointer { Type = (byte)(v >> 16), Address = (ushort)v };
        }

        private byte ReadPointer(GenericPointer p, int offset)
        {
            var address = (ushort)(p.Address + offset);
            switch(p.Type)
            {
            case 0x00: return ReadIram(address);
            case 0x01: return ReadXdata(address);
            case 0xff: return FetchCode(address);
            default: throw new RomStopException($"Read through a generic pointer of unknown type {p.Type:x2}");
            }
        }

        private void WritePointer(GenericPointer p, int offset, byte value)
        {
            var address = (ushort)(p.Address + offset);
            switch(p.Type)
            {
            case 0x00: WriteIram(address, value); break;
            case 0x01: WriteXdata(address, value); break;
            default: throw new RomStopException($"Write through a generic pointer of type {p.Type:x2}");
            }
        }

        private static int PortBit(int port) => port < 8 ? 1 << port : 0;

        private bool Succeed()
        {
            SetR(7, 0);
            return true;
        }

        private void Rom(ushort address, string name, Func<bool> run) => romEntries[address] = new RomEntry { Name = name, Run = run };

        // An entry that takes no arguments and whose effect is not visible in the firmware.  The
        // stand-in cannot know what the ROM does here, so it stops unless told to skip.
        private void RomUnknown(ushort address, string name, Func<bool> run = null) => Rom(address, name + " (effect unknown)", () =>
        {
            if(!SkipUnknownRom)
            {
                throw new RomStopException($"ROM entry {address:x4} ({name}): effect unknown");
            }
            if(reported.Add(0x10000 | address))
            {
                this.Log(LogLevel.Warning, "ROM entry {0:x4} ({1}): effect unknown, returning without doing it", address, name);
            }
            return run == null || run();
        });

        // One pass of background work: timers, then background tasks
        private bool BackgroundPass(Func<bool> then) => CallFirmware(SlotGetTicks, () =>
        {
            var now = LongArgument1;
            var due = timers.Where(x => (int)(now - x.Due) >= 0).ToList();
            foreach(var x in due)
            {
                x.Due = now + x.Period;
            }
            var calls = new Queue<Callback>(due.Where(x => timers.Contains(x)));
            foreach(var x in tasks)
            {
                calls.Enqueue(x);
            }
            return RunCallbacks(calls, () => ReceivePacket(then));
        });

        // Passes one frame to the receive handlers, highest priority first
        private bool ReceivePacket(Func<bool> then)
        {
            if(rxBuffers.Count == 0 || rxHandlers.Count == 0)
            {
                return then();
            }
            var frame = switchCore.TakeFrame(out var port);
            if(frame == null || frame.Length > MaximumFrame)
            {
                return then();
            }
            var packet = rxBuffers.Dequeue();
            rxBuffers.Enqueue(packet);      // handlers copy what they keep
            Array.Clear(xdata, packet, PacketSize);
            var start = (ushort)(packet + PacketSize);
            frame.CopyTo(xdata, start);
            xdata[packet] = 0x01;           // generic pointer to XDATA
            WriteXdataWord(packet + 1, start);
            WriteXdataWord(packet + PacketLength, (ushort)frame.Length);
            WriteXdataWord(packet + PacketPort, (ushort)port);
            var handlers = new Queue<RxHandler>(rxHandlers.OrderByDescending(x => x.Priority));
            return RunHandlers(handlers, new GenericPointer { Type = 0x01, Address = packet }, then);
        }

        private bool RunHandlers(Queue<RxHandler> handlers, GenericPointer packet, Func<bool> then)
        {
            if(handlers.Count == 0)
            {
                return then();
            }
            var next = handlers.Dequeue();
            next.Calls++;
            PushPointer(next.Argument);
            SetPointer(packet);
            // They return 1 for a packet that is not theirs and 2 for one they have used
            return CallFirmware(next.Function.Address, () => R(7) == NotMine ? RunHandlers(handlers, packet, then) : then());
        }

        private void WriteXdataWord(int address, ushort value)
        {
            WriteXdata((ushort)address, (byte)(value >> 8));
            WriteXdata((ushort)(address + 1), (byte)value);
        }

        private void PushPointer(GenericPointer p)
        {
            var sp = (ushort)(((ReadIram(0x22) << 8) | ReadIram(0x23)) - 3);
            WriteXdata(sp, p.Type);
            WriteXdataWord(sp + 1, p.Address);
            WriteIram(0x22, (byte)(sp >> 8));
            WriteIram(0x23, (byte)sp);
        }

        private uint ReadNumber(GenericPointer p, int offset, int length) =>
            ReadPointer(p, offset, length).Aggregate(0u, (a, b) => (a << 8) | b);

        private byte[] ReadPointer(GenericPointer p, int offset, int length) =>
            Enumerable.Range(offset, length).Select(i => ReadPointer(p, i)).ToArray();

        private bool RunCallbacks(Queue<Callback> calls, Func<bool> then)
        {
            while(calls.Count > 0)
            {
                var next = calls.Dequeue();
                if(next is Timer && !timers.Contains(next))
                {
                    continue;   // removed by an earlier callback
                }
                next.Calls++;
                SetPointer(next.Argument);
                return CallFirmware(next.Function.Address, () => RunCallbacks(calls, then));
            }
            return then();
        }

        private bool RunForever() => BackgroundPass(RunForever);

        private void SetPointer(GenericPointer p)
        {
            SetR(3, p.Type);
            SetR(2, p.Address >> 8);
            SetR(1, p.Address);
        }

        // Timers and tasks in use: function, argument, period in ms, calls so far
        public string RomTasks => string.Join("\n",
            timers.Select(x => $"timer {x} every {x.Period} ticks").Concat(tasks.Select(x => $"task {x}"))
                .Concat(rxHandlers.Select(x => $"receive {x}, priority {x.Priority:x2}"))
                .Concat(commands.Select(x => $"console command {(char)x.Argument.Address}: {x.Function.Address:x4}")));

        private void ResetRom()
        {
            timers.Clear();
            tasks.Clear();
            rxHandlers.Clear();
            commands.Clear();
            rxBuffers.Clear();
            romFrames.Clear();
            romCalls.Clear();
            phyUsers = 0;
        }

        private void RegisterRomEntries()
        {
            Rom(0xf5b5, "read chip revision", () =>
            {
                WritePointer(PointerArgument, 0, switchCore.ReadByte(0x02, 0x40));
                return Succeed();
            });
            Rom(0xc602, "read switch register", () =>
            {
                var buffer = PopPointer();
                var length = (int)PopArgument(1);
                var value = switchCore.Read(R(5), R(3), length);
                for(var i = 0; i < length; i++)
                {
                    WritePointer(buffer, i, value[i]);
                }
                return Succeed();
            });
            Rom(0xc731, "write switch register", () =>
            {
                var buffer = PopPointer();
                var length = (int)PopArgument(1);
                switchCore.Write(R(5), R(3), Enumerable.Range(0, length).Select(i => ReadPointer(buffer, i)).ToArray());
                return Succeed();
            });
            Rom(0xfa71, "set up serial port", () =>
            {
                var clock = PopArgument(4);
                this.Log(LogLevel.Info, "Serial port: {0} baud, clock {1} Hz", LongArgument1, clock);
                uart.SetBaudRate(LongArgument1);
                ClockKhz = (clock + 500) / 1000;
                uart.Control = 0x52;    // mode 1, receiver on, ready to send
                return true;
            });
            RomUnknown(0x7a46, "chip setup after the clock and serial port");
            RomUnknown(0xfd8d, "timer module setup");
            RomUnknown(0xf4ef, "timer module setup");
            RomUnknown(0xe2c2, "packet module setup");
            RomUnknown(0x96ca, "chip setup before the first timer");
            RomUnknown(0xfce9, "chip setup before the first timer");
            RomUnknown(0x80ff, "packet module setup before receive buffers");
            RomUnknown(0xf553, "packet module setup before receive buffers");
            RomUnknown(0xc988, "last step of switch setup");
            RomUnknown(0xb8b3, "switch setup, returns a status", Succeed);
            // v3 has its own versions of these two in the same slots, with the same arguments:
            // destination in R1-R3, which is also the result, and the rest at fixed IRAM addresses
            Rom(0xeab5, "memcpy", () =>
            {
                var source = new GenericPointer { Type = ReadIram(0x0b), Address = (ushort)((ReadIram(0x0c) << 8) | ReadIram(0x0d)) };
                var length = (ReadIram(0x0e) << 8) | ReadIram(0x0f);
                for(var i = 0; i < length; i++)
                {
                    WritePointer(PointerArgument, i, ReadPointer(source, i));
                }
                return true;
            });
            Rom(0xf1f9, "memset", () =>
            {
                var length = (ReadIram(0x1d) << 8) | ReadIram(0x1e);
                for(var i = 0; i < length; i++)
                {
                    WritePointer(PointerArgument, i, R(5));
                }
                return true;
            });
            // v2 only.  The console itself is in the ROM, so its prompt and commands are not known
            // and nothing answers on the serial port.
            Rom(0xd37b, "add console command", () =>
            {
                commands.Add(new Callback { Argument = new GenericPointer { Address = R(7) }, Function = PointerArgument });
                return true;
            });
            RomUnknown(0xf84a, "console setup");
            RomUnknown(0x701e, "console setup, probably the ROM's own commands");
            RomUnknown(0x704a, "console setup, probably the ROM's own commands");
            RomUnknown(0x62fe, "console setup, probably the ROM's own commands");
            RomUnknown(0x5b8d, "console setup, probably the ROM's own commands");
            Rom(0xb6bf, "add timer", () =>
            {
                var argument = PopPointer();
                var period = PopArgument(4) / MicrosecondsPerTick;
                var function = PointerArgument;
                return CallFirmware(SlotGetTicks, () =>
                {
                    timers.Add(new Timer { Function = function, Argument = argument, Period = period, Due = LongArgument1 + period });
                    SetR(7, 1);
                    return true;
                });
            });
            Rom(0xbfa6, "remove timer", () =>
            {
                var function = PointerArgument;
                SetR(7, timers.RemoveAll(x => x.Function.Address == function.Address) > 0 ? 1 : 0);
                return true;
            });
            Rom(0xde29, "add background task", () =>
            {
                tasks.Add(new Callback { Argument = PopPointer(), Function = PointerArgument });
                SetR(7, 1);
                return true;
            });
            Rom(0xe634, "background pass", () => BackgroundPass(() => true));
            Rom(0xcab1, "main loop", RunForever);
            Rom(0xe378, "add receive buffer", () =>
            {
                var buffer = PointerArgument;
                if(buffer.Type != 0x01 || buffer.Address + PacketSize + MaximumFrame > 0xff00)
                {
                    throw new RomStopException($"ROM entry e378: no room for a frame at {buffer.Type:x2}{buffer.Address:x4}");
                }
                rxBuffers.Enqueue(buffer.Address);
                return Succeed();
            });
            Rom(0xa138, "add receive handler", () =>
            {
                var argument = PopPointer();
                var flags = PopArgument(2);
                rxHandlers.Add(new RxHandler { Function = PointerArgument, Argument = argument, Priority = R(5), Flags = flags });
                return Succeed();
            });
            Rom(0xd274, "remove receive handler", () =>
            {
                var function = PointerArgument;
                rxHandlers.RemoveAll(x => x.Function.Address == function.Address);
                return Succeed();
            });
            Rom(0xd47b, "send packet", () =>
            {
                var callback = PopPointer();
                var packet = PointerArgument;
                var frame = ReadPointer(new GenericPointer { Type = ReadPointer(packet, 0),
                    Address = (ushort)ReadNumber(packet, 1, 2) }, 0, (int)ReadNumber(packet, PacketLength, 2));
                if(ReadPointer(packet, PacketPorts2) != 0 && reported.Add(0x10000 | 0xd47b))
                {
                    this.Log(LogLevel.Warning, "Packet field {0:x2} is set: meaning not known, ignored", PacketPorts2);
                }
                switchCore.Transmit(frame, ReadPointer(packet, PacketPorts));
                if(callback.Address == 0)
                {
                    return Succeed();
                }
                // The callback gets the packet and a status, and frees the packet
                SetPointer(packet);
                SetR(5, 0);
                return CallFirmware(callback.Address, Succeed);
            });
            Rom(0xe085, "write PHY register", () =>
            {
                switchCore.WritePhy(R(7), IntArgument2, (ushort)((R(2) << 8) | R(3)));
                return Succeed();
            });
            Rom(0xdef7, "read PHY register", () =>
            {
                var value = switchCore.ReadPhy(R(7), IntArgument2);
                WritePointer(PointerArgument, 0, (byte)(value >> 8));
                WritePointer(PointerArgument, 1, (byte)value);
                return Succeed();
            });
            // These two bracket groups of PHY accesses.  Nothing else uses the PHYs in this model,
            // so there is nothing to keep out.
            Rom(0xfa30, "begin PHY access", () =>
            {
                phyUsers++;
                return true;
            });
            Rom(0xfc53, "end PHY access", () =>
            {
                if(--phyUsers < 0)
                {
                    phyUsers = 0;
                    this.Log(LogLevel.Warning, "End of PHY access without a beginning, from {0}", RomCaller());
                }
                return true;
            });
            Rom(0xf6d6, "read port link state", () =>
            {
                WritePointer(PointerArgument, 0, switchCore.HasLink(R(5)) ? (byte)1 : (byte)0);
                return Succeed();
            });
            // Port numbers.  The ROM's map from the numbers Netgear's code uses to the chip's ports
            // is not visible in the firmware: one to one is an assumption.
            Rom(0xf186, "user port to chip port (map assumed 1:1)", () =>
            {
                var port = PopPointer();
                var number = (R(6) << 8) | R(7);
                if(number >= PortCount)
                {
                    SetR(7, BadParameter);
                    return true;
                }
                WritePointer(PointerArgument, 0, 0);
                WritePointer(port, 0, (byte)number);
                return Succeed();
            });
            Rom(0xf8f9, "chip port to user port (map assumed 1:1)", () =>
            {
                if(R(5) >= PortCount)
                {
                    SetR(7, BadParameter);
                    return true;
                }
                WritePointer(PointerArgument, 0, 0);
                WritePointer(PointerArgument, 1, R(5));
                return Succeed();
            });
            Rom(0xf792, "user port bitmap to chip ports (map assumed 1:1)", () =>
            {
                WritePointer(PopPointer(), 0, ReadPointer(PointerArgument, 0));
                return Succeed();
            });
            Rom(0xf9a0, "chip port bitmap to user ports (map assumed 1:1)", () =>
            {
                WritePointer(PointerArgument, 0, R(5));
                return Succeed();
            });
            // Port bitmaps: one byte, bit n for port n
            Rom(0xf8a3, "clear port bitmap", () =>
            {
                WritePointer(PointerArgument, 0, 0);
                return Succeed();
            });
            Rom(0xf677, "add port to bitmap", () =>
            {
                WritePointer(PointerArgument, 0, (byte)(ReadPointer(PointerArgument, 0) | PortBit(IntArgument2)));
                return Succeed();
            });
            Rom(0xf617, "remove port from bitmap", () =>
            {
                WritePointer(PointerArgument, 0, (byte)(ReadPointer(PointerArgument, 0) & ~PortBit(IntArgument2)));
                return Succeed();
            });
            Rom(0xf349, "test port in bitmap", () =>
            {
                SetR(7, (ReadPointer(PointerArgument, 0) & PortBit(IntArgument2)) != 0 ? 1 : 0);
                return true;
            });
            Rom(0xf7ef, "test bitmap not empty", () =>
            {
                SetR(7, ReadPointer(PointerArgument, 0) != 0 ? 1 : 0);
                return true;
            });
            Rom(0xcf3c, "combine port bitmaps", () =>
            {
                var source = PopPointer();
                var operation = PopArgument(1);
                if(operation > 1)
                {
                    throw new RomStopException($"ROM entry cf3c: operation {operation} not known");
                }
                var value = ReadPointer(source, 0);
                WritePointer(PointerArgument, 0, operation == 0 ? value : (byte)(ReadPointer(PointerArgument, 0) | value));
                return Succeed();
            });
        }

        private readonly Dictionary<ushort, RomEntry> romEntries = new Dictionary<ushort, RomEntry>();
        private readonly Dictionary<ushort, int> romCalls = new Dictionary<ushort, int>();
        private readonly Stack<RomFrame> romFrames = new Stack<RomFrame>();
        private readonly List<Timer> timers = new List<Timer>();
        private readonly List<Callback> tasks = new List<Callback>();
        private readonly List<Callback> commands = new List<Callback>();
        private readonly List<RxHandler> rxHandlers = new List<RxHandler>();
        private readonly Queue<ushort> rxBuffers = new Queue<ushort>();
        private int phyUsers;

        // Slot of the firmware's own tick counter in the shared jump table
        private const ushort SlotGetTicks = 0x148;
        private const uint MicrosecondsPerTick = 1000;

        // Packet structure, from the firmware's senders and receive handlers: pointer to the frame,
        // length without checksum, port it came from, ports to send it to (0: the switch decides)
        private const int PacketLength = 0x03, PacketPort = 0x0b, PacketPorts = 0x11, PacketPorts2 = 0x12;
        private const int PacketSize = 0x32;    // what the firmware allocates for one
        private const int MaximumFrame = 1522;
        private const byte NotMine = 1;

        // Where firmware called by ROM code returns to.  Our choice: no entry is near it.
        private const ushort RomResume = 0xfff0;
        private const byte SP = 0x81, PSW = 0xd0;
        private const int PortCount = 8;
        private const int BadParameter = 0xfc;      // what the firmware's own functions return for it

        // Ends a ROM entry that cannot do its work.  The CPU then stops at that entry.
        private class RomStopException : Exception
        {
            public RomStopException(string message) : base(message)
            {
            }
        }

        private class RomEntry
        {
            public string Name;
            public Func<bool> Run;      // true: return to the caller now
        }

        private class RomFrame
        {
            public byte StackPointer;
            public Func<bool> Continue;
        }

        private class Callback
        {
            public GenericPointer Function;
            public GenericPointer Argument;
            public ulong Calls;

            public override string ToString() => $"{Function.Address:x4}({Argument.Type:x2}{Argument.Address:x4}), {Calls} calls";
        }

        private class Timer : Callback
        {
            public uint Period;
            public uint Due;
        }

        private class RxHandler : Callback
        {
            public byte Priority;
            public uint Flags;
        }

        private struct GenericPointer
        {
            public byte Type;
            public ushort Address;
        }
    }
}

namespace Antmicro.Renode.Peripherals.UART
{
    // Standard 8051 serial port.  Registered on the system bus only so that Renode can find it.
    public class BCM53128_UART : UARTBase, IBytePeripheral, IKnownSize
    {
        public BCM53128_UART(IMachine machine) : base(machine)
        {
        }

        public override void Reset()
        {
            base.Reset();
            control = 0;
            Update();
        }

        public byte ReadByte(long offset) => offset == 0 ? control : (byte)0;

        public void WriteByte(long offset, byte value)
        {
        }

        public void SetBaudRate(uint value) => baudRate = value;

        public byte Control
        {
            get => control;
            set
            {
                control = value;
                // Software cleared RI: offer the next byte
                if((control & RI) == 0 && Count > 0)
                {
                    control |= RI;
                }
                Update();
            }
        }

        public byte Data
        {
            get
            {
                if(TryGetCharacter(out var c))
                {
                    last = c;
                }
                return last;
            }
            set
            {
                TransmitCharacter(value);
                control |= TI;      // sent at once
                Update();
            }
        }

        public long Size => 2;

        public override Bits StopBits => Bits.One;

        public override Parity ParityBit => Parity.None;

        public override uint BaudRate => baudRate;

        public Action<bool> StatusChanged { get; set; }

        protected override void CharWritten()
        {
            control |= RI;
            Update();
        }

        protected override void QueueEmptied()
        {
        }

        private void Update() => StatusChanged?.Invoke((control & (RI | TI)) != 0);

        private uint baudRate = 9600;
        private byte control;
        private byte last;

        private const byte RI = 1, TI = 2;
    }
}

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class BCM53128_Xdata : IBytePeripheral, IKnownSize
    {
        public void Reset() => Array.Clear(Data, 0, Data.Length);

        public byte ReadByte(long offset) => Data[offset];

        public void WriteByte(long offset, byte value) => Data[offset] = value;

        public long Size => Data.Length;

        public byte[] Data { get; } = new byte[0x10000];
    }
}
