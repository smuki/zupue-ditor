using System.Globalization;

namespace ZupuEditor.Pdf;

/// <summary>
/// 族谱数据里的「日期」处理。
///
/// 关键前提：**库里 40 列里只有 2 个是真日期**（CJtime 创建时间、EDtime 更新时间），
/// 其余带「年」「月」字样的字段都不是日期，绝不能转成时间戳：
///
/// | 字段 | 实际内容 | 能否转时间戳 |
/// |---|---|---|
/// | CJtime / EDtime | `20260223.191333` = YYYYMMDD.HHMMSS（软件自定格式） | ✅ 这是真日期 |
/// | ShengRiA 生辰公历 | `77`（年份数字） | ❌ 转了就毁 |
/// | ShengRiB 生辰农历 | `"1977年八月"`（农历文本） | ❌ 农历无公历时间戳 |
/// | MoRiA / MoRiB | 同上 | ❌ |
///
/// 写法选择：**ISO 8601 字符串**，而不是 Unix 时间戳。
///   - Unix 时间戳丢失时区信息（同一个数字在不同机器上解析出不同本地时刻），
///     且人眼完全不可读，与本存档「多年后还能看懂」的目标相悖；
///   - ISO 8601（`2026-02-23T19:13:33+08:00`）自带时区偏移、可读、是 JSON 事实标准，
///     任何语言的 JSON 库都能直接解析。
///
/// 往返无损：软件格式 ↔ ISO 8601 可精确互转（软件格式本身精度到秒，往返无误差），
/// 因此从 JSON 读回出的 PDF 与直接从 MDB 读出的 PDF 逐片段一致。
/// </summary>
internal static class ClanDate
{
    /// <summary>真日期字段（库字段名）——只有这些会做日期转换</summary>
    internal static readonly HashSet<string> DateFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "CJtime",   // 创建时间
        "EDtime",   // 更新时间
    };

    // 软件自定的日期格式 YYYYMMDD.HHMMSS（如 20260223.191333）在 SoftwareToIso 里按 yyyyMMddHHmmss 解析。

    /// <summary>软件格式 → ISO 8601 字符串。无法解析时返回 null（按空值处理）</summary>
    public static string SoftwareToIso(double v)
    {
        // 0 表示未记录（软件初始值）
        if (v <= 0) return null;

        // 小数部分是 HHmmss 的十进制写法，不是「天的小数」，需按整数处理
        double dayPart = Math.Floor(v);
        double frac = v - dayPart;
        long hms = (long)Math.Round(frac * 1_000_000d);   // 例：.191333 → 191333 → 19:13:33
        if (hms >= 86_400_000L) return null;               // 非法

        string ymd = ((long)dayPart).ToString("00000000", CultureInfo.InvariantCulture);
        if (ymd.Length != 8) return null;

        string hh = (hms / 10000).ToString("00", CultureInfo.InvariantCulture);
        string mm = ((hms / 100) % 100).ToString("00", CultureInfo.InvariantCulture);
        string ss = (hms % 100).ToString("00", CultureInfo.InvariantCulture);

        if (!DateTime.TryParseExact(ymd + hh + mm + ss, "yyyyMMddHHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return null;

        return dt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    }

    /// <summary>ISO 8601 字符串 → 软件格式的 double。无法解析时返回原值</summary>
    public static double IsoToSoftware(string iso)
    {
        if (string.IsNullOrEmpty(iso)) return 0;
        if (!DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var dto))
            return 0;
        var local = dto.ToLocalTime();
        double dayPart = local.Year * 10000 + local.Month * 100 + local.Day;
        double frac = (local.Hour * 10000 + local.Minute * 100 + local.Second) / 1000000d;
        return dayPart + frac;
    }

    /// <summary>判断某个库字段是否为真日期字段</summary>
    public static bool IsDateField(string field) => DateFields.Contains(field);

    /// <summary>把库里存的值转成可写出的 JSON 值；非日期字段原样返回</summary>
    public static object ToJsonValue(string field, object v, out bool handled)
    {
        handled = false;
        if (v == null || v == DBNull.Value) return null;
        if (!IsDateField(field)) return v;

        double d;
        try { d = Convert.ToDouble(v, CultureInfo.InvariantCulture); }
        catch { return v; }

        var iso = SoftwareToIso(d);
        handled = true;
        return iso;   // null 表示未记录，写出时省略
    }
}
