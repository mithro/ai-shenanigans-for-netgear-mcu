*** Settings ***
Documentation           Runs the original firmware with a stand-in for the BCM53128's mask ROM.
...                     All serial output and all replies on the network are made by the firmware.
Library                 ${CURDIR}/network_peer.py
Library                 ${CURDIR}/odd_frames.py
Library                 OperatingSystem
Library                 Process
Library                 String

*** Variables ***
${ROOT}                 ${CURDIR}/..
${V2}                   ${ROOT}/firmware/GS108Ev2/GS108EV2_V1.00.12/GS108EV2_V1.00.12.bin
${V3}                   ${ROOT}/firmware/GS108Ev3/GS108Ev3_V2.06.24EN/GS108Ev3_V2.06.24EN.bin
${MAC}                  02:00:00:12:34:56
${PEER_IP}              192.168.77.1
${SWITCH_IP}            192.168.77.50

*** Keywords ***
Create Switch
    [Arguments]         ${image}
    ${flash}=           Allocate Temporary File
    ${r}=               Run Process  python3  ${ROOT}/tools/mkflash_gs108e.py  --mac  ${MAC}  ${image}  ${flash}
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    Execute Command     $flash=@${flash}
    Execute Command     include @${ROOT}/renode/gs108e.resc

Flash Tool Should Refuse
    [Arguments]         ${message}  @{arguments}
    ${r}=               Run Process  python3  ${ROOT}/tools/mkflash_gs108e.py  @{arguments}
    Should Not Be Equal As Integers  ${r.rc}  0
    Should Contain      ${r.stderr}  ${message}
    Should Not Contain  ${r.stderr}  Traceback

Boot Firmware
    [Documentation]     Skips the ROM entries whose effect is not known; the CPU stops at the first one otherwise.
    [Arguments]         ${image}  ${port}=1
    Create Switch       ${image}
    Execute Command     cpu SkipUnknownRom true
    Create Terminal Tester  sysbus.uart  timeout=6
    Register Failing Uart String  Switch init failed!
    Connect Peer        sysbus.port${port}  ${PEER_IP}
    Start Emulation

Boot Firmware With DHCP
    [Arguments]         ${image}  ${port}=1
    Boot Firmware       ${image}  ${port}
    ${client}=          Serve Address  ${SWITCH_IP}  timeout=20
    Should Be Equal     ${client}  ${MAC}
    ${found}=           Resolve Address  ${SWITCH_IP}
    Should Be Equal     ${found}  ${MAC}

Timer Calls
    [Documentation]     How often the firmware's timer with this period, in ticks of 1 ms, has been called.
    [Arguments]         ${period}
    ${tasks}=           Execute Command  cpu RomTasks
    ${calls}=           Get Regexp Matches  ${tasks}  , (\\d+) calls every ${period} ticks  1
    Should Not Be Empty  ${calls}
    RETURN              ${calls}[0]

Check Timers
    [Documentation]     The timers run from the firmware's own tick counter, inside its main loop.
    Execute Command     pause
    Execute Command     emulation RunFor "3"
    ${fast}=            Timer Calls  500
    ${slow}=            Timer Calls  1000
    Execute Command     emulation RunFor "4"
    ${fast2}=           Timer Calls  500
    ${slow2}=           Timer Calls  1000
    ${difference}=      Evaluate  ${fast2} - ${fast}
    Should Be True      7 <= ${difference} <= 9
    ${difference}=      Evaluate  ${slow2} - ${slow}
    Should Be True      3 <= ${difference} <= 5

Check Network
    [Arguments]         ${image}  ${model}  ${version}  ${port}
    Boot Firmware With DHCP  ${image}  ${port}
    FOR  ${i}  IN RANGE  20
        Ping            ${SWITCH_IP}  ${MAC}
    END
    Run Keyword And Expect Error  *no ARP reply*  Resolve Address  192.168.77.51  tries=2
    ${switch}=          Discover Switch
    Should Be Equal     ${switch}[model]  ${model}
    Should Be Equal     ${switch}[mac]  ${MAC}
    Should Be Equal     ${switch}[ip]  ${SWITCH_IP}
    Should Be Equal     ${switch}[firmware]  ${version}

Check Switch Init Failure
    [Documentation]     Makes the ROM's switch setup return an error, by changing R7 where the firmware continues.
    [Arguments]         ${image}  ${return address}
    Create Switch       ${image}
    Execute Command     cpu SkipUnknownRom true
    Execute Command     cpu AddHook ${return address} "self.WriteIram(7, 0xff)"
    Create Terminal Tester  sysbus.uart  timeout=6
    Start Emulation
    Wait For Line On Uart  Switch init failed!

