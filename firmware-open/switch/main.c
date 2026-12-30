// A minimal firmware for the GS105PE: forwards frames between the ports, shows the
// link state on the serial console, and answers ARP and ping.
#include "chip.h"
#include "net.h"

#define TICK_RELOAD (65536 - TIMER_HZ / 100)    // 10 ms

static volatile __data uint8_t ticks;

static __xdata uint8_t link_state[5];
static __xdata char line[20];
static __xdata uint8_t line_length;
static __xdata uint8_t last_tick, hundredths;
static __xdata uint16_t seconds;

void timer0_interrupt(void) __interrupt(1)
{
    // Stops for a moment, which loses under 1 us per tick
    TR0 = 0;
    TL0 = TICK_RELOAD & 0xff;
    TH0 = TICK_RELOAD >> 8;
    TR0 = 1;
    ticks++;
}

static void show_ip(void)
{
    uint8_t i;

    for(i = 0; i < 4; i++)
    {
        if(i != 0)
        {
            put_char('.');
        }
        put_number(ip_address[i]);
    }
}

static void show_link(uint8_t port)
{
    uint8_t state = link_state[port];

    put_text("Port ");
    put_number(port + 1);
    if((state & 0x10) == 0)
    {
        put_text(": down\n");
        return;
    }
    put_text(": up, ");
    put_text((state & 3) == 2 ? "1000" : (state & 3) == 1 ? "100" : "10");
    put_text(" Mbit/s, ");
    put_text((state & 4) != 0 ? "full" : "half");
    put_text(" duplex\n");
}

static void poll_links(uint8_t show_all)
{
    uint8_t port, state;

    for(port = 0; port < 5; port++)
    {
        state = reg_read(0x1352 + port) & 0x17;     // link, duplex, speed
        if(state != link_state[port] || show_all)
        {
            link_state[port] = state;
            show_link(port);
        }
    }
}

// The flash holds the address where Netgear's firmware keeps it.  Without one, use a
// locally administered address.
static void load_mac(void)
{
    static const __code uint8_t fallback[6] = { 0x02, 0x00, 0x00, 0x10, 0x50, 0xee };
    uint8_t i, all = 0xff, any = 0;

    for(i = 0; i < 6; i++)
    {
        if((i & 3) == 0)
        {
            flash_read(0x1f, 0xc000 + i);
        }
        mac_address[i] = flash_data[i & 3];
        all &= mac_address[i];
        any |= mac_address[i];
    }
    if(all == 0xff || any == 0 || (mac_address[0] & 1) != 0)
    {
        for(i = 0; i < 6; i++)
        {
            mac_address[i] = fallback[i];
        }
    }
}

static void show_status(void)
{
    uint8_t i;

    put_text("MAC ");
    for(i = 0; i < 6; i++)
    {
        if(i != 0)
        {
            put_char(':');
        }
        put_hex8(mac_address[i]);
    }
    put_text(", IP ");
    show_ip();
    put_text("\nUp ");
    put_number(seconds);
    put_text(" s, received ");
    put_number(frames_received);
    put_text(", sent ");
    put_number(frames_sent);
    put_text(", timeouts ");
    put_number(timeouts);
    put_text("\n");
}

// Reads a hexadecimal number and moves the position past it.  Returns 0 if there is none.
static __xdata uint8_t position;
static __xdata uint16_t number;

static uint8_t parse_hex(void)
{
    uint8_t digits = 0;
    char c;

    while(line[position] == ' ')
    {
        position++;
    }
    number = 0;
    while((c = line[position]) != 0 && c != ' ')
    {
        if(c >= '0' && c <= '9')
        {
            c -= '0';
        }
        else if(c >= 'a' && c <= 'f')
        {
            c -= 'a' - 10;
        }
        else
        {
            return 0;
        }
        if(++digits > 4)
        {
            return 0;
        }
        number = (number << 4) | c;
        position++;
    }
    return digits;
}

static void run_command(void)
{
    uint16_t address;
    char command = line[0];

    if(command == 0)
    {
        return;
    }
    position = 1;
    if(line[1] != 0 && line[1] != ' ')
    {
        command = '?';
    }
    if(command == 'l')
    {
        poll_links(1);
        return;
    }
    if(command == 's')
    {
        show_status();
        return;
    }
    if((command == 'r' || command == 'w') && parse_hex())
    {
        address = number;
        if(command == 'w')
        {
            if(!parse_hex())
            {
                put_text("No value\n");
                return;
            }
            reg_write(address, number);
        }
        put_hex16(address);
        put_text(" = ");
        put_hex16(reg_read(address));
        put_text("\n");
        return;
    }
    put_text("l: links, s: status, r ADDRESS: read register, w ADDRESS VALUE: write register\n");
}

static void poll_console(void)
{
    char c;

    if(!RI)
    {
        return;
    }
    c = SBUF;
    RI = 0;
    if(c == '\r')
    {
        put_text("\n");
        line[line_length] = 0;
        run_command();
        line_length = 0;
        put_text("> ");
    }
    else if((c == 8 || c == 0x7f) && line_length != 0)
    {
        line_length--;
        put_text("\b \b");
    }
    // Anything else that is not text is ignored, such as the zeros that the reset button makes
    else if(c >= ' ' && c < 0x7f && line_length < sizeof(line) - 1)
    {
        line[line_length++] = c;
        put_char(c);
    }
}

void main(void)
{
    chip_init(1);
    put_text("\nGS105PE open firmware, build ");
    put_text(build_id);
    put_text("\n");

    ip_address[0] = 192;
    ip_address[1] = 168;
    ip_address[2] = 0;
    ip_address[3] = 239;
    load_mac();
    net_init();
    show_status();

    TMOD = 0x01;
    TF0 = 1;            // the first interrupt loads the timer
    ET0 = 1;
    EA = 1;
    poll_links(1);
    put_text("> ");

    while(1)
    {
        net_poll();
        poll_console();
        while(last_tick != ticks)
        {
            last_tick++;
            if(++hundredths % 10 == 0)
            {
                poll_links(0);
            }
            if(hundredths == 100)
            {
                hundredths = 0;
                seconds++;
            }
        }
    }
}
