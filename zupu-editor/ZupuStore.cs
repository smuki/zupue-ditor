using System.Globalization;
using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>
/// 对本地数据层 ZupuEditor.Data.ZupuRepository 的薄封装：集中放置界面需要的组合操作（重算世代、分支统计、日期时间换算等）。
/// 数据读写的具体实现全部在 ZupuEditor/Data（JSON 族谱文件读写，保存时自动 .bak 备份）中完成。
/// </summary>
public sealed class ZupuStore : IDisposable
{
    public ZupuRepository Repo { get; }
    public ZupuInfo Info { get; private set; }
    public List<Person> People { get; private set; } = new();
    public Dictionary<string, Person> ByMeid { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    private FileEditLock _editLock;
    /// <summary>当前文件被另一个 ZupuEditor 实例占用时的提示（仍可查看；保存有冲突检测）。</summary>
    public string LockWarning { get; private set; }

    public ZupuStore(ZupuRepository repo)
    {
        Repo = repo ?? throw new ArgumentNullException(nameof(repo));
        // “消息/操作记录”展示本次会话的操作日志；日志只保留在内存，不写入 JSON（保存时移除旧 tb_CaoZuoRj 表）。
        Repo.EnableOperationLog = true;
        AcquireLock(Repo.DatabasePath);
    }

    public string DatabasePath => Repo.DatabasePath;

    private void AcquireLock(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _editLock = FileEditLock.TryAcquire(path);
        LockWarning = _editLock == null
            ? "该族谱文件已在另一个 ZupuEditor 窗口中打开：\n" + path +
              "\n\n同一族谱只允许一个编辑窗口；请先关闭已打开的窗口，本窗口将退出。"
            : null;
    }

    public void Open(string path)
    {
        string oldPath = DatabasePath;
        bool same = !string.IsNullOrEmpty(oldPath) && !string.IsNullOrEmpty(path) &&
                    string.Equals(Path.GetFullPath(oldPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        FileEditLock newLock = null;
        if (!same)
        {
            newLock = FileEditLock.TryAcquire(path);
            if (newLock == null)
                throw new InvalidOperationException("该族谱已在另一个 ZupuEditor 窗口中打开：" + path);
        }
        try
        {
            Repo.Open(path);
        }
        catch
        {
            newLock?.Dispose();
            throw;
        }
        if (!same)
        {
            _editLock?.Dispose();
            _editLock = newLock;
            LockWarning = null;
        }
        else if (_editLock == null)
        {
            // 启动时文件正被占用、后来对方已退出：借这次同文件重开补拿锁。
            AcquireLock(path);
        }
    }

    public void Reload()
    {
        People = Repo.LoadPeople();
        ByMeid = new Dictionary<string, Person>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in People)
            if (!string.IsNullOrEmpty(p.Meid)) ByMeid[p.Meid] = p;
        try { Info = Repo.LoadInfo("1"); } catch { Info = null; }
    }

    // ---------------- 树结构辅助 ----------------

    public IEnumerable<Person> Roots()
        => People.Where(p => string.IsNullOrEmpty(p.Upid) || !ByMeid.ContainsKey(p.Upid))
                 .OrderBy(p => p.PaiHang).ThenBy(p => p.Id);

    /// <summary>某族员的下级节点：配偶（DaiShu 同级）+ 子女，按排行、ID 排序（与原软件一致：排行小的在前）。</summary>
    public List<Person> ChildrenOf(string meid)
    {
        if (string.IsNullOrEmpty(meid)) return new();
        return People.Where(p => string.Equals(p.Upid, meid, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(p => p.IsSpouse ? 0 : 1)
                     .ThenBy(p => p.PaiHang).ThenBy(p => p.Id).ToList();
    }

    /// <summary>当前节点及全部后代（含配偶）的 MEID 集合。</summary>
    public HashSet<string> Subtree(string meid)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        if (!string.IsNullOrEmpty(meid) && ByMeid.ContainsKey(meid)) stack.Push(meid);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (!set.Add(cur)) continue;
            foreach (var c in ChildrenOf(cur)) stack.Push(c.Meid);
        }
        return set;
    }

    public int BranchCount(string meid) => Subtree(meid).Count;

    public Person Find(string meid) => meid != null && ByMeid.TryGetValue(meid, out var p) ? p : null;
    public string NameOf(string meid)
    {
        var p = Find(meid);
        return p == null ? "" : (string.IsNullOrWhiteSpace(p.Ming) ? Loc.T("tree.noname") : p.Ming);
    }

    // ---------------- 业务组合操作 ----------------

    /// <summary>重算世代与排行，并把根祖世代设为 newRootGeneration（原软件“世代”功能）。</summary>
    public int RebuildGenerations(int newRootGeneration)
    {
        var before = new Dictionary<string, (int DaiShu, int PaiHang)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in People) before[p.Meid ?? ""] = (p.DaiShu, p.PaiHang);

        // 先让仓库把世代/排行规范化（根=1、逐级+1），再在规范值上整体平移到新根世代。
        // 注意不能继续使用调用前的 People 快照，否则会把仓库刚重建的结果覆盖成“旧世代+偏移”。
        Repo.RebuildGenerations();
        Reload();
        int shift = newRootGeneration - 1;
        if (shift != 0)
        {
            foreach (var p in People.OrderBy(p => p.Id).ToList())
            {
                int want = p.DaiShu + shift;
                if (want == p.DaiShu) continue;
                Repo.UpdatePerson(p.Meid, x => x.DaiShu = want);
            }
            Reload();
        }

        int changed = 0;
        foreach (var p in People)
        {
            if (!before.TryGetValue(p.Meid ?? "", out var b) || b.DaiShu != p.DaiShu || b.PaiHang != p.PaiHang)
                changed++;
        }
        return changed;
    }

    public int MinRootGeneration()
    {
        var roots = Roots().ToList();
        return roots.Count == 0 ? 1 : roots.Min(r => r.DaiShu);
    }

    // ---------------- 日期 / 时间换算 ----------------

    /// <summary>原库时间为 yyyymmdd.hhmmss 的 double，转成可读文本。</summary>
    public static string FormatStamp(double stamp)
    {
        if (stamp <= 0) return "";
        try
        {
            // 20261223.174236 → 日期 + 时间
            long whole = (long)Math.Floor(stamp);
            double frac = stamp - whole;
            string s = whole.ToString("00000000", CultureInfo.InvariantCulture);
            if (s.Length != 8) return stamp.ToString("0.######", CultureInfo.InvariantCulture);
            int secs = (int)Math.Round(frac * 1000000.0); // hhmmss 以 6 位十进制小数保存
            // 原值是 hhmmss 形式的“数字小数部分”，如 .174236 = 17:42:36
            string t = secs.ToString("000000", CultureInfo.InvariantCulture);
            if (t.Length != 6) return stamp.ToString("0.######", CultureInfo.InvariantCulture);
            string ymd = s.Substring(0, 4) + "-" + s.Substring(4, 2) + "-" + s.Substring(6, 2);
            string hms = t.Substring(0, 2) + ":" + t.Substring(2, 2) + ":" + t.Substring(4, 2);
            return ymd + " " + hms;
        }
        catch { return stamp.ToString(CultureInfo.InvariantCulture); }
    }

    // ShengRiA / MoRiA 的兼容编码：
    //   只到年（可带旧时分）        → 年 + 旧时分（整数年或 0..1 的日内小数，保持原库含义）
    //   年-月 / 年-月-日（可带时分）→ 年 + (月*100 + 日 + 时分小数) / 10000
    // 例：1990-05 = 1990.0500；1990-05-12 = 1990.0512；1990-05-12 08:30 = 1990.0512354166…
    private const double DateScale = 10000.0;

    /// <summary>尝试从（年-月/日编码的）小数部分还原月、日、时分；旧式“仅时分”小数返回 false。</summary>
    private static bool TryDecodeDate(double frac, out int month, out int day, out double timeFraction)
    {
        month = 0; day = 0; timeFraction = frac;
        if (frac <= 0) return false;
        double raw = frac * DateScale;
        // 年份越大，double 减去整数部分后的误差越大（如 1977.0928 的 raw≈927.999999999）；
        // 1e-6 足够吸收 4 位年份的浮点误差，同时不会把 23:59:59 的时分误进位到次日。
        int code = (int)Math.Floor(raw + 1e-6);
        int m = code / 100, d = code % 100;
        if (m < 1 || m > 12) return false;
        if (d > DateTime.DaysInMonth(2000, m)) return false;
        month = m; day = d;
        timeFraction = raw - code;
        if (timeFraction < 0) timeFraction = 0;
        if (timeFraction > 1) timeFraction = 1;
        return true;
    }

    private static readonly string[] LunarMonthNames =
        { "", "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "十一月", "十二月" };
    private static readonly string[] LunarDayNames =
        { "", "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
          "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
          "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十" };

    /// <summary>
    /// 公历换算农历文本：
    ///   年-月-日 → 精确到日（1990-05-12 → 一九九〇年四月十八）；
    ///   年-月    → 取该公历月 15 日所在农历月，输出到月（1990-05 → 一九九〇年四月）；
    ///   仅年份   → 取该年 7 月 1 日所在农历年，输出到年（1990 → 一九九〇年）。
    /// 闰月显示“闰四月”；超出 .NET 农历历表范围（1901-02-19 至 2101-01-28）时返回空串。
    /// </summary>
    public static string SolarToLunar(double solarValue)
    {
        if (solarValue <= 0) return "";
        int year = (int)Math.Floor(solarValue);
        int month = 0, day = 0;
        bool decoded = TryDecodeDate(solarValue - year, out month, out day, out _);
        if (decoded && month < 1) return "";
        int precision; // 2=日，1=月，0=年
        DateTime solar;
        try
        {
            if (month == 0)
            {
                // 只到年：取年中（7 月 1 日）所在农历年；此时必与公历年份同一年。
                solar = new DateTime(year, 7, 1);
                precision = 0;
            }
            else if (day == 0)
            {
                // 只到月：公历月跨两个农历月时，以该月 15 日所在的农历月为准。
                solar = new DateTime(year, month, 15);
                precision = 1;
            }
            else
            {
                solar = new DateTime(year, month, day);
                precision = 2;
            }
        }
        catch { return ""; }
        var cal = new ChineseLunisolarCalendar();
        if (solar < cal.MinSupportedDateTime.Date || solar > cal.MaxSupportedDateTime.Date) return "";
        int lunarYear = cal.GetYear(solar);
        int lunarMonth = cal.GetMonth(solar);
        int lunarDay = cal.GetDayOfMonth(solar);
        int leap = cal.GetLeapMonth(lunarYear);
        bool isLeap = leap > 0 && lunarMonth == leap;
        // 有闰月时，闰月及其之后的 GetMonth 会把月份序号 +1；显示时还原为正常月序。
        int displayMonth = leap > 0 && lunarMonth >= leap ? lunarMonth - 1 : lunarMonth;
        if (displayMonth < 1 || displayMonth > 12 || lunarDay < 1 || lunarDay > 30) return "";
        string y = LunarYearText(lunarYear) + "年";
        if (precision == 0) return y;
        string m = (isLeap ? "闰" : "") + LunarMonthNames[displayMonth];
        return precision == 1 ? y + m : y + m + LunarDayNames[lunarDay];
    }

    /// <summary>农历年份统一用中文数字：1990 → 一九九〇。</summary>
    private static string LunarYearText(int year)
    {
        const string digits = "〇一二三四五六七八九";
        string y = year.ToString("0000", CultureInfo.InvariantCulture);
        var chars = new char[y.Length];
        for (int i = 0; i < y.Length; i++) chars[i] = digits[y[i] - '0'];
        return new string(chars);
    }

    /// <summary>
    /// 按公历年计算享年（用于“终于/卒于”措辞）：卒年 − 生年，不精确到月/日；
    /// 缺少年份或卒年早于生年返回 -1。满 70 岁用“终于”，否则（含未知）用“卒于”。
    /// </summary>
    public static int AgeAtDeath(double birth, double death)
    {
        if (birth <= 0 || death <= 0) return -1;
        int by = (int)Math.Floor(birth), dy = (int)Math.Floor(death);
        if (by <= 0 || dy <= 0 || dy < by) return -1;
        return dy - by;
    }

    /// <summary>从表单里的公历文本（年 / 年-月 / 年-月-日）换算农历；超出历表范围或非法时返回 false。</summary>
    public static bool TrySolarTextToLunar(string solarText, out string lunar)
    {
        lunar = "";
        double value = CombineDate(solarText, "", out bool ok);
        if (!ok) return false;
        lunar = SolarToLunar(value);
        return lunar.Length > 0;
    }

    private static double ExtractTimeFraction(double value)
    {
        double frac = value - Math.Floor(value);
        if (frac <= 0) return 0;
        return TryDecodeDate(frac, out _, out _, out double tf) ? tf : frac;
    }

    public static string FormatDate(double yearValue)
    {
        if (yearValue <= 0) return "";
        double whole = Math.Floor(yearValue);
        double frac = yearValue - whole;
        if (frac > 0 && TryDecodeDate(frac, out int month, out int day, out _))
        {
            return day > 0
                ? whole.ToString("0", CultureInfo.InvariantCulture) + "-" + month.ToString("00") + "-" + day.ToString("00")
                : whole.ToString("0", CultureInfo.InvariantCulture) + "-" + month.ToString("00");
        }
        return whole.ToString("0", CultureInfo.InvariantCulture);
    }

    public static string FormatTime(double dateValue)
    {
        double frac = dateValue - Math.Floor(dateValue);
        if (frac <= 0.0000001) return "";
        double timeFraction = TryDecodeDate(frac, out _, out _, out double tf) ? tf : frac;
        if (timeFraction <= 1e-9) return "";
        int minutes = (int)Math.Round(timeFraction * 24 * 60);
        minutes = ((minutes % (24 * 60)) + 24 * 60) % (24 * 60);
        return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00");
    }

    /// <summary>
    /// 把公历日期（年 / 年-月 / 年-月-日，支持 - / . 分隔或“1990年5月12日”）+ “HH:mm” 文本合成原库 double。
    /// 时分不在表单显示，但旧值仍通过隐藏控件传入并保留。
    /// </summary>
    public static double CombineDate(string dateText, string timeText, out bool ok)
    {
        ok = true;
        int year = 0, month = 0, day = 0;
        string d = (dateText ?? "").Trim();
        if (d.Length > 0)
        {
            d = d.Replace('年', '-').Replace('月', '-').Replace('日', '-').TrimEnd('-', ' ', '\t');
            var parts = d.Split(new[] { '-', '/', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 1 || parts.Length > 3) { ok = false; return 0; }
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out year) || year < 0 || year > 9999)
            { ok = false; return 0; }
            if (parts.Length >= 2)
            {
                if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out month) || month < 1 || month > 12 || year == 0)
                { ok = false; return 0; }
                if (parts.Length == 3)
                {
                    if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out day) ||
                        day < 1 || day > DateTime.DaysInMonth(year, month))
                    { ok = false; return 0; }
                }
            }
        }
        double timeFraction = 0;
        string t = (timeText ?? "").Trim().Replace('：', ':');
        if (t.Length > 0)
        {
            var parts = t.Split(':');
            if (parts.Length < 2 || parts.Length > 3) { ok = false; return 0; }
            if (!int.TryParse(parts[0], out int hh) || !int.TryParse(parts[1], out int mm) ||
                (parts.Length == 3 && !int.TryParse(parts[2], out _)))
            { ok = false; return 0; }
            if (hh < 0 || hh > 23 || mm < 0 || mm > 59) { ok = false; return 0; }
            timeFraction = (hh * 60 + mm) / 1440.0;
        }
        if (year == 0 && month == 0 && timeFraction == 0) return 0;
        if (month == 0) return Math.Floor((double)year) + timeFraction; // 年 + 旧式时分
        return year + ((month * 100 + day) + timeFraction) / DateScale;
    }

    /// <summary>
    /// 界面只编辑 HH:mm，但历史数据可能带秒（日内小数）。若用户没有改动“时分”文本，
    /// 保存时沿用旧值的秒/小数部分，避免只是打开再保存就把 17:42:36 取整成 17:43。
    /// 日期改为年-月/日编码时，秒也保留在新的日期分量上。
    /// </summary>
    public static double PreserveSeconds(double oldValue, double newValue, string newTimeText)
    {
        if (oldValue <= 0 || newValue <= 0) return newValue;
        string oldDisplayed = FormatTime(oldValue);
        string typed = (newTimeText ?? "").Trim().Replace('：', ':');
        if (!string.Equals(typed, oldDisplayed, StringComparison.Ordinal)) return newValue;
        double oldTimeFraction = ExtractTimeFraction(oldValue);
        if (oldTimeFraction <= 0) return newValue;
        double newYear = Math.Floor(newValue);
        double newFrac = newValue - newYear;
        if (TryDecodeDate(newFrac, out int month, out int day, out _))
            return newYear + ((month * 100 + day) + oldTimeFraction) / DateScale;
        return newYear + oldTimeFraction;
    }

    public void Dispose()
    {
        try { Repo.Dispose(); } finally { _editLock?.Dispose(); _editLock = null; }
    }
}
