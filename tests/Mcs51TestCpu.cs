//
// The bare 8051 core with flat memories, for tests/mcs51.robot.
// RunTrace executes cases written by tests/mcs51_compare.py and records the
// complete state after every instruction; all judging happens in Python.
//
using System;
using System.IO;

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.CPU
{
    public class Mcs51TestCpu : Mcs51
    {
        public Mcs51TestCpu(IMachine machine, string cpuType = "mcs51-test") : base(machine, cpuType)
        {
        }

        // For the hook tests
        public int HookHits { get; set; }

        public void WriteCode(int address, byte value) => code[address] = value;

        // From a hook: PC itself wants a RegisterValue
        public void JumpTo(int address) => PC = (uint)address;

        public void SetPin(int number, bool asserted) => OnGPIO(number, asserted);

        // Runs instructions on the calling thread and returns the host time in ms
        public long Benchmark(ulong instructions)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while(instructions > 0)
            {
                var chunk = Math.Min(instructions, 100000);
                ExecuteInstructions(chunk, out var executed);
                instructions -= executed;
            }
            return watch.ElapsedMilliseconds;
        }

        public void RunTrace(string input, string output)
        {
            using(var r = new BinaryReader(File.OpenRead(input)))
            using(var w = new BinaryWriter(new BufferedStream(File.Create(output), 1 << 20)))
            {
                code = r.ReadBytes(0x10000);
                var initialXdata = r.ReadBytes(0x10000);
                var cases = r.ReadInt32();
                for(var i = 0; i < cases; i++)
                {
                    RunCase(r, w, initialXdata);
                }
            }
        }

        protected override byte FetchCode(ushort address) => code[address];

        protected override byte ReadXdata(ushort address)
        {
            Record(1, address, xdata[address]);
            return xdata[address];
        }

        protected override void WriteXdata(ushort address, byte value)
        {
            Record(2, address, value);
            xdata[address] = value;
        }

        protected override byte MovxPage => sfr[0x92];

        private void RunCase(BinaryReader r, BinaryWriter w, byte[] initialXdata)
        {
            Array.Copy(initialXdata, xdata, xdata.Length);
            OnGPIO(0, false);
            OnGPIO(1, false);
            SerialPending = false;
            Reset();

            var steps = r.ReadInt32();
            var pc = r.ReadUInt16();
            if(r.ReadBoolean())     // false: start from the reset state
            {
                for(var i = 0; i < 256; i++)
                {
                    WriteIram(i, r.ReadByte());
                }
                var values = r.ReadBytes(128);
                Array.Copy(values, 0, sfr, 0x80, 128);
                WriteDirect(TconAddress, values[TconAddress - 0x80]);
            }
            PC = pc;

            var events = r.ReadInt32();
            var next = events > 0 ? r.ReadInt32() : -1;
            for(var step = 0; step < steps; step++)
            {
                while(next == step)
                {
                    var kind = r.ReadByte();
                    var value = r.ReadByte() != 0;
                    switch(kind)
                    {
                    case 0: case 1: OnGPIO(kind, value); break;
                    case 2: SerialPending = value; break;
                    case 3: Reset(); break;
                    }
                    next = --events > 0 ? r.ReadInt32() : -1;
                }
                accessKind = 0;
                accessAddress = 0;
                accessValue = 0;
                ExecuteInstructions(1, out var _);
                w.Write((ushort)PC.RawValue);
                w.Write(accessKind);
                w.Write(accessAddress);
                w.Write(accessValue);
                for(var a = 0x80; a < 0x100; a++)
                {
                    w.Write(a == PswAddress || a == TconAddress ? ReadDirect((byte)a) : sfr[a]);
                }
                for(var a = 0; a < 256; a++)
                {
                    w.Write(ReadIram(a));
                }
            }
        }

        private void Record(byte kind, ushort address, byte value)
        {
            accessKind = kind;
            accessAddress = address;
            accessValue = value;
        }

        private byte accessKind;
        private ushort accessAddress;
        private byte accessValue;
        private byte[] code = new byte[0x10000];
        private readonly byte[] xdata = new byte[0x10000];

        private const int TconAddress = 0x88, PswAddress = 0xd0;
    }
}
