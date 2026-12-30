//
// Realtek RTL8367N: the 8051 inside the switch chip, its flash controller,
// serial port and switch register window.
//
// SFR meanings come from Netgear's GS105PE loader and from RTLPlayground's
// public notes on the related RTL837x (github.com/logicog/RTLPlayground).
//
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.Memory;
using Antmicro.Renode.Peripherals.UART;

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
        }

        public override void Reset()
        {
            base.Reset();
            code = null;
            sfr[PSBANK] = 1;
            sfr[MAP_FLASH] = 1;
            writeEnabled = false;
            bankStack.Clear();
            reportedSfrs.Clear();
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override byte FetchCode(ushort address)
        {
            if(code == null)
            {
                code = flash.ReadBytes(0, (int)flash.Size);
            }
            // Shared window: skips the 2-byte prefetch size at the start of the flash
            var offset = address < 0x4000 ? address + 2 : address + ((sfr[PSBANK] & 0x3f) - 1) * 0xc000;
            return offset >= 0 && offset < code.Length ? code[offset] : (byte)0xff;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override byte ReadXdata(ushort address) => xdata[address];

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected override void WriteXdata(ushort address, byte value) => xdata[address] = value;

        protected override uint CodeBank(ushort address) => address < 0x4000 ? 0u : sfr[PSBANK] & 0x3fu;

        protected override byte MovxPage => sfr[MPAGE];

        protected override byte ReadChipSfr(byte address)
        {
            switch(address)
            {
            case SCON: return uart.Control;
            case SBUF: return uart.Data;
            case FLASH_EXEC: return (byte)(sfr[address] & ~0x05);    // never busy
            case REG_STATUS: return 0;                               // done at once
            case BANK_RET:
                if(bankStack.Count == 0)
                {
                    this.Log(LogLevel.Warning, "Return bank stack is empty at {0:x6}", CodeAddress);
                    return sfr[PSBANK];
                }
                return bankStack.Pop();
            case PSBANK: case MPAGE:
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
            case BANK_RET:
                bankStack.Push(value);
                break;
            case PSBANK: case MPAGE: case MAP_FLASH:
            case FLASH_CMD_R: case FLASH_CMD: case FLASH_TCONF:
            case 0x9a: case 0x9b: case 0x9c: case 0x9d: case 0xbc:   // flash timing and read mode
            case 0xa2: case 0xa3: case 0xa4: case 0xa5: case 0xa6: case 0xa7:
            case 0xa9: case 0xaa: case 0xab: case 0xac: case 0xad: case 0xae: case 0xaf:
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
            case 0x9f:  // Winbond W25Q80
                sfr[0xac] = 0xef;
                sfr[0xad] = 0x40;
                sfr[0xae] = 0x14;
                break;
            case 0x03:
            case 0x0b:
            case 0x3b:
            case 0xbb:
                for(var i = 0; i < count && i < 4; i++)
                {
                    sfr[0xac + i] = address + i < flash.Size ? flash.ReadByte(address + i) : (byte)0xff;
                }
                break;
            case 0x02:
                if(CheckWriteEnabled(command))
                {
                    for(var i = 0; i < count && i < 4; i++)
                    {
                        Program(address + i, (byte)(flash.ReadByte(address + i) & sfr[0xac + i]));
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

        private void Program(int address, byte value)
        {
            if(address >= flash.Size)
            {
                return;
            }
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
        private bool writeEnabled;
        private readonly MappedMemory flash;
        private readonly byte[] xdata;
        private readonly Miscellaneous.RTL8367N_Switch switchCore;
        private readonly UART.RTL8367N_UART uart;
        private readonly HashSet<int> reportedSfrs = new HashSet<int>();

        private const byte FLASH_EXEC = 0x80, MPAGE = 0x92, PSBANK = 0x96, MAP_FLASH = 0x97, SCON = 0x98, SBUF = 0x99;
        private const byte FLASH_TCONF = 0x9e, REG_GO = 0xa0, REG_STATUS = 0xa1, FLASH_CMD_R = 0xb1, FLASH_CMD = 0xb2, BANK_RET = 0xbb;
    }
}

namespace Antmicro.Renode.Peripherals.UART
{
    // Standard 8051 serial port.  Registered on the system bus only so that Renode can find it.
    public class RTL8367N_UART : UARTBase, IBytePeripheral, IKnownSize
    {
        public RTL8367N_UART(IMachine machine) : base(machine)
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
                control |= TI;
                Update();
            }
        }

        public long Size => 2;

        public override Bits StopBits => Bits.One;

        public override Parity ParityBit => Parity.None;

        public override uint BaudRate => 57600;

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

        private byte control;
        private byte last;

        private const byte RI = 1, TI = 2;
    }
}

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // XDATA RAM.  A plain array: MappedMemory costs several times an 8051 instruction per access.
    public class Mcs51Xdata : IBytePeripheral, IKnownSize
    {
        public void Reset() => Array.Clear(Data, 0, Data.Length);

        public byte ReadByte(long offset) => Data[offset];

        public void WriteByte(long offset, byte value) => Data[offset] = value;

        public long Size => Data.Length;

        public byte[] Data { get; } = new byte[0x10000];
    }

    // Switch register file: 64K 16-bit registers behind the A0-A7 SFR window.
    // On the system bus, register N is the 16-bit word at offset 2 * N.
    public class RTL8367N_Switch : IWordPeripheral, IKnownSize
    {
        public RTL8367N_Switch()
        {
            Reset();
        }

        public void Reset()
        {
            Array.Clear(registers, 0, registers.Length);
            Array.Clear(phy, 0, phy.Length);
            seen.Clear();
            tables.Clear();
            for(var p = 0; p < PhyCount; p++)
            {
                phy[p, 0] = 0x1140;
                phy[p, 1] = 0x7949;     // no link
                phy[p, 2] = 0x001c;     // Realtek
                phy[p, 3] = 0xc980;
                phy[p, 4] = 0x01e1;
                phy[p, 9] = 0x0200;
            }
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
                value = phy[(address >> 5) & 0x1f, address & 0x1f];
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
            else if(address == TableControl)
            {
                AccessTable(value & 7, (value & 8) != 0);
            }
            else if(IsPhyRegister(address))
            {
                phy[(address >> 5) & 0x1f, address & 0x1f] = value;
            }
        }

        // For tests and scripts
        public void SetRegister(int address, int value) => registers[address] = (ushort)value;

        public int GetRegister(int address) => registers[address];

        public ushort ReadWord(long offset) => registers[offset / 2];

        public void WriteWord(long offset, ushort value) => registers[offset / 2] = value;

        public long Size => 0x20000;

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
                phy[p, r] = registers[PhyWriteData];
                this.Log(LogLevel.Debug, "PHY {0} register {1} = {2:x4}", p, r, phy[p, r]);
            }
            else
            {
                registers[PhyReadData] = phy[p, r];
            }
        }

        // The firmware also reads PHY registers directly at 0x2000 | phy << 5 | register
        private static bool IsPhyRegister(ushort address) => address >= 0x2000 && address < 0x2000 + PhyCount * 0x20;

        // Tables: 1 = ACL rules, 2 = ACL actions, 3 = 4K VLANs, 4 = L2.
        // The L2 table is indexed only; hash lookup by MAC address is not modelled.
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

        private readonly Dictionary<int, ushort[]> tables = new Dictionary<int, ushort[]>();
        private readonly ushort[] registers = new ushort[0x10000];
        private readonly ushort[,] phy = new ushort[PhyCount, 32];
        private readonly HashSet<ushort> seen = new HashSet<ushort>();

        private const int PhyCount = 5, TableWords = 10;
        private const int TableControl = 0x0500, TableAddress = 0x0501, TableWriteData = 0x0510, TableReadData = 0x0520;
        private const ushort PhyControl = 0x1f00, PhyStatus = 0x1f01, PhyAddress = 0x1f02, PhyWriteData = 0x1f03, PhyReadData = 0x1f04;
    }
}
