//
// Realtek RTL8367N: the 8051 inside the switch chip, its flash controller,
// serial port and switch register window.
//
// SFR meanings come from Netgear's GS105PE loader and from RTLPlayground's
// public notes on the related RTL837x (github.com/logicog/RTLPlayground).
//
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

using Antmicro.Renode.Core;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.Memory;
using Antmicro.Renode.Peripherals.UART;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.CPU
{
    public class RTL8367N : Mcs51
    {
        public RTL8367N(IMachine machine, MappedMemory flash, Miscellaneous.Mcs51Xdata xdata,
            Miscellaneous.RTL8367N_Switch switchCore, UART.RTL8367N_UART uart, string cpuType = "rtl8367n") : base(machine, cpuType)
        {
            this.flash = flash;
            this.xdata = xdata.Data;
            this.switchCore = switchCore;
            this.uart = uart;
            uart.StatusChanged = value => SerialPending = value;
            switchCore.Nic.InterruptChanged = value => OnGPIO(1, value);
            switchCore.ChipResetRequested = () =>
            {
                // Renode resets the machine at the next synchronisation point.  Until then
                // the 8051 must not go on: it runs "SJMP $" with interrupts off.
                resetPending = true;
                heldByte = 0;
                sfr[IE] = 0;
                machine.RequestReset();
            };
            switchCore.ClockChanged = khz => ClockKhz = khz;
            ResetChip();
        }

        public override void Reset()
        {
            base.Reset();
            ResetChip();
        }

        private void ResetChip()
        {
            ClockKhz = RTL8367N_DefaultClockKhz;
            resetPending = false;
            code = null;    // read again from the flash, which keeps its contents
            sfr[PSBANK] = 1;
            sfr[MAP_FLASH] = 1;
            writeEnabled = false;
            bankStack.Clear();
            reportedSfrs.Clear();
        }

        // Inferred: the firmware restores the factory settings while GPIO 1 reads low, and
        // public notes on the GS105Ev2 name the same pin as its reset button
        public bool ResetButton { get; set; }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override byte FetchCode(ushort address)
        {
            if(resetPending)
            {
                heldByte ^= 1;
                return heldByte == 1 ? (byte)0x80 : (byte)0xfe;
            }
            if(code == null)
            {
                code = flash.ReadBytes(0, (int)flash.Size);
            }
            // Shared window: skips the 2-byte prefetch size at the start of the flash
            var offset = address < 0x4000 ? address + 2 : address + ((int)Bank - 1) * 0xc000;
            return code[offset < code.Length ? offset : offset % code.Length];
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override byte ReadXdata(ushort address) => xdata[address];

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override void WriteXdata(ushort address, byte value) => xdata[address] = value;

        protected override uint CodeBank(ushort address) => address < 0x4000 ? 0u : Bank;

        // 0 selects bank 1 (RTLPlayground)
        private uint Bank => Math.Max(sfr[PSBANK] & 0x3fu, 1u);

        protected override byte MovxPage => sfr[MPAGE];

        protected override byte ReadChipSfr(byte address)
        {
            switch(address)
            {
            case SCON: return uart.Control;
            case SBUF: return uart.Data;
            case FLASH_EXEC: return (byte)(sfr[address] & ~0x05);    // never busy
            case REG_STATUS: case NIC_GO: return 0;                  // done at once
            case GPIO_IN:   // outputs read back what was written, inputs are pulled up
                return (byte)((sfr[address] & sfr[GPIO_DIR]) | ((ResetButton ? 0xfd : 0xff) & ~sfr[GPIO_DIR]));
            case BANK_RET:
                if(bankStack.Count == 0)
                {
                    this.Log(LogLevel.Warning, "Return bank stack is empty at {0:x6}", CodeAddress);
                    return sfr[PSBANK];
                }
                return bankStack.Pop();
            case PSBANK: case MPAGE: case GPIO_DIR:
            case FLASH_CMD_R: case FLASH_CMD: case FLASH_TCONF:
            case 0xa2: case 0xa3: case 0xa4: case 0xa5: case 0xa6: case 0xa7:
            case 0xa9: case 0xaa: case 0xab: case 0xac: case 0xad: case 0xae: case 0xaf:
                return sfr[address];
            default:
                Report(address, "read");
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
            case FLASH_EXEC:
                if((value & 0x04) != 0)
                {
                    ExecuteFlashCommand();
                }
                break;
            case REG_GO:
                ExecuteRegisterAccess(value);
                break;
            case NIC_GO:    // B3-B6: XDATA and buffer address, low byte first; B7: length in 8-byte words
                switchCore.Nic.Transfer(xdata, (ushort)((sfr[0xb4] << 8) | sfr[0xb3]), (ushort)((sfr[0xb6] << 8) | sfr[0xb5]), value);
                break;
            case BANK_RET:
                bankStack.Push(value);
                break;
            case PSBANK: case MPAGE: case MAP_FLASH: case GPIO_DIR: case GPIO_IN:
            case FLASH_CMD_R: case FLASH_CMD: case FLASH_TCONF:
            case 0x9a: case 0x9b: case 0x9c: case 0x9d: case 0xbc:   // flash timing and read mode
            case 0xa2: case 0xa3: case 0xa4: case 0xa5: case 0xa6: case 0xa7:
            case 0xa9: case 0xaa: case 0xab: case 0xac: case 0xad: case 0xae: case 0xaf:
            case 0xb3: case 0xb4: case 0xb5: case 0xb6:
                break;
            default:
                Report(address, "write", value);
                break;
            }
        }

        private void ExecuteRegisterAccess(byte command)
        {
            var address = (ushort)((sfr[0xa2] << 8) | sfr[0xa3]);
            switch(command)
            {
            case 1:
            {
                var value = switchCore.Read(address, CodeAddress);
                sfr[0xa4] = sfr[0xa5] = 0;
                sfr[0xa6] = (byte)(value >> 8);
                sfr[0xa7] = (byte)value;
                break;
            }
            case 3:
                // Writes use A4/A5, reads return in A6/A7
                switchCore.Write(address, (ushort)((sfr[0xa4] << 8) | sfr[0xa5]), CodeAddress);
                break;
            default:
                this.Log(LogLevel.Warning, "Unknown register window command {0:x2} at {1:x6}", command, CodeAddress);
                break;
            }
        }

        // TCONF: bits 0-2 = data bytes, bit 3 = write, bit 4 = no address phase
        private void ExecuteFlashCommand()
        {
            var tconf = sfr[FLASH_TCONF];
            var count = tconf & 7;
            var isWrite = (tconf & 0x08) != 0;
            var command = isWrite ? sfr[FLASH_CMD] : sfr[FLASH_CMD_R];
            var address = (sfr[0xab] << 16) | (sfr[0xaa] << 8) | sfr[0xa9];
            this.Log(LogLevel.Noisy, "Flash command {0:x2} tconf {1:x2} address {2:x6}", command, tconf, address);
            if((tconf & 0x10) == 0 && address >= flash.Size)
            {
                this.Log(LogLevel.Debug, "Flash address {0:x6} wraps to {1:x6}", address, Wrap(address));
            }
            switch(command)
            {
            case 0x01:  // write status
                writeEnabled = false;
                break;
            case 0x05:
                sfr[0xac] = (byte)(writeEnabled ? 2 : 0);
                break;
            case 0x06:
                writeEnabled = true;
                break;
            case 0x04:
                writeEnabled = false;
                break;
            case 0x9f:  // Winbond W25Q16
                sfr[0xac] = 0xef;
                sfr[0xad] = 0x40;
                sfr[0xae] = 0x15;
                break;
            case 0x03:
            case 0x0b:
            case 0x3b:
            case 0xbb:
                for(var i = 0; i < count && i < 4; i++)
                {
                    sfr[0xac + i] = ReadFlash(address + i);
                }
                break;
            case 0x02:
                if(CheckWriteEnabled(command))
                {
                    for(var i = 0; i < count && i < 4; i++)
                    {
                        // Programming wraps within a 256-byte page
                        var target = (address & ~0xff) | ((address + i) & 0xff);
                        Program(target, (byte)(ReadFlash(target) & sfr[0xac + i]));
                    }
                }
                break;
            case 0x20:
                Erase(command, address & ~0xfff, 0x1000);
                break;
            case 0x52:
                Erase(command, address & ~0x7fff, 0x8000);
                break;
            case 0xd8:
                Erase(command, address & ~0xffff, 0x10000);
                break;
            default:
                this.Log(LogLevel.Warning, "Unknown flash command {0:x2} tconf {1:x2} address {2:x6} at {3:x6}", command, tconf, address, CodeAddress);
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

        private void Erase(byte command, int start, int length)
        {
            if(!CheckWriteEnabled(command))
            {
                return;
            }
            this.Log(LogLevel.Info, "Flash erase {0:x6}, {1:x} bytes", start, length);
            for(var i = 0; i < length; i++)
            {
                Program(start + i, 0xff);
            }
        }

        // The part ignores address bits it does not have: the GS105Ev2 firmware uses 0x1fc000
        // and 0x1ff000, but the dump of its 1 MB flash has that data at 0xfc000 and 0xff000
        private int Wrap(int address) => (int)(address % flash.Size);

        private byte ReadFlash(int address) => flash.ReadByte(Wrap(address));

        private void Program(int address, byte value)
        {
            address = Wrap(address);
            flash.WriteByte(address, value);
            if(code != null)
            {
                code[address] = value;
            }
        }

        private void Report(byte address, string what, int value = -1)
        {
            if(reportedSfrs.Add((what == "read" ? 0x100 : 0) | address))
            {
                this.Log(LogLevel.Warning, "Unmodelled SFR {0} {1:x2}{2} at {3:x6}", what, address, value < 0 ? "" : $" = {value:x2}", CodeAddress);
            }
        }

        // Inferred, not documented: cross-bank call stubs save the caller's bank with
        // "MOV BB,96" and restore it with "MOV 96,BB".  They nest without saving BB
        // anywhere, which only works if BB is a stack.
        private readonly Stack<byte> bankStack = new Stack<byte>();
        private byte[] code;
        private const uint RTL8367N_DefaultClockKhz = 62500;
        private bool writeEnabled;
        private bool resetPending;
        private int heldByte;
        private readonly MappedMemory flash;
        private readonly byte[] xdata;
        private readonly Miscellaneous.RTL8367N_Switch switchCore;
        private readonly UART.RTL8367N_UART uart;
        private readonly HashSet<int> reportedSfrs = new HashSet<int>();

        private const byte FLASH_EXEC = 0x80, MPAGE = 0x92, GPIO_DIR = 0x93, GPIO_IN = 0x95, IE = 0xa8, PSBANK = 0x96, MAP_FLASH = 0x97, SCON = 0x98, SBUF = 0x99;
        private const byte FLASH_TCONF = 0x9e, REG_GO = 0xa0, REG_STATUS = 0xa1, NIC_GO = 0xb7, FLASH_CMD_R = 0xb1, FLASH_CMD = 0xb2, BANK_RET = 0xbb;
    }
}

namespace Antmicro.Renode.Peripherals.UART
{
    // Standard 8051 serial port.  Registered on the system bus only so that Renode can find it.
    public class RTL8367N_UART : UARTBase, IBytePeripheral, IKnownSize
    {
        public RTL8367N_UART(IMachine machine) : base(machine)
        {
            this.machine = machine;
        }

        public override void Reset()
        {
            base.Reset();
            control = 0;
            deliveryScheduled = 0;
            incoming.Clear();
            Update();
        }

        public byte ReadByte(long offset) => offset == 0 ? control : (byte)0;

        public void WriteByte(long offset, byte value)
        {
        }

        public byte Control
        {
            get => control;
            set
            {
                control = value;
                ScheduleDelivery();
                Update();
            }
        }

        public byte Data
        {
            get => last;     // a holding register: reading it has no side effects
            set
            {
                TransmitCharacter(value);
                control |= TI;
                Update();
            }
        }

        public long Size => 2;

        public override Bits StopBits => Bits.One;

        public override Parity ParityBit => Parity.None;

        public override uint BaudRate => 57600;

        public Action<bool> StatusChanged { get; set; }

        // Does not use UARTBase's queue.  Its lock would be held while an action is scheduled,
        // and taken again by the action, in the opposite order to the clock's own lock.
        public override void WriteChar(byte value)
        {
            if((control & REN) == 0)
            {
                this.Log(LogLevel.Debug, "Receiver is off, dropped {0:x2}", value);
                return;
            }
            incoming.Enqueue(value);
            ScheduleDelivery();
        }

        protected override void CharWritten()
        {
        }

        // Bytes arrive one character time apart, and wait here until software has cleared RI.
        // Scheduled actions run while the CPU is paused, so they cannot race with its accesses.
        private void ScheduleDelivery()
        {
            Interlocked.MemoryBarrier();
            if(incoming.IsEmpty || (control & RI) != 0 || Interlocked.Exchange(ref deliveryScheduled, 1) != 0)
            {
                return;
            }
            machine.ScheduleAction(TimeInterval.FromMicroseconds(10 * 1000000 / BaudRate), _ => Deliver());
        }

        private void Deliver()
        {
            Interlocked.Exchange(ref deliveryScheduled, 0);
            if((control & RI) != 0 || !incoming.TryDequeue(out var c))
            {
                return;
            }
            last = c;
            control |= RI;
            Update();
        }

        protected override void QueueEmptied()
        {
        }

        private void Update() => StatusChanged?.Invoke((control & (RI | TI)) != 0);

        private volatile byte control;
        private byte last;
        private int deliveryScheduled;
        private readonly ConcurrentQueue<byte> incoming = new ConcurrentQueue<byte>();
        private readonly IMachine machine;

        private const byte RI = 1, TI = 2, REN = 0x10;
    }
}

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // XDATA RAM.  A plain array: MappedMemory costs several times an 8051 instruction per access.
    public class Mcs51Xdata : IBytePeripheral, IKnownSize
    {
        public void Reset() => Array.Clear(Data, 0, Data.Length);

        public byte ReadByte(long offset) => Data[Check(offset)];

        public void WriteByte(long offset, byte value) => Data[Check(offset)] = value;

        // The bus checks the range, but the monitor can call these directly
        private long Check(long offset)
        {
            if(offset < 0 || offset >= Data.Length)
            {
                throw new RecoverableException($"XDATA address {offset:x} is out of range");
            }
            return offset;
        }

        public long Size => Data.Length;

        public byte[] Data { get; } = new byte[0x10000];
    }

    // Switch register file: 64K 16-bit registers behind the A0-A7 SFR window.
    // On the system bus, register N is the 16-bit word at offset 2 * N.
    public class RTL8367N_Switch : IWordPeripheral, IKnownSize
    {
        public RTL8367N_Switch(Network.RTL8367N_Port port1, Network.RTL8367N_Port port2, Network.RTL8367N_Port port3,
            Network.RTL8367N_Port port4, Network.RTL8367N_Port port5)
        {
            ports = new [] { port1, port2, port3, port4, port5 };
            forwarding = new RTL8367N_Forwarding(sync, registers, tables, () => this.GetMachine().ElapsedVirtualTime.TimeElapsed.TotalSeconds + skippedSeconds, LinkUp);
            Nic = new RTL8367N_Nic { Transmitted = SendFromCpu };
            for(var i = 0; i < ports.Length; i++)
            {
                var port = i;
                ports[port].Received = frame => ReceiveFromPort(port, frame);
                ports[port].LinkChanged = () => UpdateLink(port);
            }
            Reset();
        }

        public void Reset()
        {
            lock(sync)
            {
                Array.Clear(registers, 0, registers.Length);
                Array.Clear(phy, 0, phy.Length);
                seen.Clear();
                tables.Clear();
                forwarding.Reset();
                registers[ClockSelect] = 0x40;  // inferred: 62.5 MHz, as after the loader has run
                for(var p = 0; p < PhyCount; p++)
                {
                    phy[p, 0] = 0x1140;
                    phy[p, 1] = 0x7949;     // link bits are added on reading
                    phy[p, 2] = 0x001c;     // Realtek
                    phy[p, 3] = 0xc980;
                    phy[p, 4] = 0x01e1;
                    phy[p, 9] = 0x0200;
                }
            }
            Nic.Reset();
        }

        public ushort Read(ushort address, uint pc)
        {
            var value = registers[address];
            if(address == PhyStatus)
            {
                value = 0;
            }
            else if(IsPhyRegister(address))
            {
                value = ReadPhy((address >> 5) & 0x1f, address & 0x1f);
            }
            else if(address >= PortStatus && address < PortStatus + PhyCount)
            {
                value = GetPortStatus(address - PortStatus);
            }
            else if(RTL8367N_Nic.Contains(address))
            {
                value = Nic.Read(address);
            }
            if(seen.Add(address))
            {
                this.Log(LogLevel.Debug, "First read of register {0:x4} = {1:x4} at {2:x6}", address, value, pc);
            }
            this.Log(LogLevel.Noisy, "Read {0:x4} = {1:x4} at {2:x6}", address, value, pc);
            return value;
        }

        public void Write(ushort address, ushort value, uint pc)
        {
            this.Log(LogLevel.Debug, "Write {0:x4} = {1:x4} at {2:x6}", address, value, pc);
            registers[address] = value;
            if(address == PhyControl && (value & 1) != 0)
            {
                AccessPhy((value & 2) != 0);
            }
            else if(RTL8367N_Nic.Contains(address))
            {
                Nic.Write(address, value);
            }
            else if(address == ClockSelect)
            {
                // The firmware reads this field back to compute its timer reload values
                var khz = ((value >> 4) & 7) switch { 0 => 200000u, 1 => 125000u, 2 => 100000u, 4 => 62500u, _ => 20800u };
                ClockChanged?.Invoke(khz);
            }
            else if(address == ChipReset)
            {
                if((value & 1) != 0)
                {
                    this.Log(LogLevel.Info, "Chip reset requested at {0:x6}", pc);
                    ChipResetRequested?.Invoke();
                }
                else if((value & 0x20) != 0)
                {
                    Nic.Reset();
                }
            }
            else if(address == TableControl)
            {
                if((value & 7) == L2Table)
                {
                    forwarding.AccessL2((value >> 4) & 7, (value & 8) != 0);
                }
                else
                {
                    lock(sync)
                    {
                        AccessTable(value & 7, (value & 8) != 0);
                    }
                }
            }
            else if(address == MibAddress)
            {
                forwarding.SelectCounter();
            }
            else if(address == MibControl)
            {
                forwarding.ControlCounters(value);
            }
            else if(IsPhyRegister(address))
            {
                WritePhy((address >> 5) & 0x1f, address & 0x1f, value);
            }
        }

        // For tests and scripts
        public void SetRegister(int address, int value) => WriteWord(2L * address, (ushort)value);

        public int GetRegister(int address) => ReadWord(2L * address);

        public ushort ReadWord(long offset)
        {
            var address = CheckRegister(offset);
            if(address >= PortStatus && address < PortStatus + PhyCount)
            {
                return GetPortStatus(address - PortStatus);
            }
            return IsPhyRegister(address) ? ReadPhy((address >> 5) & 0x1f, address & 0x1f) : registers[address];
        }

        public void WriteWord(long offset, ushort value)
        {
            var address = CheckRegister(offset);
            if(IsPhyRegister(address))
            {
                WritePhy((address >> 5) & 0x1f, address & 0x1f, value);
            }
            registers[address] = value;
        }

        private static ushort CheckRegister(long offset)
        {
            if(offset < 0 || offset >= 0x20000)
            {
                throw new RecoverableException($"Switch register {offset / 2:x} is out of range");
            }
            return (ushort)(offset / 2);
        }

        // Called with the 8051 clock in kHz when the firmware selects it
        public Action<uint> ClockChanged { get; set; }

        // Bit 0 of register 0x1322 resets the whole chip, including the 8051
        public Action ChipResetRequested { get; set; }

        public RTL8367N_Nic Nic { get; }

        // Moves only the clock that ages addresses: minutes of virtual time take too long to simulate in a test
        public void SkipAgeingTime(int seconds) => skippedSeconds += Math.Max(0, seconds);

        public long Size => 0x20000;

        // Without a cable, or with the PHY powered down, there is no link
        private bool LinkUp(int port) => ports[port].LinkUp && (phy[port, 0] & PhyPowerDown) == 0;

        private void UpdateLink(int port)
        {
            if(!LinkUp(port))
            {
                forwarding.LinkDown(port);
            }
        }

        private void WritePhy(int p, int r, ushort value)
        {
            this.Log(LogLevel.Debug, "PHY {0} register {1} = {2:x4}", p, r, value);
            phy[p, r] = value;
            if(r == 0)
            {
                UpdateLink(p);
            }
        }

        // Bits 0-1 speed, 2 full duplex, 4 link, 7 negotiated.  The other end of the cable can do everything.
        private ushort GetPortStatus(int p)
        {
            if(!LinkUp(p))
            {
                return 0;
            }
            var control = phy[p, 0];
            var offers = phy[p, 4];
            if((control & 0x1000) == 0)     // no negotiation
            {
                var forced = (control & 0x0040) != 0 ? 2 : (control & 0x2000) != 0 ? 1 : 0;
                return (ushort)(0x10 | forced | ((control & 0x0100) != 0 ? 4 : 0));
            }
            var negotiated = (phy[p, 9] & 0x0200) != 0 ? 6 : (offers & 0x0100) != 0 ? 5 : (offers & 0x0080) != 0 ? 1 : (offers & 0x0040) != 0 ? 4 : 0;
            return (ushort)(0x90 | negotiated);
        }

        private ushort ReadPhy(int p, int r)
        {
            if(LinkUp(p))
            {
                switch(r)
                {
                case 1: return (ushort)(phy[p, r] | 0x24);  // link up, negotiation complete
                case 5: return 0x41e1;                      // partner: 10/100, acknowledged
                case 10: return 0x3800;                     // partner: 1000 full duplex
                }
            }
            return phy[p, r];
        }

        private void ReceiveFromPort(int port, byte[] frame)
        {
            if(!LinkUp(port))
            {
                return;
            }
            Send(port, forwarding.Receive(port, frame));
        }

        private void SendFromCpu(byte[] frame)
        {
            Send(CpuPort, forwarding.Transmit(frame));
        }

        private void Send(int from, List<RTL8367N_Forwarding.Output> outputs)
        {
            foreach(var output in outputs)
            {
                this.Log(LogLevel.Noisy, "Port {0} to {1}: {2} bytes{3}", from + 1, output.Port + 1, output.Frame.Length, output.Trapped ? ", trapped" : "");
                if(output.Port == CpuPort)
                {
                    SendToCpu(from, output.Frame, output.Trapped);
                }
                else
                {
                    ports[output.Port].Send(output.Frame);
                }
            }
        }

        // The insert mode decides which frames get the 8-byte tag of tag_rtl8_4.c: 0 = all, 1 = trapped only
        private void SendToCpu(int port, byte[] frame, bool trapped)
        {
            var control = registers[CpuControl];
            var insertMode = (control >> 1) & 3;
            if((control & 1) != 0 && (insertMode == 0 || (insertMode == 1 && trapped)))
            {
                var tag = new byte[] { 0x88, 0x99, 0x04, (byte)(trapped ? 80 : 0), 0, 0, 0, (byte)port };
                frame = frame.Take(12).Concat(tag).Concat(frame.Skip(12)).ToArray();
            }
            Nic.Receive(frame);
        }

        // Indirect PHY access: 0x2000 | phy << 5 | register
        private void AccessPhy(bool write)
        {
            var address = registers[PhyAddress];
            var p = (address >> 5) & 0x1f;
            var r = address & 0x1f;
            if((address & 0xe000) != 0x2000 || p >= PhyCount)
            {
                this.Log(LogLevel.Warning, "PHY access outside the known range: {0:x4}", address);
                registers[PhyReadData] = 0;
                return;
            }
            if(write)
            {
                WritePhy(p, r, registers[PhyWriteData]);
            }
            else
            {
                registers[PhyReadData] = ReadPhy(p, r);
            }
        }

        // The firmware also reads PHY registers directly at 0x2000 | phy << 5 | register
        private static bool IsPhyRegister(ushort address) => address >= 0x2000 && address < 0x2000 + PhyCount * 0x20;

        // Tables: 1 = ACL rules, 2 = ACL actions, 3 = 4K VLANs
        private void AccessTable(int table, bool write)
        {
            var key = (table << 16) | registers[TableAddress];
            if(write)
            {
                var entry = new ushort[TableWords];
                Array.Copy(registers, TableWriteData, entry, 0, TableWords);
                tables[key] = entry;
                return;
            }
            if(tables.TryGetValue(key, out var stored))
            {
                Array.Copy(stored, 0, registers, TableReadData, TableWords);
            }
            else
            {
                Array.Clear(registers, TableReadData, TableWords);
            }
        }

        private readonly object sync = new object();    // for tables and forwarding; never held while frames are sent
        private readonly Dictionary<int, ushort[]> tables = new Dictionary<int, ushort[]>();
        private readonly ushort[] registers = new ushort[0x10000];
        private readonly ushort[,] phy = new ushort[PhyCount, 32];
        private readonly HashSet<ushort> seen = new HashSet<ushort>();

        private readonly Network.RTL8367N_Port[] ports;
        private readonly RTL8367N_Forwarding forwarding;
        private double skippedSeconds;

        private const int PhyCount = 5, TableWords = 10, CpuPort = 7, L2Table = 4, MibAddress = 0x1004, MibControl = 0x1005;
        private const int CpuControl = 0x121a, ChipReset = 0x1322, ClockSelect = 0x1336, PortStatus = 0x1352;
        private const int PhyPowerDown = 0x0800;
        private const int TableControl = 0x0500, TableAddress = 0x0501, TableWriteData = 0x0510, TableReadData = 0x0520;
        private const ushort PhyControl = 0x1f00, PhyStatus = 0x1f01, PhyAddress = 0x1f02, PhyWriteData = 0x1f03, PhyReadData = 0x1f04;
    }
}
