// Switch registers after reset.  Reads only.
#include "hwtest.h"

static const __code uint16_t registers[] = {
    0x0600, 0x0614, 0x06d5, 0x0890, 0x0891, 0x0892, 0x08a2, 0x08a3, 0x08a4, 0x08a5, 0x08a6, 0x08a9, 0x0a00,
    0x1200, 0x1219, 0x121a, 0x1322, 0x1350, 0x13a0, 0x13a5, 0x13c2, 0x13c3, 0x13c4,
    0x1a04, 0x1a05, 0x1a08, 0x1a09, 0x1a0e, 0x1a0f, 0x1a15, 0x1a16, 0x1a17, 0x1a44, 0x1a45, 0x1a46, 0x1a47, 0x1a48,
    0x1a50, 0x1a51, 0x1a52, 0x1a53, 0x1a5c, 0x1b00, 0x1b03, 0x1b26,
};

void test_regs(void)
{
    uint8_t i;

    // Read before chip_init() changed them
    key_hex("reset", REG_MISC_CONFIG, '=');
    put_hex16(misc_config_at_reset);
    end_line();
    key_hex("reset", REG_CLOCK_SELECT, '=');
    put_hex16(clock_select_at_reset);
    end_line();

    for(i = 0; i < sizeof(registers) / sizeof(registers[0]); i++)
    {
        key_hex("reset", registers[i], '=');
        put_hex16(reg_read(registers[i]));
        end_line();
    }
    // Depends on the cables
    for(i = 0; i < 5; i++)
    {
        key_hex("link", 0x1352 + i, '?');
        put_hex16(reg_read(0x1352 + i));
        end_line();
    }
}
