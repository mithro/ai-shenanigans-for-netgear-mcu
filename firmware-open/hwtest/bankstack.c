// Is SFR BB a stack, and how deep is it?
#include "hwtest.h"

#define MAX_DEPTH 32

static __xdata uint8_t values[MAX_DEPTH];

// Writes 1 to count, then reads count values into the array
static void write_and_read(uint8_t count)
{
    uint8_t i;

    for(i = 1; i <= count; i++)
    {
        BANK_RETURN = i;
    }
    for(i = 0; i < count; i++)
    {
        values[i] = BANK_RETURN;
    }
}

static void print_values(uint8_t count)
{
    uint8_t i;

    for(i = 0; i < count; i++)
    {
        put_hex8(values[i]);
    }
    end_line();
}

static uint8_t is_reversed(uint8_t count)
{
    uint8_t i;

    for(i = 0; i < count; i++)
    {
        if(values[i] != count - i)
        {
            return 0;
        }
    }
    return 1;
}

void test_bankstack(void)
{
    uint8_t depth, first, second;

    // A stack gives 030201, a plain register 030303
    write_and_read(3);
    key("write_123_read", '=');
    print_values(3);

    for(depth = 0; depth < MAX_DEPTH; depth++)
    {
        write_and_read(depth + 1);
        if(!is_reversed(depth + 1))
        {
            break;
        }
    }
    // 32 means 32 or more
    key("depth", '=');
    put_number(depth);
    end_line();
    write_and_read(MAX_DEPTH);
    key("write_32_read", '=');
    print_values(MAX_DEPTH);

    BANK_RETURN = 0xff;
    first = BANK_RETURN;
    key("write_ff", '=');
    put_hex8(first);
    end_line();

    // Does writing PSBANK change BB?
    BANK_RETURN = 5;
    PSBANK = 2;
    PSBANK = 1;
    first = BANK_RETURN;
    key("after_psbank", '=');
    put_hex8(first);
    end_line();

    // Everything written has been read now.  What do further reads give?
    PSBANK = 3;
    first = BANK_RETURN;
    second = BANK_RETURN;
    PSBANK = 1;
    key("empty_read", '=');
    put_hex8(first);
    put_hex8(second);
    end_line();
}
