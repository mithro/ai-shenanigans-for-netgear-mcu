#include "chip.h"

__xdata uint16_t clock_select_at_reset;
__xdata uint16_t misc_config_at_reset;
__xdata uint8_t flash_data[4];
__xdata uint16_t timeouts;

#define BAUD_RELOAD (65536 - 34)    // 62.5 MHz / 32 / 34 = 57445 baud

void chip_init(uint8_t can_receive)
{
    misc_config_at_reset = reg_read(REG_MISC_CONFIG);
    clock_select_at_reset = reg_read(REG_CLOCK_SELECT);
    // Netgear's loader writes these two values first.  What 130c does is not known.
    reg_write(REG_MISC_CONFIG, 0x1470);
    reg_write(REG_CLOCK_SELECT, 0x0041);
    CKCON = 0;

    RCAP2H = TH2 = BAUD_RELOAD >> 8;
    RCAP2L = TL2 = BAUD_RELOAD & 0xff;
    T2CON = 0x34;                   // timer 2 makes the baud rate
    SCON = can_receive ? 0x50 : 0x40;
    TI = 1;
}

static void reg_wait(void)
{
    uint8_t tries = 255;

    __asm__("nop\nnop\nnop\nnop");
    while(REG_STATUS != 0)
    {
        if(--tries == 0)
        {
            timeouts++;
            return;
        }
    }
}

uint16_t reg_read(uint16_t address)
{
    REG_ADDR_H = address >> 8;
    REG_ADDR_L = address & 0xff;
    REG_GO = 1;
    reg_wait();
    return ((uint16_t)REG_READ_H << 8) | REG_READ_L;
}

void reg_write(uint16_t address, uint16_t value)
{
    REG_ADDR_H = address >> 8;
    REG_ADDR_L = address & 0xff;
    REG_WRITE_H = value >> 8;
    REG_WRITE_L = value & 0xff;
    REG_GO = 3;
    reg_wait();
}

// Indirect access, with the register numbers of Linux's rtl8365mb.c
uint16_t phy_read(uint8_t phy, uint8_t reg)
{
    uint8_t tries = 255;

    reg_write(0x1f02, 0x2000 | ((uint16_t)phy << 5) | reg);
    reg_write(0x1f00, 1);
    while(reg_read(0x1f01) != 0)
    {
        if(--tries == 0)
        {
            timeouts++;
            break;
        }
    }
    return reg_read(0x1f04);
}

static void flash_wait(void)
{
    uint16_t tries = 0;

    while(FLASH_BUSY)
    {
        if(--tries == 0)
        {
            timeouts++;
            return;
        }
    }
}

// Runs from the shared window, which does not need the flash.  All settings are put
// back afterwards, because code in the banks is fetched with them.
static void flash_run(uint8_t command, uint8_t tconf, uint8_t dummy_cycles)
{
    uint8_t mode = FLASH_MODE, dummy = FLASH_DUMMY, old_tconf = FLASH_TCONF, old_command = FLASH_READ_COMMAND;

    flash_wait();
    FLASH_MODE = 0;
    FLASH_DUMMY = dummy_cycles;
    FLASH_TCONF = tconf;
    FLASH_READ_COMMAND = command;
    FLASH_START = 1;
    flash_wait();
    flash_data[0] = FLASH_DATA_0;
    flash_data[1] = FLASH_DATA_1;
    flash_data[2] = FLASH_DATA_2;
    flash_data[3] = FLASH_DATA_3;
    FLASH_MODE = mode;
    FLASH_READ_COMMAND = old_command;
    FLASH_DUMMY = dummy;
    FLASH_TCONF = old_tconf;
}

void flash_command(uint8_t command, uint8_t count)
{
    flash_run(command, 0x10 | count, 0);
}

// Command 0b works at the full speed of the flash.  Command 03 has a lower limit.
void flash_read(uint8_t address_2, uint16_t address)
{
    FLASH_ADDR_2 = address_2;
    FLASH_ADDR_1 = address >> 8;
    FLASH_ADDR_0 = address & 0xff;
    flash_run(0x0b, 4, 8);
}

void put_char(char c)
{
    while(!TI)
    {
    }
    TI = 0;
    SBUF = c;
}

void put_text(const __code char *text)
{
    while(*text != 0)
    {
        if(*text == '\n')
        {
            put_char('\r');
        }
        put_char(*text++);
    }
}

static void put_digit(uint8_t value)
{
    put_char(value < 10 ? '0' + value : 'a' - 10 + value);
}

void put_hex8(uint8_t value)
{
    put_digit(value >> 4);
    put_digit(value & 15);
}

void put_hex16(uint16_t value)
{
    put_hex8(value >> 8);
    put_hex8(value & 0xff);
}

void put_number(uint16_t value)
{
    uint16_t unit = 10000;

    while(unit > value && unit > 1)
    {
        unit /= 10;
    }
    for(; unit != 0; unit /= 10)
    {
        put_digit((value / unit) % 10);
    }
}
