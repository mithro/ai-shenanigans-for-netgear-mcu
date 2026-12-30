# ai-shenanigans-for-netgear-mcu
Bunch of collected information about what is found in cheap netgear smart switches that only have a small microcontroller, such as an 8051, like the GS105PE and GS108E

- [PLAN.md](PLAN.md): what is being built and what is done
- [docs/gs105pe-hardware.md](docs/gs105pe-hardware.md): GS105PE memory map, flash layout and registers
- [docs/gs108e-hardware.md](docs/gs108e-hardware.md): GS108Ev2/v3 memory banks, registers and mask ROM dependency

## Run the GS105PE firmware in Renode

Needs Renode 1.16.1 or later and Python 3.

```
V=V1.6.0.17
python3 tools/mkflash.py firmware/GS105PE/GS105PE_V1.5.0.4/GS105PE_loader_V1.4.0.5.bin \
    firmware/GS105PE/GS105PE_$V/GS105PE_$V.bin flash.bin
renode -e '$flash=@flash.bin; include @renode/gs105pe.resc; showAnalyzer uart; start'
```

Tests: `renode-test tests/gs105pe.robot`
