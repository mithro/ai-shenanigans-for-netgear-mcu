#include "hwtest.h"

const __code char *__xdata test_name;
static __xdata uint16_t reported_timeouts;

static void start_key(const __code char *name)
{
    put_text(test_name);
    put_char('.');
    put_text(name);
}

static void end_key(char kind)
{
    put_char(' ');
    put_char(kind);
    put_char(' ');
}

void key(const __code char *name, char kind)
{
    start_key(name);
    end_key(kind);
}

void key_hex(const __code char *name, uint16_t number, char kind)
{
    start_key(name);
    put_char('_');
    put_hex16(number);
    end_key(kind);
}

void end_line(void)
{
    if(timeouts != reported_timeouts)
    {
        reported_timeouts = timeouts;
        put_text(" (timeout)");
    }
    put_text("\n");
}

static void run(const __code char *name, void (*test)(void))
{
    test_name = name;
    put_text("BEGIN ");
    put_text(name);
    end_line();
    test();
    put_text("END ");
    put_text(name);
    end_line();
}

// The Makefile sets PROGRAM to the name, and TESTS to RUN(name) for each test in it
#define RUN(name) run(#name, test_##name);

void main(void)
{
    chip_init(0);
    put_text("\nHWTEST 2 " PROGRAM " ");
    put_text(build_id);
    put_text("\n");
    TESTS
    put_text("HWTEST DONE timeouts ");
    put_number(timeouts);
    put_text("\n");
    while(1)
    {
    }
}
