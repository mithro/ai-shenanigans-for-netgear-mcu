*** Settings ***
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

Boot Firmware
    [Arguments]         ${version}
    ${flash}=           Allocate Temporary File
    ${r}=               Run Process  python3  ${ROOT}/tools/mkflash.py  ${LOADER}  ${FW}/GS105PE_${version}/GS105PE_${version}.bin  ${flash}
    Should Be Equal As Integers  ${r.rc}  0  ${r.stderr}
    Create Switch       ${flash}
    Create Terminal Tester  sysbus.uart  timeout=6
    Start Emulation
    Wait For Line On Uart  Chksum Correct!
    Wait For Line On Uart  RunTime Kernel Starting
    Wait For Line On Uart  sal_vlan_config_restore()...OK
    Wait For Line On Uart  sal_igmp_restore()...OK

*** Test Cases ***
Should Execute 8051 Instructions Correctly
    ${flash}=           Allocate Temporary File
    Write Flash         ${flash}
    Create Switch       ${flash}
    Execute Command     emulation RunFor "0.001"
    ${length}=          Result Length
    ${bytes}=           Execute Command  sysbus ReadBytes 0x01000000 ${length}
    Check Results       ${bytes}

Should Boot V1.4.0.2
    Boot Firmware       V1.4.0.2

Should Boot V1.4.0.6
    Boot Firmware       V1.4.0.6

Should Boot V1.4.0.9
    Boot Firmware       V1.4.0.9

Should Boot V1.5.0.4
    Boot Firmware       V1.5.0.4

Should Boot V1.5.0.5
    Boot Firmware       V1.5.0.5

Should Boot V1.6.0.3
    Boot Firmware       V1.6.0.3

Should Boot V1.6.0.4
    Boot Firmware       V1.6.0.4

Should Boot V1.6.0.6
    Boot Firmware       V1.6.0.6

Should Boot V1.6.0.10
    Boot Firmware       V1.6.0.10

Should Boot V1.6.0.17
    Boot Firmware       V1.6.0.17
