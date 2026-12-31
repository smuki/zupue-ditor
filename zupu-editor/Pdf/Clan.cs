using System.Data;

namespace ZupuEditor.Pdf;

/// <summary>族员一条记录（tb_zongpu）</summary>
internal sealed class Person
{
    public string Meid = "";
    public string Upid = "";
    public int Id;
    public string Ming = "";
    public string ZiHao = "";
    public int DaiShu;
    public int PaiHang;
    public int UpGx;          // 0=配偶 1=男 2=女
    public string JuDi = "";
    public double ShengRiA;          // 公历生辰（用于判断享年）
    public string ShengRiB = "";
    public string MoTxt = "";
    public double MoRiA;             // 公历卒殁（用于判断享年）
    public string MoRiB = "";
    public string ZangDi = "";
    public string ZhiYe = "";
    public string JianJie = "";      // 备注（自由文本）
    public string GrXX = "";         // 个人信息（自由文本）
    public string XiaoZhu = "";      // 小注（自定义注文）
    public string Txt1 = "", Txt2 = "", Txt3 = "";   // 自定义文本 1/2/3

    /// <summary>同性别兄弟中的排行（男/女各排一套）</summary>
    public int SonRank, DauRank;

    public bool IsFemale => UpGx == 2;

    public static Person From(DataRow r)
    {
        string Str(string c) => r[c] == DBNull.Value ? "" : Convert.ToString(r[c])?.Trim() ?? "";
        int Num(string c) => r[c] == DBNull.Value ? 0 : Convert.ToInt32(r[c]);
        double Dbl(string c) => r[c] == DBNull.Value ? 0 : Convert.ToDouble(r[c], System.Globalization.CultureInfo.InvariantCulture);
        return new Person
        {
            Meid = Str("MEID"),
            Upid = Str("UPID"),
            Id = Num("ID"),
            Ming = Str("Ming"),
            ZiHao = Str("ZiHao"),
            DaiShu = Num("DaiShu"),
            PaiHang = Num("PaiHang"),
            UpGx = Num("UPGX"),
            JuDi = Str("JuDi"),
            ShengRiA = Dbl("ShengRiA"),
            ShengRiB = Str("ShengRiB"),
            MoTxt = Str("MoTxt"),
            MoRiA = Dbl("MoRiA"),
            MoRiB = Str("MoRiB"),
            ZangDi = Str("ZangDi"),
            ZhiYe = Str("ZhiYe"),
            JianJie = Str("JianJie"),
            GrXX = Str("GrXX"),
            XiaoZhu = Str("XiaoZhu"),
            Txt1 = Str("Txt1"),
            Txt2 = Str("Txt2"),
            Txt3 = Str("Txt3"),
        };
    }
}

/// <summary>谱书信息（tb_zongpu_info）</summary>
internal sealed class ClanInfo
{
    public string Xing = "", ZpMc = "", Txt1 = "", Txt2 = "", Txt3 = "";

    public static ClanInfo From(DataRow r)
    {
        string Str(string c) => r[c] == DBNull.Value ? "" : Convert.ToString(r[c])?.Trim() ?? "";
        return new ClanInfo
        {
            Xing = Str("Xing"),
            ZpMc = Str("zpMc"),
            Txt1 = Str("txt1"),
            Txt2 = Str("txt2"),
            Txt3 = Str("txt3"),
        };
    }
}

/// <summary>
/// 存档的「空值」判定：哪些值在 JSON 里可以省略不写。
///
/// 规则：
///  * NULL（数据库空值）—— 省略
///  * 空字符串 ""   —— 省略（Access 里 NULL 与 "" 都是「没填」，业务等价）
///  * 数值 0        —— 省略（零值即「无」，如学源=0、贡献积分=0、权限=0）
///
/// 例外：**语义性的 0 必须保留**——`UPGX`（与上关系）0 表示「配偶」，
/// 与 1=男、2=女 是并列的分类值，不是「无」。这类字段列在 ZeroIsMeaningful 里。
/// </summary>
internal static class EmptyValue
{
    /// <summary>零值有独立语义、不能省略的字段（库字段名）</summary>
    private static readonly HashSet<string> ZeroIsMeaningful = new(StringComparer.OrdinalIgnoreCase)
    {
        "UPGX",      // 与上关系：0 配偶 / 1 男 / 2 女
        "ID",        // 序号：0 是合法的主键值
    };

