using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace SentinelGlamour;

// https://ffxivcollect.com/api/docs allows non-commercial use. Only the public outfits
// endpoint is requested. No IDs, names, language preferences or per-player requests.
internal sealed record Collect(Dictionary<uint, Extra> Entries, string Message)
{
    private const int MaxBytes = 6 * 1024 * 1024;
    internal const string Address = "https://ffxivcollect.com/api/outfits";

    private static string String(JsonElement row, string field, int limit)
    {
        if (!row.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.String) return "";
        string s = value.GetString()!.Trim();
        return s.Length > limit || s.Any(char.IsControl) ? "" : s;
    }

    internal static Dictionary<uint,Extra> Parse(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Outfit response exceeds cache limit.");
        using var doc = JsonDocument.Parse(bytes, new() { MaxDepth = 12 });
        var results = doc.RootElement.GetProperty("results");
        if (results.GetArrayLength() is 0 or > 12000 || results.GetArrayLength() != doc.RootElement.GetProperty("count").GetInt32())
            throw new InvalidDataException("Incomplete response.");
        Dictionary<uint,Extra> output = [];
        foreach (var row in results.EnumerateArray())
        {
            uint id = row.GetProperty("item_id").GetUInt32();
            if (id == 0) continue;
            var patch = String(row, "patch", 12);
            if (!Version.TryParse(patch, out _)) patch = "";
            List<Lead> sources = [];
            foreach (var source in row.GetProperty("sources").EnumerateArray().Take(16))
            {
                string kind = String(source, "type", 64);
                string note = String(source, "text", 400);
                if (kind != "" && note != "") sources.Add(new(kind,note));
            }
            output[id] = new(patch, sources.ToArray());
        }
        if (output.Count == 0) throw new InvalidDataException("No valid outfits.");
        return output;
    }

    internal static async Task<Collect> Fetch(string path, bool refresh, CancellationToken ct)
    {
        Dictionary<uint, Extra>? prior = null;
        var file = new FileInfo(path);
        DateTime seen = default;
        try
        {
            if (file.Exists && file.Length <= MaxBytes)
            {
                prior = Parse(await File.ReadAllBytesAsync(path, ct));
                seen = file.LastWriteTimeUtc;
                var age = DateTime.UtcNow - seen;
                if (age >= TimeSpan.Zero && age < (refresh ? TimeSpan.FromMinutes(15) : TimeSpan.FromDays(7)))
                    return new(prior, $"FFXIV Collect · {prior.Count:N0} source records cached {seen:d} UTC");
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { /* Corrupt or inaccessible cache. */ }
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(18));
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.All }) { MaxResponseContentBufferSize = MaxBytes };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("SentinelGlamour/0.1 (+https://github.com/MarshalTitan/SentinelGlamour)");
            var bytes = await http.GetByteArrayAsync(Address, limit.Token);
            var result = Parse(bytes);
            ct.ThrowIfCancellationRequested();
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                file.Directory?.Create();
                await File.WriteAllBytesAsync(tmp, bytes, ct);
                ct.ThrowIfCancellationRequested();
                File.Move(tmp, path, true);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return new(result, "FFXIV Collect loaded. Could not save the local cache.");
            }
            finally { try { File.Delete(tmp); } catch { } }
            return new(result, $"FFXIV Collect · {result.Count:N0} records loaded");
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new(prior ?? [], prior == null ? "FFXIV Collect unavailable. Using native data." :
                $"FFXIV Collect unavailable. Using old cache from {seen:d} UTC.");
        }
    }
}
