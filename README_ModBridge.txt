MOD BRIDGE 3.1
Move anything between Tiberian Sun, Red Alert 2 and Yuri's Revenge games and mods.

START
  Open ModBridge.exe. Keep ModBridge.exe.config next to it.
  Windows may warn that it is not signed: click "More info", then "Run anyway".
  From (left)  = the game, mod folder, zip or file you take things out of.
  To (right)   = your own game or mod. Leave it empty if you only want to extract.

THE ORIGINAL GAMES
  Change... on the left side also opens the original Tiberian Sun, Red Alert 2 or Yuri's Revenge.
  Mod Bridge looks for them by itself. In Settings you see which folder it uses and can pick another.
  "Also view all vanilla assets" in Settings shows original things in every list,
  and puts the original game under a small mod or zip.

PICK
  Choose a kind on the left, then an entry in the list.
  New = not in the original game. Changed = the mod changed an original. Original = untouched.
  "Comes with it" shows everything the entry needs: weapons, projectiles, warheads,
  animations, particles, debris, sounds and files. Things that are new are already ticked.
  "Change it" lets you set another name, ID, icon, weapon, voice or any other setting.
  "INI lines" shows the lines themselves. "Replace..." swaps a file for your own.

SIZE
  RA2 pictures are 125% of TS pictures. Under the picture you pick the size for one entry:
  To TS (80%), To RA2 (125%) or your own percentage. What it uses, like explosions, follows along.
  In Review and go you pick the size of everything, and "Apply ... to all" clears the separate sizes.
  Player colours, shadows and the middle of the frame stay right. Pixel offsets in the INI go along.
  Models (VXL) are scaled too. Icons and terrain tiles keep their size, because the games need that.
  "Compare resizers..." shows one frame made by each resizer. Magic Kernel Sharp 2021 is the standard.
  In Settings you can download special resizers for making things bigger.

PALETTES
  Mod Bridge knows which palette the game uses: unittem, unitsno and so on for units and buildings,
  also for the moving parts of buildings. Choose the climate under the picture to see it.
  "Palettes..." in Review and go shows which palette becomes which, before and after.
  There you can pick any palette of both games, or a .pal file of your own.

REVIEW AND GO
  Shows every line and file that will change before you install.
  You can install into your game, or save to a folder or a zip.
  If your game already has a different entry with that ID, the new one gets its own ID.

MY MODS
  Switch a mod off and on, uninstall it, or save it as a zip.
  Installs from the old TS Mod Installer are listed here too and can be undone.
  That undo puts the old backup files back, so later changes to those files are lost.

ALL FILES
  Look at, play and save any file with a known name: SHP, VXL, TMP, AUD, WAV, INI and more.
  "Resize and recolour..." makes a new size or another palette from the files you select.

GOOD TO KNOW
  - Close the game before installing, and keep your own backup of a mod you care about.
  - Terrain tiles don't go between Tiberian Sun and Red Alert 2: their tiles differ in size.
  - Units that come with only pictures or art lines get simple starter rules.
    Set their cost, weapon and voices under "Change it".

SOURCE
  ModBridge_source\App: dotnet build -c Release
