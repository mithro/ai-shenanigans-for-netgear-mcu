*** Settings ***
Documentation           Checks the chip model itself: reset state, serial port, clock and flash.
Library                 ${CURDIR}/mcs51_program.py
Library                 OperatingSystem
Library                 Process

*** Variables ***
${ROOT}                 ${CURDIR}/..
${FW}                   ${ROOT}/firmware/GS105PE
${LOADER}               ${FW}/GS105PE_V1.5.0.4/GS105PE_loader_V1.4.0.5.bin

*** Keywords ***
Create Switch
    [Arguments]         ${flash}
    Execute Command     $flash=@${flash}
    Execute Command     include @${ROOT}/renode/gs105pe.resc

Create Serial Switch
    [Arguments]         ${order}
    ${flash}=           Allocate Temporary File
    Write Serial Flash  ${flash}  ${order}
    Create Switch       ${flash}

Create Flash Program Switch
    [Arguments]         ${name}
    ${flash}=           Allocate Temporary File
    Write Flash Program  ${flash}  ${name}
    Create Switch       ${flash}

Create Firmware Switch
    [Arguments]         ${version}
    ${flash}=           Allocate Temporary File
    ${r}=               Run Process  python3  ${ROOT}/tools/mkflash.py  ${LOADER}  ${FW}/GS105PE_${version}/GS105PE_${version}.bin  ${flash}
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    Create Switch       ${flash}

Command Should Give Number
    [Arguments]         ${command}  ${expected}
    ${value}=           Execute Command  ${command}
    Should Be Equal As Integers  ${value.strip()}  ${expected}

Received Bytes Should Be
    [Arguments]         @{expected}
    # REN is off after reset, so let the program turn it on first
    Execute Command     emulation RunFor "0.001"
    Execute Command     uart WriteChar 0x41
    Execute Command     uart WriteChar 0x42
    Execute Command     uart WriteChar 0x43
    Execute Command     emulation RunFor "0.01"
    ${address}=         Set Variable  ${0}
    FOR  ${byte}  IN  @{expected}
        Command Should Give Number  xdata ReadByte ${address}  ${byte}
        ${address}=     Evaluate  ${address} + 1
    END

Settings Should Be Stored
    Command Should Give Number  sysbus ReadByte 0x021FF000  0x4e
    Command Should Give Number  sysbus ReadByte 0x021FF001  0x47

*** Test Cases ***
Should Start In The Reset State
    Create Serial Switch  clear first
    ${state}=           Execute Command  cpu DumpState
    Should Contain      ${state}  sp=07
    # The byte after the shared window is only visible through bank 1
    Command Should Give Number  cpu PeekCode 0x4000  0x5a

Should Receive Each Byte Once
    Create Serial Switch  clear first
    Received Bytes Should Be  0x41  0x42  0x43  0

Should Hold The Received Byte After RI Is Cleared
    Create Serial Switch  read twice
    Received Bytes Should Be  0x41  0x41  0x42  0x42  0x43  0x43  0

Should Reject Bad Register Numbers Without Stopping
    Create Serial Switch  clear first
    Run Keyword And Expect Error  *out of range*  Execute Command  switchCore SetRegister 0x10000 1
    Run Keyword And Expect Error  *out of range*  Execute Command  xdata ReadByte 0x10000
    Command Should Give Number  switchCore GetRegister 0x1336  0x40

Should Receive While Running
    Create Serial Switch  clear first
    Execute Command     emulation RunFor "0.001"
    Start Emulation
    FOR  ${byte}  IN RANGE  1  101
        Execute Command  uart WriteChar ${byte}
    END
    Execute Command     pause
    Execute Command     emulation RunFor "0.05"
    FOR  ${address}  IN RANGE  0  100
        ${byte}=        Evaluate  ${address} + 1
        Command Should Give Number  xdata ReadByte ${address}  ${byte}
    END

