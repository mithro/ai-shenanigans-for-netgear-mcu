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
    # The priority of a tag survives, also when VLAN 0 says to use the VLAN of the port
    Frame Should Reach  1  broadcast  3:10/5  vlan=10/5
    Frame Should Reach  1  broadcast  3:10/5  vlan=0/5
    # Unknown VLANs, and VLANs that the port is not in, are dropped at the entrance
    Frame Should Reach  3  broadcast  vlan=30
    Frame Should Reach  1  broadcast  vlan=20
    # Untagged frames of port 3 are in VLAN 1, which ports 1 and 2 have left
    Frame Should Reach  3  broadcast
    # Nothing was learned from a dropped frame: address 9 is still unknown in VLAN 20
    Frame Should Reach  1  broadcast  vlan=20  source=9
    Frame Should Reach  3  9  2  vlan=20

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
    # More than 16 bits
    Burst Should Be Limited  1  2  2  0  count=70
    Counters Should Be  1  ${one}[0] + 72208  ${one}[1] + 904
    Counters Should Be  2  ${two}[0] + 904  ${two}[1] + 72208
    # The button "Clear Counters"
    Submit              /portStatistics.cgi  clearCounters=1
    Counters Should Be  1  0  0
    Counters Should Be  2  0  0
    Frame Should Reach  2  broadcast  1  3  size=1000
    Counters Should Be  1  0  1004
    Counters Should Be  2  1004  0

Check Mirroring
    # Port 3 gets what port 1 sends and receives, and nothing else
    Frame Should Reach  1  2  2  3
    Frame Should Reach  2  1  1  3
    Frame Should Reach  3  2  2
    Frame Should Reach  2  3  3
    # nor does it get back what it sent itself
    Frame Should Reach  3  1  1

Port Becomes
    [Arguments]         ${port}  @{state}
    Wait Until Keyword Succeeds  10  0.2  Port Should Be  ${SWITCH_IP}  ${MAC}  ${port}  @{state}

Set Switch Register
    [Arguments]         ${register}  ${value}
    Execute Command     sysbus.switchCore SetRegister ${register} ${value}

Port Status Should Be
    [Arguments]         ${port}  ${expected}
    ${status}=          Execute Command  sysbus.switchCore GetRegister ${{0x1351 + int($port)}}
    Should Be Equal As Integers  ${status}  ${expected}

*** Test Cases ***
Should Learn Addresses
    Boot And Log In
    Check Learning
    # Host 2 moves to port 3
    Frame Should Reach  3  broadcast  1  2  source=2
    Frame Should Reach  1  2  3
    # A multicast address is no sender, so nothing is learned from it
    Frame Should Reach  1  broadcast  2  3  source=03:00:00:00:00:07
    Frame Should Reach  2  03:00:00:00:00:07  1  3

Should Learn Addresses On V1.4.0.2
    Boot And Log In     V1.4.0.2
    Check Learning

Should Forget Silent Addresses
    # The firmware sets the ageing time: 7 steps of about 52 seconds
    Boot And Log In
    Frame Should Reach  2  broadcast  1  3
    Execute Command     sysbus.switchCore SkipAgeingTime 200
    Frame Should Reach  1  2  2
    # Host 2 speaks, which starts its time again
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
    # With 802.1Q the firmware adds its own address to the table as static, on port 7.
    # Port 3 is untagged in VLAN 1 and pretends to have that address.
    ${before}=          L2 Entry  ${MAC}  1
    Should Be Equal     ${before}  ${{[0x3456, 0x0012, 0x0200, 0x2001, 0x7f00, 0x0020]}}
    Frame Should Reach  3  broadcast  source=${MAC}
    ${after}=           L2 Entry  ${MAC}  1
    Should Be Equal     ${after}  ${before}

Should Count Traffic
    Boot And Log In
    Check Counters

Should Count Traffic On V1.4.0.2
    Boot And Log In     V1.4.0.2
    Check Counters

Should Mirror A Port
    Boot And Log In
    Check Learning
    # On this page 0 means enable and 1 disable.  hiddenMem has a digit for each source port.
    Submit              /mirror.cgi  mirroring=0 select=3 hiddenMem=10000
    Check Mirroring
    Submit              /mirror.cgi  mirroring=1 select=3 hiddenMem=10000
    Frame Should Reach  1  2  2

Should Mirror Sent Frames With Their Tag
    Boot And Log In
    Connect Hosts       4
    Set Up Two VLANs
    Submit              /mirror.cgi  mirroring=0 select=4 hiddenMem=00100
    Frame Should Reach  1  broadcast  3:10/0  4:10/0

