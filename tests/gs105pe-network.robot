*** Settings ***
Documentation           Talks to the original firmware over a switch port.  All replies are made by the firmware.
Library                 ${CURDIR}/network_peer.py
Library                 OperatingSystem
Library                 Process

*** Variables ***
${ROOT}                 ${CURDIR}/..
${FW}                   ${ROOT}/firmware/GS105PE
${LOADER}               ${FW}/GS105PE_V1.5.0.4/GS105PE_loader_V1.4.0.5.bin
${LATEST}               V1.6.0.17
${MAC}                  02:00:00:12:34:56
${PEER_IP}              192.168.77.1
${SWITCH_IP}            192.168.77.50

*** Keywords ***
Boot Firmware
    [Arguments]         ${version}  ${port}=1
    ${flash}=           Allocate Temporary File
    ${r}=               Run Process  python3  ${ROOT}/tools/mkflash.py  --mac  ${MAC}  ${LOADER}  ${FW}/GS105PE_${version}/GS105PE_${version}.bin  ${flash}
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    Execute Command     $flash=@${flash}
    Execute Command     include @${ROOT}/renode/gs105pe.resc
    Connect Peer        sysbus.port${port}  ${PEER_IP}
    Start Emulation

Boot Firmware With DHCP
    [Arguments]         ${version}  ${port}=1
    Boot Firmware       ${version}  ${port}
    ${client}=          Serve Address  ${SWITCH_IP}
    Should Be Equal     ${client}  ${MAC}

Resolve Switch
    ${found}=           Resolve Address  ${SWITCH_IP}
    Should Be Equal     ${found}  ${MAC}

Check Discovery
    [Arguments]         ${version}
    ${switch}=          Discover Switch
    Should Be Equal     ${switch}[model]  GS105PE
    Should Be Equal     ${switch}[mac]  ${MAC}
    Should Be Equal     ${switch}[ip]  ${SWITCH_IP}
    Should Be Equal     ${switch}[netmask]  255.255.255.0
    Should Be Equal     ${switch}[firmware]  ${version}

Check Login Page
    ${page}=            Get Web Page  ${SWITCH_IP}  ${MAC}  /login.cgi
    Should Start With   ${page}  HTTP/1.1 200 OK
    Should Match Regexp  ${page}  (?i)<title>netgear
    Should Contain      ${page}  type="password"
    Should Contain      ${page}  </html>

Check All Services
    [Arguments]         ${version}
    Boot Firmware With DHCP  ${version}
    Resolve Switch
    Ping                ${SWITCH_IP}  ${MAC}
    Check Discovery     ${version}
    Check Login Page

*** Test Cases ***
Should See Link On The Connected Port
    # The firmware sends LLDP on ports that have a link and names the port in the frame
    Boot Firmware       ${LATEST}  port=3
    ${description}=     Wait For Port Description
    Should Be Equal     ${description}  Device Port 3

Should Get An Address By DHCP
    Boot Firmware With DHCP  ${LATEST}
    Resolve Switch

Should Not Answer ARP For Another Address
    Boot Firmware With DHCP  ${LATEST}
    Resolve Switch
    Run Keyword And Expect Error  *no ARP reply*  Resolve Address  192.168.77.51  tries=2

Should Answer Ping
    Boot Firmware With DHCP  ${LATEST}  port=5
    Resolve Switch
    FOR  ${i}  IN RANGE  50
        Ping            ${SWITCH_IP}  ${MAC}
    END

Should Answer NSDP Discovery
    Boot Firmware With DHCP  ${LATEST}
    Resolve Switch
    Check Discovery     ${LATEST}

Should Serve The Login Page
    Boot Firmware With DHCP  ${LATEST}
    Resolve Switch
    ${page}=            Get Web Page  ${SWITCH_IP}  ${MAC}
    Should Contain      ${page}  Redirect to Login
    Check Login Page

Should Run All Services On V1.4.0.2
    Check All Services  V1.4.0.2

Should Run All Services On V1.4.0.6
    Check All Services  V1.4.0.6

Should Run All Services On V1.4.0.9
    Check All Services  V1.4.0.9

Should Run All Services On V1.5.0.4
    Check All Services  V1.5.0.4

Should Run All Services On V1.5.0.5
    Check All Services  V1.5.0.5

Should Run All Services On V1.6.0.3
    Check All Services  V1.6.0.3

Should Run All Services On V1.6.0.4
    Check All Services  V1.6.0.4

Should Run All Services On V1.6.0.6
    Check All Services  V1.6.0.6

Should Run All Services On V1.6.0.10
    Check All Services  V1.6.0.10
