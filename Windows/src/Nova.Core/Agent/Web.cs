using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Nova.Core.Agent;

/// <summary>Public web reading over plain HTTPS: search results, page text, store prices, news headlines and weather.</summary>
public static class Web
{
    public sealed record Result(string Title, string Url, string Snippet, string? Price = null, bool Sponsored = false);
    public sealed record Headline(string Title, string Url, string Source, DateTime? Date);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = true };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-IN,en;q=0.9");
        return client;
    }

    public static string Text(string html)
    {
        var text = Regex.Replace(html, @"(?is)<(script|style|noscript|svg|head)[^>]*>.*?</\1>", " ");
        text = Regex.Replace(text, @"(?i)<br\s*/?>|</(p|div|li|h\d|tr)>", "\n");
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[ \t\r\f]+", " ");
        return Regex.Replace(text, @"\n\s*\n+", "\n").Trim();
    }

    /// <summary>Search results from DuckDuckGo's plain HTML page. Only the query is sent.</summary>
    public static async Task<List<Result>> SearchAsync(string query, CancellationToken cancel = default)
    {
        var html = await Http.GetStringAsync("https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query), cancel);
        var results = new List<Result>();
        foreach (Match m in Regex.Matches(html, @"(?s)class=""result__a""[^>]*href=""([^""]+)""[^>]*>(.*?)</a>.*?class=""result__snippet""[^>]*>(.*?)</a>"))
        {
            var href = WebUtility.HtmlDecode(m.Groups[1].Value);
            var uddg = Regex.Match(href, @"uddg=([^&]+)");
            if (uddg.Success) href = Uri.UnescapeDataString(uddg.Groups[1].Value);
            if (!href.StartsWith("http") || href.Contains("duckduckgo.com/y.js")) continue;
            results.Add(new Result(Text(m.Groups[2].Value), href, Text(m.Groups[3].Value)));
            if (results.Count >= 8) break;
        }
        return results;
    }

    public static async Task<string> ReadAsync(string url, CancellationToken cancel = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new LinkException("Only http and https pages can be read.");
        var html = await Http.GetStringAsync(uri, cancel);
        var title = Regex.Match(html, @"(?is)<title[^>]*>(.*?)</title>").Groups[1].Value;
        var body = Text(html);
        return (Text(title) + "\n" + (body.Length > 12_000 ? body[..12_000] : body)).Trim();
    }

    public static Uri StoreSearchUrl(string product, string host) =>
        new(host == "flipkart.com" ? $"https://www.flipkart.com/search?q={Uri.EscapeDataString(product)}" : $"https://www.{host}/s?k={Uri.EscapeDataString(product)}");

    /// <summary>Product titles and prices from a store's public search page. Throws STORE_BUSY when the store refuses.</summary>
    public static async Task<List<Result>> ShopAsync(string product, string host, CancellationToken cancel = default)
    {
        using var response = await Http.GetAsync(StoreSearchUrl(product, host), cancel);
        var html = await response.Content.ReadAsStringAsync(cancel);
        if ((int)response.StatusCode is 503 or 429 || Regex.IsMatch(html, "(?i)captcha|not a robot|automated access"))
            throw new LinkException($"STORE_BUSY: {host} is limiting visits right now.");
        var results = new List<Result>();
        if (host.StartsWith("amazon"))
        {
            foreach (Match card in Regex.Matches(html, @"(?s)data-component-type=""s-search-result""(.*?)(?=data-component-type=""s-search-result""|$)"))
            {
                var block = card.Groups[1].Value;
                var asin = Regex.Match(block, @"data-asin=""([A-Z0-9]{10})""").Groups[1].Value;
                var title = Text(Regex.Match(block, @"(?s)<h2[^>]*>(.*?)</h2>").Groups[1].Value);
                var price = Regex.Match(block, @"class=""a-price-whole"">([\d,]+)").Groups[1].Value;
                if (title.Length == 0 || price.Length == 0) continue;
                var symbol = host == "amazon.in" ? "₹" : host == "amazon.co.uk" ? "£" : "$";
                results.Add(new Result(title, asin.Length > 0 ? $"https://www.{host}/dp/{asin}" : StoreSearchUrl(product, host).ToString(), "",
                    symbol + price, block.Contains("Sponsored")));
                if (results.Count >= 6) break;
            }
        }
        else
        {
            foreach (Match m in Regex.Matches(html, @"(?s)<a[^>]+href=""(/[^""]+/p/itm[^""]+)""[^>]*>(.*?)</a>"))
            {
                var title = Text(m.Groups[2].Value);
                var after = html.Substring(m.Index, Math.Min(2500, html.Length - m.Index));
                var price = Regex.Match(after, @"₹[\d,]+").Value;
                if (title.Length < 8 || price.Length == 0 || results.Any(r => r.Title == title)) continue;
                results.Add(new Result(title, "https://www.flipkart.com" + WebUtility.HtmlDecode(m.Groups[1].Value).Split('?')[0], "", price));
                if (results.Count >= 6) break;
            }
        }
        if (results.Count == 0) throw new LinkException($"STORE_BUSY: {host} did not show products to NOVA's check.");
        return results;
    }

    public static double? Number(string? price) =>
        price is null ? null : double.TryParse(new string(price.Where(c => char.IsDigit(c) || c == '.').ToArray()), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Recent headlines from Google News' public RSS feed. Only the search words are sent.</summary>
    public static async Task<List<Headline>> HeadlinesAsync(string query, CancellationToken cancel = default)
    {
        var topic = string.Join(' ', Regex.Replace(query, @"(?i)\b(the\s+)?(latest|news|headlines?|today'?s?|this week|breaking|about|on|look up|find)\b", " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var region = RegionInfo.CurrentRegion.TwoLetterISORegionName;
        var url = $"https://news.google.com/rss/search?q={Uri.EscapeDataString((topic.Length == 0 ? query : topic) + " when:7d")}&hl=en-{region}&gl={region}&ceid={region}:en";
        try
        {
            var xml = XDocument.Parse(await Http.GetStringAsync(url, cancel));
            return xml.Descendants("item").Take(8).Select(item => new Headline(
                (string?)item.Element("title") ?? "", (string?)item.Element("link") ?? "", (string?)item.Element("source") ?? "",
                DateTime.TryParse((string?)item.Element("pubDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null))
                .Where(h => h.Title.Length > 0).ToList();
        }
        catch (OperationCanceledException) { throw; }
        catch { return []; }
    }

    /// <summary>Today's weather from Open-Meteo. Only the city name and its coordinates are sent.</summary>
    public static async Task<string?> WeatherAsync(string city, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(city)) return null;
        try
        {
            using var geo = JsonDocument.Parse(await Http.GetStringAsync($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city.Trim())}&count=1", cancel));
            if (!geo.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
            var place = results[0];
            var lat = place.GetProperty("latitude").GetDouble().ToString(CultureInfo.InvariantCulture);
            var lon = place.GetProperty("longitude").GetDouble().ToString(CultureInfo.InvariantCulture);
            using var forecast = JsonDocument.Parse(await Http.GetStringAsync(
                $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=1", cancel));
            var current = forecast.RootElement.GetProperty("current");
            var daily = forecast.RootElement.GetProperty("daily");
            var line = $"{place.GetProperty("name").GetString()}: {Math.Round(current.GetProperty("temperature_2m").GetDouble())}°C, {Describe(current.GetProperty("weather_code").GetInt32())}";
            line += $", high {Math.Round(daily.GetProperty("temperature_2m_max")[0].GetDouble())}° / low {Math.Round(daily.GetProperty("temperature_2m_min")[0].GetDouble())}°";
            if (daily.GetProperty("precipitation_probability_max")[0].ValueKind == JsonValueKind.Number)
                line += $", {daily.GetProperty("precipitation_probability_max")[0].GetInt32()}% chance of rain";
            return line;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private static string Describe(int code) => code switch
    {
        0 => "clear", 1 or 2 => "partly cloudy", 3 => "cloudy", 45 or 48 => "foggy", >= 51 and <= 57 => "drizzle",
        >= 61 and <= 67 or >= 80 and <= 82 => "rain", >= 71 and <= 77 or 85 or 86 => "snow", >= 95 => "thunderstorms", _ => "mixed",
    };

    /// <summary>The first real video for a search, so YouTube opens playing it.</summary>
    public static async Task<string?> FirstYouTubeVideoAsync(string query, CancellationToken cancel = default)
    {
        try
        {
            var html = await Http.GetStringAsync("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query), cancel);
            var id = Regex.Match(html, @"""videoId"":""([A-Za-z0-9_-]{11})""");
            return id.Success ? $"https://www.youtube.com/watch?v={id.Groups[1].Value}" : null;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    public static async Task<string> FingerprintAsync(string url, CancellationToken cancel = default)
    {
        var text = Text(await Http.GetStringAsync(url, cancel));
        return $"{(uint)text.GetHashCode()}:{text.Length}";
    }
}

/// <summary>Watches a product price or a web page and alerts when it crosses a target or changes.</summary>
public static class Watchers
{
    public sealed class Target
    {
        public string? Product { get; set; }
        public string? Store { get; set; }
        public string? Url { get; set; }
        public double? Below { get; set; }
        public string? Last { get; set; }
    }

    public static (Target Target, string Interval)? Parse(string text)
    {
        var lower = text.ToLowerInvariant();
        var every = Regex.Match(lower, @"every\s+(\d+)\s*(hour|hr|minute|min|day)s?");
        string? interval = every.Success ? $"every {every.Groups[1].Value} {every.Groups[2].Value}" : null;
        var url = Regex.Match(text, @"(?i)\b((?:https?://)?[a-z0-9-]+(?:\.[a-z0-9-]+)+(?:/\S*)?)");
        if (url.Success && Regex.IsMatch(lower, @"\b(changes?|updates?)\b|^(watch|monitor|keep an eye on)\s") && !Regex.IsMatch(lower, @"\b(price|cost|below|under)\b"))
        {
            var address = url.Groups[1].Value.StartsWith("http") ? url.Groups[1].Value : "https://" + url.Groups[1].Value;
            return (new Target { Url = address }, interval ?? "every 1 hour");
        }
        if (!Regex.IsMatch(lower, @"\b(tell me|let me know|alert me|notify me|watch|track|monitor)\b")) return null;
        var limit = Regex.Match(lower, @"(?:below|under|less than|drops? to|falls? to)\s*(?:rs\.?|inr|₹|\$|£|€)?\s*([\d,]+(?:\.\d+)?)\s*(k)?");
        if (!limit.Success || !double.TryParse(limit.Groups[1].Value.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)) return null;
        if (limit.Groups[2].Success) amount *= 1000;
        var product = text;
        foreach (var pattern in new[]
                 {
                     @"(?i)^(?:please\s+)?(?:tell me|let me know|alert me|notify me|watch|track|monitor)\s+(?:when|if)?\s*",
                     @"(?i)\b(the\s+)?price\s+of\s+", @"(?i)\s+(?:drops?|falls?|goes|is|gets)?\s*(?:below|under|less than|to)\s+.*$",
                     @"(?i)\s+(?:on|at|in)\s+(?:amazon(?:\.in|\.com|\.co\.uk)?|flipkart)\b", @"(?i)'?s?\s+price$",
                 })
            product = Regex.Replace(product, pattern, "");
        product = product.Trim(' ', '.', ',', '?', '!');
        if (product.Length == 0) return null;
        return (new Target { Product = product, Store = TaskPlanner.StoreName(lower) ?? TaskPlanner.DefaultAmazon, Below = amount }, interval ?? "every 6 hours");
    }

    public static string Describe(Target target) =>
        target.Product is { } p && target.Below is { } below ? $"the price of {p} on {target.Store} dropping below {below:0}" : $"changes to {target.Url}";

    /// <summary>One check. Returns an alert to show (or null) and the value to remember.</summary>
    public static async Task<(string? Alert, string? Value)> CheckAsync(Target target, CancellationToken cancel = default)
    {
        try
        {
            if (target.Product is { } product && target.Below is { } below)
            {
                var host = target.Store is null or "compare" ? TaskPlanner.DefaultAmazon : target.Store;
                var rows = await Web.ShopAsync(product, host, cancel);
                var best = rows.Where(r => !r.Sponsored && Web.Number(r.Price) is not null).OrderBy(r => Web.Number(r.Price)).FirstOrDefault();
                if (best is null) return (null, target.Last);
                var value = Web.Number(best.Price)!.Value.ToString("0", CultureInfo.InvariantCulture);
                return Web.Number(best.Price) < below ? ($"{product} is now {best.Price} on {host}: {LongMemory.Truncate(best.Title, 80)}\n{best.Url}", value) : (null, value);
            }
            if (target.Url is null) return (null, target.Last);
            var print = await Web.FingerprintAsync(target.Url, cancel);
            if (target.Last is { } last && last != print
                && int.TryParse(last.Split(':').Last(), out var oldCount) && int.TryParse(print.Split(':').Last(), out var newCount)
                && Math.Abs(oldCount - newCount) * 50 > Math.Max(oldCount, 1))
                return ($"{new Uri(target.Url).Host} changed. Open it to see what is new: {target.Url}", print);
            return (null, target.Last ?? print);
        }
        catch (OperationCanceledException) { throw; }
        catch { return (null, target.Last); }
    }
}
