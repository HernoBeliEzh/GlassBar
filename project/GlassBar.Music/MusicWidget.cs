using GlassBar.WidgetSdk;
using Windows.Media.Control;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace GlassBar.Music;

public sealed class MusicWidget : IGlassWidget, IConfigurableWidget
{
    public static IReadOnlyList<WidgetOption> Settings { get; } =
    [
        new(
            "autoHide",
            "Только во время воспроизведения",
            false,
            "При паузе плеер исчезнет и вернётся, когда музыка или видео продолжит играть."
        ),
        new(
            "lyrics",
            "Показывать текст песни",
            false,
            "Вместо названия появится текущая строка. Для поиска текста GlassBar передаст LRCLIB название и имя исполнителя. Длительность сверяется на компьютере."
        ),
    ];
    public IReadOnlyList<WidgetOption> Options => Settings;
    public bool Playing { get; private set; }
    private bool autoHide;
    private bool lyrics;
    private CancellationTokenSource? sync;
    private string? track;
    private byte[]? cover;
    private string? line;
    public string? LyricsStatus { get; private set; }
    private string title = "",
        artistName = "";

    public void Configure(IReadOnlyDictionary<string, bool> values)
    {
        lock (gate)
        {
            var automatic = values.GetValueOrDefault("autoHide");
            if (lyrics == values["lyrics"] && autoHide == automatic)
                return;
            autoHide = automatic;
            lyrics = values["lyrics"];
            Reset();
            if (session != null)
                _ = RefreshAsync();
        }
    }

    private void Reset()
    {
        sync?.Cancel();
        sync?.Dispose();
        sync = null;
        tracking = false;
        LyricsStatus = null;
        line = track = null;
        cover = null;
    }

    public string Id => "glassbar.music";
    public string Name => "Музыка";
    public event EventHandler? Changed;
    public WidgetView View { get; private set; } = new("Музыка", "Нет воспроизведения", []);
    private readonly object gate = new();
    private Manager? manager;
    private Session? session;
    private int revision;
    private CancellationToken lifetime;

    public async Task ShowAsync(WidgetTheme theme, CancellationToken lifetime)
    {
        this.lifetime = lifetime;
        var source = await Manager.RequestAsync();
        lock (gate)
        {
            if (lifetime.IsCancellationRequested || source == null)
                return;
            manager = source;
            source.CurrentSessionChanged += OnSession;
        }
        Attach();
    }

    private void OnSession(Manager sender, CurrentSessionChangedEventArgs args) => Attach();

    private void Attach()
    {
        lock (gate)
        {
            Detach();
            session = manager?.GetCurrentSession();
            if (session != null)
            {
                session.MediaPropertiesChanged += OnTrack;
                session.PlaybackInfoChanged += OnPlayback;
            }
        }
        _ = RefreshAsync();
    }

    private void OnTrack(Session sender, MediaPropertiesChangedEventArgs args) =>
        _ = RefreshAsync();

