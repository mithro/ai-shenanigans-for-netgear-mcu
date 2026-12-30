*** Settings ***
Documentation           Runs the original firmware with a stand-in for the BCM53128's mask ROM.
...                     All serial output and all replies on the network are made by the firmware.
Library                 ${CURDIR}/network_peer.py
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

Boot Firmware
    [Documentation]     Skips the ROM entries whose effect is not known; the CPU stops at the first one otherwise.
    [Arguments]         ${image}  ${port}=1
    Create Switch       ${image}
    Execute Command     cpu SkipUnknownRom true
    Create Terminal Tester  sysbus.uart  timeout=6
    Connect Peer        sysbus.port${port}  ${PEER_IP}
    Start Emulation

Boot Firmware With DHCP
    [Arguments]         ${image}  ${port}=1
    Boot Firmware       ${image}  ${port}
    ${client}=          Serve Address  ${SWITCH_IP}  timeout=20
    Should Be Equal     ${client}  ${MAC}
    ${found}=           Resolve Address  ${SWITCH_IP}
    Should Be Equal     ${found}  ${MAC}

*** Test Cases ***
Should Stop At A ROM Entry Of Unknown Effect
    Create Switch       ${V3}
    Create Log Tester   1
    Start Emulation
    Wait For Log Entry  ROM entry 7a46

V3 Should Print Its Banner
    Boot Firmware       ${V3}
    Wait For Line On Uart  GS108Ev3 Firmware
    Wait For Line On Uart  Version: 2.06.24.00

V3 Should Talk To The Network
    Boot Firmware With DHCP  ${V3}
    Ping                ${SWITCH_IP}  ${MAC}
    ${switch}=          Discover Switch
    Log                 ${switch}
    ${page}=            Get Web Page  ${SWITCH_IP}  ${MAC}
    Log                 ${page}
