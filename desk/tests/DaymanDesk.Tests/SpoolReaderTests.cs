using System.IO.Compression;
using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3: jobs of a real Windows print queue (fixtures/spool/jobs.zip, printed by the lab, an invented shop) and EMF pages built here.</summary>
public static class SpoolReaderTests
{
    static readonly Dictionary<string, byte[]> Jobs = Load();

    static Dictionary<string, byte[]> Load()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "fixtures", "spool", "jobs.zip"))) d = d.Parent;
        using var z = ZipFile.OpenRead(Path.Combine(d!.FullName, "fixtures", "spool", "jobs.zip"));
        return z.Entries.ToDictionary(e => e.Name, e => { using var s = e.Open(); var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); });
    }

    /// <summary>The glyph tables the lab recorded with GetGlyphIndices, per font.</summary>
    sealed class Glyphs : IGlyphMap
    {
        readonly Dictionary<string, Dictionary<ushort, char>> _t = new(StringComparer.OrdinalIgnoreCase);
        public Glyphs(string windows)
        {
            foreach (var line in Encoding.UTF8.GetString(Jobs[windows + "-glyphs.txt"]).Split('\n'))
                if (line.IndexOf(": ") is > 0 and var i)
                    _t[line[..i]] = line[(i + 2)..].Split(' ').Select(x => x.Split(':')).Where(x => x.Length == 2).ToDictionary(x => Convert.ToUInt16(x[0], 16), x => (char)Convert.ToInt32(x[1], 16));
        }
        public char? CharOf(SpoolFont f, ushort g) => _t.TryGetValue(f.Face, out var t) && t.TryGetValue(g, out var c) ? c : null;
    }

    static readonly Dictionary<string, Glyphs> Maps = new() { ["2022"] = new("2022"), ["2025"] = new("2025") };

    static SpoolContent Read(string job) => SpoolReader.Read(Jobs[job + ".spl"], Maps[job.StartsWith("2025") ? "2025" : "2022"]);

    public static void TestSpoolShow()
    {
        foreach (var j in Jobs.Keys.Where(k => k.EndsWith(".spl")).OrderBy(k => k))
        {
            var c = Read(j[..^4]);
            Console.WriteLine($"== {j} {c.Kind} {c.Why}");
            if (Environment.GetEnvironmentVariable("SHOW") != null) foreach (var l in c.Page?.Lines ?? Array.Empty<string>()) Console.WriteLine("   " + l);
        }
    }
}
