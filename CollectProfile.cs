using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace SentinelGlamour;

// Public, opt-in FFXIV Collect lookup. Store only Collect IDs. The caller
// supplies any character comparison values locally, never in the request.
internal sealed class CollectProfile
{
    private const int MaxBytes = 1024 * 1024;
    private const int MaxItems = 24000;
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 16, AllowDuplicateProperties = false };
    private readonly uint[] outfits, armoires;
    internal uint[] Outfits => [.. outfits];
    internal uint[] Armoires => [.. armoires];

    internal CollectProfile(uint[] outfits, uint[] armoires)
    {
        this.outfits = Sorted(outfits);
        this.armoires = Sorted(armoires);
    }

    private static uint[] Sorted(uint[] values)
    {
        if (values.Length > MaxItems || values.Contains(0u))
            throw new InvalidDataException("Check the collection size and IDs.");
        return values.Distinct().Order().ToArray();
    }

    internal static bool ValidId(string id) => id is { Length: > 0 and <= 10 } &&
        id[0] != '0' && id.All(char.IsAsciiDigit) &&
        uint.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private static InvalidDataException Invalid() =>
        new("Expected complete FFXIV Collect outfit and armoire lists with numeric IDs.");

    private static JsonElement Field(JsonElement parent, string key, JsonValueKind kind)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(key, out var element) ||
            element.ValueKind != kind) throw Invalid();
        return element;
    }

    private static uint[] Ids(JsonElement parent, string key)
    {
        var values = Field(parent, key, JsonValueKind.Array);
        if (values.GetArrayLength() > MaxItems) throw Invalid();
        var ids = new uint[values.GetArrayLength()];
        int index = 0;
        foreach (var value in values.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetUInt32(out uint id) || id == 0)
                throw Invalid();
            ids[index++] = id;
        }
        return ids;
    }

    private static void RequirePublic(JsonElement obj)
    {
        if (obj.TryGetProperty("public", out var flag) && flag.ValueKind != JsonValueKind.True)
            throw new InvalidDataException("The character or collection is private. Use a local export instead.");
    }

    // /api/characters/:id?ids=true returns each collection in its own
    // { count, total, ids } object. Never fall back to an empty set on error.
    internal static CollectProfile ParseProfile(byte[] bytes, string id, string? characterName, string? homeWorld)
    {
        if (!ValidId(id) || bytes.Length is 0 or > MaxBytes) throw Invalid();
        try
        {
            using var doc = JsonDocument.Parse(bytes, Options);
            var root = doc.RootElement;
            if (!Field(root, "id", JsonValueKind.Number).TryGetUInt32(out uint actual) ||
                actual.ToString(CultureInfo.InvariantCulture) != id) throw Invalid();
            RequirePublic(root);
            bool Matches(string key, string? expected)
            {
                string value = Field(root, key, JsonValueKind.String).GetString()!.Trim();
                return value.Length > 0 && (expected == null ||
                    value.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            if (!Matches("name", characterName) || !Matches("server", homeWorld))
                throw new InvalidDataException("The public profile does not match this character and home world.");
            uint[] Read(string key)
            {
                var section = Field(root, key, JsonValueKind.Object);
                RequirePublic(section);
                var ids = Ids(section, "ids");
                if (!Field(section, "count", JsonValueKind.Number).TryGetInt32(out int count) ||
                    count != ids.Length || count != ids.Distinct().Count()) throw Invalid();
                return ids;
            }
            return new(Read("outfits"), Read("armoires"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        { throw Invalid(); }
    }

    internal static async Task<CollectProfile> Fetch(string id, CancellationToken ct,
        string? characterName = null, string? homeWorld = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!ValidId(id)) throw new InvalidDataException("Enter the numeric ID from the Lodestone character URL.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(18));
        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All
        }) { MaxResponseContentBufferSize = MaxBytes };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SentinelGlamour/0.1 (+https://github.com/MarshalTitan/SentinelGlamour)");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        try
        {
            using var reply = await http.GetAsync("https://ffxivcollect.com/api/characters/" + id + "?ids=true",
                limit.Token).ConfigureAwait(false);
            if (reply.StatusCode != HttpStatusCode.OK)
                throw new InvalidDataException(reply.StatusCode switch
                {
                    HttpStatusCode.Forbidden => "This FFXIV Collect profile is private. Use a local export instead.",
                    HttpStatusCode.NotFound => "Profile unavailable. Check the Lodestone ID and FFXIV Collect registration.",
                    HttpStatusCode.TooManyRequests => "FFXIV Collect is limiting requests. Try again later.",
                    _ => "FFXIV Collect is unavailable. Try again later."
                });
            var bytes = await reply.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
            var result = ParseProfile(bytes, id, characterName, homeWorld);
            ct.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new InvalidDataException("FFXIV Collect timed out. Try again later."); }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        { throw new InvalidDataException("Unable to read FFXIV Collect. Check the connection and try later."); }
    }

    // The website export is a flat object with no character identifier.
    // Always use a new export from the intended character before merging.
    internal static CollectProfile ParseExport(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBytes || Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new InvalidDataException("Copy a fresh FFXIV Collect JSON export of up to 1 MiB.");
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'), Options);
            return new(Ids(doc.RootElement, "outfits"), Ids(doc.RootElement, "armoires"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        { throw Invalid(); }
    }

    // The signed-in website REPLACES submitted categories. Keep every
    // exported ID, including future IDs absent from the local game sheets.
    // Return only changed categories for manual verification at /import.
    internal static string Merge(string freshExport, CollectProfile local, CollectProfile? expected = null)
    {
        var site = ParseExport(freshExport);
        if (expected != null && (expected.outfits.Except(site.outfits).Any() ||
            expected.armoires.Except(site.armoires).Any()))
            throw new InvalidDataException("Export is missing known entries. Check the selected character and export again.");
        var changes = new Dictionary<string, uint[]>();
        void Add(string category, uint[] before, uint[] additions)
        {
            uint[] merged = before.Union(additions).Order().ToArray();
            if (merged.Length > MaxItems) throw Invalid();
            if (merged.Length > before.Length) changes.Add(category, merged);
        }
        Add("outfits", site.outfits, local.outfits);
        Add("armoires", site.armoires, local.armoires);
        if (changes.Count == 0) return "";
        string json = JsonSerializer.Serialize(changes);
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes) throw Invalid();
        return json;
    }
}
