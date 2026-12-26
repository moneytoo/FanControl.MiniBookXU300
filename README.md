# FanControl.MiniBookXU300

[Fan Control](https://github.com/Rem0o/FanControl.Releases) plugin for the CHUWI MiniBook X with Intel U300.

| Sensor | Type | Source |
|---|---|---|
| MiniBook X EC | Temperature | CPU temperature reported by the embedded controller (EC) |
| MiniBook X Fan | Speed | Fan tachometer, rpm |
| MiniBook X Fan | Control | Fan duty, 0–100 % |

## Supported hardware

| | |
|---|---|
| Model | CHUWI MiniBook X, Intel U300 |
| BIOS | tested with `ZW.RP11D.26060101.009` |

## Requirements

- Fan Control, .NET Framework 4.8 or .NET 10 build (tested with V291)
- [PawnIO](https://pawnio.eu) (tested with 2.2.0)

## Installation

1. Download `FanControl.MiniBookXU300.zip` from the [latest release](../../releases/latest).
2. In Fan Control, open *Settings* > *Plugins* > *Install plugin...* and select the zip file.
3. Assign a curve to the *MiniBook X Fan* control and enable it.

## Credits

- [minibookx-ctl](https://github.com/ishad0w/minibookx-ctl): EC register map
- [FanControl.AXB35](https://github.com/crmaris/FanControl.AXB35): EC access code
- [PawnIO](https://pawnio.eu): signed driver and `LpcACPIEC` module
