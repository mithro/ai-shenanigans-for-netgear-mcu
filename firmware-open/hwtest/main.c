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

// A timeout that belongs to no result gets its own line.  BEGIN and END lines hold only a name.
static void report_other_timeouts(void)
{
    if(timeouts != reported_timeouts)
    {
        reported_timeouts = timeouts;
        put_text("TIMEOUT outside a result\n");
    }
}

static void run(const __code char *name, void (*test)(void))
{
    test_name = name;
    report_other_timeouts();
    put_text("BEGIN ");
    put_text(name);
    put_text("\n");
    test();
    report_other_timeouts();
    put_text("END ");
    put_text(name);
    put_text("\n");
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