    private void OnPlayback(Session sender, PlaybackInfoChangedEventArgs args) =>
        _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        var stamp = Interlocked.Increment(ref revision);
        Session? current;
        lock (gate)
            current = session;
        WidgetView next = new("Музыка", "Нет воспроизведения", []);
        bool playing = false;
        string? identity = null;
        Windows.Storage.Streams.IRandomAccessStreamReference? image = null;
        try
        {
            if (current != null)
            {
                var playback = current.GetPlaybackInfo();
                var controls = playback.Controls;
                var actions = new List<WidgetAction>();
                if (controls.IsPreviousEnabled)
                    actions.Add(new("prev", "Предыдущий трек", "\uE892"));
                playing =
                    playback.PlaybackStatus
                    == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                if (
                    controls.IsPlayPauseToggleEnabled
                    || (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled)
                )
                    actions.Add(
                        new(
                            playing ? "pause" : "play",
                            playing ? "Пауза" : "Воспроизвести",
                            playing ? "\uE769" : "\uE768"
                        )
                    );
                if (controls.IsNextEnabled)
                    actions.Add(new("next", "Следующий трек", "\uE893"));
                var metadata = await current.TryGetMediaPropertiesAsync();
                next = new(
                    string.IsNullOrWhiteSpace(metadata.Title) ? "Музыка" : metadata.Title,
                    string.IsNullOrWhiteSpace(metadata.Artist)
                        ? metadata.AlbumArtist ?? ""
                        : metadata.Artist,
                    actions
                );
                identity = next.Title + "\n" + next.Subtitle;
                image = metadata.Thumbnail;
            }
        }
        catch (Exception)
        { /* A player can exit between notifications. */
        }
        lock (gate)
        {
            if (
                lifetime.IsCancellationRequested
                || stamp != Volatile.Read(ref revision)
                || current != session
            )
                return;
            Playing = playing;
            if (autoHide && !playing)
            {
                identity = null;
                image = null;
            }
            if (identity != track)
            {
                Reset();
                track = identity;
                if (identity != null)
                    sync = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            }
            title = next.Title;
            artistName = next.Subtitle;
            View = next with
            {
                Title = line ?? title,
                Subtitle = line == null ? artistName : "",
                Artwork = cover,
            };
            if (sync != null && current != null)
            {
                var token = sync.Token;
                if (cover == null && image != null)
                    _ = ReadCover(image, token);
                if (lyrics && !tracking)
                {
                    tracking = true;
                    LyricsStatus = "Ищу текст песни…";
                    _ = TrackLyrics(current, next.Subtitle, title, token);
                }
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool tracking;

    private async Task ReadCover(
        Windows.Storage.Streams.IRandomAccessStreamReference image,
        CancellationToken token
    )
    {
        try
        {
            using var stream = await image.OpenReadAsync();
            if (stream.Size is 0 or > 8388608 || token.IsCancellationRequested)
                return;
            var bytes = new byte[(int)stream.Size];
            using var source = stream.AsStreamForRead();
            await source.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            lock (gate)
            {
                if (token.IsCancellationRequested)
                    return;
                cover = bytes;
                View = View with { Artwork = cover };
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception)
        { /* Artwork is optional and its stream may expire. */
        }
    }

    private async Task TrackLyrics(
        Session player,
        string artist,
        string name,
        CancellationToken token
    )
    {
        try
        {
            int duration = -1;
            Lyrics? text = null;
            var nextAttempt = DateTime.MinValue;
            while (!token.IsCancellationRequested)
            {
                var p = player.GetTimelineProperties();
                var length = p.EndTime.TotalSeconds;
                var currentDuration = length is > 0 and < 86400 ? (int)Math.Round(length) : 0;
                if (duration != currentDuration || (text == null && DateTime.UtcNow >= nextAttempt))
                {
                    duration = currentDuration;
                    text = await Lyrics
                        .FindAsync(artist, name, duration, token)
                        .ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    nextAttempt = DateTime.UtcNow.AddSeconds(Lyrics.Unavailable ? 30 : 181);
                    p = player.GetTimelineProperties();
                }
                var status = player.GetPlaybackInfo();
                bool playing =
                    status.PlaybackStatus
                    == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                double age =
                    p.LastUpdatedTime > DateTimeOffset.UnixEpoch
                        ? (DateTimeOffset.UtcNow - p.LastUpdatedTime).TotalSeconds
                        : 0;
                double seconds = Lyrics.Position(
                    p.Position.TotalSeconds,
                    age,
                    playing,
                    status.PlaybackRate,
                    duration
                );
                string? value = duration <= 0 || seconds < duration ? text?.At(seconds) : null;
                string state =
                    text == null
                        ? Lyrics.Unavailable
                            ? "Сервис текста временно недоступен"
                            : "Нет текста с синхронизацией"
                        : playing && seconds == 0 && age == 0
                            ? "Плеер не передаёт позицию"
                            : text.Adjusted
                                ? "Примерная синхронизация · LRCLIB"
                                : "Текст синхронизирован · LRCLIB";
                bool changed;
                lock (gate)
                {
                    if (token.IsCancellationRequested)
                        return;
                    changed = value != line || state != LyricsStatus;
                    line = value;
                    LyricsStatus = state;
                    if (changed)
                        View = View with
                        {
                            Title = line ?? title,
                            Subtitle = line == null ? artistName : "",
                        };
                }
                if (changed)
                    Changed?.Invoke(this, EventArgs.Empty);
                await Task.Delay(
                        text == null ? 2000
                            : playing ? 180
                            : 700,
                        token
                    )
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            lock (gate)
            {
                if (token.IsCancellationRequested)
                    return;
                tracking = false;
                line = null;
                LyricsStatus = "Плеер не передаёт позицию";
                View = View with { Title = title, Subtitle = artistName };
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task InvokeAsync(string id)
    {
        var current = session;
        if (current == null)
            return;
        switch (id)
        {
            case "prev":
                await current.TrySkipPreviousAsync();
                break;
            case "next":
                await current.TrySkipNextAsync();
                break;
            case "play":
                if (current.GetPlaybackInfo().Controls.IsPlayEnabled)
                    await current.TryPlayAsync();
                else
                    await current.TryTogglePlayPauseAsync();
                break;
            case "pause":
                if (current.GetPlaybackInfo().Controls.IsPauseEnabled)
                    await current.TryPauseAsync();
                else
                    await current.TryTogglePlayPauseAsync();
                break;
        }
    }

    private void Detach()
    {
        Reset();
        if (session != null)
        {
            session.MediaPropertiesChanged -= OnTrack;
            session.PlaybackInfoChanged -= OnPlayback;
            session = null;
        }
    }

    public void ApplyTheme(WidgetTheme theme) { }

    public void Hide()
    {
        lock (gate)
        {
            Interlocked.Increment(ref revision);
            if (manager != null)
                manager.CurrentSessionChanged -= OnSession;
            manager = null;
            Detach();
        }
    }

    public void Dispose() => Hide();
}
