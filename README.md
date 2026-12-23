# Mod Bridge

Moves units, buildings, sounds and everything else between Tiberian Sun, Red Alert 2 and Yuri's Revenge games and mods. Extract, change, resize, recolour, and install into a game or save as a folder or zip.

How to use it: [README_ModBridge.txt](README_ModBridge.txt)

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
