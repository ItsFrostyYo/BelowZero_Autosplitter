# Console Swim Speed

A minimal BepInEx 5 plugin for current Subnautica 2.0+ and Subnautica: Below
Zero. It permanently registers with the game's built-in high-precision physics
manager while a save is loaded, changing the normal PC physics timestep from
`0.10` seconds (10 Hz) to `0.02` seconds (50 Hz).

This reproduces the modern console swimming behavior. Underwater Rigidbody
drag retains `0.95` of velocity per physics step instead of `0.75`, producing
the observed `19 / 15`, or approximately `1.2666667x`, swim speed.

The plugin has no hotkey, overlay, configuration, gameplay messages, or direct
speed multiplier. It uses the same high-precision registration path already
built into both games.

## Installation

Install BepInEx 5, then place the DLL for the appropriate game in a folder
under `BepInEx/plugins`:

```text
Release/BelowZero/ConsoleSwimspeedMod.dll
Release/Subnautica/ConsoleSwimspeedMod.dll
```

Both DLLs contain the same behavior but are compiled against their respective
game assemblies. This physics modification should not be used for speedrun
submissions unless the category rules explicitly allow it.

## Building

Run `Build.ps1`. Its optional parameters can override the local game folders:

```powershell
.\Build.ps1 `
    -BelowZeroGameDir "C:\Path\To\SubnauticaZero" `
    -SubnauticaGameDir "C:\Path\To\Subnautica"
```
