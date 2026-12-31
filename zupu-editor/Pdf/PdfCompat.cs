using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Filters;
using PdfSharp.Pdf.IO;
using PdfSharpDoc = PdfSharp.Pdf.PdfDocument;

namespace ZupuEditor.Pdf;

// 纯托管 PDF 绘图兼容层：保留原 Skia 绘图代码使用的少量类型/方法签名，
// 底层全部由 PDFsharp 6.2.4（MIT，纯托管）实现；不使用任何原生库。

public struct PdfColor
{
    public byte R, G, B;
    public PdfColor(byte r, byte g, byte b) { R = r; G = g; B = b; }
}

public static class PdfColors
{
    public static readonly PdfColor Black = new(0, 0, 0);
}

public enum PdfPaintStyle { Fill, Stroke }

public readonly struct PdfRect
{
    public readonly float Left, Top, Right, Bottom;
    public PdfRect(float left, float top, float right, float bottom)
    {
        Left = left; Top = top; Right = right; Bottom = bottom;
    }
}

internal sealed class PdfFontRegistry : IFontResolver
{
    private static readonly Dictionary<string, byte[]> Fonts = new();
    private static readonly PdfFontRegistry Instance = new();
    private static bool _installed;
    public static void Ensure()
    {
        if (_installed) return;
        GlobalFontSettings.FontResolver = Instance;
        _installed = true;
    }

    public static void Add(string familyName, byte[] fontBytes)
    {
        Ensure();
        Fonts[familyName] = fontBytes;
    }

    public static void Remove(string familyName)
    {
        if (familyName != null) Fonts.Remove(familyName);
    }

    public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic)
        => new FontResolverInfo(familyName);

    public byte[] GetFont(string faceName)
        => Fonts.TryGetValue(faceName, out var bytes) ? bytes : throw new FileNotFoundException("找不到内嵌字体：" + faceName);
}

public sealed class PdfTypeface : IDisposable
{
    private static int _next;
    internal string FamilyName { get; }
    internal TrueTypeUtil.FontData Data { get; }
    /// <summary>主字体缺字（含扩展区非 BMP 汉字）时按码点依次回退的字体链。</summary>
    internal List<PdfTypeface> Fallbacks { get; } = new();

    private PdfTypeface(string familyName, TrueTypeUtil.FontData data)
    {
        FamilyName = familyName; Data = data;
    }

    public static PdfTypeface FromFile(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return Create(File.ReadAllBytes(path));
        }
        catch { return null; }
    }

    public static PdfTypeface FromStream(Stream stream)
    {
        try
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return Create(ms.ToArray());
        }
        catch { return null; }
    }

    private static PdfTypeface Create(byte[] raw)
    {
        string family = "ZupuEditorPdfFont" + Interlocked.Increment(ref _next);
        var data = TrueTypeUtil.Load(raw, family);
        PdfFontRegistry.Add(family, data.Bytes);
        return new PdfTypeface(family, data);
    }

    private bool _disposed;
    /// <summary>导出结束释放该字体：同时移除静态注册表与 XFont 缓存，避免 GUI 多次导出累积系统字体（约 30MB/次）。</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var f in Fallbacks) f.Dispose();
        Fallbacks.Clear();
        PdfFontRegistry.Remove(FamilyName);
        PdfFontCache.Remove(FamilyName);
    }
}

public sealed class PdfFont : IDisposable
{
    public PdfTypeface Typeface { get; }
    public float Size { get; }

    public PdfFont(PdfTypeface typeface, float size)
    {
        Typeface = typeface; Size = size;
    }

    public ushort GetGlyph(char ch) => GetGlyph((int)ch);
    /// <summary>按 Unicode 码点取字形（支持扩展区汉字/代理对）。</summary>
    public ushort GetGlyph(int codePoint) => Typeface == null ? (ushort)0 : (ushort)Typeface.Data.Cmap.GlyphId(codePoint);
    public void Dispose() { }
}

public sealed class PdfFontMetrics
{
    public float Ascent;
}

public sealed class PdfPathEffect
{
    internal float[] Intervals { get; }
    internal float Phase { get; }

    private PdfPathEffect(float[] intervals, float phase)
    {
        Intervals = intervals; Phase = phase;
    }