Should Forget Everything On A Chip Reset
    Boot And Log In
    Check Learning
    Frame Should Reach  2  1  1  size=1500
    Submit Web Form     ${SWITCH_IP}  ${MAC}  /device_reboot.cgi  CBox=on
    ${client}=          Serve Address  ${SWITCH_IP}
    Should Be Equal     ${client}  ${MAC}
    Resolve Switch
    Log In              ${SWITCH_IP}  ${MAC}  ${PASSWORD}
    # Host 2 has sent nothing since
    ${counters}=        Read Statistics  ${SWITCH_IP}  ${MAC}  2
    Should Be Equal As Integers  ${counters}[0]  0
    Frame Should Reach  1  2  2  3

Should Give LLDP Frames To The 8051 Only
    Boot And Log In
    LLDP Should Reach No Host  2
    # The firmware reads them: when a neighbour on port 5 offers power, it repeats the offer
    Offer Power         20
    Switch Should Accept Power  20
    # The neighbour bridge group addresses without a setting are forwarded
    Frame Should Reach  2  01:80:c2:00:00:21  1  3
    # Operation 2 drops them.  The firmware does not use it: this checks the model against the public source
    Set Switch Register  0x0821  0x0100
    Frame Should Reach  2  01:80:c2:00:00:21

Should Give LLDP Frames To The 8051 From Any VLAN
    Boot And Log In
    Set Up Two VLANs
    # Port 5 gets the PVID setting of port 2: its frames are now in VLAN 20, which it is not a member of
    ${ports12}=         Execute Command  sysbus.switchCore GetRegister 0x0700
    ${port5}=           Execute Command  sysbus.switchCore GetRegister 0x0702
    Set Switch Register  0x0702  ${{int($port5, 0) & 0xff00 | int($ports12, 0) >> 8}}
    Offer Power         20
    Switch Should Accept Power  20
    # Without bit 1, "ignore VLANs", the frame is lost
    Set Switch Register  0x080e  0x0081
    Offer Power         15
    Run Keyword And Expect Error  *  Switch Should Accept Power  15

Should Disable A Port
    Boot And Log In
    Check Learning
    Submit              /status.cgi  port2=checked SPEED=2 FLOW_CONTROL=2 DESCRIPTION=
    Port Becomes        2  Down
    Frame Should Reach  1  broadcast  3
    Frame Should Reach  2  broadcast
    Submit              /status.cgi  port2=checked SPEED=1 FLOW_CONTROL=2 DESCRIPTION=
    Port Becomes        2  Up  1000M
    Frame Should Reach  1  broadcast  2  3
    Frame Should Reach  2  broadcast  1  3

Should Set The Speed Of A Port
    # The page shows the speed from the chip's port status: bits 0-1 = speed (0 = 10, 1 = 100,
    # 2 = 1000 Mbit/s), 2 = full duplex, 4 = link, 7 = negotiated.
    Boot And Log In
    Port Becomes        2  Up  1000M
    Port Status Should Be  2  0x96
    Submit              /status.cgi  port2=checked SPEED=6 FLOW_CONTROL=2 DESCRIPTION=
    Port Becomes        2  Up  100M
    Port Status Should Be  2  0x15
    Submit              /status.cgi  port2=checked SPEED=3 FLOW_CONTROL=2 DESCRIPTION=
    Port Becomes        2  Up  10M
    Port Status Should Be  2  0x10
    Frame Should Reach  1  broadcast  2  3

Should Notice A Pulled Cable
    Boot And Log In
    Check Learning
    Execute Command     sysbus.port2 Unplugged true
    Port Becomes        2  Down
    Frame Should Reach  3  broadcast  1
    Execute Command     sysbus.port2 Unplugged false
    Port Becomes        2  Up  1000M
    # The address of host 2 went with the link, those of other ports stayed
    Frame Should Reach  3  1  1
    Frame Should Reach  1  2  2  3

Should Limit The Rate Of A Port
    Boot And Log In
    Check Learning
    Burst Should Be Limited  1  2  2  0
    # Port 1 may send 512 kbit/s into the switch
    Submit              /rateLimit.cgi  port1=checked IngressRate=2 EgressRate=1
    Burst Should Be Limited  1  2  2  512
    Burst Should Be Limited  2  1  1  0
    # and now only 1024 kbit/s out of it
    Submit              /rateLimit.cgi  port1=checked IngressRate=1 EgressRate=3
    Burst Should Be Limited  1  2  2  0
    Burst Should Be Limited  2  1  1  1024
    # Each port has its own allowance
    Submit              /rateLimit.cgi  port1=checked port2=checked IngressRate=1 EgressRate=2
    Burst Should Be Limited  3  broadcast  1 2  512

Should Limit Storms
    Boot And Log In
    Check Learning
    Submit              /broadCastFilter.cgi  status=Enable  status=Enable port1=checked stormControlRate=2
    Burst Should Be Limited  1  broadcast  3  512
    # Unknown addresses count as a storm too, known ones do not
    Burst Should Be Limited  1  9  3  512
    Burst Should Be Limited  1  2  2  0
