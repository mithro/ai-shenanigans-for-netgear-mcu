//
// Interpreted MCS-51 (8051) core for Renode.  Renode has no 8051 of its own.
//
// The core is generic: chip specific code fetch, XDATA and SFR behaviour is
// supplied by a subclass (see RTL8367N.cs).
//
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

using Antmicro.Renode.Core;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Utilities;

using ELFSharp.ELF;

using Endianess = ELFSharp.ELF.Endianess;

namespace Antmicro.Renode.Peripherals.CPU
{
    // Renode compiles included files without waiting for the JIT to warm up well, so
    // the methods on the hot path ask for full optimisation themselves.
    public abstract class Mcs51 : BaseCPU, IGPIOReceiver, ICpuSupportingGdb
    {
        protected Mcs51(IMachine machine, string cpuType) : base(0, cpuType, machine, Endianess.BigEndian)
        {
            ResetCore();
        }

        public override void Reset()
        {
            base.Reset();
            ResetCore();
        }

        // Also run by the constructor: Renode does not reset a new machine
        private void ResetCore()
        {
            // The internal RAM keeps its contents, as the DW8051 databook and Intel's manual say
            Array.Clear(sfr, 0, sfr.Length);
            pc = 0;
            sfr[SP] = 7;
            sfr[CKCON] = 1;
            sfr[IP] = 0x80;
            activePriorities = 0;
            interruptBlocked = false;
            externalEdge[0] = externalEdge[1] = false;
            stoppedAt = NoAddress;
            timerAccumulator0 = timerAccumulatorTh0 = timerAccumulator1 = timerAccumulator2 = 0;
        }

