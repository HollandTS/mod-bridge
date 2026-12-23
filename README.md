![Mod Bridge: take anything from one game to the other. Extract, resize, recolour, customize and install between Tiberian Sun, Red Alert 2 and Yuri's Revenge](ModBridge_banner.png)

# Mod Bridge

Moves units, buildings, sounds and everything else between Tiberian Sun, Red Alert 2 and Yuri's Revenge games and mods. Extract, change, resize, recolour, and install into a game or save as a folder or zip.

How to use it: [README_ModBridge.txt](README_ModBridge.txt)

## Download

Get `ModBridge_3.1.zip` from the [releases](https://github.com/HollandTS/mod-bridge/releases), unpack it and start `ModBridge.exe`. It needs .NET Framework 4.8, which Windows 10 and 11 normally have. Windows may warn that the program is not signed: click "More info", then "Run anyway".

## Build

Windows with the .NET SDK (targets .NET Framework 4.8):

```
cd ModBridge_source/App
dotnet build -c Release
```

The program ends up in `ModBridge_source/App/bin/Release/net48`.

- `Core`: file formats, game reading, resizing, planning and installing
- `App`: the window
- `Tests`: command line checks; `ModBridgeTests unit` needs no game

`TSModInstaller_v2.1_source` is the tool that came before Mod Bridge; [README.txt](README.txt) belongs to it.
