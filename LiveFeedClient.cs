using System.Globalization;
using System.Text.Json;
using GitHubZune;

internal sealed class LiveFeedClient : IFeedRefresh, IDisposable
{
    private readonly HttpClient http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
    })
    {
        MaxResponseContentBufferSize = 256 * 1024,
        Timeout = TimeSpan.FromSeconds(25),
    };
    private readonly Uri endpoint;
    private Task<FeedUpdate> pending;

    internal LiveFeedClient(int port) => endpoint = new Uri($"http://127.0.0.1:{port}/feed");

    internal bool IsRefreshing => pending != null;

    public void Start() => pending = FetchAsync();

    public FeedUpdate TakeResult()
    {
        if (pending == null || !pending.IsCompleted) return null;
        FeedUpdate result = pending.GetAwaiter().GetResult();
        pending = null;
        return result;
    }

    private async Task<FeedUpdate> FetchAsync()
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(endpoint);
            if (!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"Passerelle : HTTP {(int)response.StatusCode}.");
                return new FeedUpdate(response.StatusCode == System.Net.HttpStatusCode.BadGateway
                    ? "GitHub indisponible" : "synchro impossible");
            }

            using Stream content = await response.Content.ReadAsStreamAsync();
            using JsonDocument document = await JsonDocument.ParseAsync(content);
            JsonElement root = document.RootElement;
            DateTimeOffset syncedAt = root.GetProperty("syncedAt").GetDateTimeOffset();
            var items = new List<FeedItem>();
            foreach (JsonElement item in root.GetProperty("items").EnumerateArray())
            {
                items.Add(new FeedItem(item.GetProperty("isPullRequest").GetBoolean(),
                    item.GetProperty("isOpen").GetBoolean(), Text(item, "status"), Text(item, "reference"),
                    Text(item, "title"), Text(item, "author"), Text(item, "updated"), Text(item, "excerpt")));
            }
            Console.WriteLine($"Passerelle : {items.Count} entr\u00e9es ({syncedAt:O}).");
            return new FeedUpdate(items.ToArray(),
                syncedAt.ToUniversalTime().ToString("HH:mm:ss 'UTC'", CultureInfo.InvariantCulture));
        }
        catch (HttpRequestException error)
        {
            Console.Error.WriteLine($"Passerelle : {error.Message}");
            return new FeedUpdate("passerelle inaccessible");
        }
        catch (OperationCanceledException error)
        {
            Console.Error.WriteLine($"Passerelle : {error.Message}");
            return new FeedUpdate("d\u00e9lai d\u00e9pass\u00e9");
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or
                                      InvalidOperationException or FormatException or InvalidDataException)
        {
            Console.Error.WriteLine($"Flux invalide : {error.Message}");
            return new FeedUpdate("flux invalide");
        }
    }

    private static string Text(JsonElement item, string key) =>
        item.GetProperty(key).GetString() ?? throw new InvalidDataException($"Champ vide : {key}.");

    public void Dispose() => http.Dispose();
}
