// Runs before SDCC's own start-up code.
#include "chip.h"

// SDCC's start-up code selects an XDATA page through this register.  Its default is
// A0, which on this chip would start a switch register access.
__sfr __at(0x92) _XPAGE;

__xdata __at(0x3f00) uint8_t saved_sfrs[SAVED_SFR_COUNT];

#define SAVE(address) __asm__("mov a," #address "\nmovx @dptr,a\ninc dptr");

// SDCC changed the name of this hook between versions, so both names are defined
void startup_hook(void) __naked
{
    __asm__(".globl __sdcc_external_startup\n"
            ".globl ___sdcc_external_startup\n"
            "__sdcc_external_startup:\n"
            "___sdcc_external_startup:\n"
            "mov dptr,#_saved_sfrs");
    SAVED_SFRS(SAVE)
    __asm__("mov 0x97,#0\n"         // XDATA is RAM everywhere
            "mov 0xb9,#0\n"         // meaning not known; Netgear's loader starts with these two
            "mov 0xba,#0x80\n"
            "mov 0x96,#1\n"
            "mov dpl,#0\n"          // carry on and initialise the variables
            "ret");
}
