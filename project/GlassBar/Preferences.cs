using System.Text.Json.Serialization;
using GlassBar.Shell;
using GlassBar.WidgetSdk;

namespace GlassBar;

internal sealed record Palette(string Name, string Glass, string Ink, string Accent, string Rim)
{
    internal WidgetTheme Widget => new(Name, Glass, Ink, Accent) { Language = L.Code };
    internal static readonly Palette[] All =
    [
        new("Жемчуг", "#D5F5EFE7", "#FF24201C", "#FF745438", "#ECFFFFFF"),
        new("Графит", "#D42C2D32", "#FFF6F4F7", "#FFD3B8EE", "#A9CFCDD2"),
        new("Лёд", "#CBDFEEF6", "#FF122C40", "#FF175E85", "#FBFFFFFF"),
        new("Шалфей", "#D4DDE8D6", "#FF182B20", "#FF386543", "#DFEFFBE9"),
        new("Янтарь", "#D6F4DEAA", "#FF382817", "#FF7D4A18", "#FFFFF6D6"),
        new("Сакура", "#D8F4DDE4", "#FF402631", "#FF933756", "#FFFFF6F8"),
        new("Лаванда", "#CFE7DFF3", "#FF30263F", "#FF694299", "#F8F9F1FF"),
        new("Кобальт", "#D120365B", "#FFF0F5FF", "#FFA4CAFF", "#9FCADDF9"),
        new("Малахит", "#CE173B33", "#FFE6FFF3", "#FF92E2C2", "#A8B1E2CE"),
        new("Бордо", "#D3482739", "#FFFFEFF3", "#FFFFAEC9", "#AEEBBBCA"),
        new("Дым", "#C6D9DADD", "#FF22252A", "#FF495A72", "#EEF5F5F6"),
        new("Полночь", "#E21D2032", "#FFF3F2FF", "#FFB9ADFF", "#94B8B8DD"),
    ];
}

internal sealed class Preferences
{
    private static readonly string FileName = Path.Combine(ShellNative.Folder, "settings.json");
    internal const string Explorer = "Microsoft.Windows.Explorer";
    public string Theme { get; set; } = "Жемчуг";
    public bool Enabled { get; set; } = true;
    public bool SetupCompleted { get; set; }
    public QualityLevel Quality { get; set; } = QualityLevel.Perfect;
    internal bool Fast => Quality == QualityLevel.Fast;
    internal bool LiveBlur => Quality == QualityLevel.Perfect;
    internal static bool HasProfile => File.Exists(FileName);

