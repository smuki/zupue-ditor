
namespace ZupuEditor.Pdf;

/// <summary>世系表的一行</summary>
internal sealed class ShiXingRow
{
    public int No;
    public Person Person;
    public int Gen;
    public string GenText = "";
    public string Order = "";     // 行引小字：成球之子
    public string Name = "";
    public string Bio = "";
    public int? Up;                // ↑ 父的行号
    public int? Down;              // ↓ 首子女的行号
}

/// <summary>页面几何（奇偶页镜像、页位移）</summary>
internal sealed class PageGeom
{
    public bool Even;
    public float Dx, Dy, BandDy;
    public float X0, X1;
    public float[] ColL = new float[5];
    public float[] ColR = new float[5];
    public (float, float)[] Rules = Array.Empty<(float, float)>();
}

internal interface IRenderer : IDisposable
{
    string FontLabel { get; }
    void BeginPage(int pageNo);
    void EndPage();
    void DrawFrame();
    void DrawHeader();
    void DrawTableRules();
    void DrawTitle(string title);
    void DrawRows(List<ShiXingRow> rows, float startY);
    void DrawBand(string bandTitle, string bandTang);
}

/// <summary>《世系表》PDF 渲染器</summary>
internal sealed class Renderer : IRenderer
{
    // ---- 版面常量（量自样例 PDF，单位 pt）----
    public const float PageW = 595.32f, PageH = 841.92f;
    private const float DxEven = 25.6f;          // 偶数页整体右移
    private const float LineHeight = 18.95f;     // 简介行距
    private const int MinRowLines = 2;           // 行最少两行
    public const int WrapChars = 25;             // 简介每行 25 字

    // 表格（奇数页坐标）
    private static readonly float[] TableColL = { 22.4f, 38.5f, 87.1f, 152.5f, 497.5f };
    private static readonly float[] TableColR = { 38.5f, 87.1f, 152.5f, 497.5f, 546.0f };
    private static readonly (float, float)[] TableRules = { (38.0f, 39.0f), (86.5f, 87.5f), (497.0f, 498.0f) };

    // 外框
    private static readonly float[] BarOdd = { 16.0f, 18.8f };
    private static readonly float[] BarEven = { 574.2f, 577.1f };
    private static readonly float[] BarTopOdd = { 18.8f, 575.8f }, BarTopEven = { 17.4f, 577.1f };
    private static readonly float[] BarBotOdd = { 18.8f, 575.8f }, BarBotEven = { 17.4f, 577.1f };
    private static readonly float[] ThinLOdd = { 21.5f, 22.4f }, ThinROdd = { 545.0f, 546.0f };
    private static readonly float[] ThinLEven = { 47.0f, 48.0f }, ThinREven = { 570.6f, 571.6f };
    private static readonly float[] ThinTopOdd = { 22.4f, 575.8f }, ThinTopEven = { 17.4f, 571.6f };
    private static readonly float[] ThinBotOdd = { 22.4f, 575.8f }, ThinBotEven = { 17.4f, 571.6f };
    private static readonly (float, float) BarTopY = (38.6f, 41.5f), BarBotY = (751.7f, 754.6f);
    private static readonly (float, float) ThinTopY = (43.9f, 44.9f), ThinBotY = (748.3f, 749.3f);

    // 纵向节奏（文字上沿相对行顶的偏移）
    private const float OffBio12 = 4.8f, OffSmall9 = 6.06f, OffName18 = 11.0f, OffGen8 = 10.5f;
    private const float HeaderY = 49.5f;
    private const float TitleTextY = 77.7f;
    private const float RowTopPage1 = 103.7f, RowTopOther = 65.8f;
    private const float ContentBottom = 748.3f;

