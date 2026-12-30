// Chip and PHY identification.  Writes only the unlock register 13c2 and the PHY
// address and command registers.  PHY registers are read, never written.
#include "hwtest.h"

static void print_chip(const __code char *name)
{
    uint8_t i;

    for(i = 0; i < 3; i++)
    {
        key_hex(name, 0x1300 + i, '=');
        put_hex16(reg_read(0x1300 + i));
        end_line();
    }
}

void test_ids(void)
{
    uint8_t port, reg;
    uint16_t indirect, direct;

    print_chip("locked");
    // Linux's rtl8365mb.c and Netgear's firmware write this before reading the chip ID
    reg_write(0x13c2, 0x0249);
    print_chip("unlocked");
    reg_write(0x13c2, 0);

    for(port = 0; port < 5; port++)
    {
        for(reg = 0; reg < 4; reg++)
        {
            // Register 1 depends on the cables
            key_hex("phy", ((uint16_t)port << 8) | reg, reg == 1 ? '?' : '=');
            indirect = phy_read(port, reg);
            direct = reg_read(0x2000 | ((uint16_t)port << 5) | reg);
            put_hex16(indirect);
            put_text(direct == indirect ? " direct same" : " direct ");
            if(direct != indirect)
            {
                put_hex16(direct);
            }
            end_line();
        }
    }
}