    public static PdfPathEffect CreateDash(float[] intervals, float phase) => new(intervals, phase);
}

public sealed class PdfPaint : IDisposable
{
    public PdfTypeface Typeface { get; set; }
    public float TextSize { get; set; }
    public PdfColor Color { get; set; }
    public bool IsAntialias { get; set; }
    public bool SubpixelText { get; set; }
    public PdfPaintStyle Style { get; set; } = PdfPaintStyle.Fill;
    public float StrokeWidth { get; set; } = 1f;
    public PdfPathEffect PathEffect { get; set; }

#pragma warning disable WFO2000 // 每次按当前字体/字号新建度量对象是有意的（类似 Skia 的按需值）
    public PdfFontMetrics FontMetrics
    {
        get
        {
            float ascent = 0;
            if (Typeface != null && TextSize != 0)
                ascent = -(float)(Typeface.Data.Ascender * (double)TextSize / Typeface.Data.UnitsPerEm);
            return new PdfFontMetrics { Ascent = ascent };
        }
    }
#pragma warning restore WFO2000

    internal XFont GetXFont()
    {
        if (Typeface == null) return null;
        return PdfFontCache.Get(Typeface.FamilyName, TextSize);
    }

    /// <summary>按码点选择字体：主字体没有字形时依次尝试回退链，返回实际绘图字体（找不到则回主字体）。</summary>
    private PdfTypeface PickTypeface(int codePoint)
    {
        if (Typeface == null) return null;
        if (Typeface.Data.Cmap.GlyphId(codePoint) != 0) return Typeface;
        foreach (var f in Typeface.Fallbacks)
            if (f.Data.Cmap.GlyphId(codePoint) != 0) return f;
        return Typeface;
    }

    /// <summary>把一段文本按实际字体切成连续段（支持代理对/扩展区汉字）。</summary>
    internal List<(string Text, PdfTypeface Font)> SplitRuns(string text)
    {
        var runs = new List<(string Text, PdfTypeface Font)>();
        if (string.IsNullOrEmpty(text) || Typeface == null) return runs;
        for (int i = 0; i < text.Length;)
        {
            int cp = text[i], len = 1;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                len = 2;
            }
            var tf = PickTypeface(cp);
            string piece = text.Substring(i, len);
            if (runs.Count > 0 && ReferenceEquals(runs[^1].Font, tf))
                runs[^1] = (runs[^1].Text + piece, tf);
            else
                runs.Add((piece, tf));
            i += len;
        }
        return runs;
    }

    internal XFont FontOf(PdfTypeface typeface) => PdfFontCache.Get(typeface.FamilyName, TextSize);

    public float MeasureText(string text)
    {
        if (string.IsNullOrEmpty(text) || Typeface == null) return 0;
        float width = 0;
        foreach (var run in SplitRuns(text))
            width += (float)PdfMeasure.Width(run.Text, FontOf(run.Font));
        return width;
    }

    public void Dispose() { }
}

internal static class PdfFontCache
{
    private static readonly Dictionary<(string Family, float Size), XFont> Cache = new();

    public static XFont Get(string family, float size)
    {
        PdfFontRegistry.Ensure();
        var key = (family, size);
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var font)) return font;
            font = new XFont(family, size, XFontStyleEx.Regular,
                new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset));
            Cache[key] = font;
            return font;
        }
    }

    public static void Remove(string family)
    {
        if (family == null) return;
        lock (Cache)
        {
            foreach (var key in Cache.Keys.Where(k => k.Family == family).ToList()) Cache.Remove(key);
        }
    }
}

internal static class PdfMeasure
{
    private static XGraphics _gfx;

    private static void Ensure()
    {
        if (_gfx != null) return;
        var doc = new PdfSharpDoc();
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(400);
        page.Height = XUnit.FromPoint(400);
        _gfx = XGraphics.FromPdfPage(page);
    }

    public static double Width(string text, XFont font)
    {
        Ensure();
        return _gfx.MeasureString(text, font).Width;
    }
}

public sealed class PdfPath : IDisposable
{
    private readonly List<(float X, float Y)> _points = new();
    private bool _closed;

