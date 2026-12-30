// What does SFR 97 do to XDATA?  While it is 1 this only reads the window at 4000 and uses
// no other XDATA, in case more of XDATA changes than expected.
#include "hwtest.h"

#define WINDOW ((volatile __xdata uint8_t *)0x4000)

static __xdata uint8_t old[6];
static __idata uint8_t data[6];     // not in XDATA, see above
static __data uint8_t i;

static void print_window(const __code char *name, uint8_t bank, uint8_t map)
{
    for(i = 0; i < 6; i++)
    {
        data[i] = 0xee;     // shows if a read did not store anything
    }
    PSBANK = bank;
    MAP_FLASH = map;
    for(i = 0; i < 6; i++)
    {
        data[i] = WINDOW[i];
    }
    MAP_FLASH = 0;
    PSBANK = 1;
    key(name, '=');
    for(i = 0; i < 6; i++)
    {
        put_hex8(data[i]);
    }
    end_line();
}

void test_mapflash(void)
{
    MAP_FLASH = 0;
    for(i = 0; i < 6; i++)
    {
        old[i] = WINDOW[i];
        WINDOW[i] = 0xc0 + i;
    }
    // RAM gives c0c1c2c3c4c5.  A flash bank starts with 42414e4b3031, "BANK01".
    print_window("off", 1, 0);
    print_window("on_bank1", 1, 1);
    print_window("on_bank2", 2, 1);
    print_window("off_again", 1, 0);
    for(i = 0; i < 6; i++)
    {
        WINDOW[i] = old[i];
    }
}
