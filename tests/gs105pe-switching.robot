*** Settings ***
Documentation           Sets up switching features through the original firmware, then sends frames between
...                     hosts on the ports and checks who receives them.  The managing host is on port 5.
Resource                ${CURDIR}/gs105pe_firmware.resource
Library                 ${CURDIR}/switching_hosts.py

*** Variables ***
${PASSWORD}             password

*** Keywords ***
Boot And Log In
    [Arguments]         ${version}=${LATEST}
    Boot Firmware With DHCP  ${version}  port=5
    Connect Hosts       1  2  3
    Resolve Switch
    Log In              ${SWITCH_IP}  ${MAC}  ${PASSWORD}

Submit
    [Arguments]         ${page}  @{steps}
    ${answer}=          Configure  ${SWITCH_IP}  ${MAC}  ${page}  @{steps}
    RETURN              ${answer}

Check Learning
    # Nobody has heard of host 2, so its frame is flooded
    Frame Should Reach  1  2  2  3
    Frame Should Reach  1  broadcast  2  3
    # Host 2 answers, and from then on host 3 is left alone
    Frame Should Reach  2  1  1
    Frame Should Reach  1  2  2
    Frame Should Reach  3  2  2

*** Test Cases ***
Should Learn Addresses
    Boot And Log In
    Check Learning
    # Host 2 moves to port 3
    Frame Should Reach  3  broadcast  1  2  source=2
    Frame Should Reach  1  2  3

Should Learn Addresses On V1.4.0.2
    Boot And Log In     V1.4.0.2
    Check Learning

Should Forget Silent Addresses
    # The firmware sets the ageing time: 7 steps of about 52 seconds
    Boot And Log In
    Frame Should Reach  2  broadcast  1  3
    Execute Command     sysbus.switchCore SkipAgeingTime 200
    Frame Should Reach  1  2  2
    Execute Command     sysbus.switchCore SkipAgeingTime 200
    Frame Should Reach  1  2  2  3
