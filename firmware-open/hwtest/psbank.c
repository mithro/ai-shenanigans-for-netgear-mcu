// Which bank does each PSBANK value select?  tools/mkopen.py puts a marker such as
// "BANK01" at address 4000 of banks 1 to 4.  Other banks show what the flash holds.
#include "hwtest.h"

static const __code uint8_t banks[] = { 0, 1, 2, 3, 4, 5, 0x3f, 0x40, 0x41, 0x80, 0x82 };

static void print_code(const __code uint8_t *address, uint8_t count)
{
    static __xdata uint8_t data[6];
    uint8_t i, is_text = 1;

    for(i = 0; i < count; i++)
    {
        data[i] = address[i];
        if(data[i] < '0' || data[i] > 'Z')
        {
            is_text = 0;
        }
    }
    for(i = 0; i < count; i++)
    {
        if(is_text)
        {
            put_char(data[i]);
        }
        else
        {
            put_hex8(data[i]);
        }
    }
}

void test_psbank(void)
{
    uint8_t i, readback;

    for(i = 0; i < sizeof(banks); i++)
    {
        key_hex("select", banks[i], '=');
        PSBANK = banks[i];
        readback = PSBANK;
        print_code((const __code uint8_t *)0x4000, 6);
        PSBANK = 1;
        put_text(" reads back ");
        put_hex8(readback);
        end_line();
    }
    // The last two bytes of the shared window would come from flash 4000 and 4001,
    // which is after the 4000 bytes that the chip is told to load
    key("shared_end", '=');
    print_code((const __code uint8_t *)0x3ffe, 2);
    end_line();
}
