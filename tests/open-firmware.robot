*** Settings ***
Documentation           Builds the open firmware and talks to it over the serial console and a switch port.
Suite Setup             Build Open Firmware
Suite Teardown          Remove Build
Library                 ${CURDIR}/open_firmware_peer.py
Resource                ${CURDIR}/open_firmware.resource

*** Variables ***
${NAME}                 gs105pe-open
${MAC}                  02:00:00:12:34:56
${SWITCH_IP}            192.168.0.239
${PEER_IP}              192.168.0.1
# Everything net_init() and net_poll() write.  Spanning tree must include port 7.
@{NETWORK_WRITES}       08a[2-6] = 009f  08a9 = 001f  0890 = 009f  0891 = 001f  0892 = 009f  0a00 = c3ff
...                     1219 = 0080  121a = 00ba  1322 = 0020  1322 = 0000  1a0c = 0001  1a0d = 0001  1a0f = 0000
...                     1a44 = 00fe  1a45 = 0003  1a46 = 00ff  1a47 = 0002  1a48 = 0004  1a1[56] = 000[13]  1a17 = 0000  1a5c = 0001

*** Keywords ***
Boot Open Firmware
    [Arguments]         ${port}=1
    Load Program        ${NAME}  --mac  ${MAC}
    Connect Peer        sysbus.port${port}  ${PEER_IP}
    Execute Command     include @${CURDIR}/nic_access.py
    Start Emulation
    Wait For Line On Uart  GS105PE open firmware, build [0-9a-f]{8}$  treatAsRegex=true

Wait For Prompt
    Wait For Prompt On Uart  >

Type Command
    [Arguments]         ${text}
    Write To Uart       ${text}
    Write Char On Uart  ${{chr(13)}}

*** Test Cases ***
Should Write Only Expected SFRs
    # Also the interrupt enable register and the packet DMA
    SFR Writes Should Be Only  ${BUILD}/${NAME}  @{COMMON_SFRS}  a8  b3  b4  b5  b6  b7

Should Show Address And Links
    Boot Open Firmware  port=3
    Wait For Line On Uart  MAC ${MAC}, IP ${SWITCH_IP}
    Wait For Line On Uart  Port 1: down
    Wait For Line On Uart  Port 2: down
    Wait For Line On Uart  Port 3: up, 1000 Mbit/s, full duplex
    Wait For Line On Uart  Port 4: down
    Wait For Line On Uart  Port 5: down
    Wait For Prompt
    Wait For Log Entry  Flash command 0b  keep=true  timeout=0
    Chip Access Should Be Safe  @{NETWORK_WRITES}

Should Use Its Own Address When The Flash Has None
    Load Program        ${NAME}
    Start Emulation
    Wait For Line On Uart  MAC 02:00:00:10:50:ee

Should Keep Other Bits Of Shared Registers
    Load Program        ${NAME}
    Execute Command     switchCore SetRegister 0x0a00 0x1400
    Execute Command     switchCore SetRegister 0x1322 0x0100
    Start Emulation
    Wait For Prompt
    ${state}=           Execute Command  switchCore GetRegister 0x0a00
    Should Be Equal As Integers  ${state.strip()}  0xd7ff
    ${reset}=           Execute Command  switchCore GetRegister 0x1322
    Should Be Equal As Integers  ${reset.strip()}  0x0100

Should Notice A New Link
    Boot Open Firmware  port=1
    Wait For Prompt
    Execute Command     pause
    Create Network Interface Tester  sysbus.port4
    Start Emulation
    Wait For Line On Uart  Port 4: up

Should Run Console Commands
    Boot Open Firmware
    Wait For Prompt
    Type Command        r 1336
    Wait For Line On Uart  1336 = 0041
    Type Command        w 13a5 beef
    Wait For Line On Uart  13a5 = beef
    Type Command        l
    Wait For Line On Uart  Port 1: up
    Type Command        w 13a5
    Wait For Line On Uart  No value
    Type Command        s
    Wait For Line On Uart  timeouts 0
    # Only 19 characters fit
    Type Command        nonsense that is longer than the line buffer
    Wait For Line On Uart  > nonsense that is lo$  treatAsRegex=true
    Wait For Line On Uart  l: links

Should Keep Time
    Boot Open Firmware
    Wait For Prompt
    Execute Command     pause
    Execute Command     emulation RunFor "5"
    Start Emulation
    Type Command        s
    ${line}=            Wait For Line On Uart  Up (\\d+) s  treatAsRegex=true
    ${difference}=      Evaluate  ${line.Timestamp} / 1000 - ${line.Groups[0]}
    Should Be True      -0.1 < ${difference} < 1.1  the clock is wrong by ${difference} s

Should Answer ARP
    Boot Open Firmware
    ${found}=           Resolve Address  ${SWITCH_IP}
    Should Be Equal     ${found}  ${MAC}

Should Answer Ping
    # Enough data to go round both rings several times
    Boot Open Firmware  port=5
    Resolve Address     ${SWITCH_IP}
    Ping                ${SWITCH_IP}  ${MAC}
    FOR  ${size}  IN  0  1  7  8  17  18  19  1471  1472
        Ping With Size  ${SWITCH_IP}  ${MAC}  ${size}
    END
    FOR  ${i}  IN RANGE  40
        Ping With Size  ${SWITCH_IP}  ${MAC}  ${{${i} * 37}}
    END
    Ping With IP Options  ${SWITCH_IP}  ${MAC}
    Chip Access Should Be Safe  @{NETWORK_WRITES}

Should Handle A Frame Whose Header Is In The Last Slot
    # The model would accept a start behind the end of the ring.  The related RTL837x does not,
    # so look at the addresses that the firmware uses.
    Boot Open Firmware
    Execute Command     pause
    ${address}=         Find SFR Write  ${BUILD}/${NAME}  b7
    Execute Command     dma_watch ${address}
    Start Emulation
    Fill Ring Up To Last Slot
    Ping                ${SWITCH_IP}  ${MAC}
    ${report}=          Execute Command  dma_report
    Should Contain      ${report}  headers in the last slot 1, starts outside the ring 0

Should Ignore Bad Frames
    Boot Open Firmware
    Ignores Bad Frames  ${SWITCH_IP}  ${MAC}

Should Ignore Damaged Frames
    Boot Open Firmware
    Wait For Prompt
    ${count}=           Ignores Damaged Frames  ${SWITCH_IP}  ${MAC}
    Type Command        s
    Wait For Line On Uart  received ${count}, sent 1, timeouts 0
    Ping                ${SWITCH_IP}  ${MAC}

Should Forward Between Ports
    Boot Open Firmware  port=2
    Resolve Address     ${SWITCH_IP}
    Should Forward Broadcast To  sysbus.port4
