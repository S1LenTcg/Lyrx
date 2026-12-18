using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Musebase.Core.Search;

/// <summary>缺失的专辑和时长允许后补。播放器之间的时长舍入差异不应拆成两个版本。</summary>
public readonly record struct LyricsCacheIdentity(string SongKey, string? Album, long? DurationMs)
{
    public static LyricsCacheIdentity Create(string title, string artist, string? album = null, TimeSpan? duration = null) =>
        new(LyricsCacheStore.MakeKey(title, artist),
            string.IsNullOrWhiteSpace(album) ? null : album.Trim(),
            duration is { TotalMilliseconds: > 0 } d ? (long)d.TotalMilliseconds : null);

    public bool Matches(LyricsCacheIdentity other) =>
        SongKey == other.SongKey
        && (Album is null || other.Album is null || string.Equals(Album, other.Album, StringComparison.OrdinalIgnoreCase))
        && (DurationMs is not long a || other.DurationMs is not long b || Math.Abs(a - b) <= 3000);

    public LyricsCacheIdentity WithMissingFrom(LyricsCacheIdentity other) =>
        new(SongKey, Album ?? other.Album, DurationMs ?? other.DurationMs);
}

/// <summary>
/// 首个版本沿用标题和歌手组成的旧键，其他版本使用独立行，旧客户端仍能读取原记录。
/// 由于整体保存含翻译附件的扩展 LRC 文本，
/// 缓存命中时无需网络（含离线）即可立即显示。
/// </summary>
public sealed class LyricsCacheStore : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _lock = new();

    public LyricsCacheStore(string dbPath)
    {
        var fullPath = Path.GetFullPath(dbPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
        };
        _connection = new SqliteConnection(csb.ConnectionString);
        _connection.Open();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS lyrics_cache (
                key             TEXT PRIMARY KEY,
                lrc             TEXT NOT NULL,
                service         TEXT,
                is_manual       INTEGER NOT NULL DEFAULT 0,
                checked_sources TEXT,
                updated_at      TEXT NOT NULL DEFAULT (datetime('now'))
            );
            """;
        cmd.ExecuteNonQuery();
        EnsureExtraColumns();
    }

    private void EnsureExtraColumns()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = _connection.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(lyrics_cache);";
            using var reader = info.ExecuteReader();
            while (reader.Read())
                existing.Add(reader.GetString(1));
        }

        if (!existing.Contains("is_manual"))
        {
            using var alter = _connection.CreateCommand();
            alter.CommandText = "ALTER TABLE lyrics_cache ADD COLUMN is_manual INTEGER NOT NULL DEFAULT 0;";
            alter.ExecuteNonQuery();
        }
        if (!existing.Contains("checked_sources"))
        {
            using var alter = _connection.CreateCommand();
            alter.CommandText = "ALTER TABLE lyrics_cache ADD COLUMN checked_sources TEXT;";
            alter.ExecuteNonQuery();
        }
        foreach (var column in new[] { "song_key TEXT", "album TEXT", "duration_ms INTEGER" })
        {
            if (existing.Contains(column.Split(' ')[0])) continue;
            using var alter = _connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE lyrics_cache ADD COLUMN {column};";
            alter.ExecuteNonQuery();
        }
        using var index = _connection.CreateCommand();
        index.CommandText = "CREATE INDEX IF NOT EXISTS lyrics_song_key ON lyrics_cache(song_key)";
        index.ExecuteNonQuery();
    }

    /// <summary>搜索键规范化：转小写 + 空白压缩</summary>
    public static string MakeKey(string title, string artist) =>
        $"{Normalize(title)}|{Normalize(artist)}";

    private static string Normalize(string s) =>
        string.Join(' ', s.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    // 只在同名同歌手的少量候选中匹配。缺少元数据且无法区分时不猜测，不覆盖已有版本。
    private (string? Key, LyricsCacheIdentity Identity, bool HasRows, bool Ambiguous) Find(LyricsCacheIdentity requested)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT key, album, duration_ms FROM lyrics_cache WHERE key = $k OR song_key = $k";
        cmd.Parameters.AddWithValue("$k", requested.SongKey);
        using var reader = cmd.ExecuteReader();
        bool hasRows = false;
        string? key = null;
        var identity = requested;
        int best = -1;
        while (reader.Read())
        {
            hasRows = true;
            var stored = new LyricsCacheIdentity(requested.SongKey,
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2));
            if (!stored.Matches(requested)) continue;
            var score = ((stored.Album is null) == (requested.Album is null) ? 1 : 0)
                + (stored.DurationMs.HasValue == requested.DurationMs.HasValue ? 1 : 0);
            if (score < best) continue;
            key = score == best ? null : reader.GetString(0);
            best = score;
            identity = stored;
        }
        return (key, key is null ? requested : identity, hasRows, key is null && best >= 0);
    }

    public Lyrics? Get(string title, string artist) => Get(LyricsCacheIdentity.Create(title, artist), out _, out _);

    public Lyrics? Get(LyricsCacheIdentity requested, out LyricsCacheIdentity resolved, out bool ambiguous)
    {
        lock (_lock)
        {
            var row = Find(requested);
            ambiguous = row.Ambiguous;
            resolved = row.Identity.WithMissingFrom(requested);
            if (row.Key is null) return null;
            if (resolved != row.Identity) BindMetadata(row.Key, requested);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT lrc, service, is_manual, checked_sources, updated_at FROM lyrics_cache WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", row.Key);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            var lyrics = Lyrics.Parse(reader.GetString(0));
            if (lyrics is null) return null;
            var service = reader.IsDBNull(1) ? "Cache" : reader.GetString(1);
            lyrics.Metadata.ServiceName = service;
            lyrics.Metadata.IsManualSelection = (!reader.IsDBNull(2) && reader.GetInt64(2) != 0)
                || string.Equals(service, "用户编辑", StringComparison.Ordinal);
            lyrics.Metadata.CheckedSources = reader.IsDBNull(3) ? null : reader.GetString(3);
            if (!reader.IsDBNull(4)
                && DateTime.TryParse(reader.GetString(4), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var updated))
            {
                lyrics.Metadata.CachedAtUtc = updated;
            }
            return lyrics;
        }
    }

    public void CompleteMetadata(LyricsCacheIdentity previous, LyricsCacheIdentity updated)
    {
        if (previous == updated || !previous.Matches(updated)) return;
        lock (_lock)
        {
            var row = Find(previous);
            if (row.Key is not null && row.Identity.Matches(updated)) BindMetadata(row.Key, updated);
        }
    }

    private void BindMetadata(string key, LyricsCacheIdentity track)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            UPDATE lyrics_cache SET album = coalesce(album, $a), duration_ms = coalesce(duration_ms, $d)
            WHERE key = $k AND ((album IS NULL AND $a IS NOT NULL) OR (duration_ms IS NULL AND $d IS NOT NULL))
            """;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$a", (object?)track.Album ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$d", (object?)track.DurationMs ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void Set(string title, string artist, Lyrics lyrics) => Set(LyricsCacheIdentity.Create(title, artist), lyrics);

    public void Set(LyricsCacheIdentity track, Lyrics lyrics)
    {
        lock (_lock)
        {
            var row = Find(track);
            // 等待播放器补全信息，避免用一个不确定的新版本遮住两条已编辑记录。
            if (row.Ambiguous)
            {
                if (lyrics.Metadata.IsManualSelection)
                    throw new InvalidOperationException("当前歌曲有多个版本，请等播放器补全专辑或时长后再保存。");
                return;
            }
            var identity = row.Identity.WithMissingFrom(track);
            var key = row.Key ?? (row.HasRows ? Guid.NewGuid().ToString("N") : track.SongKey);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO lyrics_cache (key, song_key, album, duration_ms, lrc, service, is_manual, checked_sources, updated_at)
                VALUES ($k, $song, $a, $d, $l, $s, $m, $c, datetime('now'))
                ON CONFLICT (key) DO UPDATE SET
                    album = $a, duration_ms = $d,
                    lrc = $l,
                    service = $s,
                    is_manual = $m,
                    checked_sources = $c,
                    updated_at = datetime('now')
                """;
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$song", track.SongKey);
            cmd.Parameters.AddWithValue("$a", (object?)identity.Album ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$d", (object?)identity.DurationMs ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$l", lyrics.ToString());
            cmd.Parameters.AddWithValue("$s", (object?)lyrics.Metadata.ServiceName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$m", lyrics.Metadata.IsManualSelection ? 1 : 0);
            cmd.Parameters.AddWithValue("$c", (object?)lyrics.Metadata.CheckedSources ?? DBNull.Value);
            cmd.ExecuteNonQuery();
            lyrics.Metadata.CachedAtUtc = DateTime.UtcNow;
        }
    }

    public void Remove(string title, string artist) => Remove(LyricsCacheIdentity.Create(title, artist));

    public void Remove(LyricsCacheIdentity track)
    {
        lock (_lock)
        {
            var row = Find(track);
            if (row.Key is null) return;
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "DELETE FROM lyrics_cache WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", row.Key);
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose() => _connection.Dispose();
}