    // Import development profiles once without writing the obsolete switch back.
    [JsonPropertyName("Fast")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyFast
    {
        get => null;
        init
        {
            if (value == true)
                Quality = QualityLevel.Fast;
        }
    }

    public bool AutoUpdate { get; set; }
    public string Language { get; set; } = "";
    public Dictionary<string, WidgetPosition> Floating { get; set; } = [];
    public bool ClearGlass { get; set; }
    public int DockHeight { get; set; } = 42;
    public int DockGap { get; set; } = 9;
    public int DockWidthPercent { get; set; } = 78;
    public int Tint { get; set; } = 100;
    public int Shine { get; set; } = 65;
    public int IdleSeconds { get; set; } = 2;
    public int LineWidth { get; set; } = 320;
    public int LineHeight { get; set; } = 9;
    public int LineOpacity { get; set; } = 75;
    public int SpectrumHeight { get; set; } = 16;
    public int OpenDuration { get; set; } = 320;

    internal void ClampLayout()
    {
        if (!Enum.IsDefined(Quality))
            Quality = QualityLevel.Balance;
        DockHeight = Math.Clamp(DockHeight, 38, 60);
        DockGap = Math.Clamp(DockGap, 0, 40);
        DockWidthPercent = Math.Clamp(DockWidthPercent, 55, 96);
        Tint = Math.Clamp(Tint, 35, 100);
        Shine = Math.Clamp(Shine, 0, 100);
        IdleSeconds = Math.Clamp(IdleSeconds, 1, 15);
        LineWidth = Math.Clamp(LineWidth, 120, 760);
        LineHeight = Math.Clamp(LineHeight, 5, 20);
        LineOpacity = Math.Clamp(LineOpacity, 20, 100);
        SpectrumHeight = Math.Clamp(SpectrumHeight, 2, 32);
        OpenDuration = Math.Clamp(OpenDuration, 100, 650);
    }

    public bool AutoCollapse { get; set; } = true;
    public bool MusicPulse { get; set; } = true;
    public Dictionary<string, bool> WidgetSettings { get; set; } = [];

    internal bool Option(string id, WidgetOption option) =>
        WidgetSettings.GetValueOrDefault(id + "/" + option.Key, option.Default);

    public bool HideInGames { get; set; } = true;
    public Dictionary<string, GameRule> GameRules { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] GameFolders =
    [
        @"\steamapps\common\",
        @"\XboxGames\",
        @"\GOG Galaxy\Games\",
    ];

    internal bool GameHidden(string? id, string? path, bool fullscreen)
    {
        if (!HideInGames)
            return false;
        var rule = GameRules.GetValueOrDefault(id ?? "");
        if (rule == GameRule.Automatic)
            rule = GameRules.GetValueOrDefault(path ?? "");
        if (rule != GameRule.Automatic)
            return rule == GameRule.Hide;
        return fullscreen
            || (
                path != null
                && GameFolders.Any(part => path.Contains(part, StringComparison.OrdinalIgnoreCase))
            );
    }

    public Dictionary<string, PanelMode> Monitors { get; set; } = [];
    public List<string> Pinned { get; set; } = [Explorer];
    public HashSet<string> Hidden { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public Palette Colors
    {
        get
        {
            var p = Palette.All.FirstOrDefault(x => x.Name == Theme) ?? Palette.All[0];
            if (Fast)
                return p with { Glass = "#FF" + p.Glass[3..] };
            if (Quality == QualityLevel.Balance)
                return p with { Glass = (ClearGlass ? "#CA" : "#E4") + p.Glass[3..] };
            if (!ClearGlass)
                return p;
            bool dark = Convert.ToByte(p.Ink.Substring(3, 2), 16) > 160;
            return p with
            {
                Glass = dark ? "#AF151B24" : "#B4F7FAFF",
                Ink = dark ? "#FFF9FBFF" : "#FF0D1927",
                Rim = dark ? "#92E0F1FF" : "#F9FFFFFF",
            };
        }
    }

    internal PanelMode Mode(Display screen) =>
        Monitors.GetValueOrDefault(screen.Id, screen.Primary ? PanelMode.Glass : PanelMode.None);

    internal bool Visible(string key) => !Hidden.Contains(key);

    internal bool IsPinned(string id) =>
        Visible("app:" + id) && Pinned.Contains(id, StringComparer.OrdinalIgnoreCase);

    internal void SetPinned(string id, bool pinned)
    {
        if (!pinned)
        {
            Pinned.RemoveAll(x => x.Equals(id, StringComparison.OrdinalIgnoreCase));
            return;
        }
        // A hidden pin keeps its slot until the user explicitly brings it back.
        Hidden.Remove("app:" + id);
        if (!Pinned.Contains(id, StringComparer.OrdinalIgnoreCase))
            Pinned.Add(id);
    }

    internal void Save() => ShellNative.Save(FileName, this);

    internal static Preferences Load()
    {
        try
        {
            var settings = ShellNative.Read<Preferences>(FileName) ?? new();
            settings.ClampLayout();
            settings.Floating ??= [];
            // Migrate old profiles which allowed the only menu button to be hidden.
            settings.Hidden = new(settings.Hidden ?? [], StringComparer.OrdinalIgnoreCase);
            if (settings.Hidden.Remove("super"))
                settings.Save();
            settings.GameRules = new(settings.GameRules ?? [], StringComparer.OrdinalIgnoreCase);
            return settings;
        }
        catch (System.Text.Json.JsonException)
        {
            return new();
        }
    }
}

internal enum GameRule
{
    Automatic,
    Hide,
    Allow,
}

internal sealed record WidgetPosition(int X, int Y);
