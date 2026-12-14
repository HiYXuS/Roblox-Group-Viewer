using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace RobloxGroupViewer;

sealed record Me(long Id, string Name, string DisplayName);

sealed record PassRow(long Id, string Name, long? Price, bool? ForSale)
{
    public string Game { get; init; } = "";
}

sealed class GameRow
{
    public long UniverseId, RootPlaceId, Playing, Visits, Favorites, Up, Down, MaxPlayers;
    public long? Price;
    public string Name = "", Created = "", Updated = "", Genre = "", IconUrl = "";
}

sealed class GroupInfo
{
    public long Id;
    public string Name = "";
    public long MemberCount;
    public string RoleName = "";
    public long? Funds;
    public string? FundsError;
    public Image? Icon;
    public Task<GroupData>? LoadTask;
    public GroupData? Data;
}

sealed class GroupData
{
    public JsonNode? Details;
    public string? DetailsError;
    public Dictionary<string, JsonObject> Revenue = new();
    public Dictionary<string, string> RevenueErrors = new();
    public List<GameRow> Games = new();
    public string? GamesError;
    public List<JsonObject> Payouts = new();
    public string? PayoutsError;
    public List<PassRow>? Passes;
    public string? PassesError;
    public Task? PassesTask;
    public Dictionary<string, TxState> Tx = new();
}

sealed class TxState
{
    public List<JsonObject> Rows = new();
    public string? Next;
    public string? Error;
    public Task? Loading;
    public bool Loaded;
}

/// Small helpers for reading loosely-typed JSON without throwing.
static class J
{
    public static JsonNode? O(this JsonNode? n, string key) =>
        n is JsonObject o && o.TryGetPropertyValue(key, out var v) ? v : null;

    public static long? LN(this JsonNode? n, string key)
    {
        if (n.O(key) is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<double>(out var d)) return (long)Math.Round(d);
        if (v.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
        return null;
    }

    public static long L(this JsonNode? n, string key) => n.LN(key) ?? 0;

    public static string S(this JsonNode? n, string key)
    {
        var v = n.O(key);
        if (v is null) return "";
        if (v is JsonValue jv && jv.TryGetValue<string>(out var s)) return s;
        return v.ToJsonString();
    }

    public static bool? BN(this JsonNode? n, string key) =>
        n.O(key) is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    public static List<JsonObject> Arr(this JsonNode? n, string key) =>
        (n.O(key) as JsonArray)?.OfType<JsonObject>().ToList() ?? new();
}

/// Optional "remember me": the cookie is encrypted with Windows DPAPI (current user only).
static class CookieStore
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RobloxGroupViewer");
    static string FilePath => Path.Combine(Dir, "cookie.bin");
    static readonly byte[] Entropy = "RobloxGroupViewer.v1"u8.ToArray();

    public static void Save(string cookie)
    {
        Directory.CreateDirectory(Dir);
        var enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(cookie), Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(FilePath, enc);
    }

    public static string? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var dec = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(dec);
        }
        catch { return null; }
    }

    public static void Delete()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
    }
}
