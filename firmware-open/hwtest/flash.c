// Flash type and size.  Uses only the commands 9f (ID), 05 (status) and 0b (read).  Command 35,
// the second status byte of some makes, is "enter QPI mode" on Macronix parts, so it is not used.
#include "hwtest.h"

static void print_data(uint8_t count)
{
    uint8_t i;

    for(i = 0; i < count; i++)
    {
        put_hex8(flash_data[i]);
    }
    end_line();
}

// Do the first 16 bytes appear again at this address (in units of 64 KB)?
static uint8_t is_start(uint8_t address_2)
{
    static __xdata uint8_t expected[4];
    uint8_t offset, i;

    for(offset = 0; offset < 16; offset += 4)
    {
        flash_read(0, offset);
        for(i = 0; i < 4; i++)
        {
            expected[i] = flash_data[i];
        }
        flash_read(address_2, offset);
        for(i = 0; i < 4; i++)
        {
            if(expected[i] != flash_data[i])
            {
                return 0;
            }
        }
    }
    return 1;
}

void test_flash(void)
{
    uint8_t address_2;

    flash_command(0x9f, 3);
    key("jedec_id", '=');
    print_data(3);
    flash_command(0x05, 1);
    key("status", '=');
    print_data(1);

    flash_read(0, 0);
    key("start", '=');
    print_data(4);
    // The first "yes" is the size of the flash: 080000 is 512 KB, 100000 is 1 MB
    for(address_2 = 0x08; address_2 != 0; address_2 <<= 1)
    {
        put_text("flash.same_at_");
        put_hex8(address_2);
        put_text("0000 = ");
        put_text(is_start(address_2) ? "yes" : "no");
        end_line();
    }
}