    /// <summary>该值是否应从 JSON 中省略</summary>
    public static bool ShouldOmit(string field, object v, Type clr)
    {
        if (v == null || v == DBNull.Value) return true;      // NULL

        if (clr == typeof(string))
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) == "";

        // 数值 0：仅当该字段的 0 无独立语义时才省略
        if (ZeroIsMeaningful.Contains(field)) return false;
        try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) == 0d; }
        catch { return false; }
    }
}

/// <summary>族谱关系模型：父子、配偶、排行</summary>
internal sealed class Clan
{
    private readonly Dictionary<string, Person> _byId = new();
    private readonly Dictionary<string, List<Person>> _children = new();
    private readonly Dictionary<string, List<Person>> _spouses = new();
    private readonly Dictionary<string, (List<Person> sons, List<Person> daughters)> _meta = new();

    public Clan(IEnumerable<Person> people)
    {
        foreach (var p in people) _byId[p.Meid] = p;
        foreach (var p in people)
        {
            if (!_byId.ContainsKey(p.Upid)) continue;
            var bag = p.UpGx == 0 ? _spouses : _children;
            if (!bag.TryGetValue(p.Upid, out var list)) bag[p.Upid] = list = new List<Person>();
            list.Add(p);
        }
        foreach (var (pid, kids) in _children)
        {
            // 按行序（PaiHang）升序：行序是父母所有子女（不分男女）的统一排序号，
            // 不能先拆成「男、女」两段再排，否则排行在前的女儿会被挪到兄弟之后。
            // 未填行序（0 或负数）的排在同辈末尾，行序相同再按录入序号。
            kids.Sort((a, b) =>
            {
                int ra = a.PaiHang > 0 ? a.PaiHang : int.MaxValue;
                int rb = b.PaiHang > 0 ? b.PaiHang : int.MaxValue;
                return ra != rb ? ra.CompareTo(rb) : a.Id.CompareTo(b.Id);
            });
            int son = 0, dau = 0;
            var sons = new List<Person>();
            var daughters = new List<Person>();
            foreach (var k in kids)
            {
                if (k.IsFemale) { k.DauRank = ++dau; daughters.Add(k); }
                else { k.SonRank = ++son; sons.Add(k); }
            }
            _meta[pid] = (sons, daughters);
        }
    }

    public Person ById(string meid) => meid != null && _byId.TryGetValue(meid, out var p) ? p : null;

    public List<Person> Kids(string meid) => _children.TryGetValue(meid, out var l) ? l : new List<Person>();

    public List<Person> Wives(string meid) => _spouses.TryGetValue(meid, out var l) ? l : new List<Person>();

    /// <summary>子女显示顺序：按行序（PaiHang）从小到大，男女统一排序</summary>
    public List<Person> DisplayKids(string meid) => new List<Person>(Kids(meid));

    /// <summary>行引小字：父名 + 长子/次子/三女/之女 …</summary>
    public string RelationText(Person p)
    {
        var parent = ById(p.Upid);
        if (parent == null) return "";
        _meta.TryGetValue(parent.Meid, out var m);
        int rank = p.IsFemale ? p.DauRank : p.SonRank;
        int same = m.sons == null ? 0 : (p.IsFemale ? m.daughters.Count : m.sons.Count);
        string kind = p.IsFemale ? "女" : "子";
        string prefix = (rank == 1 && same <= 1) ? "之" : RankPrefix(rank);
        return StripGenPrefix(parent.Ming) + prefix + kind;
    }

    /// <summary>子女概述：子三：甲、乙、丙，女一：丁。</summary>
    public string ChildrenText(Person p)
    {
        if (!_meta.TryGetValue(p.Meid, out var m)) return "";
        var parts = new List<string>();
        if (m.sons.Count > 0)
            parts.Add("子" + CnNum(m.sons.Count) + "：" + string.Join("、", m.sons.ConvertAll(x => x.Ming)));
        if (m.daughters.Count > 0)
            parts.Add("女" + CnNum(m.daughters.Count) + "：" + string.Join("、", m.daughters.ConvertAll(x => x.Ming)));
        return parts.Count == 0 ? "" : string.Join("，", parts) + "。";
    }

    /// <summary>人物简介正文（notes=true 时带出备注/个人信息/小注/备注1-3）</summary>
    public string BioText(Person p, bool notes, bool includeRank = true)
    {
        string rankText = includeRank ? "行" + CnNum(p.PaiHang) : "排行" + CnNum(p.PaiHang);
        var text = rankText + string.Join("", DetailFields(p).ConvertAll(f => "，" + f)) + "。";
        text += ChildrenText(p);
        text += TextSegments(p, notes);
        foreach (var w in Wives(p.Meid))
            text += "\n◎配" + w.Ming + string.Join("", DetailFields(w).ConvertAll(f => "，" + f)) + "。" + TextSegments(w, notes);
        return text;
    }