    public void MoveTo(float x, float y) { _points.Add((x, y)); }
    public void LineTo(float x, float y) { _points.Add((x, y)); }
    public void Close() { _closed = true; }

    internal XGraphicsPath ToXGraphicsPath()
    {
        var path = new XGraphicsPath();
        if (_points.Count >= 2)
        {
            path.AddLines(_points.Select(p => new XPoint(p.X, p.Y)).ToArray());
            if (_closed) path.CloseFigure();
        }
        return path;
    }

    public void Dispose() { }
}

public sealed class PdfCanvas
{
    private readonly PdfDocument _doc;
    internal PdfCanvas(PdfDocument doc) { _doc = doc; }

    private XGraphics Gfx => _doc.CurrentGraphics;

    private static XSolidBrush Brush(PdfColor c)
        => new(XColor.FromArgb(255, c.R, c.G, c.B));

    private static XPen Pen(PdfPaint paint)
    {
        var pen = new XPen(XColor.FromArgb(255, paint.Color.R, paint.Color.G, paint.Color.B), paint.StrokeWidth);
        if (paint.PathEffect != null && paint.PathEffect.Intervals != null && paint.PathEffect.Intervals.Length > 0)
            pen.DashPattern = paint.PathEffect.Intervals.Select(v => (double)v).ToArray();
        return pen;
    }

    public void DrawText(string text, float x, float baselineY, PdfPaint paint)
    {
        if (string.IsNullOrEmpty(text) || paint == null || paint.Typeface == null) return;
        // 按字体切段绘制：主字体缺字时自动用回退字体画该字（例如扩展区汉字由 SimSun-ExtB/微软雅黑补齐）。
        foreach (var run in paint.SplitRuns(text))
        {
            var font = paint.FontOf(run.Font);
            Gfx.DrawString(run.Text, font, Brush(paint.Color), x, baselineY, XStringFormats.BaseLineLeft);
            x += (float)PdfMeasure.Width(run.Text, font);
        }
    }

    public void DrawRect(float x, float y, float w, float h, PdfPaint paint)
    {
        if (paint.Style == PdfPaintStyle.Fill)
            Gfx.DrawRectangle(Brush(paint.Color), x, y, w, h);
        else
            Gfx.DrawRectangle(Pen(paint), x, y, w, h);
    }

    public void DrawRect(PdfRect rect, PdfPaint paint)
        => DrawRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, paint);

    public void DrawLine(float x1, float y1, float x2, float y2, PdfPaint paint)
        => Gfx.DrawLine(Pen(paint), x1, y1, x2, y2);

    public void DrawCircle(float x, float y, float radius, PdfPaint paint)
    {
        if (paint.Style == PdfPaintStyle.Fill)
            Gfx.DrawEllipse(Brush(paint.Color), x - radius, y - radius, radius * 2, radius * 2);
        else
            Gfx.DrawEllipse(Pen(paint), x - radius, y - radius, radius * 2, radius * 2);
    }

    public void DrawPath(PdfPath path, PdfPaint paint)
    {
        if (path == null) return;
        var xpath = path.ToXGraphicsPath();
        if (paint.Style == PdfPaintStyle.Fill)
            Gfx.DrawPath(Brush(paint.Color), xpath);
        else
            Gfx.DrawPath(Pen(paint), xpath);
    }
}

public sealed class PdfDocument : IDisposable
{
    private readonly PdfSharpDoc _doc = new();
    private readonly string _path;
    private XGraphics _gfx;
    private bool _closed;

    private PdfDocument(string path) { _path = path; }

    public static PdfDocument CreatePdf(string path) => new(path);

    internal XGraphics CurrentGraphics => _gfx ?? throw new InvalidOperationException("尚未开始 PDF 页面。");

    public PdfCanvas BeginPage(float width, float height)
    {
        EndPage();
        var page = _doc.AddPage();
        // 原 Skia 输出把 MediaBox 取整为整数页宽高（595×842）；保持与旧 PDF 相同。
        page.Width = XUnit.FromPoint(Math.Round(width, MidpointRounding.AwayFromZero));
        page.Height = XUnit.FromPoint(Math.Round(height, MidpointRounding.AwayFromZero));
        _gfx = XGraphics.FromPdfPage(page);
        return new PdfCanvas(this);
    }

