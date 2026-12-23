![Mod Bridge: take anything from a zip or folder or a an entire mod to another mod or game to the other game. or Extract, resize, recolour, customize and install between Tiberian Sun mods, RA2/YR games & mods](ModBridge_banner.png)

# Mod Bridge

Moves units, buildings, sounds and everything else between Tiberian Sun mods, Red Alert 2 and Yuri's Revenge mods, or even between TS and RA2 themselves! Extract, change, resize, recolour, and install into a game or save as a folder or zip.<BR><BR>

Use simply to install mods downloaded on the internet, or to extract units from a mod, or to bridge anything between mods, and even games, including all custom voice lines, anims, vxl's, anything (ship anything else related to a custom unit).
Will install everything properly in your ini and mix files.

How to use it: [README_ModBridge.txt](README_ModBridge.txt)

<img width="1394" height="882" alt="2026-12-22 20_47_34-Mod Bridge" src="https://github.com/user-attachments/assets/9871b335-247f-46cf-961c-c8ddbbcb8778" />
Pick from a zip or files u downloaded somewhere, or a folder or any mod or game (ts/yr)
<img width="1766" height="501" alt="modbridged-2" src="https://github.com/user-attachments/assets/f4cab2ef-0a08-48d6-bdd7-73968fe77675" />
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
