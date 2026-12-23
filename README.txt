TS Mod Installer 2.1
====================

A Windows tool that installs mods into Tiberian Sun (also Red Alert 2 and Yuri's Revenge).
Run TSModInstaller.exe. Windows may say "Windows protected your PC" because the exe is not signed:
click "More info", then "Run anyway". It needs .NET Framework 4.8 (Windows 10 and 11 have it).

New in 2.1
- Fixed: the crash when you clicked empty space in the unit list.
- Fixed: your edits and new sequences were lost when the mod was read again (for example after Settings).
- "Untick installed": unticks every picked entry that is already installed (same or different).
- Settings... (bottom bar):
  Backups: backup on/off, back up mix files on/off, keep only the newest N backups, your own backup folder.
  Installing: where files go at the start, what to do with entries that are already in your game but different,
  the comment line with the mod name, the XCC name list in new mixes, the "Install?" question, Vinifera warnings.
  Looks: units only or everything, cameo and first frame in the list, play speed.
  FireFLH finder: North and West frame numbers.
- Sequence box: click the Sequence= line in the Art box. A box opens under it with the sequence lines and says
  which other entries use the same sequence (E1Sequence is used by 19 in TS). "New sequence" makes a copy only
  for this unit (like GFALCJJSequence), points the unit to it, and installs it with the unit.

Still in 2.0
- Dark look, modern folder picker, rules/art and mixes found in INI\ and MIX\ folders, pick rules/art by hand.
- Pick units one by one; what each unit needs comes with it; New / Installed / Installed but different.
- "What it brings and needs" chain with MISSING in red, SHP viewer, FireFLH finder, backups and "Undo an install".

Not done: WAV sounds (they need audio.bag).
