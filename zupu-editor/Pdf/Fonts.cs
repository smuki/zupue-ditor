using System.IO.Compression;
using System.Reflection;

namespace ZupuEditor.Pdf;

/// <summary>
/// 选择要嵌入 PDF 的字体：默认优先用内置的精简子集，缺字时退到 GB2312 子集，再退到系统完整字体。
/// 也可以按配置改用系统字体（宋体/楷体/黑体/微软雅黑/仿宋）；此时 PDF 体积会明显增大。
/// PDFsharp 会把传入字体的字体程序写进 PDF，所以直接给系统字体时 PDF 约 16MB；
/// 改用这里预先生成的子集后只有几百 KB（见 fonts/make_subsets.py）。
/// </summary>
internal static class FontSelector
{
    public const string DefaultKey = "default";

    /// <summary>可选字体 ID（与编辑器“配置”界面、--body-font / --name-font 共用）。</summary>
    public static readonly (string Key, string Name)[] Choices =
    {
        (DefaultKey, "默认（内置子集）"),
        ("simsun", "宋体"),
        ("simkai", "楷体"),
        ("simhei", "黑体"),
        ("msyh", "微软雅黑"),
        ("simfang", "仿宋"),
    };

    private static readonly (string Song, string Kai, string Label)[] Embedded =
    {
        ("ZupuEditor.Pdf.fonts.simsun-used.ttf", "ZupuEditor.Pdf.fonts.simkai-used.ttf", "子集（精确：仅当前用字）"),
        ("ZupuEditor.Pdf.fonts.simsun-gb.ttf", "ZupuEditor.Pdf.fonts.simkai-gb.ttf", "子集（GB2312 一级+二级）"),
    };

    private static readonly string FontDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    private static string FontPath(string name) => Path.Combine(FontDir, name);

    // 主字体缺字时的逐字回退候选（按优先级）。SimSun-ExtB 覆盖扩展 B 区（如 𠮷），
    // 微软雅黑覆盖部分扩展区（如 𠅤）；它们只用于主字体没有字形的少数码点。
    private static readonly string[] SongFallbackFiles =
    {
        "msyh.ttc", "simsunb.ttf", "simhei.ttf", "simkai.ttf", "simfang.ttf", "simsun.ttc",
    };
    private static readonly string[] KaiFallbackFiles =
    {
        "msyh.ttc", "simsunb.ttf", "simkai.ttf", "simhei.ttf", "simfang.ttf", "simsun.ttc",
    };

    private static readonly string[] SongCandidates =
    {
        FontPath("simsun.ttc"), FontPath("simsun.ttf"),
        FontPath("msyh.ttc"), FontPath("simhei.ttf"),
    };

    private static readonly string[] KaiCandidates =
    {
        FontPath("simkai.ttf"), FontPath("simsun.ttc"), FontPath("simhei.ttf"),
    };

    // 正文字体角色（内部沿用 Song 命名）与姓名/简介字体角色（内部沿用 Kai 命名）。
    private static string _bodyKey = DefaultKey;
    private static string _nameKey = DefaultKey;

    public static bool IsKnown(string key) =>
        !string.IsNullOrEmpty(key) && Choices.Any(c => c.Key == key);

    public static void Configure(string bodyFont, string nameFont)
    {
        _bodyKey = IsKnown(bodyFont) ? bodyFont.ToLowerInvariant() : DefaultKey;
        _nameKey = IsKnown(nameFont) ? nameFont.ToLowerInvariant() : DefaultKey;
    }

    public static (PdfTypeface Song, PdfTypeface Kai, string Label) Select(string requiredChars)
    {
        // 默认方案：成对使用内置子集，保证 PDF 最小（与旧版行为完全一致）。
        if (_bodyKey == DefaultKey && _nameKey == DefaultKey)
        {
            foreach (var tier in Embedded)
            {
                var song = LoadResource(tier.Song);
                var kai = LoadResource(tier.Kai);
                if (song != null && kai != null && Covers(song, requiredChars) && Covers(kai, requiredChars))
                    return (song, kai, tier.Label);
                song?.Dispose();
                kai?.Dispose();
            }

            var sysSong = LoadFirst(SongCandidates, "宋体");
            var sysKai = LoadFirst(KaiCandidates, "楷体");
            AttachFallbacks(sysSong, requiredChars, true);
            AttachFallbacks(sysKai, requiredChars, false);
            string sysExtra = (sysSong.Fallbacks.Count > 0 || sysKai.Fallbacks.Count > 0) ? "（含扩展区回退）" : "";
            return (sysSong, sysKai, "系统完整字体" + sysExtra);
        }

        var body = _bodyKey == DefaultKey
            ? LoadDefaultRole(true, requiredChars, out var bodyLabel)
            : LoadSystemChoice(_bodyKey, true, requiredChars, out bodyLabel);
        var name = _nameKey == DefaultKey
            ? LoadDefaultRole(false, requiredChars, out var nameLabel)
            : LoadSystemChoice(_nameKey, false, requiredChars, out nameLabel);
        AttachFallbacks(body, requiredChars, true);
        AttachFallbacks(name, requiredChars, false);
        string label = "正文字体：" + bodyLabel + "；姓名/简介：" + nameLabel;
        if (body.Fallbacks.Count > 0 || name.Fallbacks.Count > 0) label += "（含扩展区回退）";
        return (body, name, label);
    }

