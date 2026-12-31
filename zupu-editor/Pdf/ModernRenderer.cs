
namespace ZupuEditor.Pdf;

/// <summary>
/// 现代谱牒版：整行世代色带、去密网格、大姓名、宽松行距、统计页眉。
/// classic 样式仍由 Layout.cs 中的 Renderer 负责，本类只用于 --style modern。
/// </summary>
internal sealed class ModernRenderer : IRenderer
{
    private const float PageW = 595.32f, PageH = 841.92f;
    private const float X0 = 42f, X1 = 553f, ContentBottom = 786f;
    private const float TableTopFirst = 166f, TableTopOther = 74f;
    private const float BioSize = 11.5f, BioLine = 18f, RowPad = 16f;
    private const int MinRowLines = 2, WrapChars = 28;
    public const float GenerationBandHeight = 30f;

    private const float NameX = 50f, BioX = 152f, RefX = 500f;
    private static readonly PdfColor Ink = new(0x21, 0x1E, 0x1A);
    private static readonly PdfColor Muted = new(0x73, 0x6C, 0x62);
    private static readonly PdfColor Rule = new(0xDD, 0xD7, 0xCC);
    private static readonly PdfColor GenFill = new(0xF1, 0xEC, 0xE2);
    private static readonly PdfColor StatFill = new(0xF7, 0xF4, 0xEE);
    private static readonly PdfColor TitleRed = new(0x9E, 0x2B, 0x25);

    internal const string StaticText = "家族世系档案世系人数页数姓名生平行引第页共支下世系表·本世自至";

    private readonly PdfDocument _pdf;
    private readonly PdfTypeface _song, _kai;
    private readonly Dictionary<(string, float, PdfColor), PdfPaint> _paints = new();
    private readonly int _totalPages, _generations, _peopleCount;
    private readonly IReadOnlyDictionary<int, int> _rowPages;
    private readonly IReadOnlyDictionary<int, int> _genCounts;
    private readonly string _title, _subtitle, _bandTitle;
    private PdfCanvas _canvas;
    private int _pageNo;
    private float _tableTop;

    public string FontLabel { get; }

    public ModernRenderer(
        string outPath,
        string requiredChars,
        int totalPages,
        IReadOnlyDictionary<int, int> rowPages,
        IReadOnlyDictionary<int, int> genCounts,
        string title,
        string subtitle,
        string bandTitle,
        int generations,
        int peopleCount)
    {
        var picked = FontSelector.Select(requiredChars);
        _song = picked.Song;
        _kai = picked.Kai;
        FontLabel = picked.Label;
        _pdf = PdfDocument.CreatePdf(outPath);
        _totalPages = totalPages;
        _rowPages = rowPages;
        _genCounts = genCounts;
        _title = title;
        _subtitle = subtitle;
        _bandTitle = bandTitle;
        _generations = generations;
        _peopleCount = peopleCount;
    }

    public static List<string> WrapText(string text)
    {
        var result = new List<string>();
        foreach (var para in (text ?? "").Split('\n'))
        {
            if (para.Length == 0) { result.Add(""); continue; }
            int pos = 0;
            while (pos < para.Length)
            {
                int take = Math.Min(WrapChars, para.Length - pos);
                if (take < para.Length - pos)
                {
                    int minBreak = Math.Max(10, (int)(take * 0.58));
                    int breakAt = LastBreak(para, pos, take, minBreak);
                    if (breakAt >= 0) take = breakAt - pos + 1;
                }
                // 不在代理对中间换行（扩展区汉字占两个 UTF-16 单元）。
                int safeCut = pos + take;
                if (safeCut < para.Length && safeCut > pos + 1 &&
                    char.IsHighSurrogate(para[safeCut - 1]) && char.IsLowSurrogate(para[safeCut])) take--;
                result.Add(para.Substring(pos, take));
                pos += take;
            }
        }
        if (result.Count == 0) result.Add("");
        return result;
    }

    private static int LastBreak(string text, int start, int count, int minCount)
    {
        const string marks = "，。；：！？、）》」』】…";
        for (int i = start + count - 1; i >= start + minCount; i--)
            if (marks.IndexOf(text[i]) >= 0) return i;
        return -1;
    }

    public static float RowHeight(string bio) =>
        Math.Max(MinRowLines, WrapText(bio).Count) * BioLine + RowPad;

    private PdfPaint Paint(string fontKey, float size, PdfColor color)
    {
        var key = (fontKey, size, color);
        if (_paints.TryGetValue(key, out var paint)) return paint;
        paint = new PdfPaint
        {
            Typeface = fontKey == "kai" ? _kai : _song,
            TextSize = size,
            Color = color,
            IsAntialias = true,
            SubpixelText = false
        };
        _paints[key] = paint;
        return paint;
    }

    private float Measure(string text, string fontKey, float size) =>
        Paint(fontKey, size, Ink).MeasureText(text);

    private void Text(string text, float x, float top, string fontKey, float size, PdfColor color)
    {
        if (string.IsNullOrEmpty(text)) return;
        var paint = Paint(fontKey, size, color);
        float baseline = top - paint.FontMetrics.Ascent;
        _canvas.DrawText(text, x, baseline, paint);
    }

    private void RightText(string text, float right, float top, string fontKey, float size, PdfColor color)
    {
        if (string.IsNullOrEmpty(text)) return;
        Text(text, right - Measure(text, fontKey, size), top, fontKey, size, color);
    }

