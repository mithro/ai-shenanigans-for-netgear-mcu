*** Settings ***
Documentation           Checks the BCM53128 model and its ROM stand-in with small programs instead of Netgear's firmware.
Library                 ${CURDIR}/gs108e_program.py
Library                 OperatingSystem
Library                 Process

*** Variables ***
${ROOT}                 ${CURDIR}/..
${V3}                   ${ROOT}/firmware/GS108Ev3/GS108Ev3_V2.06.24EN/GS108Ev3_V2.06.24EN.bin
${A}                    02:00:00:00:00:0a
${B}                    02:00:00:00:00:0b
${BROADCAST}            ff:ff:ff:ff:ff:ff

*** Keywords ***
Load Program
    [Arguments]         ${name}
    ${flash}=           Allocate Temporary File
    Write Rom Program   ${flash}  ${name}
    Execute Command     $flash=@${flash}
    Execute Command     include @${ROOT}/renode/gs108e.resc
    Create Log Tester   0

Run For
    [Arguments]         ${seconds}
    Execute Command     emulation RunFor "${seconds}"

Run Program
    [Arguments]         ${name}
    Load Program        ${name}
    Run For             0.01

Command Should Give Number
    [Arguments]         ${command}  ${expected}
    ${value}=           Execute Command  ${command}
    Should Be Equal As Integers  ${value.strip()}  ${expected}

Results Should Be
    [Arguments]         @{expected}
    ${count}=           Get Length  ${expected}
    Command Should Give Number  cpu ReadIram 0x31  ${count}
    FOR  ${i}  ${value}  IN ENUMERATE  @{expected}
        ${address}=     Evaluate  0x100 + ${i}
        Command Should Give Number  xdata ReadByte ${address}  ${value}
    END

Halted Should Be
    [Arguments]         ${expected}
    ${halted}=          Execute Command  cpu IsHalted
    Should Be Equal     ${halted.strip()}  ${expected}

Should Have Stopped At
    [Documentation]     The entry must not have returned: the program counts its steps in XDATA 10.
    [Arguments]         ${entry}  ${steps}=0
    Halted Should Be    True
    ${state}=           Execute Command  cpu DumpState
    Should Contain      ${state}  pc=ff${entry}
    Command Should Give Number  xdata ReadByte 0x10  ${steps}

Continue After Stop
    Execute Command     cpu IsHalted false
    Run For             0.01

Send From
    [Arguments]         ${port}  ${frame}
    Send Frame          ${frame}  testerId=${port}

Should Arrive At
    [Arguments]         ${port}  ${frame}
    ${packet}=          Wait For Outgoing Packet  1  testerId=${port}
    Should Be Equal     ${packet}[Bytes]  ${{ bytes.fromhex($frame) }}

Nothing Should Arrive At
    [Arguments]         ${port}
    Run Keyword And Expect Error  *  Wait For Outgoing Packet  0.1  testerId=${port}

*** Test Cases ***
Should Stop At Once And Keep The Arguments
    # Operation 2 is not known.  A second set of arguments with operation 0 lies behind the first:
    # an entry that ran twice would find it and seem to succeed.
    Run Program         unknown operation
    Should Have Stopped At  cf3c
    Command Should Give Number  cpu ReadIram 0x22  0x10
    Command Should Give Number  cpu ReadIram 0x23  0
    Wait For Log Entry  ROM entry cf3c: operation 2 not known  timeout=0
    Should Not Be In Log  ROM entry cf3c: operation 2 not known  timeout=0
    Continue After Stop
    Should Have Stopped At  cf3c
    Wait For Log Entry  ROM entry cf3c: operation 2 not known  timeout=0

Should Log Every New Stop
    Run Program         two stops
    Should Have Stopped At  7a46
    Wait For Log Entry  ROM entry 7a46  timeout=0
    Execute Command     cpu SkipUnknownRom true
    Continue After Stop
    Should Have Stopped At  fca5  steps=1
    Wait For Log Entry  ROM entry fca5 has no stand-in  timeout=0

