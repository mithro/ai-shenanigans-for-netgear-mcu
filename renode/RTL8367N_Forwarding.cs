//
// Realtek RTL8367N forwarding: which ports a frame goes to, and with which VLAN tag.
//
// Register numbers and table layouts: Linux's rtl8365mb.c and tag_rtl8_4.c, OpenWrt's
// rtl8367b.c, and Realtek's rtl8367b API as published in the rt-n56u firmware sources.
// The order of the checks is inferred.  docs/gs105pe-hardware.md says which registers the
// GS105PE firmware uses for what.
//
using System;
using System.Collections.Generic;
using System.Linq;

using Antmicro.Renode.Core.Structure;
using Antmicro.Renode.Logging;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Ports 0-4 are the RJ45 ports, 7 is the 8051.  The lock, shared with the owner, protects the
    // tables; the methods return the frames to send, so that the caller sends them without holding it.
    public class RTL8367N_Forwarding : IEmulationElement
    {
        public class Output
        {
            public int Port;
            public byte[] Frame;
            public bool Trapped;
        }

        public RTL8367N_Forwarding(object sync, ushort[] registers, Dictionary<int, ushort[]> tables, Func<double> seconds, Func<int, bool> linkUp)
        {
            this.sync = sync;
            this.registers = registers;
            this.seconds = seconds;
            this.linkUp = linkUp;
            this.tables = tables;
            acl = new RTL8367N_Acl(registers, tables);
            l2 = new RTL8367N_L2(registers);
            mib = new RTL8367N_Mib(registers);
        }

        public void Reset()
        {
            lock(sync)
            {
                l2.Reset();
                mib.Reset();
                limiter.Reset();
                // Inferred reset values: the firmware never sets up port 7, and yet talks through it
                for(var port = 0; port < PortCount; port++)
                {
                    registers[PortIsolation + port] = 0xff;
                    SetUnlimited(IngressRate + 0x20 * port);
                    SetUnlimited(EgressRate + 2 * port);
                }
                for(var tree = 0; tree < 16; tree++)
                {
                    registers[PortStates + 2 * tree] = 0xffff;
                }
            }
        }

        private void SetUnlimited(int register)
        {
            registers[register] = 0xffff;
            registers[register + 1] = 1;
        }

        // A frame that came in on a port
        public List<Output> Receive(int port, byte[] frame)
        {
            lock(sync)
            {
                var outputs = new List<Output>();
                if(frame.Length < 14)
                {
                    return outputs;
                }
                mib.CountReceived(port, frame);
                if(!limiter.Admit(port, Rate(IngressRate + 0x20 * port), RTL8367N_Mib.SizeOnWire(frame), seconds()))
                {
                    return outputs;
                }
                var action = acl.Match(port, frame, out var aclMask);
                var vlan = Classify(port, frame);
                var mask = 0;
                if(!PassesStormControl(port, frame, vlan))
                {
                    return outputs;
                }
                var isAdmitted = IsAdmitted(port, frame, vlan);
                if(IsReserved(frame, out var control))
                {
                    ReceiveReserved(outputs, port, frame, vlan, control, isAdmitted);
                    return outputs;
                }
                if(isAdmitted)
                {
                    var state = State(port, vlan.FilteringId);
                    if(state >= Learning)
                    {
                        l2.Learn(frame, vlan.Scope, vlan.FilteringId, port, seconds());
                    }
                    if(state == Forwarding && action != RTL8367N_Acl.Forward.Trap && action != RTL8367N_Acl.Forward.Redirect)
                    {
                        mask = Lookup(frame, vlan) & registers[PortIsolation + port] & vlan.Members & ForwardingPorts(vlan.FilteringId);
                    }
                }
                // Inferred: what the ACL adds is not limited by VLANs
                mask = (mask | aclMask) & ~(1 << port);
                if(action == RTL8367N_Acl.Forward.Trap)
                {
                    mask = 1 << CpuPort;
                }
                Emit(outputs, mask, frame, vlan, action == RTL8367N_Acl.Forward.Trap, false);
                Mirror(outputs, port, frame);
                return outputs;
            }
        }

        // 01:80:c2:00:00:00 to 2f have a control register each, some of them shared
        private bool IsReserved(byte[] frame, out int control)
        {
            control = 0;
            var last = frame[5];
            if(frame[0] != 0x01 || frame[1] != 0x80 || frame[2] != 0xc2 || frame[3] != 0 || frame[4] != 0 || last > 0x2f)
            {
                return false;
            }
            var register = last >= 0x22 ? 0x22
                : last == 0x19 || last >= 0x1b && last <= 0x1f || last >= 0x13 && last <= 0x17 ? 0x13
                : last == 0x0f || last >= 0x09 && last <= 0x0c || last >= 0x04 && last <= 0x07 ? 0x04
                : last;
            control = registers[ReservedMulticast + register];
            return true;
        }

        // Inferred: this comes before the ACL, traps work in every port state, and no source address is
        // learned from trapped or dropped frames.  Trap priority and the storm filter bit are not modelled.
        private void ReceiveReserved(List<Output> outputs, int port, byte[] frame, Vlan vlan, int control, bool isAdmitted)
        {
            var operation = (ReservedOperation)((control >> 7) & 3);
            var isTrap = operation == ReservedOperation.Trap;
            var ignoresVlan = (control & 2) != 0;
            var mask = 0;
            if(isTrap)
            {
                mask = 1 << CpuPort;
            }
            else if(operation != ReservedOperation.Drop && (isAdmitted || ignoresVlan))
            {
                var state = State(port, vlan.FilteringId);
                if(state >= Learning)
                {
                    l2.Learn(frame, vlan.Scope, vlan.FilteringId, port, seconds());
                }
                mask = state == Forwarding ? Lookup(frame, vlan) & ForwardingPorts(vlan.FilteringId) : 0;
                if(operation == ReservedOperation.ForwardExceptCpu)
                {
                    mask &= ~(1 << CpuPort);
                }
            }
            if((control & 1) == 0)
            {
                mask &= registers[PortIsolation + port];
            }
            if(!ignoresVlan)
            {
                mask &= isAdmitted ? vlan.Members : 0;
            }
            Emit(outputs, mask & ~(1 << port), frame, vlan, isTrap, (control & 4) != 0);
            Mirror(outputs, port, frame);
        }

        private enum ReservedOperation
        {
            Forward = 0,
            Trap = 1,
            Drop = 2,
            ForwardExceptCpu = 3,
        }

        // A frame from the 8051, with or without the 8-byte tag of tag_rtl8_4.c
        public List<Output> Transmit(byte[] frame)
        {
            lock(sync)
            {
                var outputs = new List<Output>();
                var allowed = 0xff;
                var isDirected = false;
                var keepFormat = false;
                var learn = true;
                if(frame.Length >= 22 && frame[12] == 0x88 && frame[13] == 0x99 && frame[14] == 0x04)
                {
                    learn = (frame[17] & 0x20) == 0;
                    keepFormat = (frame[17] & 0x80) != 0;
                    isDirected = (frame[18] & 0x80) == 0;   // else the mask only limits the normal lookup
                    allowed = frame[19];
                    frame = frame.Take(12).Concat(frame.Skip(20)).ToArray();
                }
                if(frame.Length < 14)
                {
                    return outputs;
                }
                mib.CountReceived(CpuPort, frame);
                var vlan = Classify(CpuPort, frame);
                if(learn)
                {
                    l2.Learn(frame, vlan.Scope, vlan.FilteringId, CpuPort, seconds());
                }
                var mask = allowed;
                if(!isDirected)
                {
                    mask &= Lookup(frame, vlan) & registers[PortIsolation + CpuPort] & vlan.Members & ForwardingPorts(vlan.FilteringId);
                }
                Emit(outputs, mask & ~(1 << CpuPort), frame, vlan, false, keepFormat);
                Mirror(outputs, CpuPort, frame);
                return outputs;
            }
        }

        public void AccessL2(int method, bool write)
        {
            lock(sync)
            {
                l2.Access(method, write, seconds());
            }
        }

        public void SelectCounter()
        {
            lock(sync)
            {
                mib.Select();
            }
        }

        public void ControlCounters(int value)
        {
            lock(sync)
            {
                mib.Control(value);
            }
        }

        private void Emit(List<Output> outputs, int mask, byte[] frame, Vlan vlan, bool trapped, bool keepFormat)
        {
            for(var port = 0; port < PortCount; port++)
            {
                if((mask & (1 << port)) == 0 || (port != CpuPort && !(port < UserPorts && linkUp(port))))
                {
                    continue;
                }
                Emit(outputs, port, keepFormat ? frame : SetTag(port, frame, vlan), trapped);
            }
        }

        private void Emit(List<Output> outputs, int port, byte[] frame, bool trapped)
        {
            if(port < UserPorts && !limiter.Admit(EgressBuckets + port, Rate(EgressRate + 2 * port), RTL8367N_Mib.SizeOnWire(frame), seconds()))
            {
                mib.CountDiscarded(port);
                return;
            }
            mib.CountSent(port, frame);
            outputs.Add(new Output { Port = port, Frame = frame, Trapped = trapped });
        }

        // The monitor port gets what source ports receive, as it came in, and what they send, as it goes out.
        // Inferred: it gets a frame only once, never one that it sent itself, and also frames that go nowhere else.
        private void Mirror(List<Output> outputs, int from, byte[] frame)
        {
            var control = registers[MirrorControl];
            var sources = registers[MirrorSources];
            var monitor = (control >> 4) & 7;
            if(monitor >= UserPorts || monitor == from || !linkUp(monitor) || outputs.Any(x => x.Port == monitor))
            {
                return;
            }
            if((control & MirrorReceived) != 0 && (sources & (1 << from)) != 0)
            {
                Emit(outputs, monitor, frame, false);
                return;
            }
            var sent = (control & MirrorSent) == 0 ? null : outputs.FirstOrDefault(x => (sources & (1 << x.Port)) != 0);
            if(sent != null)
            {
                Emit(outputs, monitor, sent.Frame, false);
            }
        }

        // Each port has its own meter for broadcast, multicast and unknown destinations
        private bool PassesStormControl(int port, byte[] frame, Vlan vlan)
        {
            var isKnown = l2.Find(frame, 0, vlan.Scope, seconds()) != null;
            var isMulticast = (frame[0] & 1) != 0;
            if(isKnown && !isMulticast)
            {
                return true;
            }
            var kind = RTL8367N_Mib.IsBroadcast(frame) ? 0 : !isMulticast ? 2 : isKnown ? 1 : 3;
            if((registers[StormControl + kind] & (1 << port)) == 0)
            {
                return true;
            }
            var meter = (registers[StormMeters + 8 * kind + port / 2] >> (8 * (port & 1))) & 0x3f;
            return limiter.Admit(MeterBuckets + meter, Rate(MeterRates + 2 * meter), RTL8367N_Mib.SizeOnWire(frame), seconds());
        }

        private int Rate(int register) => registers[register] | ((registers[register + 1] & 1) << 16);

        public void LinkDown(int port)
        {
            lock(sync)
            {
                l2.LinkDown(port);
            }
        }

        // Ports a frame goes to, from the L2 table or else the flooding masks
        private int Lookup(byte[] frame, Vlan vlan)
        {
            var entry = l2.Find(frame, 0, vlan.Scope, seconds());
            if(entry != null)
            {
                return entry.PortMask;
            }
            if((frame[0] & 1) == 0)
            {
                return registers[FloodUnicast];
            }
            return registers[RTL8367N_Mib.IsBroadcast(frame) ? FloodBroadcast : FloodMulticast];
        }

        private int State(int port, int tree) => (registers[PortStates + 2 * (tree & 0xf)] >> (2 * port)) & 3;

        private int ForwardingPorts(int tree)
        {
            return Enumerable.Range(0, PortCount).Where(p => State(p, tree) == Forwarding).Sum(p => 1 << p);
        }

        private class Vlan
        {
            public bool IsOn;
            public bool IsTagged;
            public int Id;
            public int Priority;
            public int Members = 0xff;
            public int Untagged = 0xff;
            public int FilteringId;
            public ushort Scope;
        }

        // The VLAN comes from the tag, or from the port's member configuration if there is no tag or its ID is 0
        private Vlan Classify(int port, byte[] frame)
        {
            var vlan = new Vlan();
            if((registers[VlanControl] & 1) == 0)
            {
                return vlan;
            }
            vlan.IsOn = true;
            vlan.IsTagged = IsTagged(frame);
            if(vlan.IsTagged)
            {
                vlan.Id = ((frame[14] & 0xf) << 8) | frame[15];
                vlan.Priority = frame[14] >> 5;
            }
            if(vlan.Id == 0)
            {
                var configuration = (registers[PortVlan + port / 2] >> (8 * (port & 1))) & 0x1f;
                vlan.Id = registers[MemberConfigurations + 4 * configuration + 3] & 0xfff;
            }
            tables.TryGetValue((VlanTable << 16) | vlan.Id, out var entry);
            vlan.Members = entry == null ? 0 : entry[0] & 0xff;
            vlan.Untagged = entry == null ? 0 : entry[0] >> 8;
            vlan.FilteringId = entry == null ? 0 : entry[1] & 0xf;
            vlan.Scope = RTL8367N_L2.Scope(entry != null && (entry[1] & LearnByVlan) != 0, entry != null && (entry[1] & LearnByVlan) != 0 ? vlan.Id : vlan.FilteringId);
            return vlan;
        }

        private bool IsAdmitted(int port, byte[] frame, Vlan vlan)
        {
            if(!vlan.IsOn)
            {
                return true;
            }
            var accepted = (registers[AcceptedFrames + port / 8] >> (2 * (port & 7))) & 3;     // 1 = tagged only, 2 = untagged only
            var hasVlan = vlan.IsTagged && (((frame[14] & 0xf) << 8) | frame[15]) != 0;
            if((accepted == 1 && !hasVlan) || (accepted == 2 && hasVlan))
            {
                return false;
            }
            return vlan.Members != 0 && ((registers[IngressFilter] & (1 << port)) == 0 || (vlan.Members & (1 << port)) != 0);
        }

        // Mode 0 follows the VLAN's untagged set, 1 and 3 leave the frame as it came in, 2 (priority tag) is not modelled
        private byte[] SetTag(int port, byte[] frame, Vlan vlan)
        {
            var mode = (registers[PortSettings + 0x20 * port] >> 4) & 3;
            if(!vlan.IsOn || mode != 0)
            {
                return frame;
            }
            var bare = vlan.IsTagged ? frame.Take(12).Concat(frame.Skip(16)).ToArray() : frame;
            if((vlan.Untagged & (1 << port)) != 0)
            {
                return bare;
            }
            var tag = new byte[] { 0x81, 0x00, (byte)((vlan.Priority << 5) | (vlan.Id >> 8)), (byte)vlan.Id };
            return bare.Take(12).Concat(tag).Concat(bare.Skip(12)).ToArray();
        }

        private static bool IsTagged(byte[] frame) => frame.Length >= 18 && frame[12] == 0x81 && frame[13] == 0x00;

        private readonly object sync;
        private readonly ushort[] registers;
        private readonly Dictionary<int, ushort[]> tables;
        private readonly Func<double> seconds;
        private readonly Func<int, bool> linkUp;
        private readonly RTL8367N_Acl acl;
        private readonly RTL8367N_L2 l2;
        private readonly RTL8367N_Mib mib;
        private readonly RTL8367N_Limiter limiter = new RTL8367N_Limiter();

        private const int PortCount = 8, UserPorts = 5, CpuPort = 7, Learning = 2, Forwarding = 3;
        private const int FloodUnicast = 0x0890, FloodMulticast = 0x0891, FloodBroadcast = 0x0892, PortIsolation = 0x08a2;
        private const int ReservedMulticast = 0x0800, PortSettings = 0x000e, PortStates = 0x0a00;
        private const int VlanTable = 3, LearnByVlan = 0x4000, PortVlan = 0x0700, MemberConfigurations = 0x0728;
        private const int VlanControl = 0x07a8, IngressFilter = 0x07a9, AcceptedFrames = 0x07aa;
        private const int MirrorControl = 0x121c, MirrorReceived = 0x0200, MirrorSent = 0x0400, MirrorSources = 0x12fb;
        private const int IngressRate = 0x000f, EgressRate = 0x038c, StormControl = 0x0a40, StormMeters = 0x0a44, MeterRates = 0x1400;
        private const int EgressBuckets = 0x100, MeterBuckets = 0x200;
    }
}
