*** Settings ***
Documentation           Builds the hardware test programs and checks what they print in the simulation.
...                     The values are what the model does.  firmware-open/README.md says which are guesses.
Suite Setup             Build Open Firmware
Suite Teardown          Remove Build
Library                 ${CURDIR}/hwtest_tool.py
Resource                ${CURDIR}/open_firmware.resource

*** Variables ***
# The unlock register, and the address and read command of the indirect PHY access.  Command 3 would write.
@{ID_WRITES}            13c2 = 0249  13c2 = 0000  1f02 = 20[0-9a-f][0-9a-f]  1f00 = 0001

*** Keywords ***
Command Should Give Number
    [Arguments]         ${command}  ${expected}
    ${value}=           Execute Command  ${command}
    Should Be Equal As Integers  ${value.strip()}  ${expected}

Program Should Finish
    [Arguments]         @{register_writes}
    Wait For Line On Uart  HWTEST DONE timeouts 0
    Chip Access Should Be Safe  @{register_writes}
    # The receiver (REN, bit 4 of SCON) must stay off
    ${scon}=            Execute Command  uart ReadByte 0
    Should Be True      ${scon.strip()} & 0x10 == 0  the serial receiver is on

Program Should Print
    [Arguments]         ${test}  @{lines}
    Load Program        hwtest-${test}
    Start Emulation
    Wait For Line On Uart  HWTEST 2 ${test} [0-9a-f]{8}$  treatAsRegex=true
    Wait For Line On Uart  BEGIN ${test}
    FOR  ${line}  IN  @{lines}
        Wait For Line On Uart  ${test}.${line}
    END
    Wait For Line On Uart  END ${test}

Run Tool
    [Arguments]         ${status}  @{arguments}
    ${r}=               Run Process  python3  ${ROOT}/tools/hwtest.py  --renode  ${DIRECTORY}/renode  @{arguments}  stdout=${BUILD}/tool.log  stderr=STDOUT
    Should Be Equal As Integers  ${r.rc}  ${status}  ${r.stdout}  values=False
    RETURN              ${r.stdout}

*** Test Cases ***
Should Say That SDCC Is Missing
    ${r}=               Run Process  make  -C  ${SOURCE}  SDCC\=no-such-compiler  stderr=STDOUT
    Should Not Be Equal As Integers  ${r.rc}  0
    Should Contain      ${r.stdout}  SDCC was not found

Should Build Images And Report Errors
    Check Image Builder  ${BUILD}/hwtest-sfr.ihx  ${BUILD}

Should Report Every Kind Of Difference
    Compare Captures

Should Write Only Harmless SFRs
    FOR  ${test}  IN  all  sfr  bankstack  psbank  regs  ids  clock  flash  mapflash  xdata
        SFR Writes Should Be Only  ${BUILD}/hwtest-${test}  @{COMMON_SFRS}  bb
    END

Should Print Reset Values Of SFRs
    Program Should Print  sfr  saved = yes  8e = 01  95 ? ff  96 = 01  97 = 01  b8 = 80
    Program Should Finish

Should Find A Stack In BB
    Program Should Print  bankstack  write_123_read = 030201  depth = 32  write_ff = ff  after_psbank = 05
    Program Should Finish

Should Show What PSBANK Selects
    Program Should Print  psbank  select_0000 = BANK01 reads back 00  select_0001 = BANK01 reads back 01
    ...                 select_0002 = BANK02 reads back 02  select_0004 = BANK04 reads back 04
    Program Should Finish

Should Print Switch Registers
    Program Should Print  regs  reset_130c = 0000  reset_1336 = 0040  reset_1a5c = 0000  link_1352 ? 0000
    Program Should Finish

Should Print Chip And PHY Numbers
    Program Should Print  ids  locked_1300 = 0000  unlocked_1300 = 0000  phy_0002 = 001c direct same
    ...                 phy_0403 = c980 direct same
    Program Should Finish  @{ID_WRITES}

