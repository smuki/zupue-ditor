using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZupuEditor;

/// <summary>Native AOT 可用的设置类型元数据（源生成，避免运行时反射序列化）。</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal partial class AppSettingsJsonContext : JsonSerializerContext
{
}

/// <summary>本地偏好：上次打开的数据文件、字号/行距与导出 PDF 字体。
/// 默认存放在程序目录的 ZupuEditor.settings.json（便携配置，最近文件/字体/行距都在这里）；
/// 程序目录不可写时才退回到 %LOCALAPPDATA%\ZupuEditor\settings.json。</summary>
public sealed class AppSettings
{
    public string LastDbPath { get; set; } = "";
    public int FontSize { get; set; } = 12;
    public int LineSpacing { get; set; } = 2;
    /// <summary>导出 PDF 正文字体 ID（default=内置宋体子集；simsun/simkai/simhei/msyh/simfang）。</summary>
    public string PdfBodyFont { get; set; } = "default";
    /// <summary>导出 PDF 姓名/简介字体 ID（default=内置楷体子集；其余同上）。</summary>
    public string PdfNameFont { get; set; } = "default";
    /// <summary>最近打开的 JSON 族谱文件（最新的在最前）。</summary>
    public List<string> RecentFiles { get; set; } = new();
    public const int MaxRecentFiles = 10;

    /// <summary>记录打开过的文件：最近打开置顶、去重、最多保留 10 条，并设为下次启动文件。</summary>
    public void RememberFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full;
        try { full = Path.GetFullPath(path); } catch { full = path; }
        LastDbPath = full;
        RecentFiles ??= new List<string>();
        RecentFiles.RemoveAll(f => string.Equals(f, full, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, full);
        if (RecentFiles.Count > MaxRecentFiles) RecentFiles.RemoveRange(MaxRecentFiles, RecentFiles.Count - MaxRecentFiles);
    }

    public void RemoveRecentFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || RecentFiles == null) return;
        RecentFiles.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
    }

    private void Normalize()
    {
        RecentFiles ??= new List<string>();
        RecentFiles = RecentFiles
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxRecentFiles)
            .ToList();
        // 兼容旧版配置：只有 LastDbPath、还没有 RecentFiles 时补入最近列表。
        if (RecentFiles.Count == 0 && !string.IsNullOrWhiteSpace(LastDbPath))
            RecentFiles.Add(LastDbPath);
        PdfBodyFont = PdfFontOptions.Normalize(PdfBodyFont);
        PdfNameFont = PdfFontOptions.Normalize(PdfNameFont);
    }

    private static string LocalDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZupuEditor");
    private static string LocalFile => Path.Combine(LocalDir, "settings.json");
    private static string AppDirFile => Path.Combine(AppContext.BaseDirectory, "ZupuEditor.settings.json");

    private static IEnumerable<string> CandidateFiles()
    {
        // 默认配置文件放在程序目录（随包携带）；程序目录不可写时才用 LocalAppData 兜底。
        yield return AppDirFile;
        yield return LocalFile;
    }

    public static AppSettings Load()
    {
        // 程序目录不可写时 Save 会落到 LocalAppData；读取必须优先最新的那份，
        // 否则程序目录里随包/旧的 settings 会永远压过新保存的设置（两者原先的优先级是相反的）。
        var files = CandidateFiles()
            .Select(f => new FileInfo(f))
            .Where(fi => fi.Exists)
            .OrderByDescending(fi => fi.LastWriteTimeUtc)
            .Select(fi => fi.FullName)
            .ToList();
        foreach (var file in files)
        {
            try
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), JsonOpts);
                if (s != null)
                {
                    if (s.FontSize < 8 || s.FontSize > 24) s.FontSize = 12;
                    if (s.LineSpacing < 1 || s.LineSpacing > 5) s.LineSpacing = 2;
                    s.Normalize();
                    return s;
                }
            }
            catch { /* 损坏的配置文件忽略，继续尝试下一个位置 */ }
        }
        return new AppSettings();
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(this, JsonOpts);
        // 默认写程序目录的 ZupuEditor.settings.json；程序目录不可写时才写 LocalAppData。
        foreach (var file in CandidateFiles())
        {
            try
            {
                var dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(file, json);
                return;
            }
            catch { /* 尝试下一个位置 */ }
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = AppSettingsJsonContext.Default
    };
}

/// <summary>运行时设置（由 Program 加载，全局可访问）。</summary>
public static class App
{
    public static AppSettings Settings { get; set; } = new();
}
