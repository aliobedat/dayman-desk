using System.Security.Cryptography;
using System.Text.Json;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>A pack of knowledge: signed by the release key, for this program, and right about the exam, or the program's own goes on.</summary>
public static class EnginePackTests
{
    static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    static string Spki => Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo());
    static readonly string[] Strange = { "BLORP HOUSE", "Invoice No: 1042", "Date: 12/09/2026 17:52", "2 x 2.500   5.000", "1 x 3.000   3.000", "ZORBLAX TAMAM   8.000" };

    static (string Dir, string File) Put(EnginePack p, ECDsa? key = null)
    {
        string dir = Tmp.Dir(), file = Path.Combine(dir, "engine.pack");
        using (var s = File.Create(file)) p.Write(s);
        File.WriteAllText(file + ".sig", Convert.ToBase64String((key ?? Key).SignData(File.ReadAllBytes(file), HashAlgorithmName.SHA256)));
        return (dir, file);
    }

    public static void TestTheProgramsOwnExamIsPassed()
    {
        foreach (var p in EngineExam.Own) Assert.True(EngineExam.Passes(p), p.Name);
    }

    public static void TestAPackTeachesWordsAndGoesAgain()
    {
        Assert.Equal("the program's own", EnginePack.Start(Tmp.Dir(), "4.0.0", Spki));
        bool Knows() => Lexicon.Knows("zorblax");
        Assert.True(!Knows(), "a word nobody has");
        try
        {
            string exam = JsonSerializer.Serialize(new[] { new EngineExam.Paper { Name = "strange", Lines = Strange, Total = 8.000m, Number = "1042", Decimals = 3 } });
            var (dir, file) = Put(new EnginePack { Version = "7", MinApp = "4.0.0", Words = "en Total zorblax tamam", Exam = exam });
            Assert.Equal("pack 7", EnginePack.Start(dir, "4.0.0", Spki));
            Assert.True(Knows() && EnginePack.Running == "+e7" && PrintLetters.Shipped != null, "its words, and the program's own networks where it brings none");
            foreach (var p in EngineExam.Own) Assert.True(EngineExam.Passes(p), p.Name);
        }
        finally { EnginePack.Reset(); }
        Assert.True(!Knows() && EnginePack.Running == "", "and all as before");
    }

    public static void TestAPackThatIsNotGoodIsNotUsed()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var wrong = new EngineExam.Paper { Name = "never right", Lines = Strange, Total = 9.000m };
        foreach (var (pack, key, why) in new (EnginePack, ECDsa, string)[]
        {
            (new EnginePack { Version = "7", MinApp = "4.0.0", Words = "en Total zorblax" }, other, "signature"),
            (new EnginePack { Version = "7", MinApp = "5.0.0", Words = "en Total zorblax" }, Key, "newer program"),
            (new EnginePack { Version = "7", MinApp = "4.0.0", Words = "en Total zorblax", Exam = JsonSerializer.Serialize(new[] { wrong }) }, Key, "never right"),
            (new EnginePack { Version = "7", MinApp = "4.0.0", Letters = new byte[] { 1, 2, 3, 4, 5 } }, Key, "refused"),
            (new EnginePack { Version = "7", MinApp = "4.0.0", Words = "zz Nonsense x" }, Key, "refused"),
        })
        {
            var (dir, file) = Put(pack, key);
            string said = EnginePack.Start(dir, "4.0.0", Spki);
            Assert.True(said.Contains(why) && said.EndsWith("the program's own"), said);
            Assert.True(!File.Exists(file) && EnginePack.Running == "" && !Lexicon.Knows("zorblax"), why + ": gone, and the program's own goes on");
            foreach (var p in EngineExam.Own) Assert.True(EngineExam.Passes(p), p.Name);
        }
    }

    public static async Task TestTheServerNamesThePackAndTakesItBack()
    {
        var (from, packed) = Put(new EnginePack { Version = "8", MinApp = "4.0.0" });
        byte[] pack = File.ReadAllBytes(packed); string sig = File.ReadAllText(packed + ".sig");
        int asked = 0;
        var net = new FakeHandler { Respond = (q, _) => { asked++; return new HttpResponseMessage { Content = q.RequestUri!.AbsolutePath.EndsWith(".sig") ? new StringContent(sig) : new ByteArrayContent(pack) }; } };
        var http = new HttpClient(net);
        string dir = Path.Combine(Tmp.Dir(), "engine");
        const string Url = "https://daymanjo.com/engine/8.pack";
        Assert.True((await EnginePack.SyncAsync(http, dir, "8", Url, Spki))!.Contains("next start"), "fetched");
        Assert.Equal(null, await EnginePack.SyncAsync(http, dir, "8", Url, Spki));
        Assert.Equal(2, asked);
        Assert.Equal("pack 8", EnginePack.Start(dir, "4.0.0", Spki));
        EnginePack.Reset();
        Assert.True((await EnginePack.SyncAsync(http, dir, null, null, Spki))!.Contains("taken back"), "none named: back to the program's own");
        Assert.Equal("the program's own", EnginePack.Start(dir, "4.0.0", Spki));
        sig = Convert.ToBase64String(new byte[64]);
        Assert.True((await EnginePack.SyncAsync(http, dir, "8", Url, Spki))!.Contains("signature") && !File.Exists(Path.Combine(dir, "engine.pack")), "a pack signed by nobody is not kept");
    }
}
