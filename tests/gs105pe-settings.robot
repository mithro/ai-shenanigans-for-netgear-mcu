*** Settings ***
Documentation           Logs in, changes settings, restarts and updates the original firmware.
...                     Requests go over a switch port or the reset button; the firmware does the rest.
Resource                ${CURDIR}/gs105pe_firmware.resource

*** Variables ***
${STATIC_IP}            192.168.77.60
${PASSWORD}             password
# V1.6.0.17 asks for a digit, a lower and an upper case letter
${NEW_PASSWORD}         Example42

*** Keywords ***
Boot And Watch Serial Port
    [Arguments]         ${version}  ${size}=${2}
    Boot Firmware With DHCP  ${version}  size=${size}
    Create Terminal Tester  sysbus.uart  timeout=20
    Resolve Switch

Wait For Restart
    [Documentation]     The loader checks the runtime image and starts it, then the runtime restores its settings.
    Wait For Line On Uart  Chksum Correct!
    Wait For Line On Uart  RunTime Kernel Starting
    Wait For Line On Uart  sal_igmp_restore()...OK

Login Should Fail
    [Arguments]         ${ip}  ${password}
    Run Keyword And Expect Error  login refused*  Log In  ${ip}  ${MAC}  ${password}

Change Settings
    [Documentation]     Sets a name, a fixed address and a password.
    Log In              ${SWITCH_IP}  ${MAC}  ${PASSWORD}
    Submit Web Form     ${SWITCH_IP}  ${MAC}  /switch_info.cgi  switch_name=test-switch  dhcpMode=0
    ...                 ip_address=${STATIC_IP}  subnet_mask=255.255.255.0  gateway_address=${PEER_IP}  new_ip=${STATIC_IP}
    Resolve Address     ${STATIC_IP}
    Log In              ${STATIC_IP}  ${MAC}  ${PASSWORD}
    Submit Web Form     ${STATIC_IP}  ${MAC}  /user.cgi  oldPassword=${PASSWORD}  newPassword=${NEW_PASSWORD}  reNewPassword=${NEW_PASSWORD}
    Log In              ${STATIC_IP}  ${MAC}  ${NEW_PASSWORD}

Settings Should Be Changed
    Resolve Address     ${STATIC_IP}
    ${switch}=          Discover Switch
    Should Be Equal     ${switch}[name]  test-switch
    Should Be Equal     ${switch}[ip]  ${STATIC_IP}
    Login Should Fail   ${STATIC_IP}  ${PASSWORD}
    Log In              ${STATIC_IP}  ${MAC}  ${NEW_PASSWORD}

Settings Should Be Factory Defaults
    [Documentation]     DHCP is on again, the name is empty and the default password works.
    ${client}=          Serve Address  ${SWITCH_IP}  timeout=20
    Should Be Equal     ${client}  ${MAC}
    Resolve Switch
    ${switch}=          Discover Switch
    Should Be Equal     ${switch}[name]  ${EMPTY}
    Login Should Fail   ${SWITCH_IP}  ${NEW_PASSWORD}
    Log In              ${SWITCH_IP}  ${MAC}  ${PASSWORD}

Update Firmware
    [Documentation]     Starts loader mode, sends the update file by TFTP and waits for the new version.
    [Arguments]         ${from}  ${to}  ${by_nsdp}=${False}
    Boot And Watch Serial Port  ${from}
    IF  ${by_nsdp}
        # The Plus Utility's way: "firmware upgrade" is NSDP tag 0x0010
        Write Switch    ${MAC}  ${PASSWORD}  0x0010  01
    ELSE
        Log In          ${SWITCH_IP}  ${MAC}  ${PASSWORD}
        Submit Web Form  ${SWITCH_IP}  ${MAC}  /fwug.cgi
    END
    Wait For Line On Uart  Loader warm start
    Wait For Line On Uart  MAC:
    Resolve Switch
    TFTP Put            ${SWITCH_IP}  ${MAC}  ${FW}/GS105PE_${to}/GS105PE_${to}.bin
    Wait For Restart
    Serve Address       ${SWITCH_IP}  timeout=20
    Resolve Switch
    ${switch}=          Discover Switch
    Should Be Equal     ${switch}[firmware]  ${to}
    Log In              ${SWITCH_IP}  ${MAC}  ${PASSWORD}

*** Test Cases ***
Should Refuse A Wrong Password
    Boot And Watch Serial Port  ${LATEST}
    Login Should Fail   ${SWITCH_IP}  not-the-password
    ${page}=            Get Web Page  ${SWITCH_IP}  ${MAC}  /switch_info.cgi
    Should Not Contain  ${page}  switch_name
    Log In              ${SWITCH_IP}  ${MAC}  ${PASSWORD}
    ${page}=            Get Web Page  ${SWITCH_IP}  ${MAC}  /switch_info.cgi
    Should Contain      ${page}  switch_name

Should Keep Settings Over A Reboot
    Boot And Watch Serial Port  ${LATEST}
    Change Settings
    Submit Web Form     ${STATIC_IP}  ${MAC}  /device_reboot.cgi  CBox=on
    Wait For Restart
    Settings Should Be Changed

Should Keep Settings Over A Reboot On V1.4.0.2
    Boot And Watch Serial Port  V1.4.0.2
    Change Settings
    Submit Web Form     ${STATIC_IP}  ${MAC}  /device_reboot.cgi  CBox=on
    Wait For Restart
    Settings Should Be Changed

Should Keep Settings In A 1 MB Flash
    # The firmware uses 0x1ff000 whatever the size.  A 1 MB part sees that as 0xff000.
    Boot And Watch Serial Port  ${LATEST}  size=${1}
    Change Settings
    Submit Web Form     ${STATIC_IP}  ${MAC}  /device_reboot.cgi  CBox=on
    Wait For Restart
    Settings Should Be Changed
    ${stored}=          Execute Command  sysbus ReadWord 0x020FF000
    Should Be Equal As Integers  ${stored.strip()}  0x4E47

Should Restore Factory Defaults From The Web Page
    Boot And Watch Serial Port  ${LATEST}
    Change Settings
    Submit Web Form     ${STATIC_IP}  ${MAC}  /factory_default.cgi  CBox=on
    Wait For Restart
    Settings Should Be Factory Defaults

Should Restore Factory Defaults With The Reset Button
    Boot And Watch Serial Port  ${LATEST}
    Change Settings
    Execute Command     cpu ResetButton true
    Wait For Restart
    Execute Command     cpu ResetButton false
    Settings Should Be Factory Defaults

Should Update V1.5.0.5 To V1.6.0.17 By TFTP
    Update Firmware     V1.5.0.5  V1.6.0.17

Should Update V1.6.0.17 To V1.5.0.5 By TFTP
    Update Firmware     V1.6.0.17  V1.5.0.5

Should Update V1.4.0.2 To V1.6.0.17 By NSDP And TFTP
    Update Firmware     V1.4.0.2  V1.6.0.17  by_nsdp=${True}