Should Stop At A Bad Pointer
    Run Program         bad pointer
    Should Have Stopped At  f8a3
    # The rest of the batch, about 1500 instructions, must not run: interrupts could be taken in it
    ${executed}=        Execute Command  cpu ExecutedInstructions
    Should Be True      ${executed.strip()} < 100
    Wait For Log Entry  generic pointer of type 02  timeout=0

Should Stop With A Damaged Stack
    Run Program         bad stack
    Should Have Stopped At  fca5
    Wait For Log Entry  ROM entry fca5 has no stand-in  timeout=0

Should Stop At A Receive Buffer That Does Not Fit
    Run Program         bad buffer
    Should Have Stopped At  e378
    Wait For Log Entry  no room for a frame  timeout=0

Should Ignore PHY Registers That Do Not Exist
    Run Program         bad PHY port
    Results Should Be   0xff  0xff
    Wait For Log Entry  Ignored read of PHY 255  timeout=0

Should Ignore PHY Register Numbers Out Of Range
    Run Program         bad PHY register
    Results Should Be   0xff  0xff
    Wait For Log Entry  Ignored write of PHY 0 register ffff  timeout=0
    Halted Should Be    False

Should Drop A Frame That Renode Cannot Send
    Load Program        bad frame
    Create Network Interface Tester  sysbus.port1
    Run For             0.01
    Results Should Be   0
    Wait For Log Entry  Could not send a frame of 60 bytes  timeout=0

Should Stop Without A Firmware Image
    Run Program         no image
    Halted Should Be    True
    Wait For Log Entry  No GS108E firmware image in the flash  timeout=0

Should Run Again When Reset After A Stop
    ${flash}=           Allocate Temporary File
    ${r}=               Run Process  python3  ${ROOT}/tools/mkflash_gs108e.py  ${V3}  ${flash}
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    Execute Command     $flash=@${flash}
    Execute Command     include @${ROOT}/renode/gs108e.resc
    Create Terminal Tester  sysbus.uart  timeout=6
    Command Should Give Number  cpu ClockKhz  125000
    Run For             0.1
    Halted Should Be    True
    ${clock}=           Execute Command  cpu ClockKhz
    Should Not Be Equal As Integers  ${clock.strip()}  125000
    Execute Command     machine Reset
    Halted Should Be    False
    Command Should Give Number  cpu ClockKhz  125000
    Execute Command     cpu SkipUnknownRom true
    Start Emulation
    Wait For Line On Uart  GS108Ev3 Firmware

Should Stay Halted When Reset If The User Halted It
    Run Program         phy
    Execute Command     cpu IsHalted true
    Execute Command     machine Reset
    Halted Should Be    True

Should Read Back PHY Registers
    Run Program         phy
    Results Should Be   0x12  0x34  0  0

Should Map Ports One To One
    # An assumption of the model.  Port 8 is refused and leaves the result alone.
    Run Program         port map
    Results Should Be   0  0  0  5  0  7  0xfc  7

Should Map Port Bitmaps One To One
    Run Program         more port maps
    Results Should Be   0x21  0x42  0  0  6

Should Change And Test Port Bitmaps
    Run Program         bitmaps
    Results Should Be   0  0  0x21  1  1  0  0x20  0x23  0x23  0x03

Should Read The Chip Revision From The Switch Register
    Run Program         revision
    Results Should Be   0

Should Read Another Chip Revision
    Load Program        revision
    Execute Command     sysbus WriteByte 0x03000240 0x15
    Run For             0.01
    Results Should Be   0x15

Should Add And Remove A Timer
    # The second removal finds nothing
    Run Program         timer
    Results Should Be   1  1  0
    ${tasks}=           Execute Command  cpu RomTasks
    Should Not Contain  ${tasks}  timer

Should Send A Packet And Call Back
    Load Program        send
    ${port}=            Create Network Interface Tester  sysbus.port1
    Run For             0.01
    Results Should Be   0  0x63  0
    ${frame}=           Sent Frame
    Should Arrive At    ${port}  ${frame}