    // 版心（书口）
    private const float BandTitleX = 560.5f, BandShiX = 549.5f, BandTangX = 559.7f, BandNumX = 561.0f;
    // 偶数页版心：鱼尾按实际版心宽度从页边(0)到内框细线(47.4)刚好压线，中心轴 23.7；
    // 谱名/堂号/世系表按奇数页的相对位置以该轴镜像，避免各偏一边。
    private const float BandTitleXEven = 13.7f;   // 中心 23.7
    private const float BandShiXEven = 26.7f;      // 中心 35.7（相对谱名中心 +12，与奇数页 -12 镜像）
    private const float BandTangXEven = 14.5f;     // 中心 24.5（相对谱名中心 +0.8，与奇数页 -0.8 镜像）
    private const float BandNumXEven = 28.3f;
    private const float BandTitleY = 60.7f, BandTitleStep = 24.2f, BandTangStep = 24.2f;
    private const float BandTitleSize = 20f, BandTangSize = 20f;
    private const float BandShiY = 398.7f, BandShiStep = 23.4f;
    private const float BandTangY = 603.2f;
    // 版心鱼尾/箭头：第一页（右）从内框线到页边；偶数页（左）从页边到内框线，宽度刚好压线（内框线 47.0~48.0）。
    private static readonly float[] FishX = { 545.2f, 595.32f }, FishXEven = { 0f, 47.4f };
    private static readonly (float, float)[] FishY = { (272.3f, 314.5f), (538.6f, 580.9f) };

    // 除数据外固定会画出的字符（表头、版心、行引箭头与页码分隔符），用于字体子集覆盖检查
    internal const string StaticText = "世行序名简  介行引世系表↑↓·";

    private readonly PdfDocument _pdf;
    private readonly PdfTypeface _song, _kai;
    private readonly Dictionary<(string, float, PdfColor), PdfPaint> _paints = new();
    private readonly Dictionary<int, int> _rowPages;
    private PdfCanvas _canvas;
    private PageGeom _g;

    /// <summary>实际使用的字体档位：精确子集 / GB2312 子集 / 系统完整字体。</summary>
    public string FontLabel { get; }

    public Renderer(string outPath, string requiredChars, Dictionary<int, int> rowPages = null)
    {
        var picked = FontSelector.Select(requiredChars);
        _song = picked.Song;
        _kai = picked.Kai;
        FontLabel = picked.Label;
        _pdf = PdfDocument.CreatePdf(outPath);
        _rowPages = rowPages ?? new Dictionary<int, int>();
    }

    private PdfPaint Paint(string fontKey, float size, PdfColor color)
    {
        var key = (fontKey, size, color);
        if (_paints.TryGetValue(key, out var p)) return p;
        p = new PdfPaint
        {
            Typeface = fontKey == "kai" ? _kai : _song,
            TextSize = size,
            Color = color,
            IsAntialias = true,
            SubpixelText = false,
        };
        _paints[key] = p;
        return p;
    }

    public static PageGeom Geom(int pageNo)
    {
        bool even = pageNo % 2 == 0;
        float dx = even ? DxEven : 0f;
        var g = new PageGeom
        {
            Even = even,
            Dx = dx,
            Dy = pageNo >= 3 ? 19f : 0f,          // 第3页起整体下移（Excel 打印分页效果）
            BandDy = pageNo >= 2 ? 19f : 0f,       // 第2页起版心文字下移
            X0 = TableColL[0] + dx,
            X1 = 546.0f + dx,
            Rules = TableRules.Select(r => (r.Item1 + dx, r.Item2 + dx)).ToArray(),
        };
        for (int i = 0; i < 5; i++)
        {
            g.ColL[i] = TableColL[i] + dx;
            g.ColR[i] = TableColR[i] + dx;
        }
        return g;
    }

