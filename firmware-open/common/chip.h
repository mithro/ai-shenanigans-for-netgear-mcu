// The RTL8367N's 8051 as far as docs/gs105pe-hardware.md describes it.
#ifndef CHIP_H
#define CHIP_H

#include <stdint.h>

// Standard 8051 and 8052
__sfr __at(0x88) TCON;
__sfr __at(0x89) TMOD;
__sfr __at(0x8a) TL0;
__sfr __at(0x8b) TL1;
__sfr __at(0x8c) TH0;
__sfr __at(0x8d) TH1;
__sfr __at(0x8e) CKCON;         // bits 3 and 4: timer 0 and 1 count clock / 4, not / 12
__sfr __at(0x98) SCON;
__sfr __at(0x99) SBUF;
__sfr __at(0xa8) IE;
__sfr __at(0xc8) T2CON;
__sfr __at(0xca) RCAP2L;
__sfr __at(0xcb) RCAP2H;
__sfr __at(0xcc) TL2;
__sfr __at(0xcd) TH2;

__sbit __at(0x8c) TR0;
__sbit __at(0x8d) TF0;
__sbit __at(0x98) RI;
__sbit __at(0x99) TI;
__sbit __at(0xa9) ET0;
__sbit __at(0xaf) EA;

// Added by the chip
__sfr __at(0x80) FLASH_EXEC;    // bit 2: start, bit 0: busy
__sbit __at(0x80) FLASH_BUSY;
__sbit __at(0x82) FLASH_START;
__sfr __at(0x96) PSBANK;
__sfr __at(0x97) MAP_FLASH;
__sfr __at(0x9a) FLASH_MODE;    // 0x18 with command BB, 0 with one data line
__sfr __at(0x9d) FLASH_DUMMY;   // dummy cycles between address and data
__sfr __at(0x9e) FLASH_TCONF;   // bits 0-2: data bytes, bit 3: write, bit 4: no address
__sfr __at(0xa0) REG_GO;        // 1: read, 3: write
__sfr __at(0xa1) REG_STATUS;    // 0: done
__sfr __at(0xa2) REG_ADDR_H;
__sfr __at(0xa3) REG_ADDR_L;
__sfr __at(0xa4) REG_WRITE_H;
__sfr __at(0xa5) REG_WRITE_L;
__sfr __at(0xa6) REG_READ_H;
__sfr __at(0xa7) REG_READ_L;
__sfr __at(0xa9) FLASH_ADDR_0;
__sfr __at(0xaa) FLASH_ADDR_1;
__sfr __at(0xab) FLASH_ADDR_2;
__sfr __at(0xac) FLASH_DATA_0;
__sfr __at(0xad) FLASH_DATA_1;
__sfr __at(0xae) FLASH_DATA_2;
__sfr __at(0xaf) FLASH_DATA_3;
__sfr __at(0xb1) FLASH_READ_COMMAND;
__sfr __at(0xb3) DMA_XDATA_L;
__sfr __at(0xb4) DMA_XDATA_H;
__sfr __at(0xb5) DMA_RING_L;
__sfr __at(0xb6) DMA_RING_H;
__sfr __at(0xb7) DMA_WORDS;     // starts a transfer; 0: done
__sfr __at(0xbb) BANK_RETURN;

// Special function registers saved by startup.c before anything writes to them.
// BB is left out: reading it may remove a value from a stack.
#define SAVED_SFRS(X) \
    X(0x80) X(0x87) X(0x88) X(0x89) X(0x8a) X(0x8b) X(0x8c) X(0x8d) \
    X(0x8e) X(0x91) X(0x92) X(0x93) X(0x95) X(0x96) X(0x97) X(0x98) \
    X(0x9a) X(0x9b) X(0x9c) X(0x9d) X(0x9e) X(0xa1) X(0xa8) X(0xb1) \
    X(0xb2) X(0xb8) X(0xb9) X(0xba) X(0xbc) X(0xc8) X(0xca) X(0xcb) \
    X(0xe8)
#define SAVED_SFR_COUNT 33
// An absolute address, so SDCC does not clear it.  Below 0x4000, because after reset
// the flash may be visible in XDATA from there.
extern __xdata __at(0x3f00) uint8_t saved_sfrs[SAVED_SFR_COUNT + 4];

// Two known bytes before and after the saved registers tell whether there is RAM
#define CANARY_1 0x5a
#define CANARY_2 0xa5
#define SAVED_SFR(i) (saved_sfrs[(i) + 2])
uint8_t are_sfrs_saved(void);

// Waits that were given up.  Every wait for the chip has a limit, because a wrong value
// is easier to understand than silence.
extern __xdata uint16_t timeouts;

// 8 characters that tools/mkopen.py replaces by a checksum of the program
extern const __code char build_id[];

// Switch registers that chip_init() changes, as they were before
extern __xdata uint16_t clock_select_at_reset;
extern __xdata uint16_t misc_config_at_reset;

#define REG_MISC_CONFIG     0x130c
#define REG_CLOCK_SELECT    0x1336

// Timers 0 and 1 count this many times a second, before CKCON is changed
#define TIMER_HZ            (62500000 / 12)

// Selects the 62.5 MHz clock and starts the serial port at 57600 baud.
// can_receive: also accept input.  The input pin is shared with the reset button.
void chip_init(uint8_t can_receive);

uint16_t reg_read(uint16_t address);
void reg_write(uint16_t address, uint16_t value);

// Reads the PHY of port 0-4
uint16_t phy_read(uint8_t phy, uint8_t reg);

// There is no function that writes or erases the flash, on purpose.
// Results go to flash_data.
extern __xdata uint8_t flash_data[4];
void flash_command(uint8_t command, uint8_t count);         // no address
void flash_read(uint8_t address_2, uint16_t address);       // 4 bytes, command 0b

void put_char(char c);
void put_text(const __code char *text);
void put_hex8(uint8_t value);
void put_hex16(uint16_t value);
void put_number(uint16_t value);

#endif