Should Send Only To The Ports In The Packet
    # The frame is a broadcast, which would go to every port without the bitmap
    Load Program        send to port 3
    ${port2}=           Create Network Interface Tester  sysbus.port2
    ${port3}=           Create Network Interface Tester  sysbus.port3
    Run For             0.01
    Results Should Be   0
    ${frame}=           Sent Frame
    Should Arrive At    ${port3}  ${frame}
    # Waiting for nothing needs a running emulation
    Start Emulation
    Nothing Should Arrive At  ${port2}

Should Pass Packets To The Handlers In Order
    # Higher number first is an assumption of the model
    Load Program        receive
    ${port}=            Create Network Interface Tester  sysbus.port4
    Run For             0.01
    ${frame}=           Frame To  ${BROADCAST}  ${A}
    Send From           ${port}  ${frame}
    Run For             0.01
    Results Should Be   2  1
    # Receive port in the packet structure at 2000
    Command Should Give Number  xdata ReadByte 0x200b  0
    Command Should Give Number  xdata ReadByte 0x200c  3

Should Stop At The Handler That Uses A Packet
    Load Program        receive and use
    ${port}=            Create Network Interface Tester  sysbus.port4
    Run For             0.01
    ${frame}=           Frame To  ${BROADCAST}  ${A}
    Send From           ${port}  ${frame}
    Run For             0.01
    Results Should Be   3

Should Report The Link Of Each Port
    Load Program        links
    Create Network Interface Tester  sysbus.port4
    Run For             0.01
    Results Should Be   0  1  0  0

Should Store The VLAN Table
    Run Program         VLAN table
    Results Should Be   0  0  0  0  0  0  0x12  0x34

Should Not Call A Removed Receive Handler
    Load Program        receive after removal
    ${port}=            Create Network Interface Tester  sysbus.port4
    Run For             0.01
    ${frame}=           Frame To  ${BROADCAST}  ${A}
    Send From           ${port}  ${frame}
    Run For             0.01
    Results Should Be   1

Should Learn Addresses
    Load Program        phy
    ${one}=             Create Network Interface Tester  sysbus.port1
    ${two}=             Create Network Interface Tester  sysbus.port2
    ${three}=           Create Network Interface Tester  sysbus.port3
    Start Emulation
    ${frame}=           Frame To  ${B}  ${A}
    Send From           ${one}  ${frame}
    Should Arrive At    ${two}  ${frame}
    Should Arrive At    ${three}  ${frame}
    Nothing Should Arrive At  ${one}
    ${frame}=           Frame To  ${A}  ${B}
    Send From           ${two}  ${frame}
    Should Arrive At    ${one}  ${frame}
    Nothing Should Arrive At  ${three}

Should Use Addresses Written By Firmware
    Run Program         address
    ${one}=             Create Network Interface Tester  sysbus.port1
    ${two}=             Create Network Interface Tester  sysbus.port2
    ${three}=           Create Network Interface Tester  sysbus.port3
    Start Emulation
    ${frame}=           Frame To  02:00:00:00:00:55  ${A}
    Send From           ${one}  ${frame}
    Should Arrive At    ${three}  ${frame}
    Nothing Should Arrive At  ${two}

Should Take And Finish Interrupt 11
    Run Program         interrupt on
    Results Should Be
    Execute Command     cpu RaiseInterrupt11
    Run For             0.0001
    Results Should Be   0x5b
    ${before}=          Execute Command  xdata ReadByte 0x10
    Run For             0.00002
    ${after}=           Execute Command  xdata ReadByte 0x10
    Should Not Be Equal  ${before}  ${after}
    # The second one is only taken if RETI ended the first
    Execute Command     cpu RaiseInterrupt11
    Run For             0.0001
    Results Should Be   0x5b  0x5b

Should Not Take Interrupt 11 When Disabled
    Run Program         interrupt off
    Execute Command     cpu RaiseInterrupt11
    Run For             0.01
    Results Should Be
