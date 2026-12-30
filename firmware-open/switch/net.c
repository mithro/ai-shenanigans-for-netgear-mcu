// Packets between the switch and the 8051.  Register numbers and the frame header
// are from docs/gs105pe-hardware.md.
#include "chip.h"
#include "net.h"

#define USER_PORTS  0x1f
#define CPU_PORT    0x80            // port 7

// The rings share one memory of 8-byte slots
#define RX_LAST     0x2ff
#define TX_LAST     0x3fe

#define HEADER      8
#define MIN_FRAME   60
#define MAX_FRAME   1522

__xdata uint8_t mac_address[6];
__xdata uint8_t ip_address[4];
__xdata uint16_t frames_received, frames_sent;

static __xdata uint8_t packet[HEADER + MAX_FRAME + 6];      // whole slots
#define FRAME (packet + HEADER)
#define ARP (FRAME + 14)
#define IP (FRAME + 14)

// The DMA registers are 8 bits wide, low byte first
static uint16_t read_pair(uint16_t address)
{
    return (reg_read(address) & 0xff) | (reg_read(address + 1) << 8);
}

static void write_pair(uint16_t address, uint16_t value)
{
    reg_write(address, value & 0xff);
    reg_write(address + 1, value >> 8);
}

// Bit 15 of the ring address means towards the switch.  Returns 0 if the chip does not
// finish.
static uint8_t dma_copy(__xdata uint8_t *data, uint16_t ring_address, uint8_t words)
{
    static __xdata uint8_t is_reported;
    uint16_t tries = 0;

    DMA_XDATA_L = (uint16_t)data & 0xff;
    DMA_XDATA_H = (uint16_t)data >> 8;
    DMA_RING_L = ring_address & 0xff;
    DMA_RING_H = ring_address >> 8;
    DMA_WORDS = words;
    while(DMA_WORDS != 0)
    {
        if(--tries == 0)
        {
            if(!is_reported)
            {
                is_reported = 1;
                put_text("\nPacket DMA does not finish\n");
            }
            timeouts++;
            return 0;
        }
    }
    return 1;
}

void net_init(void)
{
    uint8_t port;
    uint16_t config;

    // Switching: every port may send to every other one and to the 8051.  Unknown
    // unicast frames go to the 8051 too, so its own address needs no table entry.
    for(port = 0; port < 5; port++)
    {
        reg_write(0x08a2 + port, USER_PORTS | CPU_PORT);
    }
    reg_write(0x08a9, USER_PORTS);
    reg_write(0x0890, USER_PORTS | CPU_PORT);
    reg_write(0x0891, USER_PORTS);
    reg_write(0x0892, USER_PORTS | CPU_PORT);
    // Spanning tree: 2 bits per port, 3 = forwarding.  Ports 0-4 and 7, others stay as they are.
    reg_write(0x0a00, reg_read(0x0a00) | 0xc3ff);
    reg_write(0x1219, CPU_PORT);
    reg_write(0x121a, 0x00ba);      // as Netgear's value 00bb, but without CPU tags

    // Packet DMA, in the order of Netgear's loader
    // Bit 5 probably resets it.  Never write 1 to bit 0, which restarts the chip.
    config = reg_read(0x1322) & ~0x0021;
    reg_write(0x1322, config | 0x0020);
    reg_write(0x1322, config);
    reg_write(0x1a0f, 0);           // no interrupt, this firmware polls
    write_pair(0x1a46, RX_LAST);
    write_pair(0x1a44, TX_LAST);
    reg_write(0x1a48, 4);
    reg_write(0x1a17, 0);
    reg_write(0x1a5c, 1);
    reg_write(0x1a16, 1);
    reg_write(0x1a15, 3);
}

static uint8_t is_equal(const __xdata uint8_t *a, const __xdata uint8_t *b, uint8_t count)
{
    while(count-- != 0)
    {
        if(*a++ != *b++)
        {
            return 0;
        }
    }
    return 1;
}

static void copy(__xdata uint8_t *to, const __xdata uint8_t *from, uint8_t count)
{
    while(count-- != 0)
    {
        *to++ = *from++;
    }
}

