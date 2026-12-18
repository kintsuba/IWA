using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace IWA;

internal sealed record GuildSearch(
    string Title = "", string Author = "", string Tags = "", string ExcludedTags = "",
    string Keywords = "", bool TagsAny = false, bool KeywordsAny = false,
    int? Duration = null, int? Level = null, bool NewestFirst = true, bool HideBroken = false,
    int PageSize = 10, int Page = 1);

internal sealed record GuildPage(IReadOnlyList<GuildEntry> Entries, int Page, int PageCount);

internal sealed record GuildEntry(
    string Title, string Author, string Date, string Size, Uri DetailUrl,
    Uri? DistributionUrl = null, Uri? AuthorUrl = null, string Description = "",
    string Level = "", string Duration = "", IReadOnlyList<string>? Tags = null,
    string Note = "", bool IsBroken = false, string Requirements = "");

internal sealed class GuildQueryException(string key) : ArgumentException(key)
{
    internal string ResourceKey { get; } = key;
}

internal static class AdventureGuildClient
{
    internal static Uri HomeUrl { get; } = new("https://cardwirth.net/AdvGuild/");
    private static readonly Uri SearchUrl = new(HomeUrl, "bin/search.cgi");
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    private static readonly SemaphoreSlim RequestGate = new(1, 1);
    private static long _previousRequestTimestamp;
    private const int MaxResponseBytes = 1024 * 1024;
    private static readonly Encoding EucJp = CodePagesEncodingProvider.Instance.GetEncoding(51932,
        EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)!;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932,
        EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)!;
    private static readonly Regex RemovedBlocks = Pattern(@"<!--.*?-->|<(script|style)\b[^>]*>.*?</\1\s*>");
    private static readonly Regex Rows = Pattern(@"<tr\b[^>]*>(?<body>.*?)</tr\s*>");
    private static readonly Regex Cells = Pattern(@"<td\b[^>]*>(?<body>.*?)</td\s*>");
    private static readonly Regex Links = Pattern(@"<a\b(?<attrs>[^>]*?)>(?<body>.*?)</a\s*>");
    private static readonly Regex Href = Pattern("""\bhref\s*=\s*(?:"(?<val>[^"]*)"|'(?<val>[^']*)'|(?<val>[^\s"'<>]+))""");
    private static readonly Regex Breaks = Pattern(@"<(?:br\b[^>]*|/p\s*)>");
    private static readonly Regex Tags = Pattern(@"</?[a-z][^>]*>");
    private static readonly Regex LineSpace = Pattern(@"[^\S\r\n]+");
    private static readonly Regex SourceWhitespace = Pattern(@"\r\n|\r|\n");
    private static readonly Regex PageNumber = Pattern(@"\[\s*(?<page>[0-9]{1,6})\s*/\s*(?<count>[0-9]{1,6})\s*\]");
    private static readonly Regex SizePattern = Pattern(@"^[0-9][0-9.,]*\s*kB$");
    private static readonly Regex TitleWrapper = Pattern(@"^■\s*(?<val>.*?)\s*■$");
    private static readonly Regex InlineEmail = Pattern(@"[a-z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-z0-9.-]+\.[a-z]{2,}");
    private static Regex Pattern(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

    private static readonly GuildListingCache Listings = new(TimeProvider.System);

    public static Task<GuildPage> SearchAsync(GuildSearch query, CancellationToken cancellation, bool refresh = false)
    {
        string form = BuildSearchBody(query);
        return Listings.GetAsync(form, refresh, token => FetchListingAsync(form, token), cancellation);
    }

    private static async Task<GuildPage> FetchListingAsync(string form, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, SearchUrl)
        {
            Content = new StringContent(form, Encoding.ASCII, "application/x-www-form-urlencoded"),
        };
        // Content is ASCII percent escapes of EUC-JP bytes, not Unicode form data.
        request.Content.Headers.ContentType!.CharSet = null;
        return ParseList(await ReadAsync(request, cancellation).ConfigureAwait(false));
    }

    public static async Task<GuildEntry> DetailAsync(Uri link, CancellationToken cancellation)
    {
        if (!IsOfficialDetail(link))
            throw new InvalidOperationException("ギルドの作品詳細へのリンクではありません。");
        using var request = new HttpRequestMessage(HttpMethod.Get, link);
        return ParseDetail(await ReadAsync(request, cancellation).ConfigureAwait(false), link);
    }

    internal static string BuildSearchBody(GuildSearch query)
    {
        if (query.PageSize is < 1 or > 30 || query.Page is < 1 or > 10000 ||
            query.Duration is < 0 or > 4 || query.Level is < 0 or > 10)
            throw new ArgumentOutOfRangeException(nameof(query), "検索条件の範囲外です。");
        static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);
        var values = new List<(string Name, string Value)>
        {
            ("TITLE", query.Title), ("AUTHOR", query.Author), ("TYPE", query.Tags),
            ("AO", query.TagsAny ? "o" : "a"), ("NOTTYPE", query.ExcludedTags),
            ("ALLWORD", query.Keywords), ("AO2", query.KeywordsAny ? "o" : "a"),
            ("TIME", query.Duration is int duration ? Num(duration) : ""),
            ("LEVEL", query.Level is int level ? Num(level) : ""),
            ("SORT_DATE", query.NewestFirst ? "ON" : "OFF"),
            ("SEARCH_MODE", "LIST"), ("DISP_NUM", Num(query.PageSize)),
            ("PLACE", Num((query.Page - 1) * query.PageSize)), ("NOW_PAGE", Num(query.Page))
        };
        if (query.HideBroken) values.Add(("NOT_DEAD", "ON"));
        return string.Join("&", values.Select(field => field.Name + "=" + EncodeField(field.Value)));
    }

    private static string EncodeField(string value)
    {
        value = value.Trim();
        if (value.Length > 200)
            throw new GuildQueryException("Error.GuildLength");
        byte[] bytes;
        try { bytes = EucJp.GetBytes(value); }
        catch (EncoderFallbackException)
        {
            throw new GuildQueryException("Error.GuildEncoding");
        }
        var encoded = new StringBuilder(bytes.Length * 3);
        foreach (byte b in bytes)
        {
            if (b == 0x20) encoded.Append('+');
            else if (b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or
                     >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'_' or (byte)'.' or (byte)'*')
                encoded.Append((char)b);
            else encoded.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return encoded.ToString();
    }

    private static async Task<string> ReadAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await RequestGate.WaitAsync(timeout.Token).ConfigureAwait(false);
            try
            {
                if (_previousRequestTimestamp != 0)
                {
                    var delay = TimeSpan.FromMilliseconds(600) -
                        System.Diagnostics.Stopwatch.GetElapsedTime(_previousRequestTimestamp);
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay, timeout.Token).ConfigureAwait(false);
                }
                request.Headers.UserAgent.ParseAdd("CardWirth-IWA/1.0");
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                string? media = response.Content.Headers.ContentType?.MediaType;
                if (media is not ("text/html" or "application/xhtml+xml"))
                    throw new InvalidDataException("ギルドからHTMLを受け取れませんでした。");
                if (response.Content.Headers.ContentLength > MaxResponseBytes)
                    throw new InvalidDataException("ギルドから届いたページが大きすぎます。");
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using var buffer = new MemoryStream();
                byte[] chunk = new byte[8192];
                while (true)
                {
                    int read = await stream.ReadAsync(chunk.AsMemory(), timeout.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    if (buffer.Length + read > MaxResponseBytes)
                        throw new InvalidDataException("ギルドから届いたページが大きすぎます。");
                    buffer.Write(chunk, 0, read);
                }
                return DecodePage(buffer.ToArray(), response.Content.Headers.ContentType?.CharSet);
            }
            finally
            {
                _previousRequestTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
                RequestGate.Release();
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException("ギルドからの応答が時間内にありませんでした。");
        }
    }

    internal static string DecodePage(byte[] bytes, string? charset = null)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            string head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
            charset = Pattern("""\bcharset\s*=\s*["']?(?<value>[a-z0-9_-]+)""").Match(head).Groups["value"].Value;
        }
        return (charset.Trim('"', '\'').ToLowerInvariant() switch
        {
            "utf-8" or "utf8" => Encoding.UTF8,
            "shift_jis" or "shift-jis" or "windows-31j" or "cp932" => ShiftJis,
            _ => EucJp
        }).GetString(bytes);
    }

    // The Guild uses fixed legacy CGI templates. Parse only their recognized rows;
    // no author HTML or link other than the three public destinations reaches the UI.
    internal static GuildPage ParseList(string html)
    {
        html = RemovedBlocks.Replace(html, "");
        if (!html.Contains("検索結果が表示されています。", StringComparison.Ordinal))
            throw ChangedPage();
        if (html.Contains("シナリオが未登録です", StringComparison.Ordinal))
            return new GuildPage(Array.Empty<GuildEntry>(), 1, 1);
        if (!html.Contains("一覧表示", StringComparison.Ordinal)) throw ChangedPage();
        Match pagination = PageNumber.Match(html);
        if (!pagination.Success ||
            !int.TryParse(pagination.Groups["page"].Value, out int page) ||
            !int.TryParse(pagination.Groups["count"].Value, out int count) ||
            page < 1 || count < page || count > 10000)
            throw ChangedPage();
        var entries = new List<GuildEntry>();
        foreach (Match row in Rows.Matches(html))
        {
            string[] cells = Cells.Matches(row.Groups["body"].Value).Select(c => c.Groups["body"].Value).ToArray();
            if (cells.Length != 7) continue;
            Match scenario = Links.Match(cells[0]);
            if (!scenario.Success || !TryHref(scenario, out Uri? detail) || !IsOfficialDetail(detail!)) continue;
            string title = Plain(scenario.Groups["body"].Value);
            string author = AuthorName(Plain(cells[1]));
            if (title.Length == 0 || !SizePattern.IsMatch(Plain(cells[3]))) continue;
            bool broken = LinkMarkedBroken(cells[4]);
            entries.Add(new GuildEntry(title, author, Plain(cells[2]), Plain(cells[3]), detail!,
                broken ? null : FirstWebLink(cells[4]), FirstWebLink(cells[5]), IsBroken: broken));
        }
        if (entries.Count == 0) throw ChangedPage();
        return new GuildPage(entries, page, count);
    }

    internal static GuildEntry ParseDetail(string html, Uri detailUrl)
    {
        if (!IsOfficialDetail(detailUrl)) throw ChangedPage();
        html = RemovedBlocks.Replace(html, "");
        if (!html.Contains("検索結果が表示されています。", StringComparison.Ordinal)) throw ChangedPage();
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        string title = "";
        Uri? download = null;
        Uri? authorUrl = null;
        bool broken = false;
        bool inFirstWork = false;
        foreach (Match row in Rows.Matches(html))
        {
            foreach (Match cellMatch in Cells.Matches(row.Groups["body"].Value))
            {
                string cell = cellMatch.Groups["body"].Value;
                var header = TitleWrapper.Match(Plain(cell));
                if (header.Success)
                {
                    if (inFirstWork) goto FirstWorkComplete;
                    inFirstWork = true;
                    title = header.Groups["val"].Value;
                    download = FirstWebLink(cell);
                    broken = LinkMarkedBroken(cell);
                    continue;
                }
                if (!inFirstWork) continue;
                foreach (string label in new[] {"ファイル名", "サイズ", "更新日", "検索タグ", "所要時間",
                    "対象レベル", "前提条件", "作者名", "解説", "作者から一言"})
                {
                    string marker = "[" + label + "]";
                    int mark = cell.IndexOf(marker, StringComparison.Ordinal);
                    if (mark < 0) continue;
                    fields.TryAdd(label, cell[(mark + marker.Length)..]);
                    if (label == "作者名") authorUrl = FirstExternalWebLink(cell) ?? authorUrl;
                    break;
                }
                if (cell.Contains("作者のホームページへ", StringComparison.Ordinal))
                    authorUrl ??= FirstExternalWebLink(cell);
            }
        }
        FirstWorkComplete:
        string Field(string name) => fields.GetValueOrDefault(name, "");
        if (title.Length == 0 || !fields.ContainsKey("作者名")) throw ChangedPage();
        return new GuildEntry(title, AuthorName(Plain(Field("作者名"))), Plain(Field("更新日")),
            Plain(Field("サイズ")), detailUrl, broken ? null : download, authorUrl,
            Plain(Field("解説"), preserveBreaks: true), Plain(Field("対象レベル")), Plain(Field("所要時間")),
            Links.Matches(Field("検索タグ")).Select(a => Plain(a.Groups["body"].Value))
                .Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray(),
            Plain(Field("作者から一言"), preserveBreaks: true), broken, Plain(Field("前提条件")));
    }

    private static string Plain(string raw, bool preserveBreaks = false)
    {
        string text = SourceWhitespace.Replace(raw, " ");
        if (preserveBreaks) text = Breaks.Replace(text, "\n");
        text = WebUtility.HtmlDecode(Tags.Replace(text, ""));
        text = InlineEmail.Replace(text, "");
        return string.Join("\n", text.Split('\n').Select(line => LineSpace.Replace(line, " ").Trim())).Trim();
    }

    private static string AuthorName(string author) =>
        author.EndsWith(" さん", StringComparison.Ordinal) ? author[..^3].TrimEnd() : author;

    private static Uri? FirstWebLink(string cell)
    {
        foreach (Match a in Links.Matches(cell))
            if (TryHref(a, out Uri? target)) return target;
        return null;
    }

    private static Uri? FirstExternalWebLink(string cell)
    {
        foreach (Match a in Links.Matches(cell))
            if (TryHref(a, out Uri? target) && !target!.Host.Equals(HomeUrl.Host, StringComparison.OrdinalIgnoreCase))
                return target;
        return null;
    }

    private static bool LinkMarkedBroken(string cell) =>
        cell.Contains("リンク切れ", StringComparison.Ordinal) || cell.Contains("img_dead.", StringComparison.OrdinalIgnoreCase);

    private static bool TryHref(Match anchor, out Uri? target)
    {
        string link = WebUtility.HtmlDecode(Href.Match(anchor.Groups["attrs"].Value).Groups["val"].Value).Trim();
        if (link.Length == 0 || link.Length > 2048 || link.Any(char.IsControl) || link.Contains('\\') ||
            !Uri.TryCreate(SearchUrl, link, out target))
        {
            target = null;
            return false;
        }
        if (target.Scheme is not ("https" or "http") || target.UserInfo.Length > 0 ||
            !target.IsDefaultPort || target.IsLoopback || !target.Host.Contains('.'))
        {
            target = null;
            return false;
        }
        return true;
    }

    private static bool IsOfficialDetail(Uri link)
    {
        const string detailPrefix = "?SEARCH_MODE=DETAIL&TITLE=";
        return link.IsAbsoluteUri && link.Scheme == SearchUrl.Scheme && link.Host == SearchUrl.Host &&
               link.IsDefaultPort && link.UserInfo.Length == 0 && link.Fragment.Length == 0 &&
               link.AbsolutePath == SearchUrl.AbsolutePath &&
               link.Query.StartsWith(detailPrefix, StringComparison.OrdinalIgnoreCase) &&
               link.Query.Length > detailPrefix.Length && link.Query.IndexOf('&', detailPrefix.Length) < 0;
    }

    private static InvalidDataException ChangedPage() =>
        new("ギルドのページを読み取れませんでした。公式サイトで確認してください。");
}
