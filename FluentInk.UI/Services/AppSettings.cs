using System.IO;
using System.Text.Json;

namespace FluentInk.UI.Services;

internal sealed record PenPreset(string Name, string Tool, uint ColorArgb, double Width);

internal sealed record AppSettingsData(
    string Language = "auto",
    string Theme = "System",
    List<PenPreset>? PenPresets = null,
    List<uint>? CustomColors = null,
    bool SnapTemplates = false,
    bool SeenQuickStart = true,
    bool SeenOnboarding = false,
    bool SeenTour = false,
    string? DefaultFolder = null,
    int HistoryRetention = 5,
    bool TouchWriteEnabled = false,
    bool RightDragErase = false,
    double LastPngScale = 2.0,
    bool LastPngTransparent = false,
    bool LastNotebookPrintWhite = false,
    bool SmartShapeLinesOnly = false,
    bool LibraryGalleryView = true,
    string DefaultBoardColor = "ChalkGreen",
    string DefaultPaper = "Grid",
    string DefaultPageFormat = "Infinite",
    int LaunchCount = 0,
    int SuccessfulMilestones = 0,
    bool ReviewPrompted = false
);

internal sealed class AppSettings
{
    private readonly string _path;
    public AppSettingsData Data { get; private set; }

    public AppSettings(string folder)
    {
        _path = Path.Combine(folder, "settings.json");
        Data = Load(folder);
    }

    public static List<PenPreset> DefaultPresets() =>
    [
        new("Bút đen 2.5", "Pen", 0xFF1E2B30, 2.5),
        new("Bút xanh 2.5", "Fountain", 0xFF4169E1, 2.5),
        new("Bút đỏ 2.5", "Pen", 0xFFDC143C, 2.5),
        new("Bút lục 2.5", "Pen", 0xFF2E8B57, 2.5),
        new("Dạ quang vàng", "Marker", 0xFFFFD700, 4.0),
    ];

    private AppSettingsData Load(string folder)
    {
        bool legacySnap = File.Exists(Path.Combine(folder, "template-grid.enabled"));
        try
        {
            if (File.Exists(_path))
            {
                var loaded = JsonSerializer.Deserialize<AppSettingsData>(File.ReadAllText(_path));
                if (loaded != null)
                {
                    return loaded with
                    {
                        Language = loaded.Language is "vi" or "en" or "ja" or "ko" or "zh-CN" or "es" or "auto"
                            ? loaded.Language
                            : "auto",
                        Theme = loaded.Theme is "System" or "Light" or "Dark" ? loaded.Theme : "System",
                        PenPresets = loaded.PenPresets is { Count: > 0 } ? loaded.PenPresets.Take(8).ToList() : DefaultPresets(),
                        CustomColors = loaded.CustomColors?.Take(16).ToList() ?? [],
                        DefaultFolder = string.IsNullOrWhiteSpace(loaded.DefaultFolder) ? null : loaded.DefaultFolder.Trim(),
                        HistoryRetention = loaded.HistoryRetention is 5 or 10 or 20 ? loaded.HistoryRetention : 5,
                        LastPngScale = double.IsFinite(loaded.LastPngScale) && loaded.LastPngScale is >= 1.0 and <= 3.0
                            ? loaded.LastPngScale
                            : 2.0,
                        DefaultBoardColor = loaded.DefaultBoardColor is "ChalkGreen" or "Cream" or "White" or "OledBlack"
                            ? loaded.DefaultBoardColor
                            : "ChalkGreen",
                        DefaultPaper = loaded.DefaultPaper is "Grid" or "Dots" or "SchoolGrid" or "Ruled" or "White"
                            or "Oled" or "SchoolRuled" or "HandwritingPractice" or "GradingBook" or "MusicStaff"
                            ? loaded.DefaultPaper
                            : "Grid",
                        DefaultPageFormat = loaded.DefaultPageFormat is "Infinite" or "A4" or "Letter" or "Slide16x9"
                            ? loaded.DefaultPageFormat
                            : "Infinite",
                        LaunchCount = Math.Max(0, loaded.LaunchCount),
                        SuccessfulMilestones = Math.Max(0, loaded.SuccessfulMilestones),
                    };
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return new AppSettingsData("auto", "System", DefaultPresets(), [], legacySnap, SeenQuickStart: true);
    }

    public void Update(Func<AppSettingsData, AppSettingsData> transform)
    {
        Data = transform(Data);
        Save();
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(dir);
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, Data);
                stream.Flush(true);
            }
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