// Sends the frame in the buffer back to where it came from
static void reply(uint16_t length)
{
    static __xdata uint8_t sequence;
    uint8_t words;

    copy(FRAME, FRAME + 6, 6);
    copy(FRAME + 6, mac_address, 6);
    while(length < MIN_FRAME)
    {
        FRAME[length++] = 0;
    }
    words = 1 + (length + 7) / 8;
    if(read_pair(0x1a08) < words)
    {
        return;
    }
    packet[0] = sequence++;
    // Netgear's firmware sets 7 here, for checksums made by the chip.  This firmware
    // makes its own.
    packet[1] = 0;
    packet[2] = packet[3] = packet[4] = packet[5] = 0;
    packet[6] = length >> 8;
    packet[7] = length & 0xff;
    if(dma_copy(packet, 0x8000 | (read_pair(0x1a52) << 3), words))
    {
        reg_write(0x1a0d, 1);
        frames_sent++;
    }
}

static void handle_arp(void)
{
    // Ethernet, IPv4, request
    static const __code uint8_t request[8] = { 0, 1, 8, 0, 6, 4, 0, 1 };
    uint8_t i;

    for(i = 0; i < 8; i++)
    {
        if(ARP[i] != request[i])
        {
            return;
        }
    }
    if(!is_equal(ARP + 24, ip_address, 4))
    {
        return;
    }
    ARP[7] = 2;
    copy(ARP + 18, ARP + 8, 10);    // the sender becomes the target
    copy(ARP + 8, mac_address, 6);
    copy(ARP + 14, ip_address, 4);
    reply(42);
}

// One's complement sum of the IP header
static uint16_t header_sum(uint8_t length)
{
    uint32_t sum = 0;
    uint8_t i;

    for(i = 0; i < length; i += 2)
    {
        sum += ((uint16_t)IP[i] << 8) | IP[i + 1];
    }
    sum = (sum & 0xffff) + (sum >> 16);
    return (sum & 0xffff) + (sum >> 16);
}

static void handle_ping(uint16_t frame_length)
{
    uint8_t header = (IP[0] & 15) * 4;
    uint16_t length = ((uint16_t)IP[2] << 8) | IP[3];
    uint16_t sum;
    __xdata uint8_t *icmp = IP + header;

    if((IP[0] >> 4) != 4 || header < 20 || length < header + 8 || length > frame_length - 14
        || (IP[6] & 0x3f) != 0 || IP[7] != 0        // a fragment
        || IP[12] >= 224            // sent by a multicast or broadcast address
        || IP[9] != 1 || !is_equal(IP + 16, ip_address, 4)
        || header_sum(header) != 0xffff || icmp[0] != 8 || icmp[1] != 0)
    {
        return;
    }
    copy(IP + 16, IP + 12, 4);
    copy(IP + 12, ip_address, 4);
    IP[8] = 64;
    IP[10] = IP[11] = 0;
    sum = ~header_sum(header);
    IP[10] = sum >> 8;
    IP[11] = sum & 0xff;
    // Only the type changes, from 8 to 0, so the ICMP checksum grows by 0800.
    // One that was wrong stays wrong, and the sender will notice.
    icmp[0] = 0;
    sum = ((uint16_t)icmp[2] << 8) | icmp[3];
    sum += 0x0800;
    if(sum < 0x0800)
    {
        sum++;
    }
    icmp[2] = sum >> 8;
    icmp[3] = sum & 0xff;
    reply(14 + length);
}

static void handle_frame(uint16_t length)
{
    // Never answer to a multicast or broadcast address
    if((FRAME[6] & 1) != 0)
    {
        return;
    }
    if(FRAME[12] == 0x08 && FRAME[13] == 0x06 && length >= 42)
    {
        handle_arp();
    }
    else if(FRAME[12] == 0x08 && FRAME[13] == 0x00 && length >= 42 && is_equal(FRAME, mac_address, 6))
    {
        handle_ping(length);
    }
}

void net_poll(void)
{
    uint16_t slot, length;
    uint8_t is_good;

    if(read_pair(0x1a04) == 0)
    {
        return;
    }
    slot = read_pair(0x1a50);
    is_good = dma_copy(packet, slot << 3, 1);
    length = ((uint16_t)packet[6] << 8) | packet[7];
    // Long enough for an Ethernet header, and fits in the buffer
    is_good = is_good && (packet[1] & 1) == 0 && length >= 14 && length <= MAX_FRAME;
    if(is_good)
    {
        // The chip wraps a transfer that crosses the end of the ring, but on the
        // related RTL837x not one that starts there
        slot = slot >= RX_LAST ? 0 : slot + 1;
        is_good = dma_copy(FRAME, slot << 3, (length + 7) / 8);
    }
    reg_write(0x1a0c, 1);
    if(is_good)
    {
        frames_received++;
        handle_frame(length);
    }
}
