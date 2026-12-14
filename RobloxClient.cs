using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace RobloxGroupViewer;

sealed class ApiException : Exception
{
    public HttpStatusCode Status { get; }
    public ApiException(HttpStatusCode status, string message) : base(message) => Status = status;
}

/// Attaches the cookie only to HTTPS GET requests for roblox.com hosts. Anything else is refused,
/// so the cookie can never be sent somewhere else and the tool can never change anything.
sealed class RobloxOnlyHandler : DelegatingHandler
{
    readonly string _cookie;
    public RobloxOnlyHandler(string cookie, HttpMessageHandler inner) : base(inner) => _cookie = cookie;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var u = req.RequestUri ?? throw new InvalidOperationException("No URL.");
        bool robloxHost = u.Host.Equals("roblox.com", StringComparison.OrdinalIgnoreCase)
                          || u.Host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase);
        if (u.Scheme != Uri.UriSchemeHttps || !robloxHost)
            throw new InvalidOperationException($"Blocked request to non-Roblox host: {u.Host}");
        if (req.Method != HttpMethod.Get)
            throw new InvalidOperationException("This tool is read-only.");
        req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + _cookie);
        return base.SendAsync(req, ct);
    }
}

sealed class RobloxClient : IDisposable
{
    readonly HttpClient _http;
    readonly SemaphoreSlim _gate = new(4); // max parallel requests, keeps us under rate limits