    /// <summary>简介换行：每行 25 字</summary>
    public static List<string> WrapText(string text, int width)
    {
        var res = new List<string>();
        foreach (var para in (text ?? "").Split('\n'))
        {
            var chars = para.ToCharArray();
            if (chars.Length == 0) { res.Add(""); continue; }
            for (int i = 0; i < chars.Length;)
            {
                int n = Math.Min(width, chars.Length - i);
                // 不在代理对中间换行（扩展区汉字占两个 UTF-16 单元）。
                if (i + n < chars.Length && n > 1 && char.IsHighSurrogate(chars[i + n - 1]) && char.IsLowSurrogate(chars[i + n])) n--;
                res.Add(new string(chars, i, n));
                i += n;
            }
        }
        if (res.Count == 0) res.Add("");
        return res;
    }

    public static float RowHeight(string bio) => Math.Max(MinRowLines, WrapText(bio, WrapChars).Count) * LineHeight;

    // ---------------- 绘图基元 ----------------

    /// <summary>画文本（y 为文字上沿，与样例 PDF 的字框上沿一致）</summary>
    private void Text(string text, float x, float bboxTop, string fontKey, float size, PdfColor color)
    {
        if (string.IsNullOrEmpty(text)) return;
        var paint = Paint(fontKey, size, color);
        float baseline = bboxTop - paint.FontMetrics.Ascent;   // Ascent 为负值
        _canvas.DrawText(text, x, baseline, paint);
    }

    private float Measure(string text, string fontKey, float size) =>
        Paint(fontKey, size, PdfColors.Black).MeasureText(text);

    private void Rect(float x, float y, float w, float h, PdfColor color)
    {
        using var p = new PdfPaint { Color = color, Style = PdfPaintStyle.Fill, IsAntialias = false };
        _canvas.DrawRect(new PdfRect(x, y, x + w, y + h), p);
    }

    /// <summary>虚线（用于世系表外框，替换原来上下粗黑条）。</summary>
    private void DashedLine(float x1, float y1, float x2, float y2, float width = 1.15f)
    {
        using var p = new PdfPaint
        {
            Color = PdfColors.Black, Style = PdfPaintStyle.Stroke, StrokeWidth = width,
            IsAntialias = false, PathEffect = PdfPathEffect.CreateDash(new[] { 4f, 3f }, 0f)
        };
        _canvas.DrawLine(x1, y1, x2, y2, p);
    }