    /// <summary>自由文本字段：表字段 → 标签（标签取自软件窗体定义）</summary>
    private static readonly (string Field, string Label)[] TextFields =
    {
        ("GrXX", "个人信息"),
        ("JianJie", "备注"),
        ("XiaoZhu", "小注"),
        ("Txt1", "备注1"),
        ("Txt2", "备注2"),
        ("Txt3", "备注3"),
    };

    /// <summary>自由文本字段各自成句，附在子女概述之后</summary>
    private static string TextSegments(Person p, bool notes)
    {
        if (!notes) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var (field, label) in TextFields)
        {
            var v = field switch
            {
                "GrXX" => p.GrXX,
                "JianJie" => p.JianJie,
                "XiaoZhu" => p.XiaoZhu,
                "Txt1" => p.Txt1,
                "Txt2" => p.Txt2,
                _ => p.Txt3,
            };
            if (v.Length == 0) continue;
            if (!v.EndsWith("。") && !v.EndsWith("！") && !v.EndsWith("？")) v += "。";
            sb.Append(label).Append("：").Append(v);
        }
        return sb.ToString();
    }

    /// <summary>字号、生卒、居所、职业、葬地等明细字段（顺序固定）</summary>
    private static List<string> DetailFields(Person p)
    {
        var f = new List<string>();
        if (p.ZiHao.Length > 0 && !p.ZiHao.StartsWith("@@")) f.Add(p.ZiHao);
        if (p.ShengRiB.Length > 0) f.Add("生于" + p.ShengRiB);
        if (p.JuDi.Length > 0) f.Add("居" + p.JuDi);
        if (p.ZhiYe.Length > 0) f.Add(p.ZhiYe);
        if (p.MoTxt.Length > 0)
        {
            string deathText = p.MoTxt.TrimStart('~');
            // 非 ~ 标记的措辞（殁于/卒于/故于/殇于/殁年）后面接农历卒年；~ 开头的完整标记句照原样输出。
            if (!p.MoTxt.StartsWith("~", StringComparison.Ordinal) && p.MoRiB.Length > 0 && IsDeathWordingPrefix(deathText))
                deathText += p.MoRiB;
            f.Add(deathText);
        }
        else if (p.MoRiB.Length > 0)
        {
            // 享年 >=70 用“终于”，不到 70 或无法判断年龄用“卒于”。
            int age = ZupuEditor.ZupuStore.AgeAtDeath(p.ShengRiA, p.MoRiA);
            f.Add((age >= 70 ? "终于" : "卒于") + p.MoRiB);
        }
        if (p.ZangDi.Length > 0)
        {
            // “~”开头为完整标记句（如“~夫妻同葬于某地”）：去掉标记符后直接输出，不再加“葬”前缀。
            if (p.ZangDi.StartsWith("~", StringComparison.Ordinal)) f.Add(p.ZangDi.TrimStart('~'));
            else f.Add("葬" + p.ZangDi);
        }
        return f;
    }

    /// <summary>卒殁措辞（不含 ~ 标记）：后面可直接拼接农历卒年。</summary>
    private static bool IsDeathWordingPrefix(string text) =>
        text == "殁于" || text == "卒于" || text == "故于" || text == "殇于" || text == "殁年";

    /// <summary>占位名去掉世代前缀：「8代-未知」→「未知」</summary>
    public static string StripGenPrefix(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name ?? "", @"^\d+代-?", "");

    /// <summary>是否占位名（用于默认起点判定）</summary>
    public static bool IsPlaceholder(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"^(\d+代-|\d+代未知|.*未知$)");

    /// <summary>兄弟排行前缀：长、次、三、四…</summary>
    public static string RankPrefix(int rank) => rank == 1 ? "长" : rank == 2 ? "次" : CnNum(rank);

    /// <summary>中文数字</summary>
    public static string CnNum(int n)
    {
        string[] d = { "零", "一", "二", "三", "四", "五", "六", "七", "八", "九" };
        if (n < 0) return "";
        if (n < 10) return d[n];
        if (n == 10) return "十";
        if (n < 20) return "十" + d[n % 10];
        if (n < 100) return d[n / 10] + "十" + (n % 10 != 0 ? d[n % 10] : "");
        return n.ToString();
    }
}
