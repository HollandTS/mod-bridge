using System;
using System.IO;
using System.Linq;
using TSModInstaller;

class P {
  static void Main(string[] a) {
    Console.WriteLine("selftest " + MixFile.SelfTest());
    var g = GameInstall.Load(a[0]);
    Console.WriteLine($"game {g.GameName} rulesFromMix={g.RulesFromMix} vinifera={g.HasVinifera}");
    var t = DateTime.Now; g.IndexGameFiles(); Console.WriteLine($"indexed {g.GameFileIds.Count} ids in {(DateTime.Now-t).TotalSeconds:0.0}s");
    foreach (var pn in new[]{"unittem.pal","anim.pal","cameo.pal","unitsno.pal","isotem.pal","e1.shp","mouse.shp"}) Console.WriteLine($"  {pn}: {(g.ReadGameFile(pn)?.Length.ToString() ?? "missing")}");
    for (int i = 1; i < a.Length; i++) {
      if (a[i] == "--install") { var mod2 = ModPackage.Load(a[++i]); var an2 = ModAnalyzer.Run(mod2, g); foreach (var x in an2.Items) x.Selected = true;
        var res = Installer.Install(an2, new InstallOptions{ ModName = mod2.Name, MixName = g.NextMixName("ecache")});
        Console.WriteLine("INSTALLED: " + string.Join("\n  ", res.Log.Take(15)) + $"\n  added {res.RulesAdded} rules, {res.ArtAdded} art, listed {res.Listed}, files {res.FilesCopied}, backup {res.BackupFolder}");
        continue; }
      if (a[i] == "--restore") { var b = Installer.ListBackups(Installer.BackupRootFor(a[0], null)).First(); Console.WriteLine("RESTORE " + b.Title + ": " + string.Join("; ", Installer.Restore(b))); g.Reload(); continue; }
      if (a[i] == "--installmix") { var mod3 = ModPackage.Load(a[++i]); var an3 = ModAnalyzer.Run(mod3, g); foreach (var x in an3.Items) x.Selected = true;
        var res3 = Installer.Install(an3, new InstallOptions{ ModName = mod3.Name, MixName = a[++i], BackupMixes = Environment.GetEnvironmentVariable("NOMIXBK") == null, KeepBackups = 2}); Console.WriteLine("INSTALLED into mix: " + res3.Log.Last()); continue; }
      var mod = ModPackage.Load(a[i]);
      var an = ModAnalyzer.Run(mod, g);
      Console.WriteLine($"\n===== {mod.Name}: {mod.Files.Count} files");
      foreach (var ini in mod.Inis) Console.WriteLine($"  ini {ini.RelPath} role={ini.Role} ({ini.RoleReason}) use={ini.Use} sections={ini.Sections.Count} list={ini.ListEntries.Count} declared={ini.Declared.Count}");
      foreach (var it in an.Items) {
        Console.WriteLine($"  [{ModAnalyzer.KindLabel(it.Kind)}] {it.Name} <{it.State}> deps: {string.Join(",", it.Deps.Select(d => d.Name + ":" + d.Where))}  ({it.KindReason})  {it.StatusText}  files: {string.Join(",", it.Files)}{(it.Suggested?" SUGGESTED":"")}");
        foreach (var p in it.Problems) Console.WriteLine("      ! " + p);
      }
      foreach (var p in an.Problems.Concat(mod.Notes)) Console.WriteLine("  !! " + p);
      var u0 = an.Items.FirstOrDefault(x => ModAnalyzer.IsUnit(x.Kind)); if (u0 != null) { u0.Selected = true; Console.WriteLine($"  pick {u0.Name}: effective {string.Join(",", an.Effective().Select(x=>x.Name))} files {string.Join(",", an.FilesToInstall().Select(f=>f.Name))}"); }
      // SEQTEST
      var gf = an.Items.FirstOrDefault(x => x.Name == "GFALCJJ" && x.Suggested);
      if (gf != null) {
        Console.WriteLine("  E1Sequence users: " + an.SequenceUsers("E1Sequence", gf).Count + " e.g. " + string.Join(",", an.SequenceUsers("E1Sequence", gf).Take(5)));
        var seqLines = g.Art.GetBody("E1Sequence").Where(l => l.Trim().Length > 0).ToList();
        an.AddSequence("GFALCJJSequence", seqLines);
        gf.ArtEdited = gf.ArtLines.Select(l => l.StartsWith("Sequence=") ? "Sequence=GFALCJJSequence" : l).ToList();
        an.Refresh(gf); gf.Selected = true;
        Console.WriteLine("  after new seq deps: " + string.Join(",", gf.Deps.Select(d => d.Name + ":" + d.Where)) + " effective: " + string.Join(",", an.Effective().Select(x=>x.Name)));
        Console.WriteLine(Installer.Preview(an, new InstallOptions{ModName="t"}).Split('\n').Where(l => l.Contains("GFALCJJ")).Aggregate("", (x,y)=>x+y+"|"));
      }
      foreach (var ini in mod.Inis.Where(i=>i.Role==IniRole.Other)) Console.WriteLine($"  other ini {ini.RelPath} -> {ini.TargetIni} use={ini.Use} ({ini.RoleReason})");
      foreach (var f in mod.Files.Where(f=>f.Eligible && f.UsedBy.Count==0)) Console.WriteLine("  unused: " + f.RelPath + " " + f.Info);
    }
  }
}