Should Survive Bad Transmit Requests
    Create Serial Switch  clear first
    Create Log Tester   1
    # After reset there is no transmit ring; then there is one, holding an empty frame
    Execute Command     switchCore Write 0x1a0d 1 0
    Wait For Log Entry  Transmit without a transmit ring
    Execute Command     switchCore Write 0x1a44 0xfe 0
    Execute Command     switchCore Write 0x1a45 0x03 0
    Execute Command     switchCore Write 0x1a46 0xff 0
    Execute Command     switchCore Write 0x1a47 0x02 0
    Execute Command     switchCore Write 0x1a0d 1 0
    Wait For Log Entry  Transmit length 0 is not possible

Should Drop A Frame That Renode Cannot Send
    # Renode's packet library throws an exception for this frame
    ${flash}=           Allocate Temporary File
    Write Bad Frame Flash  ${flash}
    Create Switch       ${flash}
    Create Log Tester   1
    Create Network Interface Tester  sysbus.port1
    Execute Command     switchCore Write 0x1a44 0xfe 0
    Execute Command     switchCore Write 0x1a45 0x03 0
    Execute Command     switchCore Write 0x1a46 0xff 0
    Execute Command     switchCore Write 0x1a47 0x02 0
    Execute Command     emulation RunFor "0.001"
    Execute Command     switchCore Write 0x1a0d 1 0
    Wait For Log Entry  Could not send a frame of 60 bytes

Should Keep Time And Store Settings
    # IRAM 0F counts seconds, 200 ticks of 5 ms each
    Create Firmware Switch  V1.6.0.17
    Create Log Tester   0
    Execute Command     logLevel 0 cpu
    Create Terminal Tester  sysbus.uart  timeout=8
    Start Emulation
    Wait For Line On Uart  sal_igmp_restore()...OK  pauseEmulation=true
    ${start}=           Execute Command  cpu ReadIram 0x0f
    Execute Command     emulation RunFor "3"
    ${end}=             Execute Command  cpu ReadIram 0x0f
    ${seconds}=         Evaluate  int($end.strip(), 0) - int($start.strip(), 0)
    Should Be Equal As Integers  ${seconds}  3
    Settings Should Be Stored
    Should Not Be In Log  outside the range
    # The firmware's addresses fit in this 2 MB flash
    Should Not Be In Log  wraps to

Should Wrap Programming At The End Of A Flash Page
    Create Flash Program Switch  page end
    Execute Command     emulation RunFor "0.001"
    Command Should Give Number  sysbus ReadByte 0x021000FE  0x11
    Command Should Give Number  sysbus ReadByte 0x021000FF  0x22
    Command Should Give Number  sysbus ReadByte 0x02100000  0x33
    Command Should Give Number  sysbus ReadByte 0x02100001  0x44
    Command Should Give Number  sysbus ReadByte 0x02100100  0xff
    # The 8051 sees the new bytes at once, without a reset
    Command Should Give Number  cpu PeekCode 0x40fe  0x11
    Command Should Give Number  cpu PeekCode 0x4000  0x33

Should Run Nothing After A Reset Request
    Create Flash Program Switch  after reset request
    Execute Command     emulation RunFor "0.001"
    Command Should Give Number  sysbus ReadByte 0x021000FE  0xff

Should Reset The Chip And Keep The Flash
    Create Serial Switch  clear first
    Execute Command     emulation RunFor "0.001"
    # A register, a RAM byte, and a flash byte that the 8051 has already cached
    Command Should Give Number  cpu PeekCode 0x4000  0x5a
    Execute Command     switchCore SetRegister 0x172e 0x5555
    Execute Command     cpu WriteIram 0x70 0x12
    Execute Command     sysbus WriteByte 0x02004000 0x33
    Execute Command     switchCore Write 0x1322 1 0
    Execute Command     emulation RunFor "0.001"
    Command Should Give Number  switchCore GetRegister 0x172e  0
    # The 8051's internal RAM is not affected either
    Command Should Give Number  cpu ReadIram 0x70  0x12
    Command Should Give Number  cpu PeekCode 0x4000  0x33

Should Boot Again After A Reset
    Create Firmware Switch  V1.6.0.17
    Create Terminal Tester  sysbus.uart  timeout=8
    Start Emulation
    Wait For Line On Uart  sal_igmp_restore()...OK
    Execute Command     machine Reset
    Wait For Line On Uart  RunTime Kernel Starting
    Wait For Line On Uart  sal_igmp_restore()...OK
    Settings Should Be Stored
