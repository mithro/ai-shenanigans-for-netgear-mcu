# Builds the open firmware and the hardware test programs with SDCC.
SDCC ?= sdcc
PYTHON ?= python3
BUILD ?= build

ifeq ($(shell command -v $(SDCC)),)
$(error SDCC was not found. Install it, for example with "apt install sdcc")
endif

# The last two write to XDATA that may not be RAM, so they come last
TESTS := sfr bankstack psbank regs ids clock flash mapflash xdata
IMAGES := $(BUILD)/gs105pe-open.bin $(BUILD)/hwtest-all.bin $(TESTS:%=$(BUILD)/hwtest-%.bin)

# Code stays in the shared window, 0000-3ffd.  XDATA from 3f00 is used by startup.c.
CFLAGS := -mmcs51 --std-c99 --model-large --Werror -Icommon
LDFLAGS := -mmcs51 --model-large --code-size 0x3ffe --xram-size 0x3f00 --iram-size 256
COMMON := $(BUILD)/common/startup.rel $(BUILD)/common/chip.rel $(BUILD)/common/build_id.rel

all: $(IMAGES)

$(BUILD)/%.rel: %.c $(wildcard common/*.h hwtest/*.h switch/*.h) Makefile
	@mkdir -p $(@D)
	$(SDCC) $(CFLAGS) -c $< -o $@

$(BUILD)/hwtest/main-%.rel: hwtest/main.c common/chip.h hwtest/hwtest.h Makefile
	@mkdir -p $(@D)
	$(SDCC) $(CFLAGS) '-DPROGRAM="$*"' '-DTESTS=$(foreach t,$(if $(filter all,$*),$(TESTS),$*),RUN($t))' -c $< -o $@

$(BUILD)/gs105pe-open.ihx: $(BUILD)/switch/main.rel $(BUILD)/switch/net.rel $(COMMON)
	$(SDCC) $(LDFLAGS) $^ -o $@

$(BUILD)/hwtest-all.ihx: $(BUILD)/hwtest/main-all.rel $(TESTS:%=$(BUILD)/hwtest/%.rel) $(COMMON)
	$(SDCC) $(LDFLAGS) $^ -o $@

$(BUILD)/hwtest-%.ihx: $(BUILD)/hwtest/main-%.rel $(BUILD)/hwtest/%.rel $(COMMON)
	$(SDCC) $(LDFLAGS) $^ -o $@

$(BUILD)/%.bin: $(BUILD)/%.ihx ../tools/mkopen.py
	$(PYTHON) ../tools/mkopen.py $< $@

clean:
	rm -rf $(BUILD)

.PHONY: all clean
.SECONDARY:
