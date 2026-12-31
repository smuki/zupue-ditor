using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>族员搜索/树过滤共用的匹配规则；查找对话框与左栏搜索框共用，避免两处条件不一致。</summary>
internal static class PersonSearch
{
    /// <summary>field：0=全部字段，1=姓名/字号/姓氏，2=居住地/葬地，3=职业，4=简介/个人信息/小注。</summary>
    public static bool Match(Person p, string q, int field)
    {
        if (p == null || string.IsNullOrEmpty(q)) return false;
        string[] keys = field switch
        {
            1 => new[] { p.Ming, p.ZiHao, p.Xing },
            2 => new[] { p.JuDi, p.ZangDi },
            3 => new[] { p.ZhiYe },
            4 => new[] { p.JianJie, p.GrXX, p.XiaoZhu },
            _ => new[] { p.Ming, p.ZiHao, p.Xing, p.ZiBei, p.JuDi, p.ZangDi, p.ZhiYe, p.JianJie, p.GrXX, p.XiaoZhu, p.MoTxt, p.ShengRiB, p.MoRiB, p.Txt1, p.Txt2, p.Txt3 }
        };
        foreach (var k in keys)
            if (!string.IsNullOrEmpty(k) && k.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    /// <summary>
    /// 计算搜索框过滤树时可见的节点：匹配者 + 其祖先链（保留谱系上下文）；
    /// 也把 forceMeid（当前选中/新增的人）及其祖先加入，避免操作后看不到当前人。
    /// query 为空时 Visible 返回 null，表示不启用过滤（显示整棵树）。
    /// </summary>
    public static (HashSet<string> Visible, HashSet<string> Matches) FilterTree(IEnumerable<Person> people, string query, string forceMeid)
    {
        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        query = (query ?? "").Trim();
        if (query.Length == 0) return (null, matches);

        var byMeid = new Dictionary<string, Person>(StringComparer.OrdinalIgnoreCase);
        var list = new List<Person>();
        foreach (var p in people)
        {
            if (p == null || string.IsNullOrEmpty(p.Meid)) continue;
            list.Add(p);
            byMeid[p.Meid] = p;
        }
        var visible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddChain(Person p)
        {
            int guard = 0;
            while (p != null && guard++ < 1000)
            {
                if (!visible.Add(p.Meid)) break;
                if (string.IsNullOrEmpty(p.Upid) || !byMeid.TryGetValue(p.Upid, out var parent)) break;
                p = parent;
            }
        }
        foreach (var p in list)
            if (Match(p, query, 0)) { matches.Add(p.Meid); AddChain(p); }
        if (!string.IsNullOrEmpty(forceMeid) && byMeid.TryGetValue(forceMeid, out var forced)) AddChain(forced);
        return (visible, matches);
    }
}