Should Measure The Clock
    Load Program        hwtest-clock
    Start Emulation
    Wait For Line On Uart  clock.select = 0041
    Wait For Line On Uart  clock.timer_ratio_x100 ~ 300
    ${loops}=           Wait For Line On Uart  clock.loops_in_1ms ~ (\\d+)  treatAsRegex=true
    Should Be True      ${loops.Groups[0]} > 100
    ${start}=           Wait For Line On Uart  clock.mark_0000
    ${end}=             Wait For Line On Uart  clock.mark_01f4
    ${time}=            Evaluate  ${end.Timestamp} - ${start.Timestamp}
    Should Be True      4990 < ${time} < 5010  5 seconds of timer periods took ${time} ms
    Program Should Finish

Should Read The Flash Type
    # The model repeats its 2 MB
    Program Should Print  flash  jedec_id = ef4015  status = 00  start = 004002  same_at_100000 = no  same_at_200000 = yes
    # Shows that the log has the flash commands
    Wait For Log Entry  Flash command 9f  keep=true  timeout=0
    Program Should Finish

Should Show What SFR 97 Does
    Load Program        hwtest-mapflash
    FOR  ${i}  IN RANGE  6
        Execute Command  xdata WriteByte ${{0x4000 + ${i}}} ${{0x31 + ${i}}}
    END
    Start Emulation
    Wait For Line On Uart  mapflash.off = c0c1c2c3c4c5
    Wait For Line On Uart  mapflash.on_bank1 =
    Wait For Line On Uart  mapflash.on_bank2 =
    Wait For Line On Uart  mapflash.off_again = c0c1c2c3c4c5
    Program Should Finish
    FOR  ${i}  IN RANGE  6
        Command Should Give Number  xdata ReadByte ${{0x4000 + ${i}}}  ${{0x31 + ${i}}}
    END

Should Measure XDATA And Put It Back
    Load Program        hwtest-xdata
    FOR  ${kb}  IN RANGE  64
        Execute Command  xdata WriteByte ${{${kb} * 1024 + 0x3f5}} ${{${kb} + 100}}
    END
    Start Emulation
    Wait For Line On Uart  xdata.ram_map = ffffffffffffffff
    Wait For Line On Uart  xdata.mirrored_kb = 0
    Program Should Finish
    FOR  ${kb}  IN RANGE  64
        Command Should Give Number  xdata ReadByte ${{${kb} * 1024 + 0x3f5}}  ${{${kb} + 100}}
    END

Should Compare A Capture With The Simulation
    # The captures here come from the simulation.  There are none from hardware yet.
    ${image}=           Set Variable  ${BUILD}/hwtest-all.bin
    ${capture}=         Set Variable  ${BUILD}/capture.txt
    Run Tool            0  ${image}  --save  ${capture}
    ${report}=          Run Tool  0  ${image}  --compare  ${capture}
    Should Contain      ${report}  No differences
    Should Contain X Times  ${report}  : same  9
    # Change one value
    ${text}=            Get File  ${capture}
    Create File         ${capture}  ${text.replace("030201", "030303", 1)}
    ${report}=          Run Tool  1  ${image}  --compare  ${capture}
    Should Contain      ${report}  write_123_read: hardware 030303, simulation 030201
    Should Contain      ${report}  1 difference(s)
    ${report}=          Run Tool  2  ${BUILD}/hwtest-sfr.bin  --compare  ${capture}
    Should Contain      ${report}  the capture is from program all

Should Simulate A Program In A 1 MB Dump
    ${dump}=            Evaluate  b"\\x00\\x40" + bytes(0x100000 - 2)
    Create Binary File  ${BUILD}/dump.bin  ${dump}
    ${r}=               Run Process  python3  ${ROOT}/tools/mkopen.py  --overlay  ${BUILD}/dump.bin  ${BUILD}/hwtest-flash.ihx  ${BUILD}/overlay.bin
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    ${text}=            Run Tool  0  ${BUILD}/overlay.bin
    Should Contain      ${text}  flash.same_at_080000 = no
    Should Contain      ${text}  flash.same_at_100000 = yes