Check Odd Frames
    [Documentation]     Neither the firmware nor the model may stop because of them.
    [Arguments]         ${image}
    Boot Firmware With DHCP  ${image}
    ${other}=           Create Network Interface Tester  sysbus.port2
    Execute Command     pause
    ${refused}=         Send Odd Frames  ${other}  ${SWITCH_IP}  ${MAC}
    Should Be True      ${refused} < 30
    Execute Command     emulation RunFor "1"
    ${halted}=          Execute Command  cpu IsHalted
    Should Be Equal     ${halted.strip()}  False
    Start Emulation
    # Each failed try takes one of the odd frames that the switch has passed on to the peer
    Wait Until Keyword Succeeds  200x  0s  Ping  ${SWITCH_IP}  ${MAC}

Check Web Page
    ${page}=            Get Web Page  ${SWITCH_IP}  ${MAC}
    Should Start With   ${page}  HTTP/1.
    Should Contain      ${page}  <title>NETGEAR
    Should Contain      ${page}  </html>

*** Test Cases ***
Flash Tool Should Explain Bad Input
    ${out}=             Allocate Temporary File
    Flash Tool Should Refuse  README.md: not a GS108Ev2  ${ROOT}/README.md  ${out}
    Flash Tool Should Refuse  No such file  ${ROOT}/missing.bin  ${out}
    Flash Tool Should Refuse  is not a MAC address  --mac  zz:00:00:00:00:01  ${V3}  ${out}
    Flash Tool Should Refuse  is not a MAC address  --mac  02:00  ${V3}  ${out}
    # 11 characters, 22 bytes
    Flash Tool Should Refuse  22 bytes long, at most 20 fit  --serial  ${{ '\u00e9' * 11 }}  ${V3}  ${out}

Should Stop At A ROM Entry Of Unknown Effect
    Create Switch       ${V3}
    Create Log Tester   1
    Start Emulation
    Wait For Log Entry  ROM entry 7a46

V3 Should Print Its Banner
    Boot Firmware       ${V3}
    Wait For Line On Uart  GS108Ev3 Firmware
    Wait For Line On Uart  Version: 2.06.24.00

V2 Should Print Its Banner
    Boot Firmware       ${V2}
    Wait For Line On Uart  GS108Ev2 Firmware
    Wait For Line On Uart  Version: 1.00.12.00

V3 Should Run Its Main Loop
    Boot Firmware       ${V3}
    Create Log Tester   2
    Wait For Line On Uart  System IP
    # The last two instructions of main: LCALL background pass, SJMP back
    Execute Command     cpu AddHook 0x415d "self.InfoLog('main loop')"
    Wait For Log Entry  main loop
    Wait For Log Entry  main loop
    Execute Command     cpu RemoveHooksAt 0x415d
    Check Timers

V2 Should Run Its Main Loop
    Boot Firmware       ${V2}
    Wait For Line On Uart  System IP
    Check Timers
    ${trace}=           Execute Command  cpu RomTrace
    Should Contain      ${trace}  cab1 main loop: 1

V3 Should Talk To The Network
    Check Network       ${V3}  GS108Ev3  2.06.24  1
    Check Web Page

V2 Should Talk To The Network
    # This version has no web server
    Check Network       ${V2}  GS108Ev2  1.00.12  8

V3 Should Survive Odd Frames
    Check Odd Frames    ${V3}

V2 Should Survive Odd Frames
    Check Odd Frames    ${V2}

V3 Should Report A Failed Switch Setup
    Check Switch Init Failure  ${V3}  0x5bbb9

V2 Should Report A Failed Switch Setup
    Check Switch Init Failure  ${V2}  0x389a5

V3 Should Keep Its Settings
    Boot Firmware       ${V3}
    Wait For Line On Uart  Some of current saved settings are invalid
    Wait For Line On Uart  System IP
    Execute Command     pause
    Execute Command     emulation RunFor "3"
    Execute Command     machine Reset
    Execute Command     cpu SkipUnknownRom true
    Start Emulation
    Wait For Line On Uart  GS108Ev3 Firmware
    # Printed next only if the settings in the flash are valid
    ${line}=            Wait For Next Line On Uart
    ${line}=            Wait For Line On Uart  System IP|invalid  treatAsRegex=true
    Should Start With   ${line.Line}  System IP

V3 Should Take Interrupt 11
    # Its handler checks the status bit at FF12, then calls a ROM entry that has no stand-in
    Boot Firmware       ${V3}
    Create Log Tester   2
    Wait For Line On Uart  System IP
    Execute Command     cpu RaiseInterrupt11
    Wait For Log Entry  ROM entry fca5 has no stand-in; called from common:4cc4  keep=true
