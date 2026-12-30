*** Settings ***
Documentation           Builds the hardware test programs and checks what they print in the simulation.
...                     The values are what the model does.  firmware-open/README.md says which are guesses.
Suite Setup             Build Open Firmware
Suite Teardown          Remove Build
Resource                ${CURDIR}/open_firmware.resource

*** Keywords ***
Program Should Print
    [Arguments]         ${test}  @{lines}
    Load Program        hwtest-${test}
    Start Emulation
    Wait For Line On Uart  HWTEST 1
    Wait For Line On Uart  BEGIN ${test}
    FOR  ${line}  IN  @{lines}
        Wait For Line On Uart  ${test}.${line}
    END
    Wait For Line On Uart  END ${test}
    Wait For Line On Uart  HWTEST DONE
    Chip Access Should Be Safe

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

Should Print Reset Values Of SFRs
    Program Should Print  sfr  8e = 01  96 = 01  97 = 01  b8 = 80

Should Find A Stack In BB
    Program Should Print  bankstack  write_123_read = 030201  depth = 32  write_ff = ff  after_psbank = 05

Should Show What PSBANK Selects
    Program Should Print  psbank  select_0000 = BANK01 reads back 00  select_0001 = BANK01 reads back 01
    ...                 select_0002 = BANK02 reads back 02  select_0004 = BANK04 reads back 04

Should Print Switch Registers
    Program Should Print  regs  reset_130c = 0000  reset_1336 = 0040  reset_1a5c = 0000  link_1352 ? 0000

Should Print Chip And PHY Numbers
    Program Should Print  ids  locked_1300 = 0000  unlocked_1300 = 0000  phy_0002 = 001c direct same
    ...                 phy_0403 = c980 direct same

Should Measure The Clock
    Load Program        hwtest-clock
    Start Emulation
    Wait For Line On Uart  clock.select = 0041
    Wait For Line On Uart  clock.timer_ratio_x100 ~ 300
    ${loops}=           Wait For Line On Uart  clock.loops_in_10ms ~ (\\d+)  treatAsRegex=true
    Should Be True      ${loops.Groups[0]} > 1000
    ${start}=           Wait For Line On Uart  clock.mark_0000
    ${end}=             Wait For Line On Uart  clock.mark_01f4
    ${time}=            Evaluate  ${end.Timestamp} - ${start.Timestamp}
    Should Be True      4990 < ${time} < 5010  5 seconds of timer periods took ${time} ms
    Wait For Line On Uart  HWTEST DONE
    Chip Access Should Be Safe

Should Measure XDATA
    Program Should Print  xdata  ram_map = ffffffffffffffff  mirrored_kb = 0

Should Read The Flash Type
    Program Should Print  flash  jedec_id = ef4015  status_1 = 00  start = 004002  same_at_100000 = no

Should Show What SFR 97 Does
    Program Should Print  mapflash  off = c0c1c2c3c4c5  on_bank1 =  on_bank2 =  off_again = c0c1c2c3c4c5

Should Compare A Capture With The Simulation
    # The captures here come from the simulation.  There are none from hardware yet.
    ${image}=           Set Variable  ${BUILD}/hwtest-all.bin
    ${capture}=         Set Variable  ${BUILD}/capture.txt
    Run Tool            0  ${image}  --save  ${capture}
    ${report}=          Run Tool  0  ${image}  --compare  ${capture}
    Should Contain      ${report}  No differences
    Should Contain X Times  ${report}  : same  9
    # The same capture with two changes and without the last test
    ${text}=            Get File  ${capture}
    ${text}=            Evaluate  $text.replace("030201", "030303", 1).replace("clock.mark_01f4", "4.0 clock.mark_01f4").split("BEGIN mapflash")[0]
    ${text}=            Evaluate  re.sub(r"\\[.*\\] 4.0 ", "[4.0] ", $text)  modules=re
    Create File         ${capture}  ${text}
    ${report}=          Run Tool  1  ${image}  --compare  ${capture}
    Should Contain      ${report}  bankstack: DIFFERENT
    Should Contain      ${report}  write_123_read: hardware 030303, simulation 030201
    Should Contain      ${report}  clock: DIFFERENT
    Should Contain      ${report}  time between marks: hardware 3.9
    Should Contain      ${report}  mapflash: MISSING
    Should Contain      ${report}  3 test(s) differ
