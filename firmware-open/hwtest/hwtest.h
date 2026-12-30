// Each test prints "BEGIN name", result lines and "END name".  A result line is
//   name.key = value    must be the same on hardware and in the simulation
//   name.key ~ value    a measured decimal number, compared with a tolerance
//   name.key ? value    for information, the value is not compared
// " (timeout)" after a value means that the chip did not finish something in time.
// The first line is "HWTEST 2 PROGRAM BUILD-ID", the last "HWTEST DONE timeouts N".
#ifndef HWTEST_H
#define HWTEST_H

#include "chip.h"

extern const __code char *__xdata test_name;

void key(const __code char *name, char kind);               // "test.name = "
void key_hex(const __code char *name, uint16_t number, char kind);  // "test.name_1234 = "
void end_line(void);        // also reports timeouts since the last line

void test_sfr(void);
void test_bankstack(void);
void test_psbank(void);
void test_regs(void);
void test_ids(void);
void test_clock(void);
void test_xdata(void);
void test_flash(void);
void test_mapflash(void);

#endif