    public void EndPage()
    {
        _gfx?.Dispose();
        _gfx = null;
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        EndPage();
        RemoveAutoDates(_doc.Info);
        // 先写入内存再落盘：避免 PDFsharp 的 Save(path) 在某些目录（如受限的 TEMP）直接创建文件失败。
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            _doc.Save(ms);
            bytes = ms.ToArray();
        }
        _doc.Dispose();
        bytes = FixSupplementaryToUnicode(bytes);
        File.WriteAllBytes(_path, bytes);
    }

    /// <summary>
    /// 策略：PDF 正文与元数据都不写自动导出时间。删除 Info 里的 CreationDate / ModDate，
    /// 使同一份族谱重复导出的元数据稳定（正文原本就没有“整理日期”）。
    /// </summary>
    private static void RemoveAutoDates(PdfDocumentInformation info)
    {
        if (info == null) return;
        info.Elements.Remove("/CreationDate");
        info.Elements.Remove("/ModDate");
    }

    private static readonly Regex ToUnicodeHexToken = new Regex("<([0-9A-Fa-f]{5,7})>", RegexOptions.Compiled);

    /// <summary>
    /// PDFsharp 6.2.4 给非 BMP 码点写 ToUnicode 时把码点直接写成 5/6 位十六进制（如 U+20164 → &lt;20164&gt;），
    /// 而 CMap 目标要求 UTF-16BE（应为 &lt;D841DC64&gt;）；否则 PDF 阅读器复制/搜索会得到错误字符。
    /// 这里在保存后重新打开 PDF，把所有 ToUnicode 流中 5–7 位的目标码点修正为代理对
    /// （源 CID 与 BMP 目标的 4 位写法不受影响）。没有非 BMP 字符时原样返回，不重写文件。
    /// </summary>
    private static byte[] FixSupplementaryToUnicode(byte[] pdf)
    {
        try
        {
            using var input = new MemoryStream(pdf);
            using var doc = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
            bool changed = false;
            foreach (PdfObject obj in doc.Internals.GetAllObjects())
            {
                if (obj is not PdfDictionary dict || !dict.Elements.ContainsKey("/ToUnicode")) continue;
                var toUnicode = dict.Elements.GetDictionary("/ToUnicode");
                var stream = toUnicode?.Stream;
                if (stream == null) continue;
                byte[] data;
                try { data = stream.UnfilteredValue; } catch { continue; }
                if (data == null || data.Length == 0) continue;
                string cmap = Encoding.ASCII.GetString(data);
                string fixedCmap = ToUnicodeHexToken.Replace(cmap, m =>
                {
                    string hex = m.Groups[1].Value;
                    int cp = Convert.ToInt32(hex, 16);
                    if (cp <= 0xFFFF || cp > 0x10FFFF) return m.Value;
                    var sb = new StringBuilder("<");
                    foreach (char c in char.ConvertFromUtf32(cp)) sb.Append(((int)c).ToString("X4"));
                    sb.Append('>');
                    return sb.ToString();
                });
                if (string.Equals(cmap, fixedCmap, StringComparison.Ordinal)) continue;
                // PdfStream.Value 要求写入“已按 Filter 编码后的原始字节”；ToUnicode 流通常带 FlateDecode。
                byte[] fixedBytes = Encoding.ASCII.GetBytes(fixedCmap);
                bool compressed = toUnicode.Elements.ContainsKey("/Filter");
                stream.Value = compressed ? new FlateDecode().Encode(fixedBytes, PdfFlateEncodeMode.Default) : fixedBytes;
                changed = true;
            }
            if (!changed) return pdf;
            // 重新打开/保存 PDFsharp 可能补上日期；这里再次清掉，保持“元数据不写自动时间”。
            RemoveAutoDates(doc.Info);
            using var output = new MemoryStream();
            doc.Save(output);
            return output.ToArray();
        }
        catch
        {
            // ToUnicode 修正只是文本复制/搜索兼容性增强；失败时回退到 PDFsharp 原始输出。
            return pdf;
        }
    }

    public void Dispose() => Close();
}
