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

Set Up Two VLANs
    # hiddenMem has one digit for each port: 1 = untagged, 2 = tagged, 3 = not a member.
    # Port 1 is in VLAN 10, port 2 in VLAN 20, port 3 carries both with tags, port 5 stays in VLAN 1.
    Submit              /8021qCf.cgi  status=Enable  status=Enable ADD_VLANID=10 vlanNum=1 ACTION=Add
    ...                 status=Enable ADD_VLANID=20 vlanNum=2 ACTION=Add
    Submit              /8021qMembe.cgi  VLAN_ID=10 hiddenMem=33333  VLAN_ID=10 hiddenMem=13233
    Submit              /8021qMembe.cgi  VLAN_ID=20 hiddenMem=33333  VLAN_ID=20 hiddenMem=31233
    Submit              /portPVID.cgi  port0=checked pvid=10
    Submit              /portPVID.cgi  port1=checked pvid=20
    Submit              /8021qMembe.cgi  VLAN_ID=1 hiddenMem=33111

Check Two VLANs
    # Untagged frames join the VLAN of their port, and leave with a tag where the VLAN is tagged
    Frame Should Reach  1  broadcast  3:10/0
    Frame Should Reach  2  broadcast  3:20/0
    # The tag selects the VLAN, and is removed where the VLAN is untagged
    Frame Should Reach  3  broadcast  1  vlan=10
    Frame Should Reach  3  broadcast  2  vlan=20
    Frame Should Reach  3  1  1  vlan=10/5
    # Unknown VLANs, and VLANs that the port is not in, are dropped at the entrance
    Frame Should Reach  3  broadcast  vlan=30
    Frame Should Reach  1  broadcast  vlan=20
    # Untagged frames of port 3 are in VLAN 1, which ports 1 and 2 have left
    Frame Should Reach  3  broadcast

Counters Should Be
    [Arguments]         ${port}  ${received}  ${sent}
    # The firmware sends LLDP frames of about 200 bytes on all ports now and then
    ${counters}=        Read Statistics  ${SWITCH_IP}  ${MAC}  ${port}
    Should Be True      $counters[0] == ${received} and 0 <= $counters[1] - (${sent}) < 800 and $counters[2] == 0
    ...                 port ${port}: ${counters}, not ${{[${received}, ${sent}, 0]}}

Check Counters
    # Port 1 receives 1000 and 1200 bytes and sends 900, each with 4 bytes of checksum
    ${one}=             Read Statistics  ${SWITCH_IP}  ${MAC}  1
    ${two}=             Read Statistics  ${SWITCH_IP}  ${MAC}  2
    Frame Should Reach  1  broadcast  2  3  size=1000
    Frame Should Reach  2  1  1  size=900
    Frame Should Reach  1  2  2  size=1200
    Counters Should Be  1  ${one}[0] + 2208  ${one}[1] + 904
    Counters Should Be  2  ${two}[0] + 904  ${two}[1] + 2208
    # The button "Clear Counters"
    Submit              /portStatistics.cgi  clearCounters=1
    Counters Should Be  1  0  0
    Counters Should Be  2  0  0
    Frame Should Reach  2  broadcast  1  3  size=1000
    Counters Should Be  1  0  1004
    Counters Should Be  2  1004  0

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

Should Separate Port-Based VLANs
    Boot And Log In
    Submit              /portBasedBasic.cgi  status=Enable  status=Enable port0=1 port1=1 port2=2 port3=2 port4=all
    Frame Should Reach  1  broadcast  2
    Frame Should Reach  3  broadcast
    Frame Should Reach  2  1  1
    # Knowing the address does not help across VLANs
    Frame Should Reach  3  1

Should Separate Port-Based VLANs On V1.4.0.2
    Boot And Log In     V1.4.0.2
    Submit              /portBasedBasic.cgi  status=Enable  status=Enable port0=1 port1=1 port2=2 port3=2 port4=all
    Frame Should Reach  1  broadcast  2
    Frame Should Reach  3  broadcast

Should Follow 802.1Q VLANs
    Boot And Log In
    Set Up Two VLANs
    Check Two VLANs
    # The management web pages still work through VLAN 1 on port 5
    ${page}=            Get Web Page  ${SWITCH_IP}  ${MAC}  /8021qCf.cgi
    Should Contain      ${page}  value="20"

Should Follow 802.1Q VLANs On V1.4.0.2
    Boot And Log In     V1.4.0.2
    Set Up Two VLANs
    Check Two VLANs

Should Learn Addresses For Each VLAN
    Boot And Log In
    Set Up Two VLANs
    # Address 9 is behind port 1 in VLAN 10 and behind port 2 in VLAN 20
    Frame Should Reach  1  broadcast  3:10/0  source=9
    Frame Should Reach  2  broadcast  3:20/0  source=9
    Frame Should Reach  3  9  1  vlan=10
    Frame Should Reach  3  9  2  vlan=20

Should Count Traffic
    Boot And Log In
    Check Counters

Should Count Traffic On V1.4.0.2
    Boot And Log In     V1.4.0.2
    Check Counters
