*** Settings ***
Documentation           Checks the 8051 core on its own, without the RTL8367N or any firmware.
Library                 ${CURDIR}/mcs51_compare.py
Library                 OperatingSystem

*** Variables ***
${ROOT}                 ${CURDIR}/..
${SEED}                 1
${CASES}                1500
${COUNT}                "self.HookHits += 1"

*** Keywords ***
Create Core
    Execute Command     include @${ROOT}/renode/Mcs51.cs
    Execute Command     include @${CURDIR}/Mcs51TestCpu.cs
    Execute Command     mach create
    Execute Command     machine LoadPlatformDescription @${CURDIR}/mcs51.repl

Create Trace Directory
    ${dir}=             Join Path  ${TEMPDIR}  mcs51-${{__import__('uuid').uuid4().hex}}
    Create Directory    ${dir}
    RETURN              ${dir}

Load Code
    [Arguments]         ${address}  @{bytes}
    FOR  ${byte}  IN  @{bytes}
        Execute Command  cpu WriteCode ${address} ${byte}
        ${address}=     Evaluate  ${address} + 1
    END

Hook Hits Should Be
    [Arguments]         ${expected}
    ${hits}=            Execute Command  cpu HookHits
    Should Be Equal As Integers  ${hits}  ${expected}

PC Should Be
    [Arguments]         ${expected}
    ${pc}=              Execute Command  cpu PC
    Should Be Equal As Integers  ${pc}  ${expected}

*** Test Cases ***
Should Match Reference Model On Random Programs
    ${dir}=             Create Trace Directory
    Write Random Cases  ${dir}/in  ${SEED}  ${CASES}
    Create Core
    Execute Command     cpu RunTrace "${dir}/in" "${dir}/out"
    ${summary}=         Check Random Cases  ${dir}/out  ${SEED}  ${CASES}
    Log                 ${summary}
    [Teardown]          Run Keywords  Remove Directory  ${dir}  recursive=True  AND  Test Teardown

Should Handle Interrupts And Timers
    ${dir}=             Create Trace Directory
    ${count}=           Write Scenarios  ${dir}
    Create Core
    FOR  ${i}  IN RANGE  ${count}
        Execute Command  cpu RunTrace "${dir}/${i}.in" "${dir}/${i}.out"
    END
    Check Scenarios     ${dir}
    [Teardown]          Run Keywords  Remove Directory  ${dir}  recursive=True  AND  Test Teardown

# Code memory is zero (NOP) unless loaded.  1 MIPS: 1 us per instruction.
Should Run A Hook At The Reset Address Once And Continue
    Create Core
    Execute Command     cpu AddHook 0x0 ${COUNT}
    Execute Command     emulation RunFor "0.0001"
    Hook Hits Should Be  1
    PC Should Be        100

Should Run A Hook On Every Pass
    Create Core
    Load Code           0x10  0x80  0xEE            # SJMP 0000
    Execute Command     cpu AddHook 0x10 ${COUNT}
    Execute Command     emulation RunFor "0.0001"
    Hook Hits Should Be  5                          # 17 instructions per pass

Should Run A Hook On A Jump To Itself Every Time
    Create Core
    Load Code           0x0  0x80  0xFE
    Execute Command     cpu AddHook 0x0 ${COUNT}
    Execute Command     emulation RunFor "0.0001"
    Hook Hits Should Be  100

Should Run A Hook At An Interrupt Vector
    Create Core
    Load Code           0x3  0x00  0x80  0xFE       # handler: NOP, SJMP $
    Execute Command     cpu AddHook 0x3 ${COUNT}
    Execute Command     cpu SetPin 0 True
    Execute Command     cpu PC 0x100
    Load Code           0x100  0x75  0xA8  0x81  0x00  0x00  # MOV IE,#81
    Execute Command     emulation RunFor "0.000002"
    Hook Hits Should Be  0
    Execute Command     emulation RunFor "0.00001"
    Hook Hits Should Be  1

Should Run A Hook Once When An Interrupt Delays Its Instruction
    Create Core
    Load Code           0x3  0x75  0xA8  0x00  0x32  # MOV IE,#0 ; RETI
    Load Code           0x100  0x75  0xA8  0x81  0x00  0x00  0x00
    Execute Command     cpu PC 0x100
    Execute Command     cpu SetPin 0 True
    Execute Command     cpu AddHook 0x104 ${COUNT}
    Execute Command     emulation RunFor "0.00002"
    Hook Hits Should Be  1

Should Step Over A Hook
    Create Core
    Execute Command     cpu AddHook 0x1 ${COUNT}
    Execute Command     cpu ExecutionMode SingleStep
    Start Emulation
    Execute Command     cpu Step
    PC Should Be        1
    Execute Command     cpu Step
    PC Should Be        2
    Hook Hits Should Be  1
    Execute Command     cpu Step 3
    PC Should Be        5
    Hook Hits Should Be  1

Should Let A Hook Change The PC
    Create Core
    Execute Command     cpu AddHook 0x10 "self.HookHits += 1; self.JumpTo(0x200)"
    Execute Command     cpu AddHook 0x200 ${COUNT}
    Execute Command     emulation RunFor "0.00002"
    Hook Hits Should Be  2
    PC Should Be        0x204
