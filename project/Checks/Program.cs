using GlassBar;
using GlassBar.Shell;

if (args is ["--dock", var pid] && int.TryParse(pid, out var process))
{
    Environment.ExitCode = WindowFixture.HasFloatingDock(process) ? 0 : 1;
    return;
}

if (args is ["--windows", var group])
{
    WindowFixture.Run(group);
    return;
}

void Check(bool ok, string label)
{
    if (!ok)
        throw new Exception(label);
    Console.WriteLine("OK  " + label);
}
int feed = Array.IndexOf(args, "--feed");
if (feed >= 0)
{
    var location = args[feed + 1];
    Velopack.Sources.IUpdateSource source = location.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
        ? new Velopack.Sources.GithubSource(location, null, false)
        : new Velopack.Sources.SimpleFileSource(new DirectoryInfo(location));
    var temp = Directory.CreateTempSubdirectory("GlassBar-test-release-");
    try
    {
        var locator = new Velopack.Locators.TestVelopackLocator(
            "GlassBar.Desktop",
            "0.9.0",
            temp.FullName
        );
        var manager = new Velopack.UpdateManager(source, null, locator);
        var update = await manager.CheckForUpdatesAsync();
        Check(
            update != null && update.TargetFullRelease.PackageId == "GlassBar.Desktop",
            "release discovered from update feed"
        );
        await manager.DownloadUpdatesAsync(update!);
        Check(
            manager.UpdatePendingRestart?.Version == update!.TargetFullRelease.Version,
            "update downloaded and verified"
        );
        var latest = new Velopack.UpdateManager(
            source,
            null,
            new Velopack.Locators.TestVelopackLocator(
                "GlassBar.Desktop",
                update.TargetFullRelease.Version.ToString(),
                temp.FullName
            )
        );
        Check(await latest.CheckForUpdatesAsync() == null, "no update offered for current release");
    }
    finally
    {
        foreach (var file in temp.GetFiles())
            file.Delete();
        if (!temp.EnumerateFileSystemInfos().Any())
            temp.Delete();
    }
}
var oldProfile = System.Text.Json.JsonSerializer.Deserialize<Preferences>(
    """{"Fast":true,"Theme":"Графит"}"""
)!;
Check(
    oldProfile.Fast && !oldProfile.SetupCompleted && oldProfile.Theme == "Графит",
    "Legacy profile keeps Fast and awaits setup"
);
foreach (var quality in Enum.GetValues<QualityLevel>())
{
    var json = System.Text.Json.JsonSerializer.Serialize(
        new Preferences
        {
            Quality = quality,
            Language = "es",
            SetupCompleted = true,
        }
    );
    var restored = System.Text.Json.JsonSerializer.Deserialize<Preferences>(json)!;
    Check(
        restored.LiveBlur == (quality == QualityLevel.Perfect)
            && restored.Fast == (quality == QualityLevel.Fast),
        "GPU profile " + quality
    );
    Check(
        restored.Quality == quality
            && restored.Language == "es"
            && restored.SetupCompleted
            && !json.Contains("\"Fast\":"),
        "persisted setup " + quality
    );
}
var basic = new GraphicsAdapter("Software", 8192, true);
var mobile = new GraphicsAdapter("Integrated", 256, false);
var dedicated = new GraphicsAdapter("Discrete", 8192, false);
Check(
    DeviceProfile.Best([mobile, basic, dedicated]) == dedicated
        && DeviceProfile.Best([basic, mobile]) == mobile,
    "GPU selection ignores software and ranks dedicated memory"
);
Check(new DeviceProfile(8, 16384, basic).Recommended == QualityLevel.Fast, "software adapter");
Check(new DeviceProfile(2, 16384, dedicated).Recommended == QualityLevel.Fast, "low thread count");
Check(new DeviceProfile(12, 4096, dedicated).Recommended == QualityLevel.Fast, "limited RAM");
Check(new DeviceProfile(8, 16384, mobile).Recommended == QualityLevel.Balance, "integrated GPU");
Check(
    new DeviceProfile(8, 0, null).Recommended == QualityLevel.Balance,
    "missing driver information"
);
Check(
    new DeviceProfile(4, 8192, dedicated).Recommended == QualityLevel.Perfect,
    "capable GPU on a modest PC"
);
Check(
    new DeviceProfile(4, 8192, mobile).Recommended == QualityLevel.Fast,
    "small integrated GPU on a modest PC"
);
Check(
    DeviceProfile.Best([dedicated, mobile with { Primary = true }])?.Name == mobile.Name,
    "prefer GPU driving the primary monitor"
);
Check(
    new DeviceProfile(28, 32768, dedicated with { VideoMiB = 2048 }).Recommended
        == QualityLevel.Balance,
    "strong CPU doesn't override limited VRAM"
);
Check(
    new DeviceProfile(8, 12288, dedicated).Recommended == QualityLevel.Perfect,
    "dedicated GPU and sufficient RAM"
);
var local = DeviceProfile.Detect();
Console.WriteLine($"Hardware: {local} / {local.Recommended}");
var config = new Preferences();
Check(
    config.Enabled && !config.Fast && !config.AutoUpdate && config.Floating.Count == 0,
    "backward compatible defaults"
);
config.Floating.Add("example.counter", new(-200, 225));
config.Quality = QualityLevel.Fast;
var copy = System.Text.Json.JsonSerializer.Deserialize<Preferences>(
    System.Text.Json.JsonSerializer.Serialize(config)
)!;
Check(
    copy.Floating["example.counter"].X == -200 && copy.Fast && copy.Colors.Glass.StartsWith("#FF"),
    "floating positions and fast palette"
);
foreach (var code in L.Codes)
{
    var beforeLanguage = L.Code;
    var preview = L.Preview(code);
    Check(
        L.Code == beforeLanguage
            && (code == "ru" || preview("Запустить GlassBar") != "Запустить GlassBar"),
        "independent setup locale " + code
    );
    L.Select(code);
    Check(
        L.Code == code
            && (code == "ru" || L.T("Настройки") != "Настройки")
            && L.T("Custom") == "Custom",
        "language " + code
    );
}
L.Select("ru");
using (var example = new WidgetTemplate.ExampleWidget())
{
    example.Configure(new Dictionary<string, bool> { { "label", true } });
    await example.ShowAsync(config.Colors.Widget, CancellationToken.None);
    await example.InvokeAsync("add");
    Check(
        example.View.Title == "1" && example.View.Subtitle == "Счётчик",
        "SDK actions and locale"
    );
    example.Hide();
    example.Configure(new Dictionary<string, bool> { { "label", false } });
    await example.ShowAsync(config.Colors.Widget, CancellationToken.None);
    Check(example.View.Title == "1" && example.View.Subtitle == "", "SDK redock retains state");
}
Check(
    LoadCounter.Busiest([
        ("pid_3_luid_0_eng_0", 22),
        ("pid_4_luid_0_eng_0", 31),
        ("pid_3_luid_1_eng_1", 46),
    ]) == 53,
    "combine GPU clients by adapter and engine"
);
Check(LoadCounter.Busiest([]) == null, "missing GPU counter has no invented value");
if (args.Contains("--load"))
{
    using var cpu = new LoadCounter(false);
    using var gpu = new LoadCounter(true);
    for (int i = 0; i < 4; i++)
    {
        Console.WriteLine($"CPU {cpu.Read()} GPU {gpu.Read()}");
        Thread.Sleep(700);
    }
}
var lyrics = new GlassBar.Music.Lyrics(
    "[ar:Artist]\n[00:02.30][00:12.3]A\n[00:04.017]B\n[00:09.80]\n[01:23.1]C"
);
Check(
    lyrics.At(2) == null && lyrics.At(2.3) == "A" && lyrics.At(4.02) == "B",
    "timed captions and leading silence"
);
Check(
    lyrics.At(10) == null && lyrics.At(12.5) == "A" && lyrics.At(84) == "C" && lyrics.At(3) == "A",
    "skip, repeated markers, empty lyrics, seek backwards"
);
if (args.Contains("--lyrics"))
{
    var result = await GlassBar.Music.Lyrics.FindAsync(
        "Rick Astley",
        "Never Gonna Give You Up",
        213,
        CancellationToken.None
    );
    Check(
        result != null && Enumerable.Range(1, 210).Any(t => result.At(t) != null),
        "synced lyrics for fixed public test track"
    );
}
var parsed = GlassBar
    .Music.Lyrics.Queries("Upload Channel", "Автор — Название (Official Video)")
    .First();