    /// <summary>按可用宽度裁剪文字（模拟 Excel 单元格显示溢出时的截断）</summary>
    private string FitText(string text, string fontKey, float size, float maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (Measure(text, fontKey, size) <= maxWidth) return text;
        var chars = text.ToCharArray();
        var sb = new System.Text.StringBuilder();
        foreach (var ch in chars)
        {
            if (Measure(sb.ToString() + ch, fontKey, size) > maxWidth) break;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    // ---------------- 页面各部分 ----------------

    public void BeginPage(int pageNo)
    {
        CurrentPage = pageNo;
        _g = Geom(pageNo);
        _canvas = _pdf.BeginPage(PageW, PageH);
    }

    public void EndPage() => _pdf.EndPage();

    public void DrawFrame()
    {
        var g = _g;
        float dy = g.Dy;
        float[] bar = g.Even ? BarEven : BarOdd;
        float[] thinL = g.Even ? ThinLEven : ThinLOdd;
        float[] thinR = g.Even ? ThinREven : ThinROdd;
        float[] barTop = g.Even ? BarTopEven : BarTopOdd;
        float[] barBot = g.Even ? BarBotEven : BarBotOdd;
        float[] thinTop = g.Even ? ThinTopEven : ThinTopOdd;
        float[] thinBot = g.Even ? ThinBotEven : ThinBotOdd;
        var k = PdfColors.Black;

        // 外框保持原样（厚黑边 + 内细框）；虚线只用于版心“世系表”上下的鱼尾/箭头位置。
        Rect(bar[0], BarTopY.Item1 + dy, bar[1] - bar[0], BarBotY.Item2 - BarTopY.Item1, k);
        Rect(barTop[0], BarTopY.Item1 + dy, barTop[1] - barTop[0], BarTopY.Item2 - BarTopY.Item1, k);
        Rect(barBot[0], BarBotY.Item1 + dy, barBot[1] - barBot[0], BarBotY.Item2 - BarBotY.Item1, k);
        Rect(thinL[0], ThinTopY.Item1 + dy, thinL[1] - thinL[0], ThinBotY.Item2 - ThinTopY.Item1, k);
        Rect(thinR[0], ThinTopY.Item1 + dy, thinR[1] - thinR[0], ThinBotY.Item2 - ThinTopY.Item1, k);
        Rect(thinTop[0], ThinTopY.Item1 + dy, thinTop[1] - thinTop[0], ThinTopY.Item2 - ThinTopY.Item1, k);
        Rect(thinBot[0], ThinBotY.Item1 + dy, thinBot[1] - thinBot[0], ThinBotY.Item2 - ThinBotY.Item1, k);
    }

    public void DrawHeader()
    {
        var g = _g;
        string[] labels = { "世", "行序", "名", "简  介", "行引" };
        for (int i = 0; i < labels.Length; i++)
        {
            float w = Measure(labels[i], "song", 10);
            Text(labels[i], g.ColL[i] + (g.ColR[i] - g.ColL[i] - w) / 2, HeaderY + g.Dy, "song", 10, PdfColors.Black);
        }
    }

    /// <summary>表格竖线与顶线</summary>
    public void DrawTableRules()
    {
        var g = _g;
        float top = (CurrentPage == 1 ? RowTopPage1 : RowTopOther) + g.Dy;
        foreach (var (rx0, rx1) in g.Rules)
            Rect(rx0, top, rx1 - rx0, ContentBottom + g.Dy - top, PdfColors.Black);
        Rect(g.X0, top, g.X1 - g.X0, 1, PdfColors.Black);
        if (CurrentPage == 1) Rect(g.X0, RowTopOther + g.Dy, g.X1 - g.X0, 1, PdfColors.Black);
    }

    public int CurrentPage { get; private set; }

    /// <summary>第一页的红色标题</summary>
    public void DrawTitle(string title)
    {
        var g = _g;
        float w = Measure(title, "song", 16);
        Text(title, (g.X0 + g.X1) / 2 - w / 2, TitleTextY + g.Dy, "song", 16, new PdfColor(0xC0, 0x00, 0x00));
    }

    /// <summary>表体</summary>
    public void DrawRows(List<ShiXingRow> rows, float startY)
    {
        var g = _g;
        float y = startY;
        foreach (var row in rows)
        {
            var lines = WrapText(row.Bio, WrapChars);
            float h = Math.Max(MinRowLines, lines.Count) * LineHeight;

            Rect(g.X0, y + h - 1, g.X1 - g.X0, 1, PdfColors.Black);   // 行底线

            // 世（竖排）
            var genChars = row.GenText.ToCharArray();
            for (int i = 0; i < genChars.Length; i++)
                Text(genChars[i].ToString(), g.ColL[0] + (g.ColR[0] - g.ColL[0] - 8) / 2,
                     y + OffGen8 + i * 8, "song", 8, PdfColors.Black);

            // 行序：关系小字 + 序号
            Text(row.Order, g.ColL[1] + 6.7f, y + OffSmall9, "song", 9, PdfColors.Black);
            string no = row.No.ToString();
            Text(no, g.ColL[1] + (g.ColR[1] - g.ColL[1] - Measure(no, "song", 12)) / 2,
                 y + OffBio12 + LineHeight, "song", 12, PdfColors.Black);

            // 名（超出列宽按单元格显示方式截断）
            float nameRoom = g.ColR[2] - (g.ColL[2] + 2.7f);
            Text(FitText(row.Name, "kai", 18, nameRoom), g.ColL[2] + 2.7f, y + OffName18, "kai", 18, PdfColors.Black);

            // 简介
            for (int i = 0; i < lines.Count; i++)
                Text(lines[i], g.ColL[3], y + OffBio12 + i * LineHeight, "kai", 12, PdfColors.Black);

            // 行引：↑ 父行号（第一行）、↓ 首子女行号（第二行），后面跟目标所在页码（如 ↑2·P1）。
            string PageRef(int no) => _rowPages.TryGetValue(no, out int page) ? no + "·P" + page : no.ToString();
            float cx = g.ColL[4] + (g.ColR[4] - g.ColL[4]) / 2;
            if (row.Up.HasValue)
            {
                string t = "↑" + PageRef(row.Up.Value);
                Text(t, cx - Measure(t, "song", 9) / 2, y + OffSmall9, "song", 9, PdfColors.Black);
            }
            if (row.Down.HasValue)
            {
                string t = "↓" + PageRef(row.Down.Value);
                Text(t, cx - Measure(t, "song", 9) / 2, y + OffSmall9 + LineHeight, "song", 9, PdfColors.Black);
            }
            y += h;
        }
    }

    /// <summary>版心：竖排谱名、类型、堂号 + 鱼尾 + 页码</summary>
    public void DrawBand(string bandTitle, string bandTang)
    {
        var g = _g;
        float bdy = g.BandDy;
        float bx = g.Even ? BandTitleXEven : BandTitleX;
        float sx = g.Even ? BandShiXEven : BandShiX;
        float tx = g.Even ? BandTangXEven : BandTangX;
        float numX = g.Even ? BandNumXEven : BandNumX;

        Vertical(bandTitle, bx, BandTitleY + bdy, BandTitleStep, BandTitleSize);
        Vertical("世系表", sx, BandShiY + bdy, BandShiStep, 18);
        Vertical(bandTang, tx, BandTangY + bdy, BandTangStep, BandTangSize);

        // 鱼尾（“世系表”竖排标题上下的箭头状装饰）：改为虚线轮廓。
        float[] fx = g.Even ? FishXEven : FishX;
        var (f1a, f1b) = FishY[0];
        var (f2a, f2b) = FishY[1];
        float mid = (fx[0] + fx[1]) / 2;
        using (var p = new PdfPaint
        {
            Color = PdfColors.Black, Style = PdfPaintStyle.Stroke, StrokeWidth = 0.95f,
            IsAntialias = false, PathEffect = PdfPathEffect.CreateDash(new[] { 3f, 2f }, 0f)
        })
        {
            using var path = new PdfPath();
            path.MoveTo(fx[0], f1a + bdy); path.LineTo(fx[1], f1a + bdy); path.LineTo(fx[1], f1b + bdy);
            path.LineTo(mid, (f1a + f1b) / 2 + bdy); path.LineTo(fx[0], f1b + bdy); path.Close();
            _canvas.DrawPath(path, p);
            DashedLine(fx[0], f1a + 4.9f + bdy, fx[1] - 9.4f, f1a + 4.9f + bdy, 0.95f);

            using var path2 = new PdfPath();
            path2.MoveTo(fx[1], f2b + bdy); path2.LineTo(fx[0], f2b + bdy); path2.LineTo(fx[0], f2a + bdy);
            path2.LineTo(mid, (f2a + f2b) / 2 + bdy); path2.LineTo(fx[1], f2a + bdy); path2.Close();
            _canvas.DrawPath(path2, p);
            DashedLine(fx[0], f2b - 5.0f + bdy, fx[1] - 9.4f, f2b - 5.0f + bdy, 0.95f);
        }

        // 页码
        Text(CurrentPage.ToString(), numX, ContentBottom - 12.9f + g.Dy, "song", 9, PdfColors.Black);
    }

    private void Vertical(string text, float x, float yTop, float step, float size)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            Text(chars[i].ToString(), x, yTop + i * step, "song", size, PdfColors.Black);
    }

    public void Dispose()
    {
        _pdf.Close();
        _song?.Dispose();
        _kai?.Dispose();
        foreach (var p in _paints.Values) p.Dispose();
    }
}
