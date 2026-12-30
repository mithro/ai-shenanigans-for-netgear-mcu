*** Settings ***
Documentation           Boots a published GS105PE firmware with the test host on one of its ports.
Library                 ${CURDIR}/network_peer.py
Library                 OperatingSystem
Library                 Process
Library                 String

*** Variables ***
${ROOT}                 ${CURDIR}/..
${FW}                   ${ROOT}/firmware/GS105PE
${LOADER}               ${FW}/GS105PE_V1.5.0.4/GS105PE_loader_V1.4.0.5.bin
${LATEST}               V1.6.0.17
${MAC}                  02:00:00:12:34:56
${PEER_IP}              192.168.77.1
${SWITCH_IP}            192.168.77.50

*** Keywords ***
Use Flash Size
    [Documentation]     The platform file describes the default of 2 MB.
    [Arguments]         ${size}
    ${platform}=        Get File  ${ROOT}/renode/gs105pe.repl
    ${platform}=        Replace String  ${platform}  size: 0x200000  size: ${size * 0x100000}  count=1
    ${file}=            Allocate Temporary File
    Create File         ${file}  ${platform}
    Execute Command     $platform=@${file}

Boot Firmware
    [Arguments]         ${version}  ${port}=1  ${size}=${2}
    ${flash}=           Allocate Temporary File
    ${r}=               Run Process  python3  ${ROOT}/tools/mkflash.py  --mac  ${MAC}  --size  ${size}  ${LOADER}  ${FW}/GS105PE_${version}/GS105PE_${version}.bin  ${flash}
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    Run Keyword If      ${size} != 2  Use Flash Size  ${size}
    Execute Command     $flash=@${flash}
    Execute Command     include @${ROOT}/renode/gs105pe.resc
    Connect Peer        sysbus.port${port}  ${PEER_IP}
    Start Emulation

Boot Firmware With DHCP
    [Arguments]         ${version}  ${port}=1  ${size}=${2}
    Boot Firmware       ${version}  ${port}  ${size}
    ${client}=          Serve Address  ${SWITCH_IP}
    Should Be Equal     ${client}  ${MAC}

Resolve Switch
    ${found}=           Resolve Address  ${SWITCH_IP}
    Should Be Equal     ${found}  ${MAC}