        // External interrupt pins, active high here: 0 = INT0, 1 = INT1
        public void OnGPIO(int number, bool value)
        {
            if(number < 0 || number > 1)
            {
                this.Log(LogLevel.Warning, "No such interrupt input: {0}", number);
                return;
            }
            // Only a change counts as an edge, and only in edge mode (ITx set) is it remembered
            if(value && !externalLevel[number] && EdgeTriggered(number))
            {
                externalEdge[number] = true;
            }
            externalLevel[number] = value;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public override ExecutionResult ExecuteInstructions(ulong numberOfInstructionsToExecute, out ulong numberOfExecutedInstructions)
        {
            numberOfExecutedInstructions = 0;
            // Reading the property takes a lock; it cannot change within one call
            perMips = PerformanceInMips;
            // The hooks here have run already: execute the instruction they stopped at
            var resuming = stoppedAt == CodeAddress;
            stoppedAt = NoAddress;
            endBatch = false;
            while(numberOfInstructionsToExecute-- > 0)
            {
                if(resuming)
                {
                    resuming = false;
                }
                else
                {
                    // Not after RETI or a write to IE/IP: the 8051 always runs one more instruction
                    if(interruptBlocked)
                    {
                        interruptBlocked = false;
                    }
                    else if((sfr[IE] & 0x80) != 0)
                    {
                        HandleInterrupts();
                    }

                    // After interrupt entry, so that hooks see handlers start and do not
                    // fire for an instruction that an interrupt is about to delay
                    if(hooks.Count > 0 && hooks.ContainsKey(CodeAddress))
                    {
                        stoppedAt = CodeAddress;
                        return ExecutionResult.StoppedAtBreakpoint;
                    }
                }

                Step8051();
                TickTimers();
                numberOfExecutedInstructions++;
                executedInstructions++;
                if(endBatch)
                {
                    break;
                }
            }
            return ExecutionResult.Ok;
        }

        public void AddHook(ulong addr, CpuAddressHook hook)
        {
            ChangeHooks(all =>
            {
                if(!all.TryGetValue(addr, out var set))
                {
                    all[addr] = set = new HashSet<CpuAddressHook>();
                }
                set.Add(hook);
            });
        }

        public void RemoveHook(ulong addr, CpuAddressHook hook)
        {
            ChangeHooks(all =>
            {
                if(all.TryGetValue(addr, out var set) && set.Remove(hook) && set.Count == 0)
                {
                    all.Remove(addr);
                }
            });
        }

        public void RemoveHooksAt(ulong addr)
        {
            ChangeHooks(all => all.Remove(addr));
        }

        public void RemoveHooks(CpuAddressHook hook)
        {
            foreach(var addr in hooks.Keys.ToList())
            {
                RemoveHook(addr, hook);
            }
        }

        public void RemoveAllHooks()
        {
            ChangeHooks(all => all.Clear());
        }

        // The monitor changes hooks while the CPU thread reads them, so replace the whole set
        private void ChangeHooks(Action<Dictionary<ulong, HashSet<CpuAddressHook>>> change)
        {
            lock(hooksLock)
            {
                var copy = hooks.ToDictionary(x => x.Key, x => new HashSet<CpuAddressHook>(x.Value));
                change(copy);
                hooks = copy;
            }
        }

        public void AddHookAtInterruptBegin(Action<ulong> hook)
        {
            throw new RecoverableException("Not implemented for the 8051 core");
        }

        public void AddHookAtInterruptEnd(Action<ulong> hook)
        {
            throw new RecoverableException("Not implemented for the 8051 core");
        }

        public void AddHookAtWfiStateChange(Action<bool> hook)
        {
            throw new RecoverableException("Not implemented for the 8051 core");
        }

        public void EnterSingleStepModeSafely(HaltArguments args)
        {
            ExecutionMode = ExecutionMode.SingleStep;
        }

        // Register numbers: 0-7 = R0-R7, 8 = A, 9 = B, 10 = DPTR, 11 = SP, 12 = PSW, 13 = PC
        public void SetRegister(int register, RegisterValue value)
        {
            var v = (uint)value.RawValue;
            if(register >= 0 && register < 8)
            {
                iram[BankBase + register] = (byte)v;
                return;
            }
            switch(register)
            {
            case 8: sfr[ACC] = (byte)v; break;
            case 9: sfr[B] = (byte)v; break;
            case 10: Dptr = (ushort)v; break;
            case 11: sfr[SP] = (byte)v; break;
            case 12: sfr[PSW] = (byte)v; break;
            case 13: PC = v; break;
            default: throw new RecoverableException($"No register {register}");
            }
        }

        public void SetRegisterUnsafe(int register, RegisterValue value)
        {
            SetRegister(register, value);
        }

        public RegisterValue GetRegister(int register)
        {
            if(register >= 0 && register < 8)
            {
                return RegisterValue.Create(iram[BankBase + register], 32);
            }
            switch(register)
            {
            case 8: return RegisterValue.Create(sfr[ACC], 32);
            case 9: return RegisterValue.Create(sfr[B], 32);
            case 10: return RegisterValue.Create(Dptr, 32);
            case 11: return RegisterValue.Create(sfr[SP], 32);
            case 12: return RegisterValue.Create(ReadPsw(), 32);
            case 13: return PC;
            default: throw new RecoverableException($"No register {register}");
            }
        }

        public RegisterValue GetRegisterUnsafe(int register)
        {
            return GetRegister(register);
        }

        public IEnumerable<CPURegister> GetRegisters()
        {
            return Enumerable.Range(0, 14).Select(i => new CPURegister(i, 32, isGeneral: true, isReadonly: false));
        }

        // Monitor helpers
        public byte ReadIram(int address) => iram[address & 0xff];

        public void WriteIram(int address, byte value) => iram[address & 0xff] = value;

        public byte PeekCode(int address) => FetchCode((ushort)address);

        public string DumpState()
        {
            var r = string.Join(" ", Enumerable.Range(0, 8).Select(i => iram[BankBase + i].ToString("x2")));
            return $"pc={CodeAddress:x6} a={sfr[ACC]:x2} b={sfr[B]:x2} dptr={Dptr:x4} sp={sfr[SP]:x2} psw={ReadPsw():x2} r0-7={r}";
        }

        public override string Architecture => "mcs51";

        public override RegisterValue PC
        {
            get => RegisterValue.Create(CodeAddress, 32);
            set => pc = (ushort)value.RawValue;
        }

        public override ulong ExecutedInstructions => executedInstructions;

        public string GDBArchitecture => "8051";

        public List<GDBFeatureDescriptor> GDBFeatures => new List<GDBFeatureDescriptor>();

        // CPU clock in kHz.  Timers are derived from it and from PerformanceInMips,
        // so that they agree with virtual time whatever the instruction rate is.
        public uint ClockKhz { get; set; } = 125000;

        protected override bool ExecutionFinished(ExecutionResult result)
        {
            if(result == ExecutionResult.StoppedAtBreakpoint && hooks.TryGetValue(CodeAddress, out var set))
            {
                var address = CodeAddress;
                foreach(var hook in set.ToList())
                {
                    hook(this, address);
                }
                return true;
            }
            return false;
        }

        protected abstract byte FetchCode(ushort address);

        protected abstract byte ReadXdata(ushort address);

        protected abstract void WriteXdata(ushort address, byte value);

        // Called for every SFR outside the core's own set
        protected virtual byte ReadChipSfr(byte address) => sfr[address];

        protected virtual void WriteChipSfr(byte address, byte value) => sfr[address] = value;

        // Opcode A5, which the 8051 leaves undefined.  Chips and models may give it a meaning.
        protected virtual void ReservedOpcode() => this.Log(LogLevel.Error, "Undefined opcode a5 at {0:x6}", CodeAddress - 1);

        // Vector of a pending chip specific interrupt, or 0.  Served at low priority after the standard ones.
        protected virtual ushort PendingChipInterrupt => 0;

        // For models that stop the CPU: IsHalted alone lets the current batch of instructions run on
        protected void HaltNow()
        {
            IsHalted = true;
            endBatch = true;
        }

        // Upper address byte for MOVX @Ri
        protected virtual byte MovxPage => 0;

        // Bank number shown in the upper bits of the reported PC
        protected virtual uint CodeBank(ushort address) => 0;

        protected uint CodeAddress => (CodeBank(pc) << 16) | pc;

        protected bool SerialPending { get; set; }

        protected readonly byte[] sfr = new byte[256];

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Step8051()
        {
            var op = Fetch();
            var lo = op & 0x0f;

            if(lo == 1)     // AJMP / ACALL
            {
                var low = Fetch();
                var target = (ushort)((pc & 0xf800) | ((op & 0xe0) << 3) | low);
                if((op & 0x10) != 0)
                {
                    PushPc();
                }
                pc = target;
                return;
            }

            if(lo >= 4)
            {
                StepRegular(op, lo);
                return;
            }

            switch(op)
            {
            case 0x00: break;
            case 0x02: pc = Fetch16(); break;
            case 0x03: A = (byte)((A >> 1) | (A << 7)); break;
            case 0x10: // JBC
            {
                var bit = Fetch();
                var rel = Fetch();
                if(ReadBit(bit, true))
                {
                    WriteBit(bit, false);
                    Branch(rel);
                }
                break;
            }
            case 0x12:
            {
                var t = Fetch16();
                PushPc();
                pc = t;
                break;
            }
            case 0x13:
            {
                var c = Carry;
                Carry = (A & 1) != 0;
                A = (byte)((A >> 1) | (c ? 0x80 : 0));
                break;
            }
            case 0x20: { var bit = Fetch(); var rel = Fetch(); if(ReadBit(bit)) Branch(rel); break; }
            case 0x22: PopPc(); break;
            case 0x23: A = (byte)((A << 1) | (A >> 7)); break;
            case 0x30: { var bit = Fetch(); var rel = Fetch(); if(!ReadBit(bit)) Branch(rel); break; }
            case 0x32:
                PopPc();
                activePriorities &= (byte)((activePriorities & 2) != 0 ? ~2 : ~1);
                interruptBlocked = true;
                break;
            case 0x33:
            {
                var c = Carry;
                Carry = (A & 0x80) != 0;
                A = (byte)((A << 1) | (c ? 1 : 0));
                break;
            }
            case 0x40: { var rel = Fetch(); if(Carry) Branch(rel); break; }
            case 0x50: { var rel = Fetch(); if(!Carry) Branch(rel); break; }
            case 0x60: { var rel = Fetch(); if(A == 0) Branch(rel); break; }
            case 0x70: { var rel = Fetch(); if(A != 0) Branch(rel); break; }
            case 0x80: { var rel = Fetch(); Branch(rel); break; }
            case 0x42: { var d = Fetch(); WriteDirect(d, (byte)(ReadDirect(d, true) | A)); break; }
            case 0x43: { var d = Fetch(); var i = Fetch(); WriteDirect(d, (byte)(ReadDirect(d, true) | i)); break; }
            case 0x52: { var d = Fetch(); WriteDirect(d, (byte)(ReadDirect(d, true) & A)); break; }
            case 0x53: { var d = Fetch(); var i = Fetch(); WriteDirect(d, (byte)(ReadDirect(d, true) & i)); break; }
            case 0x62: { var d = Fetch(); WriteDirect(d, (byte)(ReadDirect(d, true) ^ A)); break; }
            case 0x63: { var d = Fetch(); var i = Fetch(); WriteDirect(d, (byte)(ReadDirect(d, true) ^ i)); break; }
            case 0x72: Carry |= ReadBit(Fetch()); break;
            case 0x73: pc = (ushort)(Dptr + A); break;
            case 0x82: Carry &= ReadBit(Fetch()); break;
            case 0x83: A = FetchCode((ushort)(pc + A)); break;
            case 0x90: Dptr = Fetch16(); break;
            case 0x92: { var bit = Fetch(); WriteBit(bit, Carry); break; }
            case 0x93: A = FetchCode((ushort)(Dptr + A)); break;
            case 0xa0: Carry |= !ReadBit(Fetch()); break;
            case 0xa2: Carry = ReadBit(Fetch()); break;
            case 0xa3: Dptr++; break;
            case 0xb0: Carry &= !ReadBit(Fetch()); break;
            case 0xb2: { var bit = Fetch(); WriteBit(bit, !ReadBit(bit, true)); break; }
            case 0xb3: Carry = !Carry; break;
            case 0xc0: { var d = Fetch(); sfr[SP]++; iram[sfr[SP]] = ReadDirect(d); break; }   // PUSH SP stores the new SP
            case 0xc2: WriteBit(Fetch(), false); break;
            case 0xc3: Carry = false; break;
            case 0xd0: { var d = Fetch(); WriteDirect(d, Pop()); break; }
            case 0xd2: WriteBit(Fetch(), true); break;
            case 0xd3: Carry = true; break;
            case 0xe0: A = ReadXdata(Dptr); break;
            case 0xe2:
            case 0xe3: A = ReadXdata((ushort)((MovxPage << 8) | iram[BankBase + (op & 1)])); break;
            case 0xf0: WriteXdata(Dptr, A); break;
            case 0xf2:
            case 0xf3: WriteXdata((ushort)((MovxPage << 8) | iram[BankBase + (op & 1)]), A); break;
            default:
                throw new InvalidOperationException($"unhandled opcode {op:x2}");
            }
        }

        // Opcodes whose low nibble (4-f) selects the operand
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void StepRegular(byte op, int lo)
        {
            switch(op >> 4)
            {
            case 0x0:
            case 0x1:
            {
                var delta = (op >> 4) == 0 ? 1 : -1;
                if(lo == 4) { A = (byte)(A + delta); break; }
                if(lo == 5) { var d = Fetch(); WriteDirect(d, (byte)(ReadDirect(d, true) + delta)); break; }
                var a = OperandAddress(lo);
                iram[a] = (byte)(iram[a] + delta);
                break;
            }
            case 0x2: Add(Operand(lo), false); break;
            case 0x3: Add(Operand(lo), Carry); break;
            case 0x4: A |= Operand(lo); break;
            case 0x5: A &= Operand(lo); break;
            case 0x6: A ^= Operand(lo); break;
            case 0x7:
                if(lo == 4) { A = Fetch(); break; }
                if(lo == 5) { var d = Fetch(); WriteDirect(d, Fetch()); break; }
                iram[OperandAddress(lo)] = Fetch();
                break;
            case 0x8:
                if(lo == 4) { Divide(); break; }
                if(lo == 5) { var s = Fetch(); var d = Fetch(); WriteDirect(d, ReadDirect(s)); break; }
                WriteDirect(Fetch(), iram[OperandAddress(lo)]);
                break;
            case 0x9: Subtract(Operand(lo)); break;
            case 0xa:
                if(lo == 4) { Multiply(); break; }
                if(lo == 5) { ReservedOpcode(); break; }
                iram[OperandAddress(lo)] = ReadDirect(Fetch());
                break;
            case 0xb:
            {
                byte left, right;
                if(lo == 4) { left = A; right = Fetch(); }
                else if(lo == 5) { left = A; right = ReadDirect(Fetch()); }
                else { left = iram[OperandAddress(lo)]; right = Fetch(); }
                var rel = Fetch();
                Carry = left < right;
                if(left != right) Branch(rel);
                break;
            }
            case 0xc:
            {
                if(lo == 4) { A = (byte)((A << 4) | (A >> 4)); break; }
                var old = A;
                if(lo == 5) { var d = Fetch(); A = ReadDirect(d, true); WriteDirect(d, old); break; }
                var a = OperandAddress(lo);
                A = iram[a];
                iram[a] = old;
                break;
            }
            case 0xd:
            {
                if(lo == 4) { DecimalAdjust(); break; }
                if(lo == 5)
                {
                    var d = Fetch();
                    var rel = Fetch();
                    var v = (byte)(ReadDirect(d, true) - 1);
                    WriteDirect(d, v);
                    if(v != 0) Branch(rel);
                    break;
                }
                var a = OperandAddress(lo);
                if(lo < 8)      // XCHD
                {
                    var m = iram[a];
                    iram[a] = (byte)((m & 0xf0) | (A & 0x0f));
                    A = (byte)((A & 0xf0) | (m & 0x0f));
                    break;
                }
                var r = Fetch();
                if(--iram[a] != 0) Branch(r);
                break;
            }
            case 0xe:
                A = lo == 4 ? (byte)0 : Operand(lo);
                break;
            case 0xf:
                if(lo == 4) { A = (byte)~A; break; }
                if(lo == 5) { WriteDirect(Fetch(), A); break; }
                iram[OperandAddress(lo)] = A;
                break;
            }
        }

        // lo: 6,7 = @R0,@R1; 8-f = R0-R7
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private int OperandAddress(int lo)
        {
            return lo < 8 ? iram[BankBase + (lo & 1)] : BankBase + (lo & 7);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private byte Operand(int lo)
        {
            switch(lo)
            {
            case 4: return Fetch();
            case 5: return ReadDirect(Fetch());
            default: return iram[OperandAddress(lo)];
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Add(byte value, bool carry)
        {
            var c = carry ? 1 : 0;
            var a = A;
            var r = a + value + c;
            var psw = sfr[PSW] & ~(FlagC | FlagAC | FlagOV);
            if(r > 0xff) psw |= FlagC;
            if((a & 15) + (value & 15) + c > 15) psw |= FlagAC;
            if(((a ^ r) & (value ^ r) & 0x80) != 0) psw |= FlagOV;
            sfr[PSW] = (byte)psw;
            A = (byte)r;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Subtract(byte value)
        {
            var c = Carry ? 1 : 0;
            var a = A;
            var r = a - value - c;
            var psw = sfr[PSW] & ~(FlagC | FlagAC | FlagOV);
            if(r < 0) psw |= FlagC;
            if((a & 15) - (value & 15) - c < 0) psw |= FlagAC;
            if(((a ^ value) & (a ^ r) & 0x80) != 0) psw |= FlagOV;
            sfr[PSW] = (byte)psw;
            A = (byte)r;
        }

        private void Multiply()
        {
            var r = A * sfr[B];
            A = (byte)r;
            sfr[B] = (byte)(r >> 8);
            sfr[PSW] = (byte)((sfr[PSW] & ~(FlagC | FlagOV)) | (r > 0xff ? FlagOV : 0));
        }

        private void Divide()
        {
            var psw = sfr[PSW] & ~(FlagC | FlagOV);
            if(sfr[B] == 0)
            {
                psw |= FlagOV;
            }
            else
            {
                var a = A;
                A = (byte)(a / sfr[B]);
                sfr[B] = (byte)(a % sfr[B]);
            }
            sfr[PSW] = (byte)psw;
        }

        private void DecimalAdjust()
        {
            int a = A;
            var carry = Carry;
            if((a & 15) > 9 || (sfr[PSW] & FlagAC) != 0) a += 6;
            if(a > 0xff) carry = true;
            if(((a >> 4) & 15) > 9 || carry) a += 0x60;
            if(a > 0xff) carry = true;
            Carry = carry;
            A = (byte)a;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected byte ReadDirect(byte address, bool readModifyWrite = false)
        {
            if(address < 0x80) return iram[address];
            switch(address)
            {
            case ACC: case B: case SP: case DPL: case DPH:
            case IE: case IP: case TMOD: case TL0: case TL1: case TH0: case TH1:
            case T2CON: case RCAP2L: case RCAP2H: case TL2: case TH2: case CKCON:
                return sfr[address];
            case PSW:
                return ReadPsw();
            case TCON:
                return (byte)((sfr[TCON] & 0xf5) | (ExternalPending(0) ? 2 : 0) | (ExternalPending(1) ? 8 : 0));
            default:
                return ReadChipSfr(address);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        protected void WriteDirect(byte address, byte value)
        {
            if(address < 0x80)
            {
                iram[address] = value;
                return;
            }
            switch(address)
            {
            case IE:
            case IP:
                interruptBlocked = true;
                sfr[address] = address == IP ? (byte)(value | 0x80) : value;
                break;
            case TCON:
                // Software can set and clear IE0/IE1 in edge mode; in level mode they follow the pin
                sfr[TCON] = value;
                externalEdge[0] = (value & 0x03) == 0x03;
                externalEdge[1] = (value & 0x0c) == 0x0c;
                break;
            case ACC: case B: case PSW: case SP: case DPL: case DPH:
            case TMOD: case TL0: case TL1: case TH0: case TH1:
            case T2CON: case RCAP2L: case RCAP2H: case TL2: case TH2: case CKCON:
                sfr[address] = value;
                break;
            default:
                WriteChipSfr(address, value);
                break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private bool ReadBit(byte bit, bool readModifyWrite = false)
        {
            var address = bit < 0x80 ? (byte)(0x20 + (bit >> 3)) : (byte)(bit & 0xf8);
            return (ReadDirect(address, readModifyWrite) & (1 << (bit & 7))) != 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void WriteBit(byte bit, bool value)
        {
            var address = bit < 0x80 ? (byte)(0x20 + (bit >> 3)) : (byte)(bit & 0xf8);
            var old = ReadDirect(address, true);
            var mask = (byte)(1 << (bit & 7));
            WriteDirect(address, value ? (byte)(old | mask) : (byte)(old & ~mask));
        }

        private byte ReadPsw()
        {
            var p = A;
            p ^= (byte)(p >> 4);
            p ^= (byte)(p >> 2);
            p ^= (byte)(p >> 1);
            return (byte)((sfr[PSW] & 0xfe) | (p & 1));
        }

        private void Push(byte value) => iram[++sfr[SP]] = value;

        private byte Pop() => iram[sfr[SP]--];

        private void PushPc()
        {
            Push((byte)pc);
            Push((byte)(pc >> 8));
        }

        private void PopPc()
        {
            var high = Pop();
            pc = (ushort)((high << 8) | Pop());
        }

        private void Branch(byte rel) => pc = (ushort)(pc + (sbyte)rel);

        private byte Fetch() => FetchCode(pc++);

        private ushort Fetch16()
        {
            var high = Fetch();
            return (ushort)((high << 8) | Fetch());
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void HandleInterrupts()
        {
            var ie = sfr[IE];
            var tcon = sfr[TCON];
            for(var level = 1; level >= 0; level--)
            {
                if((activePriorities & (level == 1 ? 2 : 3)) != 0)
                {
                    continue;
                }
                for(var source = 0; source < 6; source++)
                {
                    if((ie & (1 << source)) == 0 || ((sfr[IP] >> source) & 1) != level)
                    {
                        continue;
                    }
                    var pending = false;
                    switch(source)
                    {
                    case 0: pending = ExternalPending(0); break;
                    case 1: pending = (tcon & 0x20) != 0; break;
                    case 2: pending = ExternalPending(1); break;
                    case 3: pending = (tcon & 0x80) != 0; break;
                    case 4: pending = SerialPending; break;
                    case 5: pending = (sfr[T2CON] & 0xc0) != 0; break;
                    }
                    if(!pending)
                    {
                        continue;
                    }
                    // Hardware clears these on entry; RI/TI and TF2 are left to software
                    if(source == 1) sfr[TCON] &= 0xdf;
                    if(source == 3) sfr[TCON] &= 0x7f;
                    if(source == 0 || source == 2) externalEdge[source / 2] = false;
                    PushPc();
                    pc = (ushort)(3 + 8 * source);
                    activePriorities |= (byte)(level == 1 ? 2 : 1);
                    return;
                }
            }
            if(activePriorities == 0 && PendingChipInterrupt != 0)
            {
                var vector = PendingChipInterrupt;
                PushPc();
                pc = vector;
                activePriorities |= 1;
            }
        }

        private bool EdgeTriggered(int line) => (sfr[TCON] & (line == 0 ? 1 : 4)) != 0;

        // The IE0/IE1 flags.  Kept outside sfr[TCON] because OnGPIO may run on another thread.
        private bool ExternalPending(int line) => EdgeTriggered(line) ? externalEdge[line] : externalLevel[line];

        // Half of TMOD.  C/T selects pins T0/T1, which are not connected; GATE needs INTx deasserted.
        private bool CountsClock(int mode, int line) => (mode & 4) == 0 && ((mode & 8) == 0 || !externalLevel[line]);

        // Advance the timers by one average instruction's worth of clocks
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void TickTimers()
        {
            var tcon = sfr[TCON];
            var tmod = sfr[TMOD];
            // Timer 0 in mode 3 is two 8-bit timers.  Its TH0 half takes over TR1 and TF1;
            // timer 1 then always runs, without an interrupt, unless it is in mode 3 itself.
            var split = (tmod & 3) == 3;
            if((tcon & 0x10) != 0 && CountsClock(tmod, 0))
            {
                timerAccumulator0 += ClockKhz;
                var limit = perMips * 1000 * ((sfr[CKCON] & 0x08) != 0 ? 4u : 12u);
                while(timerAccumulator0 >= limit) { timerAccumulator0 -= limit; TickTimer01(TL0, TH0, tmod & 3, 0x20); }
            }
            if(split && (tcon & 0x40) != 0)
            {
                timerAccumulatorTh0 += ClockKhz;
                var limit = perMips * 1000 * ((sfr[CKCON] & 0x08) != 0 ? 4u : 12u);
                while(timerAccumulatorTh0 >= limit) { timerAccumulatorTh0 -= limit; if(++sfr[TH0] == 0) sfr[TCON] |= 0x80; }
            }
            if(((tcon & 0x40) != 0 || split) && (tmod & 0x30) != 0x30 && CountsClock(tmod >> 4, 1))
            {
                timerAccumulator1 += ClockKhz;
                var limit = perMips * 1000 * ((sfr[CKCON] & 0x10) != 0 ? 4u : 12u);
                while(timerAccumulator1 >= limit) { timerAccumulator1 -= limit; TickTimer01(TL1, TH1, (tmod >> 4) & 3, (byte)(split ? 0 : 0x80)); }
            }
            // Timer 2 as baud rate generator (RCLK/TCLK set) raises no interrupt and is not simulated
            if((sfr[T2CON] & 0x36) == 0x04)
            {
                timerAccumulator2 += ClockKhz;
                var limit = perMips * 1000 * ((sfr[CKCON] & 0x20) != 0 ? 4u : 12u);
                while(timerAccumulator2 >= limit)
                {
                    timerAccumulator2 -= limit;
                    if(++sfr[TL2] == 0 && ++sfr[TH2] == 0)
                    {
                        sfr[T2CON] |= 0x80;
                        if((sfr[T2CON] & 1) == 0)
                        {
                            sfr[TL2] = sfr[RCAP2L];
                            sfr[TH2] = sfr[RCAP2H];
                        }
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void TickTimer01(byte tl, byte th, int mode, byte overflowFlag)
        {
            var overflow = false;
            switch(mode)
            {
            case 0:
                sfr[tl] = (byte)((sfr[tl] + 1) & 0x1f);
                overflow = sfr[tl] == 0 && ++sfr[th] == 0;
                break;
            case 1:
                overflow = ++sfr[tl] == 0 && ++sfr[th] == 0;
                break;
            case 2:
                overflow = ++sfr[tl] == 0;
                if(overflow) sfr[tl] = sfr[th];
                break;
            default:    // TL0 only: timer 1 stops in mode 3
                overflow = ++sfr[tl] == 0;
                break;
            }
            if(overflow) sfr[TCON] |= overflowFlag;
        }

        private int BankBase => sfr[PSW] & 0x18;

        private byte A
        {
            get => sfr[ACC];
            set => sfr[ACC] = value;
        }

        private bool Carry
        {
            get => (sfr[PSW] & FlagC) != 0;
            set => sfr[PSW] = (byte)(value ? sfr[PSW] | FlagC : sfr[PSW] & ~FlagC);
        }

        private ushort Dptr
        {
            get => (ushort)((sfr[DPH] << 8) | sfr[DPL]);
            set
            {
                sfr[DPH] = (byte)(value >> 8);
                sfr[DPL] = (byte)value;
            }
        }

        private ushort pc;
        private uint perMips;
        private ulong executedInstructions;
        private byte activePriorities;
        private bool interruptBlocked;
        private bool endBatch;
        private uint stoppedAt = NoAddress;
        private uint timerAccumulator0;
        private uint timerAccumulatorTh0;
        private uint timerAccumulator1;
        private uint timerAccumulator2;
        private readonly bool[] externalLevel = new bool[2];
        private readonly bool[] externalEdge = new bool[2];
        private readonly byte[] iram = new byte[256];
        private readonly object hooksLock = new object();
        private volatile Dictionary<ulong, HashSet<CpuAddressHook>> hooks = new Dictionary<ulong, HashSet<CpuAddressHook>>();

        private const uint NoAddress = 0xffffffff;
        private const byte SP = 0x81, DPL = 0x82, DPH = 0x83, TCON = 0x88, TMOD = 0x89;
        private const byte TL0 = 0x8a, TL1 = 0x8b, TH0 = 0x8c, TH1 = 0x8d, CKCON = 0x8e;
        private const byte IE = 0xa8, IP = 0xb8, T2CON = 0xc8, RCAP2L = 0xca, RCAP2H = 0xcb;
        private const byte TL2 = 0xcc, TH2 = 0xcd, PSW = 0xd0, ACC = 0xe0, B = 0xf0;
        private const int FlagC = 0x80, FlagAC = 0x40, FlagOV = 0x04;
    }
}