    /// <summary>主字体缺少的码点，用系统里实际含该字的字体逐字回退（扩展区汉字等）。</summary>
    private static void AttachFallbacks(PdfTypeface primary, string requiredChars, bool body)
    {
        if (primary == null) return;
        var missing = new HashSet<int>();
        for (int i = 0; i < requiredChars.Length; i++)
        {
            int cp = requiredChars[i];
            if (char.IsHighSurrogate(requiredChars[i]) && i + 1 < requiredChars.Length && char.IsLowSurrogate(requiredChars[i + 1]))
                cp = char.ConvertToUtf32(requiredChars[i], requiredChars[++i]);
            if (cp == '\n' || cp == '\r' || cp == '\t') continue;
            if (primary.Data.Cmap.GlyphId(cp) == 0) missing.Add(cp);
        }
        if (missing.Count == 0) return;
        foreach (string file in body ? SongFallbackFiles : KaiFallbackFiles)
        {
            var tf = PdfTypeface.FromFile(FontPath(file));
            if (tf == null) continue;
            var covered = missing.Where(cp => tf.Data.Cmap.GlyphId(cp) != 0).ToList();
            if (covered.Count == 0) { tf.Dispose(); continue; }
            primary.Fallbacks.Add(tf);
            foreach (int cp in covered) missing.Remove(cp);
            if (missing.Count == 0) break;
        }
        // 系统完全没有可覆盖的扩展区字体时，用程序内置的 SimSun-ExtB（压缩后约 11.8MB）兜底，
        // 保证扩展 B 区（含 𠮷、𠅤 等）在非中文 Windows 上也能显示；仅缺字时才加载。
        if (missing.Count > 0)
        {
            var extb = LoadEmbeddedExtB();
            if (extb != null)
            {
                var covered = missing.Where(cp => extb.Data.Cmap.GlyphId(cp) != 0).ToList();
                if (covered.Count > 0) primary.Fallbacks.Add(extb);
                else extb.Dispose();
            }
        }
    }

    /// <summary>加载程序内置的 SimSun-ExtB 压缩字体（ZupuEditor.Pdf.fonts.simsunb.ttf.gz）；失败返回 null。</summary>
    internal static PdfTypeface LoadEmbeddedExtB()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ZupuEditor.Pdf.fonts.simsunb.ttf.gz");
            if (s == null) return null;
            using var gz = new GZipStream(s, CompressionMode.Decompress);
            return PdfTypeface.FromStream(gz);
        }
        catch { return null; }
    }

    /// <summary>某个角色仍用内置子集（优先精确子集，其次 GB2312，最后系统完整字体）。</summary>
    private static PdfTypeface LoadDefaultRole(bool body, string requiredChars, out string label)
    {
        foreach (var tier in Embedded)
        {
            var tf = LoadResource(body ? tier.Song : tier.Kai);
            if (tf != null && Covers(tf, requiredChars))
            {
                label = tier.Label + (body ? "·宋体" : "·楷体");
                return tf;
            }
            tf?.Dispose();
        }
        label = "系统完整字体" + (body ? "·宋体" : "·楷体");
        return LoadFirst(body ? SongCandidates : KaiCandidates, body ? "宋体" : "楷体");
    }

    /// <summary>按配置的字体 ID 从系统字体目录加载；未安装或不覆盖全文时回退到该角色的默认方案。</summary>
    private static PdfTypeface LoadSystemChoice(string key, bool body, string requiredChars, out string label)
    {
        string name = Choices.First(c => c.Key == key).Name;
        foreach (var path in SystemFiles(key))
        {
            if (!File.Exists(path)) continue;
            var tf = PdfTypeface.FromFile(path);
            if (tf == null) continue;
            if (Covers(tf, requiredChars))
            {
                label = name + "（系统字体）";
                return tf;
            }
            tf.Dispose();
        }

        var fallback = LoadDefaultRole(body, requiredChars, out var fallbackLabel);
        label = name + "（未安装或缺字，回退 " + fallbackLabel + "）";
        return fallback;
    }

    private static string[] SystemFiles(string key) => key switch
    {
        "simsun" => new[] { FontPath("simsun.ttc"), FontPath("simsun.ttf") },
        "simkai" => new[] { FontPath("simkai.ttf"), FontPath("simkai.ttc") },
        "simhei" => new[] { FontPath("simhei.ttf") },
        "msyh" => new[] { FontPath("msyh.ttc"), FontPath("msyh.ttf") },
        "simfang" => new[] { FontPath("simfang.ttf") },
        _ => Array.Empty<string>(),
    };

    private static PdfTypeface LoadResource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;
        return PdfTypeface.FromStream(ms);
    }

    /// <summary>每个字符（按 Unicode 码点，支持代理对/扩展区汉字）在字体里都有真实字形（glyph id != 0）。</summary>
    private static bool Covers(PdfTypeface typeface, string chars)
    {
        using var font = new PdfFont(typeface, 12f);
        for (int i = 0; i < chars.Length; i++)
        {
            int cp = chars[i];
            if (char.IsHighSurrogate(chars[i]) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
                cp = char.ConvertToUtf32(chars[i], chars[++i]);
            if (cp == '\n' || cp == '\r' || cp == '\t') continue;
            if (font.GetGlyph(cp) == 0) return false;
        }
        return true;
    }

    private static PdfTypeface LoadFirst(string[] candidates, string label)
    {
        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            var tf = PdfTypeface.FromFile(path);
            if (tf != null) return tf;
        }
        throw new FileNotFoundException("找不到可用的中文字体（" + label + "）：" + string.Join(" , ", candidates));
    }
}
