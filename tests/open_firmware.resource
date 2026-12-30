*** Settings ***
Documentation           Builds the programs in firmware-open/ and runs them.
Library                 OperatingSystem
Library                 Process
Library                 ${CURDIR}/sfr_writes.py

*** Variables ***
${ROOT}                 ${CURDIR}/..
${SOURCE}               ${ROOT}/firmware-open
# CPU, timer, serial and bank registers, SFR 97, and those that read the flash and access switch registers.
# Not here: B2 (flash write command), 93 and 95 (GPIO), 9B, 9C and BC (flash set-up).
@{COMMON_SFRS}          81  82  83  d0  e0  f0  88  89  8a  8b  8c  8d  8e  c8  ca  cb  cc  cd  98  99  92  96  97  b9  ba
...                     80  9a  9d  9e  a9  aa  ab  b1  a0  a2  a3  a4  a5

*** Keywords ***
Build Open Firmware
    # Setup and Teardown are Renode's own.  renode-test only adds them to suites without a setup.
    Setup
    # A directory for each suite, because suites run in parallel
    ${directory}=       Evaluate  tempfile.mkdtemp(prefix="open-firmware-")  modules=tempfile
    Set Suite Variable  ${BUILD}  ${directory}
    # To a file: without one, a process with much output waits for ever
    ${r}=               Run Process  make  -C  ${SOURCE}  BUILD\=${BUILD}  stdout=${BUILD}/make.log  stderr=STDOUT
    Should Be Equal As Integers  ${r.rc}  0  firmware-open does not build: ${r.stdout}  values=False

Remove Build
    Remove Directory    ${BUILD}  recursive=True
    Teardown

Load Program
    [Arguments]         ${name}  @{options}
    ${flash}=           Set Variable  ${BUILD}/${name}-flash.bin
    ${r}=               Run Process  python3  ${ROOT}/tools/mkopen.py  --size  0x200000  @{options}  ${BUILD}/${name}.ihx  ${flash}
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    Execute Command     $flash=@${flash}
    Execute Command     include @${ROOT}/renode/gs105pe.resc
    Create Terminal Tester  sysbus.uart  timeout=10
    # The log tester must exist before the levels are set, or it does not get these messages:
    # flash commands (-1, Noisy) and writes to switch registers (0, Debug)
    Create Log Tester   0
    Execute Command     logLevel -1 sysbus.cpu
    Execute Command     logLevel 0 sysbus.switchCore

Chip Access Should Be Safe
    [Documentation]     Fails on any flash command except reads, and on any write to a switch register
    ...                 that does not match the regular expressions.
    [Arguments]         @{register_writes}
    # Commands 05, 0b and 9f, without the write bit (3) of SFR 9E
    Should Not Be In Log  Flash command (?!05|0b|9f)  treatAsRegex=true
    Should Not Be In Log  Flash command .. tconf .[89a-f]  treatAsRegex=true
    Should Not Be In Log  Flash erase
    Should Not Be In Log  Unknown register window command
    ${allowed}=         Evaluate  "|".join(["130c = 1470", "1336 = 0041", *$register_writes])
    Should Not Be In Log  Write (?!(${allowed}) )[0-9a-f]{4} =  treatAsRegex=true
    # The clock is always set, so this shows that the log has the register writes
    Wait For Log Entry  Write 1336 = 0041  keep=true  timeout=0
