// How much XDATA RAM is there?  Writes one byte in every KB, from 03f5 to fff5, looks at
// all of them, and puts the old values back.
#include "hwtest.h"

#define BLOCKS 64
#define TAGGED(block) (*(volatile __xdata uint8_t *)(((uint16_t)(block) << 10) | 0x3f5))
#define TAG(block) ((block) ^ 0xa5)

// Not in XDATA, which is what is being tested
static __idata uint8_t old[BLOCKS];
static __data uint8_t good[BLOCKS / 8];
static __data uint8_t block, value, mirrored;

void test_xdata(void)
{
    for(block = 0; block < BLOCKS; block++)
    {
        old[block] = TAGGED(block);
    }
    // From the top, so that the lowest of several mirrored blocks keeps its tag
    for(block = BLOCKS; block-- != 0; )
    {
        TAGGED(block) = TAG(block);
    }
    mirrored = 0;
    for(block = 0; block < BLOCKS; block++)
    {
        value = TAGGED(block);
        good[block >> 3] <<= 1;
        if(value == TAG(block))
        {
            good[block >> 3] |= 1;
        }
        else if(value == TAG(block & 0x1f) || value == TAG(block & 0x0f) || value == TAG(block & 0x07))
        {
            mirrored++;
        }
    }
    for(block = 0; block < BLOCKS; block++)
    {
        TAGGED(block) = old[block];
    }

    // One bit per KB, first KB first
    key("ram_map", '=');
    for(block = 0; block < BLOCKS / 8; block++)
    {
        put_hex8(good[block]);
    }
    end_line();
    key("mirrored_kb", '=');
    put_number(mirrored);
    end_line();
}
