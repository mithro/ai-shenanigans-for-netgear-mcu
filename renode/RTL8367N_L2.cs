//
// Realtek RTL8367N L2 table: address learning, ageing, and the table accesses of the 8051.
//
// Entry layout, access methods and flush registers: Realtek's rtl8367b API as published in
// the rt-n56u firmware sources (rtl8367b_asicdrv_lut.c/.h, rtl8367b_reg.h).  The GS105PE
// firmware uses access method 0 only and writes 0x0107 to the configuration register.
//
using System;
using System.Collections.Generic;
using System.Linq;

using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Logging;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Everything here is called with the owner's lock held, and calls nothing outside.
    public class RTL8367N_L2 : IEmulationElement
    {
        public class Entry
        {
            // 0-2: MAC address, last two bytes first.  3: VLAN or filtering ID, bit 13 = keyed by VLAN.
            // 4: unicast: port << 8 | filtering ID << 3; multicast: port mask.  5: bit 5 = static
            public ushort[] Words = new ushort[WordCount];
            public double Seen;

            public bool IsMulticast => (Words[2] & 0x0100) != 0;
            public bool IsStatic => (Words[5] & Static) != 0;
            public int Port => (Words[4] >> 8) & 7;
            public int PortMask => IsMulticast ? Words[4] & 0xff : 1 << Port;
        }

        public RTL8367N_L2(ushort[] registers)
        {
            this.registers = registers;
        }

        public void Reset()
        {
            entries.Clear();
            index.Clear();
            free.Clear();
            for(var i = 0; i < Size; i++)
            {
                free.Add(i);
            }
            for(var port = 0; port < 8; port++)
            {
                registers[LearnLimit + port] = LearnLimitMax;   // inferred: the firmware never writes it
            }
        }

        // The word that selects VLAN or filtering ID in entries and lookups
        public static ushort Scope(bool byVlan, int id) => (ushort)(byVlan ? ByVlan | (id & 0xfff) : id & 0xf);

        public Entry Find(byte[] frame, int offset, ushort scope, double now)
        {
            return index.TryGetValue(Key(frame, offset, scope), out var i) && !HasExpired(i, now) ? entries[i] : null;
        }

        // Source address of a frame.  Static entries stay as they are.
        public void Learn(byte[] frame, ushort scope, int filteringId, int port, double now)
        {
            if((frame[6] & 1) != 0)
            {
                return;
            }
            var key = Key(frame, 6, scope);
            if(index.TryGetValue(key, out var i) && !HasExpired(i, now))
            {
                var known = entries[i];
                if(!known.IsStatic)
                {
                    known.Words[4] = UnicastWord(port, filteringId);
                    known.Seen = now;
                }
                return;
            }
            RemoveExpired(now);
            if(entries.Values.Count(x => !x.IsMulticast && !x.IsStatic && x.Port == port) >= registers[LearnLimit + port] || free.Count == 0)
            {
                this.Log(LogLevel.Debug, "No room to learn an address on port {0}", port);
                return;
            }
            var entry = new Entry { Seen = now };
            for(var w = 0; w < 3; w++)
            {
                entry.Words[w] = (ushort)((frame[10 - 2 * w] << 8) | frame[11 - 2 * w]);
            }
            entry.Words[3] = scope;
            entry.Words[4] = UnicastWord(port, filteringId);
            Add(key, entry);
        }

        // Method 0 finds an entry by address, 1 by index, 2 and up the next one from an index on
        public void Access(int method, bool write, int port, double now)
        {
            RemoveExpired(now);
            var words = new ushort[WordCount];
            Array.Copy(registers, WriteData, words, 0, words.Length);
            if(write)
            {
                Write(words, now);
                return;
            }
            var start = registers[Address] & (Size - 1);
            var found = -1;
            switch(method)
            {
            case 0:
                found = index.TryGetValue(Key(words), out var i) ? i : -1;
                break;
            case 1:
                found = entries.ContainsKey(start) ? start : -1;
                break;
            case 2: found = Next(start, x => true); break;
            case 3: found = Next(start, x => !x.IsMulticast); break;
            case 4: case 6: found = Next(start, x => x.IsMulticast); break;
            case 7: found = Next(start, x => !x.IsMulticast && x.Port == port); break;
            }
            registers[Status] = found < 0 ? (ushort)0 : (ushort)(Hit | found);
            var result = found < 0 ? new ushort[WordCount] : (ushort[])entries[found].Words.Clone();
            if(found >= 0 && !entries[found].IsMulticast && !entries[found].IsStatic)
            {
                result[4] |= (ushort)(Age(entries[found], now) << 11);
            }
            Array.Copy(result, 0, registers, ReadData, WordCount);
        }

        // On a write of register 0x0a36: dynamic entries of the ports, or all of them (bit 2 of 0x0a38)
        public void Flush(int ports)
        {
            var control = registers[FlushMode];
            var id = registers[FlushId];
            Remove(x => !x.IsMulticast && (ports & (1 << x.Port)) != 0 && (!x.IsStatic || (control & 4) != 0)
                && ((control & 3) != 1 || x.Words[3] == Scope(true, id & 0xfff))
                && ((control & 3) != 2 || ((x.Words[4] >> 3) & 0xf) == id >> 12));
        }

        public void LinkDown(int port)
        {
            if((registers[Configuration] & KeepOnLinkDown) == 0)
            {
                Remove(x => !x.IsMulticast && !x.IsStatic && x.Port == port);
            }
        }

        public int Count => entries.Count;

        private static ushort UnicastWord(int port, int filteringId) => (ushort)((port << 8) | ((filteringId & 0xf) << 3));

        private void Write(ushort[] words, double now)
        {
            var key = Key(words);
            var entry = new Entry { Words = words, Seen = now };
            // Inferred: the firmware deletes an entry by writing words 4 and 5 as 0
            var isValid = entry.IsStatic || (entry.IsMulticast ? (words[5] & 0x40) != 0 : (words[4] & 0x3800) != 0);
            if(index.TryGetValue(key, out var i))
            {
                Remove(i);
            }
            else
            {
                i = 0;
            }
            if(!isValid)
            {
                registers[Status] = (ushort)(Hit | i);
                return;
            }
            if(!entry.IsMulticast && !entry.IsStatic)
            {
                var age = (words[4] >> 11) & 7;
                entry.Seen = now - Math.Max(0, AgeSteps - age) * StepSeconds;
                words[4] &= 0xc7ff;
            }
            var place = Add(key, entry);
            registers[Status] = place < 0 ? (ushort)0 : (ushort)(Hit | place);
        }

        private int Next(int start, Func<Entry, bool> accept)
        {
            // Inferred: the search starts at the given index and wraps round
            return entries.Where(x => accept(x.Value)).Select(x => x.Key)
                .OrderBy(x => (x - start) & (Size - 1)).DefaultIfEmpty(-1).First();
        }

        private int Add(Tuple<ulong, ushort> key, Entry entry)
        {
            if(free.Count == 0)
            {
                this.Log(LogLevel.Warning, "L2 table is full, entry dropped");
                return -1;
            }
            var place = free.Min;
            free.Remove(place);
            entries[place] = entry;
            index[key] = place;
            return place;
        }

        private void Remove(int place)
        {
            index.Remove(Key(entries[place].Words));
            entries.Remove(place);
            free.Add(place);
        }

        private void Remove(Func<Entry, bool> which)
        {
            foreach(var place in entries.Where(x => which(x.Value)).Select(x => x.Key).ToArray())
            {
                Remove(place);
            }
        }

        private void RemoveExpired(double now) => Remove(x => IsExpired(x, now));

        private bool HasExpired(int place, double now)
        {
            if(!IsExpired(entries[place], now))
            {
                return false;
            }
            Remove(place);
            return true;
        }

        private bool IsExpired(Entry entry, double now)
        {
            return !entry.IsMulticast && !entry.IsStatic && AgeSteps != 0 && Age(entry, now) <= 0
                && (registers[AgeingOff] & (1 << entry.Port)) == 0;
        }

        // Counts down to 0
        private int Age(Entry entry, double now)
        {
            var steps = Math.Max(AgeSteps, 1);
            return Math.Max(0, Math.Min(steps, steps - (int)((now - entry.Seen) / StepSeconds)));
        }

        private int AgeSteps => registers[Configuration] & 7;

        // The rtl8367b API's table of ageing times gives 44.3, 59 and 65.4 seconds per step for
        // speeds 0, 2 and 3.  The firmware uses speed 1, which is interpolated.
        private double StepSeconds => new [] { 44.3, 51.7, 59.0, 65.4 }[(registers[Configuration] >> 8) & 3];

        private static Tuple<ulong, ushort> Key(byte[] frame, int offset, ushort scope)
        {
            var address = 0ul;
            for(var i = 0; i < 6; i++)
            {
                address = (address << 8) | frame[offset + i];
            }
            return Tuple.Create(address, scope);
        }

        private static Tuple<ulong, ushort> Key(ushort[] words)
        {
            return Tuple.Create(((ulong)words[2] << 32) | ((ulong)words[1] << 16) | words[0], (ushort)(words[3] & (ByVlan | 0xfff)));
        }

        private readonly ushort[] registers;
        private readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        private readonly Dictionary<Tuple<ulong, ushort>, int> index = new Dictionary<Tuple<ulong, ushort>, int>();
        private readonly SortedSet<int> free = new SortedSet<int>();

        private const int WordCount = 10, Size = 2048, Static = 0x20, ByVlan = 0x2000, Hit = 0x1000;
        private const int Address = 0x0501, Status = 0x0502, WriteData = 0x0510, ReadData = 0x0520;
        private const int LearnLimit = 0x0a20, LearnLimitMax = 0x0840, Configuration = 0x0a30, KeepOnLinkDown = 0x20;
        private const int AgeingOff = 0x0a31, FlushId = 0x0a37, FlushMode = 0x0a38;
    }
}