Check(parsed == "автор название", "clean channel titles and promotional suffixes");
using (
    var catalog = System.Text.Json.JsonDocument.Parse(
        """
[
 {"artistName":"Группа","trackName":"Песня","duration":195,"syncedLyrics":"[00:02.30]wrong version"},
 {"artistName":"Группа","trackName":"Песня","duration":181,"syncedLyrics":"[00:02.30]right"}
]
"""
    )
)
{
    var match = GlassBar.Music.Lyrics.Select(
        catalog.RootElement,
        "Uploader",
        "Песня. Группа.",
        180
    );
    Check(match?.At(5) == "right", "reverse order and choose closest runtime");
    Check(
        GlassBar.Music.Lyrics.Select(catalog.RootElement, "Uploader", "Другой трек", 180) == null,
        "reject unrelated lyrics"
    );
}
Check(
    GlassBar.Music.Lyrics.Position(11, 10, true, 1.5, 50) == 26
        && GlassBar.Music.Lyrics.Position(11, 10, false, 1, 50) == 11
        && GlassBar.Music.Lyrics.Position(11, 120, true, 1, 50) == 11,
    "player speed, pause, stale timeline"
);
double[] Tone(double hertz)
{
    var signal = Enumerable
        .Range(0, 2048)
        .Select(i => (float)Math.Sin(2 * Math.PI * i * hertz / 48000))
        .ToArray();
    return new Spectrum(48000).Feed(signal, 1)!;
}
var low = Tone(120);
var high = Tone(5500);
Check(
    low.Max() > .25
        && high.Max() > .25
        && Array.IndexOf(high, high.Max()) > Array.IndexOf(low, low.Max()) + 5,
    "separate bass and treble peaks"
);
Check(
    Tone(0).All(x => x == 0) && low[0] == 0 && high[^1] == 0,
    "spectrum falls flat in silence, fixed caps"
);
Check(
    DockLayout.Rise([0, 8, 2, 12, 0], .25) == 8 && DockLayout.Rise([0, 8, 2, 12, 0], .75) == 12,
    "independent crests on the top edge"
);
var prefs = new Preferences();
var hidden = new Preferences { Pinned = [], Hidden = ["app:" + Preferences.Explorer] };
hidden.SetPinned(Preferences.Explorer, true);
Check(
    hidden.IsPinned(Preferences.Explorer) && hidden.Visible("app:" + Preferences.Explorer),
    "explicit pin restores a hidden application"
);
hidden.SetPinned(Preferences.Explorer.ToUpperInvariant(), true);
Check(hidden.Pinned.Count == 1, "pinning twice does not duplicate an app");
hidden.SetPinned(Preferences.Explorer.ToLowerInvariant(), false);
Check(
    hidden.Pinned.Count == 0 && hidden.Visible("app:" + Preferences.Explorer),
    "unpinning keeps an open application visible"
);
var late = new DateTime(2026, 12, 12, 23, 59, 57, 990);
Check(
    DockLayout.NextMinute(late) == TimeSpan.FromMilliseconds(2010)
        && DockLayout.NextMinute(late.Date) == TimeSpan.FromMinutes(1),
    "clock follows minute boundaries through midnight"
);
var room = DockLayout.Allocate(1100, 478, 184, 431);
Check(room == (478d, 184d, 431d), "ordinary dock retains search label and full widgets");
foreach (var percent in new[] { 55, 65, 78, 96 })
{
    double budget = DockLayout.WidthLimit(2560 / 1.5, percent) - 235;
    var crowded = DockLayout.Allocate(budget, 958, 184, 438);
    Check(
        crowded.Apps + crowded.Search + crowded.Widgets <= budget + .001
            && crowded.Widgets == 438
            && crowded.Search == DockLayout.CompactSearch
            && crowded.Apps >= 74
            && crowded.Apps < 958,
        "24 icons and music keep both ends visible at " + percent + "%"
    );
}
Check(
    Enumerable
        .Range(0, 1600)
        .All(budget =>
        {
            var limited = DockLayout.Allocate(budget, 2038, 160, 1700);
            return limited.Apps >= 0
                && limited.Widgets >= 0
                && limited.Search >= 0
                && limited.Apps + limited.Search + limited.Widgets <= budget;
        }),
    "oversized third-party widgets cannot displace system buttons"
);
Check(DockLayout.Allocate(500, 0, 0, 0) == (0d, 0d, 0d), "no space reserved for disabled elements");
var network = new Network(Guid.Empty, "test", "74657374", "test", 70, true, true, 7, 4, true);
Check(
    network.IsConnectedOn([network]) && !network.IsConnectedOn([]),
    "active network disappears after connection loss"
);
Check(
    Wifi.SettingsFor(new System.ComponentModel.Win32Exception(5)) == "ms-settings:privacy-location",
    "access denial opens location permissions"
);
Display screen1 = new("monitor-a", "DISPLAY1", 1, new Rect { Right = 2560, Bottom = 1600 }, true);
Display screen2 = new(
    "monitor-b",
    "DISPLAY2",
    2,
    new Rect
    {
        Left = -1920,
        Right = 0,
        Bottom = 1080,
    },
    false
);
Display[] screens = [screen1, screen2];
Check(
    prefs.Mode(screen1) == PanelMode.Glass && prefs.Mode(screen2) == PanelMode.None,
    "primary glass, secondary empty"
);
Check(DockLayout.Route(2, screens, prefs.Mode) == 1, "windows from empty monitor reach primary");
foreach (var mode in new[] { PanelMode.Glass, PanelMode.Windows })
{
    prefs.Monitors[screen2.Id] = mode;
    Check(DockLayout.Route(2, screens, prefs.Mode) == 2, "windows stay on " + mode + " monitor");
}
Check(
    prefs.Mode(screen2 with { Monitor = 5, Name = "DISPLAY4" }) == PanelMode.Windows,
    "reconnected monitor retains preferences"
);
var previousPrimary = screen1 with { Primary = false };
var nextPrimary = screen2 with { Primary = true };
var fresh = new Preferences();
Check(
    fresh.Mode(previousPrimary) == PanelMode.None && fresh.Mode(nextPrimary) == PanelMode.Glass,
    "default follows changed primary"
);
foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
foreach (var display in screens)
{
    var small = DockLayout.Place(display.Bounds, scale, 350);
    var wide = DockLayout.Place(display.Bounds, scale, 5000);
    var custom = DockLayout.Place(display.Bounds, scale, 5000, 50, 16, 65);
    var thin = DockLayout.Handle(display.Bounds, scale, 430, 7);
    Check(
        custom.Height == Math.Round(50 * scale)
            && custom.Bottom == display.Bounds.Bottom - Math.Round(16 * scale)
            && thin.Width == Math.Round(430 * scale)
            && thin.Height == Math.Round(7 * scale)
            && thin.Top == thin.Bottom - thin.Height,
        "custom dock and line " + scale
    );
    var line = DockLayout.Handle(display.Bounds, scale);
    Check(
        line.Width == Math.Round(320 * scale)
            && line.Height == Math.Round(9 * scale)
            && line.Bottom == display.Bounds.Bottom
            && Math.Abs((line.Left - display.Bounds.Left) - (display.Bounds.Right - line.Right))
                <= 1,
        "compact line geometry " + display.Name + " at " + scale
    );
    int cx = line.Left + line.Width / 2;
    Check(
        DockLayout.OverHandle(line, cx, line.Top - 3, [0, 4, 0])
            && !DockLayout.OverHandle(line, cx, line.Top - 5, [0, 4, 0])
            && !DockLayout.OverHandle(line, line.Left + line.Height, line.Top - 2, [0, 4, 0]),
        "hover follows music curve " + scale
    );
    int middle = line.Top + line.Height / 2;
    Check(
        DockLayout.OverHandle(line, line.Left, middle)
            && DockLayout.OverHandle(line, line.Right - 1, middle)
            && DockLayout.OverHandle(line, line.Left + line.Width / 2, line.Bottom - 1)
            && !DockLayout.OverHandle(line, line.Left, line.Top)
            && !DockLayout.OverHandle(line, line.Right - 1, line.Bottom - 1)
            && !DockLayout.OverHandle(line, line.Left - 1, middle)
            && !DockLayout.OverHandle(line, line.Right, middle),
        "hover on both ends and bottom, transparent corners excluded "
            + display.Name
            + " at "
            + scale
    );
    Check(
        small.Width < wide.Width
            && wide.Width <= Math.Ceiling(.78 * display.Bounds.Width)
            && Math.Abs((wide.Left - display.Bounds.Left) - (display.Bounds.Right - wide.Right))
                <= 1
            && wide.Bottom < display.Bounds.Bottom,
        "floating geometry " + display.Name + " at " + scale
    );
}
var asym = new Rect
{
    Left = 0,
    Right = 410,
    Top = 100,
    Bottom = 110,
};
Check(
    DockLayout.OverHandle(asym, 305, 95, [0, 0, 0, 12, 0])
        && !DockLayout.OverHandle(asym, 105, 95, [0, 0, 0, 12, 0]),
    "right side uses its own spectrum"
);
var broken = new Preferences
{
    DockHeight = -4,
    LineHeight = 700,
    OpenDuration = 0,
    LineWidth = -5,
    IdleSeconds = 0,
};
broken.ClampLayout();
Check(
    broken.DockHeight == 38
        && broken.LineHeight == 20
        && broken.LineWidth == 120
        && broken.OpenDuration > 0
        && broken.IdleSeconds > 0,
    "invalid saved values clamped"
);
Check(Palette.All.Length == 12, "twelve themes");
double Lum(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
double Luminance(string color, int wallpaper)
{
    double alpha = Convert.ToByte(color.Substring(1, 2), 16) / 255.0;
    double Channel(int offset) =>
        Lum(
            (Convert.ToByte(color.Substring(offset, 2), 16) * alpha + wallpaper * (1 - alpha))
                / 255.0
        );
    return .2126 * Channel(3) + .7152 * Channel(5) + .0722 * Channel(7);
}
foreach (
    var p in Palette.All.Concat(
        Palette.All.Select(p => new Preferences { Theme = p.Name, ClearGlass = true }.Colors)
    )
)
foreach (int bg in new[] { 0, 255 })
{
    double fg = Luminance(p.Ink, bg),
        glass = Luminance(p.Glass, bg);
    Check(
        (Math.Max(fg, glass) + .05) / (Math.Min(fg, glass) + .05) >= 4.5,
        p.Name + " contrast on " + bg
    );
}
if (args.Contains("--shell"))
{
    var captured = ShellNative.Capture();
    Console.WriteLine(
        System.Text.Json.JsonSerializer.Serialize(
            new
            {
                captured.State,
                captured.Multi,
                captured.Visibility,
            }
        )
    );
}
