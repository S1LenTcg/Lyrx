namespace Musebase.Android.Services;

// Metadata and PlaybackState arrive independently. Keep the raw sample separate
// from the local clock so polling the same stale state cannot undo a track change.
internal sealed class MediaSessionClock
{
    private const long EndGraceMs = 10_000;
    private long? _endObservedAt;
    private string? _title;
    private string? _artist;
    private string? _album;
    private long? _duration;
    private (long Position, long Clock)? _lastReport;
    private long _position = -1;
    private long _clock;
    private float _speed;
    private bool _playing;
    private bool _awaitingNewTrackPosition;
    private long? _recentJumpAt;

    internal bool Estimating { get; private set; }
    internal bool WaitingAtEnd { get; private set; }

    internal (long Position, long Clock) Observe(string title, long position, long timestamp,
        bool playing, float speed, long now, long? durationMs = null, string? artist = null, string? album = null)
    {
        // A late artist tag is metadata completion, but two known artists can
        // have different recordings of the same title.
        var hasArtist = !string.IsNullOrWhiteSpace(artist);
        var hasAlbum = !string.IsNullOrWhiteSpace(album);
        var changed = _title != null && (!string.Equals(_title, title, StringComparison.OrdinalIgnoreCase)
            || (hasArtist && _artist != null && !string.Equals(_artist, artist, StringComparison.OrdinalIgnoreCase))
            || (hasAlbum && _album != null && !string.Equals(_album, album, StringComparison.OrdinalIgnoreCase))
            || (durationMs is > 0 && _duration is > 0 && Math.Abs(durationMs.Value - _duration.Value) > 3000));
        var reportedClock = timestamp > 0 && timestamp <= now ? timestamp : now;
        var samePosition = _lastReport?.Position == position;
        // A session may extrapolate the previous song's position on every read.
        // Only reject that timeline during handover, never on ordinary seeks.
        var handover = changed || _awaitingNewTrackPosition;
        // The only sample for the previous track may have been its initial zero.
        // Compare the projected position at handover, not the old raw position.
        var oldTimeline = handover && _playing && _lastReport is { } prior &&
            position > 1500 && reportedClock >= prior.Clock &&
            Math.Abs(position - prior.Position - (reportedClock - prior.Clock) * (double)_speed) <= 250;
        // The old position may already be clamped to the new (shorter) duration.
        var atEnd = handover && playing && durationMs > 0 && position >= durationMs;
        var elapsed = _playing ? Math.Max(0, now - _clock) : 0;
        var current = _position < 0 ? -1 : _position + (long)(elapsed * (double)_speed);

        // A seek or resume can reach us just before the corresponding title.
        // Remember only an actual discontinuity, never an initial attachment
        // or a poll advancing along the old timeline. Consume it on one switch.
        var progressFirst = changed && _recentJumpAt is long jump && now - jump <= 2500;
        var stale = handover && (atEnd || (!progressFirst && (samePosition || oldTimeline)));
        if (handover || !playing || position < 0)
            _recentJumpAt = null;
        else if (_playing && !Estimating && current >= 0 && !samePosition
            && timestamp > _lastReport?.Clock && timestamp <= now
            && Math.Abs(position + (now - timestamp) * (double)speed - current) > 1500)
            _recentJumpAt = timestamp;

        // NetEase can report the same small nonzero offset on successive starts.
        // An unchanged timestamp is just a poll, even after the duration expires.
        var replay = !changed && playing && position is >= 0 and <= 1500 && durationMs > position && current >= durationMs
            && timestamp > _lastReport?.Clock && timestamp <= now;
        if (replay)
        {
            _position = position;
            _clock = timestamp;
            Estimating = false;
        }
        else if (changed && (position < 0 || stale))
        {
            // If playback reset just before the title arrived, retain that small head start.
            _position = samePosition && !Estimating && current is >= 0 and <= 1500 ? current : 0;
            _clock = now;
            Estimating = true;
        }
        else if (position < 0 || stale)
        {
            // Freeze while paused/buffering and resume from the same point. An unknown
            // position on initial attachment gives us no trustworthy starting point.
            _position = current;
            _clock = now;
            Estimating = current >= 0;
        }
        // Repeated zero with a fresh timestamp must not restart the intro on each poll.
        else if (!samePosition || playing != _playing || speed != _speed || !playing
            || (Estimating && timestamp > _lastReport?.Clock && timestamp <= now))
        {
            _position = position;
            // A reset position can arrive with the previous track's timestamp.
            _clock = handover && reportedClock <= _lastReport?.Clock ? now : reportedClock;
            Estimating = false;
        }

        if (position >= 0) _lastReport = (position, reportedClock);
        _awaitingNewTrackPosition = handover && Estimating;
        if (changed || hasArtist) _artist = hasArtist ? artist : null;
        if (changed || hasAlbum) _album = hasAlbum ? album : null;
        if (changed || durationMs > 0) _duration = durationMs;
        _title = title;
        _playing = playing;
        _speed = speed;

        // Android may re-stamp a clamped end position at every poll. Measure how
        // long we actually observe the end, independent of the reported timestamp.
        var projected = _position + Math.Max(0, now - _clock) * (double)_speed;
        if (changed || !playing || durationMs is not > 0 || _position < 0 || projected < durationMs)
            _endObservedAt = null;
        else
            _endObservedAt ??= now;
        WaitingAtEnd = now - _endObservedAt >= EndGraceMs;
        return (_position, _clock);
    }
}
