# Monitor commands that reach into the model of the packet DMA.  Loaded by "include".
# They make frames that a cable cannot deliver, such as damaged ones.
import System
from System.Reflection import BindingFlags

PRIVATE = BindingFlags.NonPublic | BindingFlags.Instance
dma_log = {"last": 0, "outside": 0}


def private_field(item, name):
    kind = item.GetType()
    while kind is not None:
        field = kind.GetField(name, PRIVATE)
        if field is not None:
            return field.GetValue(item)
        kind = kind.BaseType
    raise Exception("no field " + name)


# Gives the 8051 a frame.  flags and length (if not 0) go into its header.
def mc_nic_inject(text, flags, length):
    nic = monitor.Machine["sysbus.switchCore"].Nic
    data = [int(text[i:i + 2], 16) for i in range(0, len(text), 2)]
    start = private_field(nic, "writeSlot") * 8
    nic.Receive(System.Array[System.Byte](data))
    memory = private_field(nic, "buffer")
    memory[start + 1] = System.Byte(flags)
    if length != 0:
        memory[start + 6] = System.Byte((length >> 8) & 0xff)
        memory[start + 7] = System.Byte(length & 0xff)


# Watches the instruction at this address, which starts a transfer
def mc_dma_watch(address):
    cpu = monitor.Machine["sysbus.cpu"]
    sfr = private_field(cpu, "sfr")

    def started(cpu, address):
        ring = (sfr[0xb6] << 8) | sfr[0xb5]
        if ring == 0x17f8:
            dma_log["last"] += 1
        elif 0x1800 <= ring < 0x8000:
            dma_log["outside"] += 1

    cpu.AddHook(address, started)


def mc_dma_report():
    print "headers in the last slot %d, starts outside the ring %d" % (dma_log["last"], dma_log["outside"])
