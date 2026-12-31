namespace ZupuEditor;

/// <summary>导出 PDF 的字体选项。ID 与内置 PDF 导出 / 命令行模式的 --body-font / --name-font 一致。</summary>
public static class PdfFontOptions
{
    public sealed record Choice(string Key, string Label);

    public static readonly Choice[] Choices =
    {
        new("default", "默认（内置子集）"),
        new("simsun", "宋体"),
        new("simkai", "楷体"),
        new("simhei", "黑体"),
        new("msyh", "微软雅黑"),
        new("simfang", "仿宋"),
    };

    public static string Normalize(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "default";
        key = key.Trim().ToLowerInvariant();
        foreach (var c in Choices)
            if (c.Key == key) return c.Key;
        return "default";
    }
}
