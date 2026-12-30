// Values of the special function registers after reset, saved by common/startup.c
#include "hwtest.h"

#define ADDRESS(x) x,
static const __code uint8_t addresses[] = { SAVED_SFRS(ADDRESS) };

void test_sfr(void)
{
    uint8_t i;

    for(i = 0; i < SAVED_SFR_COUNT; i++)
    {
        put_text(test_name);
        put_char('.');
        put_hex8(addresses[i]);
        put_text(" = ");
        put_hex8(saved_sfrs[i]);
        end_line();
    }
}
