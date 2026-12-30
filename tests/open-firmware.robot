*** Settings ***
Documentation           Builds the open firmware and talks to it over the serial console and a switch port.
Suite Setup             Build Open Firmware
Suite Teardown          Remove Build
Library                 ${CURDIR}/open_firmware_peer.py
Resource                ${CURDIR}/open_firmware.resource

*** Variables ***
${MAC}                  02:00:00:12:34:56
${SWITCH_IP}            192.168.0.239
${PEER_IP}              192.168.0.1

*** Keywords ***
Boot Open Firmware
    [Arguments]         ${port}=1
    Load Program        gs105pe-open  --mac  ${MAC}
    Connect Peer        sysbus.port${port}  ${PEER_IP}
    Start Emulation
    Wait For Line On Uart  GS105PE open firmware

Wait For Prompt
    Wait For Prompt On Uart  >

Type Command
    [Arguments]         ${text}
    Write To Uart       ${text}
    Write Char On Uart  ${{chr(13)}}

*** Test Cases ***
Should Show Address And Links
    Boot Open Firmware  port=3
    Wait For Line On Uart  MAC ${MAC}, IP ${SWITCH_IP}
    Wait For Line On Uart  Port 1: down
    Wait For Line On Uart  Port 2: down
    Wait For Line On Uart  Port 3: up, 1000 Mbit/s, full duplex
    Wait For Line On Uart  Port 4: down
    Wait For Line On Uart  Port 5: down
    Wait For Prompt
    Chip Access Should Be Safe

Should Use Its Own Address When The Flash Has None
    Load Program        gs105pe-open
    Start Emulation
    Wait For Line On Uart  MAC 02:00:00:10:50:ee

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
    Type Command        nonsense that is longer than the line buffer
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

Should Answer ARP Only For Its Own Address
    Boot Open Firmware
    ${found}=           Resolve Address  ${SWITCH_IP}
    Should Be Equal     ${found}  ${MAC}
    Run Keyword And Expect Error  *no ARP reply*  Resolve Address  192.168.0.240  tries=2

Should Answer Ping
    # Enough data to go round both rings several times
    Boot Open Firmware  port=5
    Resolve Address     ${SWITCH_IP}
    Ping                ${SWITCH_IP}  ${MAC}
    FOR  ${size}  IN  0  1  7  8  17  18  19  1471  1472
        Ping With Size  ${SWITCH_IP}  ${MAC}  ${size}
    END
    FOR  ${i}  IN RANGE  40
        ${size}=        Evaluate  ${i} * 37
        Ping With Size  ${SWITCH_IP}  ${MAC}  ${size}  ${i}
    END
    Chip Access Should Be Safe

Should Not Answer Ping For Others
    Boot Open Firmware
    Should Not Answer Ping  ${SWITCH_IP}  02:00:00:12:34:57
    Should Not Answer Ping  192.168.0.240  ${MAC}
    Ping                ${SWITCH_IP}  ${MAC}

Should Forward Between Ports
    Boot Open Firmware  port=2
    Resolve Address     ${SWITCH_IP}
    Should Forward Broadcast To  sysbus.port4
