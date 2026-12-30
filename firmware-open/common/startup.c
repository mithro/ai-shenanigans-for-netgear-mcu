// Runs before SDCC's own start-up code.
#include "chip.h"

// SDCC's start-up code selects an XDATA page through this register.  Its default is
// A0, which on this chip would start a switch register access.
__sfr __at(0x92) _XPAGE;

__xdata __at(0x3f00) uint8_t saved_sfrs[SAVED_SFR_COUNT + 4];

#define STORE(value) __asm__("mov a,#" #value "\nmovx @dptr,a\ninc dptr");
#define SAVE(address) __asm__("mov a," #address "\nmovx @dptr,a\ninc dptr");

// SDCC changed the name of this hook between versions, so both names are defined
void startup_hook(void) __naked
{
    __asm__(".globl __sdcc_external_startup\n"
            ".globl ___sdcc_external_startup\n"
            "__sdcc_external_startup:\n"
            "___sdcc_external_startup:\n"
            "mov dptr,#_saved_sfrs");
    STORE(0x5a)
    STORE(0xa5)
    SAVED_SFRS(SAVE)
    STORE(0x5a)
    STORE(0xa5)
    __asm__("mov 0x97,#0\n"         // XDATA is RAM everywhere
            "mov 0xb9,#0\n"         // meaning not known; Netgear's loader starts with these two
            "mov 0xba,#0x80\n"
            "mov 0x96,#1\n"
            "mov dpl,#0\n"          // carry on and initialise the variables
            "ret");
}

uint8_t are_sfrs_saved(void)
{
    return saved_sfrs[0] == CANARY_1 && saved_sfrs[1] == CANARY_2
        && saved_sfrs[SAVED_SFR_COUNT + 2] == CANARY_1 && saved_sfrs[SAVED_SFR_COUNT + 3] == CANARY_2;
}
