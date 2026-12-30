//
// Realtek RTL8367N port statistics (MIB counters) and rate limiting.
//
// Counter offsets and the way to read them: Linux's rtl8365mb.c and Realtek's rtl8367b API
// as published in the rt-n56u firmware sources.  Rates are in units of 8 kbit/s there.
//
using System;
using System.Collections.Generic;
using System.Linq;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Each port has 124 words of counters, lowest word first.  The address register counts in steps
    // of 4 words, and writing it copies those 4 words to the data registers.
    // The locks of the owner protect both classes.
    public class RTL8367N_Mib
    {
        public RTL8367N_Mib(ushort[] registers)
        {
            this.registers = registers;
        }

        public void Reset() => Array.Clear(words, 0, words.Length);

        public void Select()
        {
            var first = registers[Address] * 4;
            for(var i = 0; i < 4; i++)
            {
                registers[Data + i] = first + i < words.Length ? words[first + i] : (ushort)0;
            }
        }

        // The firmware's "Clear Counters" sets the bits of ports 0 to 5 one after the other
        public void Control(int value)
        {
            for(var port = 0; port < PortCount; port++)
            {
                if((value & GlobalReset) != 0 || (value & (FirstPortReset << port)) != 0)
                {
                    Array.Clear(words, port * WordsPerPort, WordsPerPort);
                }
            }
            registers[ControlRegister] = 0;     // the reset is over at once
        }

        public void CountReceived(int port, byte[] frame)
        {
            var size = SizeOnWire(frame);
            Add(port, InOctets, 4, size);
            Add(port, Octets, 4, size);
            Add(port, IsBroadcast(frame) ? InBroadcast : (frame[0] & 1) != 0 ? InMulticast : InUnicast, 2, 1);
            Add(port, size <= 64 ? Size64 : size < 128 ? Size64 + 2 : size < 256 ? Size64 + 4 : size < 512 ? Size64 + 6
                : size < 1024 ? Size64 + 8 : size <= 1522 ? Size64 + 10 : Oversize, 2, 1);
        }

        public void CountSent(int port, byte[] frame)
        {
            Add(port, OutOctets, 4, SizeOnWire(frame));
            Add(port, IsBroadcast(frame) ? OutBroadcast : (frame[0] & 1) != 0 ? OutMulticast : OutUnicast, 2, 1);
        }

        public void CountDiscarded(int port) => Add(port, OutDiscards, 2, 1);

        public static bool IsBroadcast(byte[] frame) => frame.Take(6).All(x => x == 0xff);

        // With padding and checksum
        public static int SizeOnWire(byte[] frame) => Math.Max(frame.Length, 60) + 4;

        private void Add(int port, int counter, int length, int amount)
        {
            var carry = (uint)amount;
            for(var i = 0; i < length && carry != 0; i++)
            {
                carry += words[port * WordsPerPort + counter + i];
                words[port * WordsPerPort + counter + i] = (ushort)carry;
                carry >>= 16;
            }
        }

        private readonly ushort[] registers;
        private readonly ushort[] words = new ushort[PortCount * WordsPerPort];

        private const int PortCount = 8, WordsPerPort = 124;
        private const int Data = 0x1000, Address = 0x1004, ControlRegister = 0x1005, FirstPortReset = 4, GlobalReset = 0x0800;
        private const int InOctets = 0, InUnicast = 16, InMulticast = 20, InBroadcast = 22, Octets = 40, Oversize = 46, Size64 = 48;
        private const int OutOctets = 60, OutDiscards = 78, OutUnicast = 82, OutMulticast = 84, OutBroadcast = 86;
    }

    // Token buckets.  Frames over the limit are dropped; the chip may instead queue them or send pause frames.
    public class RTL8367N_Limiter
    {
        public void Reset() => buckets.Clear();

        // The rate has 17 bits, and all ones mean no limit
        public bool Admit(int bucket, int rate, int bytes, double now)
        {
            if(rate == Unlimited)
            {
                return true;
            }
            if(!buckets.TryGetValue(bucket, out var state))
            {
                state = buckets[bucket] = new Bucket { Tokens = Burst, Updated = now };
            }
            state.Tokens = Math.Min(Burst, state.Tokens + (now - state.Updated) * rate * BytesPerSecond);
            state.Updated = now;
            if(state.Tokens < bytes)
            {
                return false;
            }
            state.Tokens -= bytes;
            return true;
        }

        private class Bucket
        {
            public double Tokens;
            public double Updated;
        }

        private readonly Dictionary<int, Bucket> buckets = new Dictionary<int, Bucket>();

        private const int Unlimited = 0x1ffff, BytesPerSecond = 1000;
        private const double Burst = 16000;     // inferred: the firmware does not set a burst size
    }
}