    public RobloxClient(string cookie)
    {
        var inner = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false, // a redirect must never carry the cookie elsewhere
            AutomaticDecompression = DecompressionMethods.All,
        };
        _http = new HttpClient(new RobloxOnlyHandler(cookie, inner)) { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("RobloxGroupViewer/1.0");
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public void Dispose() => _http.Dispose();

    public async Task<JsonNode> GetAsync(string url)
    {
        for (int attempt = 0; ; attempt++)
        {
            HttpResponseMessage resp;
            await _gate.WaitAsync();
            try { resp = await _http.GetAsync(url); }
            finally { _gate.Release(); }

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync();
                if (resp.IsSuccessStatusCode)
                    return string.IsNullOrWhiteSpace(body) ? new JsonObject() : (JsonNode.Parse(body) ?? new JsonObject());

                int code = (int)resp.StatusCode;
                if ((code == 429 || code >= 500) && attempt < 4)
                {
                    var delay = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, attempt + 1));
                    if (delay > TimeSpan.FromSeconds(30)) delay = TimeSpan.FromSeconds(30);
                    await Task.Delay(delay);
                    continue;
                }
                throw new ApiException(resp.StatusCode, Describe(resp.StatusCode, body));
            }
        }
    }

    static string Describe(HttpStatusCode code, string body)
    {
        string? msg = null;
        try { msg = JsonNode.Parse(body).O("errors") is JsonArray a && a.Count > 0 ? a[0].S("message") : null; } catch { }
        string basic = (int)code switch
        {
            401 => "Not authorized (cookie invalid or expired)",
            403 => "Forbidden (no permission)",
            404 => "Not found",
            429 => "Rate limited by Roblox, try again in a minute",
            301 or 302 or 307 or 308 => "Endpoint moved",
            _ => $"HTTP {(int)code}",
        };
        return string.IsNullOrWhiteSpace(msg) ? basic : $"{basic}: {msg}";
    }

    async Task<List<JsonObject>> PaginateAsync(string baseUrl, int maxPages = 25)
    {
        var all = new List<JsonObject>();
        string? cursor = null;
        for (int p = 0; p < maxPages; p++)
        {
            var url = cursor == null ? baseUrl : $"{baseUrl}&cursor={Uri.EscapeDataString(cursor)}";
            var j = await GetAsync(url);
            all.AddRange(j.Arr("data"));
            cursor = j.S("nextPageCursor");
            if (string.IsNullOrEmpty(cursor)) break;
        }
        return all;
    }

    // ---- Account -------------------------------------------------------------------------

    public async Task<Me> GetMeAsync()
    {
        var j = await GetAsync("https://users.roblox.com/v1/users/authenticated");
        return new Me(j.L("id"), j.S("name"), j.S("displayName"));
    }

    public async Task<long> GetUserRobuxAsync(long userId) =>
        (await GetAsync($"https://economy.roblox.com/v1/users/{userId}/currency")).L("robux");

    public async Task<List<JsonObject>> GetGroupRolesAsync(long userId) =>
        (await GetAsync($"https://groups.roblox.com/v1/users/{userId}/groups/roles?includeLocked=true")).Arr("data");

    // ---- Groups --------------------------------------------------------------------------

    public Task<JsonNode> GetGroupDetailsAsync(long groupId) =>
        GetAsync($"https://groups.roblox.com/v1/groups/{groupId}");

    public async Task<long> GetGroupFundsAsync(long groupId) =>
        (await GetAsync($"https://economy.roblox.com/v1/groups/{groupId}/currency")).L("robux");

    /// timeFrame: Day, Week, Month, Year
    public async Task<JsonObject> GetRevenueSummaryAsync(long groupId, string timeFrame) =>
        (await GetAsync($"https://economy.roblox.com/v1/groups/{groupId}/revenue/summary/{timeFrame}")) as JsonObject ?? new JsonObject();

    public async Task<List<JsonObject>> GetPayoutsAsync(long groupId) =>
        (await GetAsync($"https://economy.roblox.com/v1/groups/{groupId}/payouts")).Arr("data");

    public async Task<Dictionary<long, string>> GetGroupIconsAsync(IEnumerable<long> groupIds)
    {
        var map = new Dictionary<long, string>();
        foreach (var chunk in groupIds.Distinct().Chunk(50))
        {
            var j = await GetAsync($"https://thumbnails.roblox.com/v1/groups/icons?groupIds={string.Join(",", chunk)}&size=150x150&format=Png&isCircular=false");
            foreach (var d in j.Arr("data")) map[d.L("targetId")] = d.S("imageUrl");
        }
        return map;
    }

    public async Task<(List<JsonObject> rows, string? next)> GetTransactionsAsync(long groupId, string type, string? cursor)
    {
        string q = $"?limit=100&transactionType={Uri.EscapeDataString(type)}" + (cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
        JsonNode j;
        try { j = await GetAsync($"https://apis.roblox.com/transaction-records/v1/groups/{groupId}/transactions{q}"); }
        catch (ApiException) { j = await GetAsync($"https://economy.roblox.com/v2/groups/{groupId}/transactions{q}"); }
        var next = j.S("nextPageCursor");
        return (j.Arr("data"), string.IsNullOrEmpty(next) ? null : next);
    }

    // ---- Games ---------------------------------------------------------------------------

    public async Task<List<GameRow>> GetGroupGamesAsync(long groupId)
    {
        List<JsonObject> raw;
        try { raw = await PaginateAsync($"https://games.roblox.com/v2/groups/{groupId}/games?accessFilter=All&limit=100&sortOrder=Desc"); }
        catch (ApiException) { raw = await PaginateAsync($"https://games.roblox.com/v2/groups/{groupId}/games?accessFilter=Public&limit=100&sortOrder=Desc"); }

        var games = new Dictionary<long, GameRow>();
        foreach (var g in raw)
        {
            long id = g.L("id");
            if (id == 0 || games.ContainsKey(id)) continue;
            games[id] = new GameRow
            {
                UniverseId = id,
                Name = g.S("name"),
                RootPlaceId = g.O("rootPlace").L("id"),
                Visits = g.L("placeVisits"),
                Created = g.S("created"),
                Updated = g.S("updated"),
            };
        }

        foreach (var chunk in games.Keys.Chunk(50))
        {
            var ids = string.Join(",", chunk);
            try
            {
                var j = await GetAsync($"https://games.roblox.com/v1/games?universeIds={ids}");
                foreach (var d in j.Arr("data"))
                {
                    if (!games.TryGetValue(d.L("id"), out var g)) continue;
                    g.Playing = d.L("playing");
                    g.Visits = Math.Max(g.Visits, d.L("visits"));
                    g.Favorites = d.L("favoritedCount");
                    g.MaxPlayers = d.L("maxPlayers");
                    g.Genre = d.S("genre");
                    g.Price = d.LN("price");
                    if (g.RootPlaceId == 0) g.RootPlaceId = d.L("rootPlaceId");
                    if (d.S("created").Length > 0) g.Created = d.S("created");
                    if (d.S("updated").Length > 0) g.Updated = d.S("updated");
                }
            }
            catch (ApiException) { }
            try
            {
                var j = await GetAsync($"https://games.roblox.com/v1/games/votes?universeIds={ids}");
                foreach (var d in j.Arr("data"))
                    if (games.TryGetValue(d.L("id"), out var g)) { g.Up = d.L("upVotes"); g.Down = d.L("downVotes"); }
            }
            catch (ApiException) { }
            try
            {
                var j = await GetAsync($"https://thumbnails.roblox.com/v1/games/icons?universeIds={ids}&returnPolicy=PlaceHolder&size=150x150&format=Png&isCircular=false");
                foreach (var d in j.Arr("data"))
                    if (games.TryGetValue(d.L("targetId"), out var g)) g.IconUrl = d.S("imageUrl");
            }
            catch (ApiException) { }
        }
        return games.Values.ToList();
    }

    public async Task<List<PassRow>> GetGamePassesAsync(long universeId)
    {
        try
        {
            var list = new List<PassRow>();
            string? token = null;
            for (int p = 0; p < 20; p++)
            {
                var url = $"https://apis.roblox.com/game-passes/v1/universes/{universeId}/game-passes?passView=Full&pageSize=100"
                          + (token == null ? "" : "&pageToken=" + Uri.EscapeDataString(token));
                var j = await GetAsync(url);
                foreach (var g in j.Arr("gamePasses"))
                    list.Add(new PassRow(g.LN("gamePassId") ?? g.L("id"), FirstNonEmpty(g.S("displayName"), g.S("name")), g.LN("price"), g.BN("isForSale")));
                token = j.S("nextPageToken");
                if (string.IsNullOrEmpty(token)) break;
            }
            return list;
        }
        catch (ApiException)
        {
            var rows = await PaginateAsync($"https://games.roblox.com/v1/games/{universeId}/game-passes?limit=100&sortOrder=Asc");
            return rows.Select(g => new PassRow(g.L("id"), FirstNonEmpty(g.S("displayName"), g.S("name")), g.LN("price"), g.LN("price") != null)).ToList();
        }
    }

    static string FirstNonEmpty(params string[] s) => s.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
}
