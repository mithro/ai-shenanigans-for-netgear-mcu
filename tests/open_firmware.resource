*** Settings ***
Documentation           Builds the programs in firmware-open/ and runs them.
Library                 OperatingSystem
Library                 Process

*** Variables ***
${ROOT}                 ${CURDIR}/..
${SOURCE}               ${ROOT}/firmware-open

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
    # Shows every flash command
    Execute Command     logLevel -1 sysbus.cpu
    Create Log Tester   0

Chip Access Should Be Safe
    # Reading is commands 03, 05, 35 and 9f, without the write bit (3) of SFR 9E
    Should Not Be In Log  Flash command (?!03|05|35|9f)  treatAsRegex=true
    Should Not Be In Log  Flash command .. tconf .[89a-f]  treatAsRegex=true
    Should Not Be In Log  Flash erase
    Should Not Be In Log  Unknown register window command
