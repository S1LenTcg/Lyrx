using System.Net;
using System.Runtime.CompilerServices;

namespace Musebase.Core.Search;

/// <summary>歌词提供者通用接口。LyricsKit 的 LyricsProvider 移植版。</summary>
public interface ILyricsProvider
{
    string ServiceName { get; }

    /// <summary>搜索 → 按候选获取歌词。按到达顺序流式产出。</summary>
    IAsyncEnumerable<Lyrics> GetLyricsAsync(LyricsSearchRequest request, CancellationToken ct = default);
}

/// <summary>
/// 基于令牌(搜索结果条目)的提供者基类。LyricsKit 的 _LyricsProvider 移植版。
/// 单个候选获取失败不影响其他候选，临时网络故障由聚合层统一判断是否重试。
/// </summary>
public abstract class LyricsProviderBase<TToken> : ILyricsProvider
{
    public abstract string ServiceName { get; }

    protected abstract Task<IReadOnlyList<TToken>> SearchAsync(LyricsSearchRequest request, CancellationToken ct);

    protected abstract Task<Lyrics?> FetchAsync(TToken token, CancellationToken ct);

    public async IAsyncEnumerable<Lyrics> GetLyricsAsync(
        LyricsSearchRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        IReadOnlyList<TToken> tokens;
        try
        {
            tokens = await SearchAsync(request, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (!LyricsHttp.IsTransient(e, ct))
        {
            // 单个提供者搜索失败不应阻断整体搜索，静默结束
            yield break;
        }

        // 候选并行获取，按搜索顺序产出
        var fetchTasks = tokens.Take(request.Limit)
            .Select(t => FetchAsync(t, ct))
            .ToList();

        Exception? transient = null;
        foreach (var task in fetchTasks)
        {
            Lyrics? lyrics = null;
            try
            {
                lyrics = await task.ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (LyricsHttp.IsTransient(e, ct)) transient = e;
            }
            if (lyrics is null) continue;

            lyrics.Metadata.ServiceName = ServiceName;
            lyrics.Metadata.Request = request;
            yield return lyrics;
        }
        if (transient is not null) throw transient;
    }
}

/// <summary>提供者共用的 HttpClient (连接复用)</summary>
public static class LyricsHttp
{
    internal static bool IsTransient(Exception error, CancellationToken ct) =>
        !ct.IsCancellationRequested && error is OperationCanceledException or TimeoutException
            or HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout
                or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout };

    public static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false, // Cookie 由各提供者手动管理 (NetEase 2-pass)
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };
}
