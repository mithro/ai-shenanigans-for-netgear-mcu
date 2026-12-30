// Values of the special function registers after reset, saved by common/startup.c
#include "hwtest.h"

#define ADDRESS(x) x,
static const __code uint8_t addresses[] = { SAVED_SFRS(ADDRESS) };

void test_sfr(void)
{
    uint8_t i;

    key("saved", '=');
    if(!are_sfrs_saved())
    {
        put_text("not saved, no RAM at 3f00\n");
        return;
    }
    put_text("yes\n");
    for(i = 0; i < SAVED_SFR_COUNT; i++)
    {
        put_text(test_name);
        put_char('.');
        put_hex8(addresses[i]);
        // 95 is the level of the GPIO pins
        put_text(addresses[i] == 0x95 ? " ? " : " = ");
        put_hex8(SAVED_SFR(i));
        end_line();
    }
}
