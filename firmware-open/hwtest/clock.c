// Clock and timers.  The two mark lines are 5 seconds apart if timer 0 counts
// 62.5 MHz / 12.  Compare with a wall clock.
#include "hwtest.h"

#define PERIOD (TIMER_HZ / 100)     // 10 ms

static void start_timer0(uint16_t counts)
{
    uint16_t start = 0 - counts;

    TR0 = 0;
    TF0 = 0;
    TH0 = start >> 8;
    TL0 = start & 0xff;
    TR0 = 1;
}

// Returns 0 if the timer does not overflow in many times the expected 10 ms
static uint8_t wait_timer0(void)
{
    uint32_t tries = 0;

    while(!TF0)
    {
        if(++tries == 1000000)
        {
            timeouts++;
            return 0;
        }
    }
    return 1;
}

static void mark(uint16_t number)
{
    key_hex("mark", number, '?');
    put_text("timer periods of 10 ms");
    end_line();
}

// Timer 0 counts clock / 4 and timer 1 clock / 12, so timer 0 is 3 times as fast
static void compare_timers(void)
{
    uint16_t fast, slow, tries = 0;

    TCON = 0;
    TMOD = 0x11;
    TH0 = TL0 = TH1 = TL1 = 0;
    CKCON = 0x08;
    TCON = 0x50;
    while(TH0 < 0xc0)
    {
        if(--tries == 0)
        {
            timeouts++;
            break;
        }
    }
    TCON = 0;
    CKCON = 0;
    fast = ((uint16_t)TH0 << 8) | TL0;
    slow = ((uint16_t)TH1 << 8) | TL1;
    key("timer_ratio_x100", '~');
    if(slow == 0)
    {
        put_text("timer 1 does not run");
    }
    else
    {
        put_number(((uint32_t)fast * 100) / slow);
    }
    end_line();
}

void test_clock(void)
{
    uint16_t i, loops;

    key("select_at_reset", '=');
    put_hex16(clock_select_at_reset);
    end_line();
    key("select", '=');
    put_hex16(reg_read(REG_CLOCK_SELECT));
    end_line();
    compare_timers();

    // Instruction speed: rounds of this loop in 1 ms
    loops = 0;
    start_timer0(PERIOD / 10);
    while(!TF0 && loops != 0xffff)
    {
        loops++;
    }
    key("loops_in_1ms", '~');
    if(loops == 0xffff)
    {
        put_text("overflow");
    }
    else
    {
        put_number(loops);
    }
    end_line();

    // Let the serial port finish first, so that both marks start equally late
    while(!TI)
    {
    }
    start_timer0(PERIOD);
    mark(0);
    for(i = 0; i < 500; i++)
    {
        if(!wait_timer0())
        {
            key("timer_0", '=');
            put_text("does not run");
            end_line();
            return;
        }
        start_timer0(PERIOD);
    }
    while(!TI)
    {
    }
    mark(500);
    TR0 = 0;
}
