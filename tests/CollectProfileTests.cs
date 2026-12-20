using System.Text;

namespace SentinelGlamour;

internal static class CollectProfileTests
{
    internal static void Run()
    {
        int checks = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Collect profile · " + label);
            ++checks;
        }
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (InvalidDataException error)
            {
                Check(!error.Message.Contains("12345678") && !error.Message.Contains("Example Adventurer"), label);
                return;
            }
            throw new InvalidOperationException("Accepted " + label);
        }

        foreach (string id in new[] { "", "0", "01", "123 ", " 123", "-42", "1/2", "2?latest=true",
            "123\u0000", "２５", "4294967296", "https://example.invalid/123" })
            Check(!CollectProfile.ValidId(id), "reject malformed ID");
        Check(CollectProfile.ValidId("12345678"), "Lodestone ID");
        Reject(() => CollectProfile.Fetch("../", CancellationToken.None).GetAwaiter().GetResult(), "invalid request");
        bool cancelled = false;
        try { CollectProfile.Fetch("12345678", new CancellationToken(true)).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "pre-cancelled import");

        const string response = """
            {"id":12345678,"name":"Example Adventurer","server":"Home","verified":true,
             "outfits":{"count":2,"total":300,"ids":[45568,45567]},
             "armoires":{"count":1,"total":900,"ids":[1],"public":true},
             "achievements":{"ids":[3,4]}}
            """;
        static CollectProfile Parse(string input) => CollectProfile.ParseProfile(Encoding.UTF8.GetBytes(input),
            "12345678", "example adventurer", "HOME");
        var site = Parse(response);
        Check(site.Outfits.SequenceEqual([45567u,45568u]) && site.Armoires.SequenceEqual([1u]), "profile IDs");
        foreach (var malformed in new[] { "", "[]", "<html>", response.Replace("12345678","12345679"),
            response.Replace("Home","Away"), response.Replace("Home","\\ud800"),
            response.Replace("Example","Other"), response.Replace("true","false"),
            response.Replace("45567","45568"), response.Replace("\"count\":2","\"count\":1"),
            response.Replace("armoires","bad"), response.Replace("[1]","null"), response.Replace("[1]","[0]"),
            response.Replace("45568","45568.0"), response.Replace("\"ids\":[1]","\"ids\":[1],\"ids\":[2]") })
            Reject(() => Parse(malformed), "malformed, incomplete, private or mismatched profile");
        Reject(() => Parse(new string('x', 1024 * 1024 + 1)), "profile limit");

        const string export = """{"armoires":[1,1,4294967295],"outfits":[45568,45567],"relics":[12]}""";
        var fromFile = CollectProfile.ParseExport("\uFEFF" + export);
        Check(fromFile.Armoires.SequenceEqual([1u,uint.MaxValue]), "deduplicate and preserve unknown IDs");
        uint[] original = [45568,45569];
        var local = new CollectProfile(original, [1,5]);
        original[0] = 0;
        local.Outfits[0] = 0;
        Check(local.Outfits.SequenceEqual([45568u,45569u]), "defensive copies");
        string merged = CollectProfile.Merge(export, local, site);
        var after = CollectProfile.ParseExport(merged);
        Check(!merged.Contains("relics") && after.Outfits.SequenceEqual([45567u,45568u,45569u]) &&
            after.Armoires.SequenceEqual([1u,5u,uint.MaxValue]), "changed collections preserve all old IDs");
        Check(CollectProfile.Merge(export, new([45568],[6])) == """{"armoires":[1,6,4294967295]}""",
            "skip unchanged outfits");
        Check(CollectProfile.Merge(export, new([45569],[])) == """{"outfits":[45567,45568,45569]}""",
            "skip unchanged armoire");
        Check(CollectProfile.Merge(export, new([],[])) == "" && CollectProfile.Merge(merged, local, site) == "",
            "no empty payloads or repeat additions");
        Reject(() => CollectProfile.Merge(export, local, new([7],[])), "missing known outfit");
        Reject(() => CollectProfile.Merge(export, local, new([],[7])), "missing known armoire");
        foreach (var malformed in new[] { "{}", response, "null", """{"outfits":[1]}""",
            """{"outfits":[],"armoires":null}""", """{"outfits":[],"armoires":[],"armoires":[2]}""",
            export.Replace("45567","-3"), export.Replace("45567","0"), export.Replace("45567","\"45567\""),
            export.Replace("45567","45567.1"), export.Replace("45567","4294967296"), new string('é', 530000) })
            Reject(() => CollectProfile.Merge(malformed, local), "invalid website export");
        Reject(() => new CollectProfile([0],[]), "invalid local ID");
        Reject(() => new CollectProfile(Enumerable.Repeat(1u,24001).ToArray(),[]), "category limit");
        Check(CollectProfile.Merge("""{"armoires":[],"outfits":[]}""", new([1],[])) == """{"outfits":[1]}""",
            "previously empty outfit list");
        Console.WriteLine($"PASS {checks} FFXIV Collect profile, identity and additive export checks");
    }
}
