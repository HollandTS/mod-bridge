using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;

namespace ModBridge.App
{
    /// <summary>A resizer the user can download. They run on the graphics card and are made for enlarging.</summary>
    class ExtraResizer
    {
        public string Id, Name, Hint, Licence, Home, Url, Exe;
        public string Sha256; // waifu2x: published by its maker; the other two: of the files on their GitHub on 22 December 2026
        public long Size;
        public string[][] Modes; // id, name, arguments, factor

        public static readonly List<ExtraResizer> All = new List<ExtraResizer>
        {
            new ExtraResizer { Id = "waifu2x", Name = "waifu2x", Hint = "Clean lines, stays close to the original.", Licence = "MIT", Home = "github.com/nihui/waifu2x-ncnn-vulkan", Exe = "waifu2x-ncnn-vulkan.exe", Size = 35497352,
                Url = "https://github.com/nihui/waifu2x-ncnn-vulkan/releases/download/20250915/waifu2x-ncnn-vulkan-20250915-windows.zip", Sha256 = "7425be94b94e4c8f37a1e433ac0e0100c43790e2c37418f4b65d8235adfbdc87",
                Modes = new[] { new[] { "waifu2x", "waifu2x", "-i {in} -o {out} -n 0 -s 2 -m models-cunet -f png", "2" } } },
            new ExtraResizer { Id = "realesrgan", Name = "Real-ESRGAN", Hint = "Makes up new sharp detail. Strong, so look at the result first.", Licence = "BSD 3-Clause", Home = "github.com/xinntao/Real-ESRGAN", Exe = "realesrgan-ncnn-vulkan.exe", Size = 45474481,
                Url = "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip", Sha256 = "abc02804e17982a3be33675e4d471e91ea374e65b70167abc09e31acb412802d",
                Modes = new[] { new[] { "realesrgan-video", "Real-ESRGAN, light", "-i {in} -o {out} -n realesr-animevideov3 -s 2 -f png", "2" }, new[] { "realesrgan-anime", "Real-ESRGAN, strong", "-i {in} -o {out} -n realesrgan-x4plus-anime -s 4 -f png", "4" } } },
            new ExtraResizer { Id = "realcugan", Name = "Real-CUGAN", Hint = "Between the two: sharper than waifu2x, calmer than Real-ESRGAN.", Licence = "MIT", Home = "github.com/nihui/realcugan-ncnn-vulkan", Exe = "realcugan-ncnn-vulkan.exe", Size = 45977449,
                Url = "https://github.com/nihui/realcugan-ncnn-vulkan/releases/download/20220728/realcugan-ncnn-vulkan-20220728-windows.zip", Sha256 = "c6e08d46c11704b1e3a1ada9ddd591cb5005f52f132136c8633ba25def400e01",
                Modes = new[] { new[] { "realcugan", "Real-CUGAN", "-i {in} -o {out} -n 0 -s 2 -m models-se -f png", "2" } } },
        };

        public static string Root => Path.Combine(Options.Folder, "resizers");
        public string Folder => Path.Combine(Root, Id);
        public string FindExe() { try { return Directory.Exists(Folder) ? Directory.GetFiles(Folder, Exe, SearchOption.AllDirectories).FirstOrDefault() : null; } catch { return null; } }
        public bool Installed => FindExe() != null;

        public static IEnumerable<ResizeMethod> Methods()
        {
            foreach (var t in All)
            {
                string exe = t.FindExe(); if (exe == null) continue;
                foreach (var m in t.Modes) yield return new ResizeMethod { Id = m[0], Name = m[1], Hint = t.Hint, Support = 4.5, Filter = Resizer.BuiltIn[0].Filter, Tool = new Enlarger { Exe = exe, Arguments = m[2], Factor = int.Parse(m[3]) } };
            }
        }

        /// <summary>Downloads, checks and unpacks. Nothing is left behind when something goes wrong.</summary>
        public void Download(Action<string> tell)
        {
            var u = new Uri(Url);
            if (u.Scheme != "https" && !u.IsLoopback) throw new InvalidOperationException("Only safe (https) downloads are allowed.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Directory.CreateDirectory(Root);
            string zip = Path.Combine(Root, Id + ".download"), tmp = Path.Combine(Root, Id + ".unpack");
            try
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                var rq = (HttpWebRequest)WebRequest.Create(u); rq.UserAgent = "ModBridge"; rq.Timeout = rq.ReadWriteTimeout = 30000;
                using (var rs = rq.GetResponse()) using (var from = rs.GetResponseStream()) using (var to = File.Create(zip))
                {
                    var b = new byte[1 << 16]; long all = 0; int n, last = -1;
                    while ((n = from.Read(b, 0, b.Length)) > 0)
                    {
                        to.Write(b, 0, n); all += n; int pct = (int)(all * 100 / Math.Max(1, Size));
                        if (all > Size) throw new InvalidDataException("The download is bigger than it should be, so I did not use it.");
                        if (pct != last) { last = pct; tell?.Invoke("Downloading " + Name + "…  " + pct + "%"); }
                    }
                    if (all != Size) throw new InvalidDataException("The download is not complete. Try it again.");
                }
                if (Sha256 != null)
                    using (var h = SHA256.Create()) using (var f = File.OpenRead(zip))
                        if (!Text.Same(string.Concat(h.ComputeHash(f).Select(x => x.ToString("x2"))), Sha256)) throw new InvalidDataException("The download is not the file I know, so I did not use it.");
                tell?.Invoke("Unpacking " + Name + "…");
                Directory.CreateDirectory(tmp); string root = Path.GetFullPath(tmp) + "\\";
                using (var z = ZipFile.OpenRead(zip))
                    foreach (var e in z.Entries)
                    {
                        string to = Path.GetFullPath(Path.Combine(tmp, e.FullName));
                        if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("This zip wants to write outside its own folder, so I did not use it.");
                        if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(to); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(to)); e.ExtractToFile(to);
                    }
                if (Directory.GetFiles(tmp, Exe, SearchOption.AllDirectories).Length == 0) throw new InvalidDataException("The download does not have " + Exe + " in it.");
                if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
                Directory.Move(tmp, Folder);
            }
            finally { try { File.Delete(zip); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } }
        }

        public void Remove() { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
    }
}