    private void FillRect(float x, float y, float w, float h, PdfColor color)
    {
        using var paint = new PdfPaint { Color = color, Style = PdfPaintStyle.Fill, IsAntialias = false };
        _canvas.DrawRect(new PdfRect(x, y, x + w, y + h), paint);
    }

    private void Line(float x1, float y1, float x2, float y2, PdfColor color, float width = 0.5f)
    {
        using var paint = new PdfPaint
        {
            Color = color,
            Style = PdfPaintStyle.Stroke,
            StrokeWidth = width,
            IsAntialias = false
        };
        _canvas.DrawLine(x1, y1, x2, y2, paint);
    }

    public void BeginPage(int pageNo)
    {
        _pageNo = pageNo;
        _tableTop = pageNo == 1 ? TableTopFirst : TableTopOther;
        _canvas = _pdf.BeginPage(PageW, PageH);
    }

    public void EndPage() => _pdf.EndPage();

    public void DrawFrame()
    {
        if (_pageNo > 1)
        {
            Text(_bandTitle, X0, 27f, "song", 9f, Muted);
            RightText("世系表", X1, 27f, "song", 9f, Muted);
            Line(X0, 50f, X1, 50f, Rule, 0.6f);
        }
        Line(X0, 804f, X1, 804f, Rule, 0.5f);
    }

    public void DrawHeader()
    {
        float y = _tableTop - 16f;
        Text("姓名 / 行序", NameX, y, "song", 8f, Muted);
        Text("生平与子女", BioX, y, "song", 8f, Muted);
        RightText("行引", X1, y, "song", 8f, Muted);
    }

    public void DrawTableRules()
    {
        // 现代谱牒版刻意不画密网格，只保留世代色带和行分隔线。
    }

    public void DrawTitle(string title)
    {
        if (_pageNo != 1) return;

        Text("家族世系档案", X0, 25f, "song", 8.5f, Muted);
        Text(_title, X0, 42f, "song", 26f, TitleRed);
        Text(_subtitle, X0, 82f, "song", 10.5f, Ink);

        DrawStat(330f, _generations.ToString(), "世系");
        DrawStat(405f, _peopleCount.ToString(), "人数");
        DrawStat(480f, _totalPages.ToString(), "页数");

        Line(X0, 128f, X1, 128f, Rule, 0.7f);
    }

    private void DrawStat(float x, string number, string label)
    {
        FillRect(x, 42f, 68f, 58f, StatFill);
        float numberW = Measure(number, "song", 16f);
        Text(number, x + (68f - numberW) / 2, 49f, "song", 16f, TitleRed);
        float labelW = Measure(label, "song", 8f);
        Text(label, x + (68f - labelW) / 2, 76f, "song", 8f, Muted);
    }

    public void DrawRows(List<ShiXingRow> rows, float startY)
    {
        float y = startY;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            bool newGen = i == 0 || row.Gen != rows[i - 1].Gen;

            if (newGen)
            {
                int j = i;
                while (j + 1 < rows.Count && rows[j + 1].Gen == row.Gen) j++;
                int count = j - i + 1;
                FillRect(X0, y, X1 - X0, GenerationBandHeight, GenFill);
                FillRect(X0, y, 3f, GenerationBandHeight, TitleRed);
                Text(row.GenText, X0 + 13f, y + 7f, "song", 12.5f, Ink);
                int total = _genCounts != null && _genCounts.TryGetValue(row.Gen, out int t) ? t : count;
                string stat = count == total
                    ? "本世 " + total + " 人"
                    : "本世 " + total + " 人 · 本页 " + count + " 人";
                RightText(stat, X1 - 10f, y + 9f, "song", 8.5f, Muted);
                y += GenerationBandHeight;
            }

            var lines = WrapText(row.Bio);
            float h = Math.Max(MinRowLines, lines.Count) * BioLine + RowPad;

            string relation = string.IsNullOrEmpty(row.Order) ? "" : " · " + row.Order;
            Text("行 " + row.No + relation, NameX, y + 4f, "song", 8f, Muted);

            float nameSize = 18f;
            float nameRoom = BioX - NameX - 16f;
            while (nameSize > 13f && Measure(row.Name, "kai", nameSize) > nameRoom) nameSize -= 0.5f;
            Text(row.Name, NameX, y + 18f, "kai", nameSize, Ink);

            for (int k = 0; k < lines.Count; k++)
                Text(lines[k], BioX, y + 5f + k * BioLine, "kai", BioSize, Ink);

            string up = row.Up.HasValue ? RefText(row.Up.Value) : "";
            string down = row.Down.HasValue ? RefText(row.Down.Value) : "";
            if (up.Length > 0) RightText("↑ " + up, X1, y + 5f, "song", 8f, Muted);
            if (down.Length > 0) RightText("↓ " + down, X1, y + 22f, "song", 8f, Muted);

            y += h;
            Line(X0, y, X1, y, Rule, 0.45f);
        }
    }

    private string RefText(int rowNo)
    {
        if (_rowPages.TryGetValue(rowNo, out int page)) return rowNo + "·P" + page;
        return rowNo.ToString();
    }

    public void DrawBand(string bandTitle, string bandTang)
    {
        string page = $"第 {_pageNo} 页 / 共 {_totalPages} 页";
        RightText(page, X1, 813f, "song", 8.5f, Muted);
        Text(bandTitle + " · " + bandTang, X0, 813f, "song", 8.5f, Muted);
    }

    public void Dispose()
    {
        _pdf.Close();
        _song?.Dispose();
        _kai?.Dispose();
        foreach (var paint in _paints.Values) paint.Dispose();
    }
}
