using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ZupuEditor.Pdf;

/// <summary>
/// 族谱数据快照（JSON）——面向长期存档与跨工具流转。
///
/// 设计取舍（相对「英文键 + 独立 schema 段」）：
///  1. **键名用中文**：字段名直接就是「姓名」「世代」「居地」，打开文件即懂，
///     不必对照另一段说明；多年后的人不需要先看懂 MEID/UPID 这类缩写。
///  2. **类型就地标注**：每张表顶部有一个「字段」段，逐字段写明「中文名 → 库字段名 / 类型」，
///     既保留类型（无损还原的关键），又保留与原库列名的对应关系（将来写回 MDB 时需要）。
///  3. **无损**：数字/字符串/空值可区分，读回时按字段段还原 CLR 类型，
///     因此「从 MDB 读」与「从 JSON 读」导出的 PDF 完全一致。
///  4. **可追溯**：meta 段记录工具版本、各表行数（`--snapshot` 直接复制原 JSON；不再写导出时间）。
///  5. **人也能读**：另出一份 UTF-8 BOM 的 CSV 明细表，任何表格软件都能打开。
///
/// 兼容性：旧格式（英文键 + 根级 schema 段）仍可读入，见 FromJson。
/// </summary>
internal static class Snapshot
{
    public const string Format = "zupu-clan-snapshot";
    public const int SchemaVersion = 2;   // v2：键名中文化 + 字段段就地声明类型

    /// <summary>库字段名 → 中文名（依据：软件 SQL 脚本中的作者别名、.mde 窗体与表定义的中文标签）</summary>
    internal static readonly Dictionary<string, string> FieldCn = new()
    {
        // ---- tb_zongpu ----
        ["MEID"] = "唯一标识",
        ["UPID"] = "父标识",
        ["MUID"] = "母标识",
        ["ID"] = "序号",
        ["Ming"] = "姓名",
        ["Xing"] = "姓",
        ["ZiHao"] = "字号",
        ["ZiBei"] = "字辈",
        ["DaiShu"] = "世代",
        ["PaiHang"] = "行序",
        ["UPGX"] = "与上关系",
        ["ShengRiA"] = "生辰公历",
        ["ShengRiB"] = "生辰农历",
        ["MoRiA"] = "殁公历",
        ["MoRiB"] = "殁农历",
        ["MoTxt"] = "卒殁标识",
        ["JuDi"] = "居地",
        ["ZhiYe"] = "职业",
        ["ZangDi"] = "葬地",
        ["GrXX"] = "个人信息",
        ["JianJie"] = "备注",
        ["XiaoZhu"] = "小注",
        ["XueYuan"] = "学源",
        ["WeiWang"] = "贡献积分",
        ["TreeBn"] = "树标记",
        ["TreeBn2"] = "树标记2",
        ["BiaoJi"] = "标记",
        ["BiaoQian"] = "标记前",
        ["Qx"] = "权限",
        ["Pwd"] = "密码",
        ["UNID"] = "通用标识",
        ["EDinfo"] = "编辑信息",
        ["CJtime"] = "创建时间",
        ["EDtime"] = "更新时间",
        ["zz"] = "辅助标记",
        ["Txt1"] = "备注1",
        ["Txt2"] = "备注2",
        ["Txt3"] = "备注3",
        ["Num1"] = "数值1",
        ["Num2"] = "数值2",
        // ---- tb_zongpu_info ----
        ["ZpID"] = "谱书标识",
        ["zpMc"] = "谱名",
        ["BangBen"] = "版本",
        ["CjRq"] = "创建日期",
        ["XgRq"] = "修改日期",
        ["CjR"] = "主编人",
        ["YhID"] = "用户标识",
        ["ZiBeiPaiHang"] = "字辈排行",
        ["ZpJianJie"] = "族谱简介",
        ["txt1"] = "地名",
        ["txt2"] = "堂号",
        ["txt3"] = "堂号2",
    };

    /// <summary>字段含义补充说明（中文名之外的额外解释）</summary>
    internal static readonly Dictionary<string, string> FieldNote = new()
    {
        ["MEID"] = "族员唯一标识（UUID）",
        ["UPID"] = "父的 MEID；无父为空",
        ["MUID"] = "母的 MEID；未指定为空",
        ["ZiHao"] = "字号；@@ 开头为系统标记，不显示",
        ["UPGX"] = "配偶 / 子 / 女（中文；旧文件 0 配偶、1 子、2 女 兼容读入）",
        ["ShengRiA"] = "生辰（公历数字）",
        ["ShengRiB"] = "生辰（农历文本）",
        ["MoRiA"] = "殁年（公历数字）",
        ["MoRiB"] = "殁年（农历文本）",
        ["MoTxt"] = "卒殁语；~ 开头为标记",
        ["ZangDi"] = "葬地；~ 开头为完整标记句，PDF 去掉 ~ 且不加“葬”前缀",
        ["WeiWang"] = "贡献积分总额，明细在 tb_zongpu_ww 表",
        ["CJtime"] = "创建时间（原库为 YYYYMMDD.HHMMSS 数值，本存档转 ISO 8601）",
        ["EDtime"] = "更新时间（原库为 YYYYMMDD.HHMMSS 数值，本存档转 ISO 8601）",
    };

    /// <summary>中文键 → 库字段名</summary>
    internal static string CnToField(string cn) =>
        FieldCn.FirstOrDefault(kv => kv.Value == cn).Key ?? cn;

    // ---------------------------------------------------------------- 排序

    /// <summary>
    /// 把族员按「族谱顺序」重排：世代由小到大，同代按父辈在上一代出现的顺序分组，
    /// 组内先男后女、同性别按行序（与 PDF 世系表的排版规则一致）。
    ///
    /// 为什么必须排：数据库的物理顺序是录入流水号，兄弟在 JSON 里会是乱的
    /// （例：帝平的五个子女在库里是 冬妹、佛娣、三妹、送来、义娣），
    /// 人工翻阅与 git diff 都难以对照。存档应当按族谱顺序呈现。
    ///
    /// 排序键（依次比较）：
    ///   1. 世代（DaiShu）
    ///   2. 父辈在本代中的出场次序（保证同代的兄弟连排）
    ///   3. 性别（男先女后）
    ///   4. 行序（PaiHang）
    ///   5. 序号（ID，最后兜底，保证排序稳定且可复现）
    /// </summary>
    public static List<DataRow> SortByClanOrder(DataTable t)
    {
        var rows = t.AsEnumerable().ToList();
        if (rows.Count == 0) return rows;

        // 非族员表（如 tb_zongpu_info）没有父子结构，按原有顺序返回
        bool hasClanCols = t.Columns.Contains("MEID") && t.Columns.Contains("UPID")
                        && t.Columns.Contains("UPGX") && t.Columns.Contains("DaiShu");
        if (!hasClanCols) return rows;

        // 建索引
        var byId = new Dictionary<string, DataRow>();
        foreach (var r in rows) byId[r["MEID"].ToString()] = r;

        int I(DataRow r, string c) =>
            t.Columns.Contains(c) && r[c] != DBNull.Value ? Convert.ToInt32(r[c]) : 0;
        string S(DataRow r, string c) =>
            t.Columns.Contains(c) && r[c] != DBNull.Value ? r[c].ToString() : "";

        // 子女分组：父 MEID → 子女列表（男先女后、同性别按行序）
        var kids = new Dictionary<string, List<DataRow>>();
        foreach (var r in rows)
        {
            if (S(r, "UPGX") == "0") continue;                 // 配偶不入子女组
            var up = S(r, "UPID");
            if (!kids.TryGetValue(up, out var l)) kids[up] = l = new List<DataRow>();
            l.Add(r);
        }
        foreach (var l in kids.Values)
            l.Sort((a, b) =>
            {
                int ga = I(a, "UPGX") == 2 ? 1 : 0, gb = I(b, "UPGX") == 2 ? 1 : 0;
                if (ga != gb) return ga - gb;                   // 男先女后
                int pa = I(a, "PaiHang"), pb = I(b, "PaiHang");
                if (pa != pb) return pa.CompareTo(pb);           // 同性别按行序
                return I(a, "ID").CompareTo(I(b, "ID"));        // 兜底
            });

        // 逐代展开：从族根开始，每代按「父辈在上一代的出场次序」排列
        var ordered = new List<DataRow>();
        var placed = new HashSet<string>();
        var roots = rows.Where(r => S(r, "UPGX") != "0" && !byId.ContainsKey(S(r, "UPID")))
                        .OrderBy(r => I(r, "DaiShu")).ThenBy(r => I(r, "ID")).ToList();
        if (roots.Count == 0) roots = rows.OrderBy(r => I(r, "DaiShu")).ThenBy(r => I(r, "ID")).Take(1).ToList();

        var level = roots;
        while (level.Count > 0)
        {
            var next = new List<DataRow>();
            foreach (var p in level)
            {
                if (!placed.Add(S(p, "MEID"))) continue;
                ordered.Add(p);
                if (kids.TryGetValue(S(p, "MEID"), out var l))
                    foreach (var c in l) next.Add(c);
            }
            level = next;
        }

        // 未被族树覆盖的（断链/孤儿）按世代+行序追加在末尾，保证不丢数据
        foreach (var r in rows)
            if (!placed.Contains(S(r, "MEID")))
                ordered.Add(r);

        return ordered;
    }

    /// <summary>
    /// 写盘（JSON / git）时的固定行序：世代 → 行序 → 序号 → MEID。
    /// 与 PDF 排版用的 <see cref="SortByClanOrder"/> 分开，避免改变族谱表的排版顺序。
    /// </summary>
    public static List<DataRow> SortForStorage(DataTable t)
    {
        var rows = t.AsEnumerable().ToList();
        if (rows.Count == 0) return rows;
        // 非族员表（如 tb_zongpu_info）保持调用方传入的顺序。
        if (!t.Columns.Contains("DaiShu") || !t.Columns.Contains("PaiHang")) return rows;

        int I(DataRow r, string c) =>
            t.Columns.Contains(c) && r[c] != DBNull.Value ? Convert.ToInt32(r[c]) : 0;
        string S(DataRow r, string c) =>
            t.Columns.Contains(c) && r[c] != DBNull.Value ? r[c].ToString() : "";

        return rows.OrderBy(r => I(r, "DaiShu"))
                   .ThenBy(r => I(r, "PaiHang"))
                   .ThenBy(r => I(r, "ID"))
                   .ThenBy(r => S(r, "MEID"), StringComparer.Ordinal)
                   .ToList();
    }

    /// <summary>库字段名 → 中文键名（无对应中文名时回落到原名）</summary>
    internal static string Cn(string field) =>
        FieldCn.TryGetValue(field, out var cn) ? cn : field;

    /// <summary>与上关系：中文（配偶/子/女）或旧数字 0/1/2 → 内部 0/1/2。</summary>
    private static int ParseUpGx(string s)
    {
        var t = (s ?? "").Trim();
        if (t == "配偶" || t == "妻" || t == "夫" || t == "0") return 0;
        if (t == "女" || t == "女儿" || t == "2") return 2;
        if (t == "子" || t == "男" || t == "儿子" || t == "1") return 1;
        return int.TryParse(t, out int v) ? Math.Clamp(v, 0, 2) : 1;
    }

    public static string TypeName(Type t) => t.Name switch
    {
        "Int16" => "短整数",
        "Int32" => "整数",
        "Int64" => "长整数",
        "Double" => "双精度小数",
        "Single" => "单精度小数",
        "Decimal" => "定点小数",
        "Boolean" => "布尔",
        "DateTime" => "日期时间",
        _ => "文本",
    };

    /// <summary>类型名 → CLR 类型（读回时还原，与原库完全一致）</summary>
    internal static Type ClrType(string cn) => cn switch
    {
        "短整数" => typeof(short),
        "整数" => typeof(int),
        "长整数" => typeof(long),
        "双精度小数" => typeof(double),
        "单精度小数" => typeof(float),
        "定点小数" => typeof(decimal),
        "布尔" => typeof(bool),
        "日期时间" => typeof(DateTime),
        _ => typeof(string),
    };


    // ---------------------------------------------------------------- 读

    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

    /// <summary>读取 JSON 文本：UTF-8（有/无 BOM）、UTF-16 BOM，非法 UTF-8 时回退 GB18030。</summary>
    public static string ReadJsonText(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return StrictUtf8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try { return StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding("GB18030").GetString(bytes);
        }
    }


    /// <summary>从 JSON 文本还原数据表</summary>
    public static (DataTable Zongpu, DataTable Info) FromJson(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;

        if (root.TryGetProperty("meta", out var meta))
        {
            if (meta.TryGetProperty("format", out var fmt) && fmt.GetString() != Format)
                throw new InvalidDataException($"不是族谱快照文件（format={fmt.GetString()}）");
        }

        // v2：中文结构「表」；v1：英文结构 tables
        JsonElement tables;
        if (root.TryGetProperty("表", out var v2)) tables = v2;
        else if (root.TryGetProperty("tables", out var v1)) tables = v1;
        else throw new InvalidDataException("快照里缺少「表」段");

        var zongpu = ReadTable(root, tables, "tb_zongpu");
        var info = ReadTable(root, tables, "tb_zongpu_info");
        return (zongpu, info);
    }

    private static DataTable ReadTable(JsonElement root, JsonElement tables, string name)
    {
        if (!tables.TryGetProperty(name, out var t))
            throw new InvalidDataException("快照里缺少表：" + name);

        var dt = new DataTable(name);

        // 字段段：v2 在「表 → 表名 → 字段」，v1 在根级「schema → 表名」
        Dictionary<string, (string Field, string Type)> fieldMap = new();
        if (t.TryGetProperty("字段", out var flds2))
        {
            foreach (var p in flds2.EnumerateObject())
            {
                string field = p.Value.TryGetProperty("库字段", out var f) ? f.GetString() : CnToField(p.Name);
                string ty = p.Value.TryGetProperty("类型", out var ty2) ? ty2.GetString() : "文本";
                fieldMap[p.Name] = (field, ty);
            }
        }
        else if (root.TryGetProperty("schema", out var sch) && sch.TryGetProperty(name, out var schT))
        {
            foreach (var p in schT.EnumerateObject())
                fieldMap[p.Name] = (p.Name, p.Value.TryGetProperty("type", out var ty) ? ty.GetString() : "文本");
        }

        var rows = t.TryGetProperty("行", out var r2) ? r2
                 : t.TryGetProperty("rows", out var r1) ? r1
                 : throw new InvalidDataException($"表 {name} 里缺少「行」段");

        // 列清单以「字段」段为唯一权威（不依赖第一行）——这样空值字段可省略而列不会丢。
        // 字段段缺失时（旧格式）才退回到按首行推断。
        var cnToCol = new Dictionary<string, string>();     // 中文键 → 库字段名
        var colToCn = new Dictionary<string, string>();     // 库字段名 → 中文键
        var colType = new Dictionary<string, Type>();        // 库字段名 → CLR 类型
        foreach (var (cn, fm) in fieldMap)
        {
            cnToCol[cn] = fm.Field;
            colToCn[fm.Field] = cn;
            // 日期字段的值是 ISO 8601 字符串，但底层仍是原库的双精度小数
            colType[fm.Field] = ClanDate.IsDateField(fm.Field)
                ? typeof(double)
                : (fm.Type != "文本" ? ClrType(fm.Type) : typeof(string));
        }

        if (fieldMap.Count > 0)
        {
            foreach (var (cn, fm) in fieldMap)
                if (!dt.Columns.Contains(fm.Field))
                    dt.Columns.Add(fm.Field, colType[fm.Field]);
        }
        else
        {
            // 兜底：无字段段时按首行的实际值推断列与类型
            var first = rows.GetArrayLength() > 0 ? rows[0] : default;
            foreach (var prop in first.EnumerateObject())
            {
                Type clr = prop.Value.ValueKind == JsonValueKind.Number ? typeof(double) : typeof(string);
                if (!dt.Columns.Contains(prop.Name)) dt.Columns.Add(prop.Name, clr);
            }
        }

        foreach (var row in rows.EnumerateArray())
        {
            var dr = dt.NewRow();
            // 逐行建立「库字段名 → 值」映射，避免每格都线性扫描整行
            var rowValues = new Dictionary<string, JsonElement>();
            foreach (var prop in row.EnumerateObject())
            {
                string col = cnToCol.TryGetValue(prop.Name, out var fc) ? fc : prop.Name;
                rowValues[col] = prop.Value;
            }

            foreach (DataColumn c in dt.Columns)
            {
                if (!rowValues.TryGetValue(c.ColumnName, out var v) || v.ValueKind == JsonValueKind.Null)
                {
                    // 写出端省略了「空值」（NULL / 空串 / 零值），此处按类型还原：
                    //   数值 → 0；文本 → 空串；日期 → 0（软件用 0 表示未记录）
                    if (c.DataType == typeof(double) || c.DataType == typeof(int) ||
                        c.DataType == typeof(short) || c.DataType == typeof(long) ||
                        c.DataType == typeof(decimal) || c.DataType == typeof(float))
                        dr[c] = Convert.ChangeType(0, c.DataType, CultureInfo.InvariantCulture);
                    else if (c.DataType == typeof(string))
                        dr[c] = "";
                    continue;
                }

                object raw = v.ValueKind switch
                {
                    JsonValueKind.Number => c.DataType == typeof(decimal)
                        ? (object)v.GetDecimal()
                        : (c.DataType == typeof(double) || c.DataType == typeof(float)
                            ? v.GetDouble()
                            : (object)v.GetInt64()),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => v.GetString(),
                };

                // 与上关系：中文（配偶/子/女）或旧数字 0/1/2 → 内部 0/1/2。
                if (c.ColumnName == "UPGX" && raw is string upgxStr)
                    raw = ParseUpGx(upgxStr);

                // 真日期字段：ISO 8601 → 软件格式（还原成原库的数值形态，保证往返一致）
                if (ClanDate.IsDateField(c.ColumnName) && raw is string isoStr)
                {
                    dr[c] = ClanDate.IsoToSoftware(isoStr);
                    continue;
                }
                dr[c] = c.DataType == typeof(DateTime)
                    ? DateTime.Parse((string)raw, CultureInfo.InvariantCulture)
                    : Convert.ChangeType(raw, c.DataType, CultureInfo.InvariantCulture);
            }
            dt.Rows.Add(dr);
        }
        return dt;
    }

    // ---------------------------------------------------------------- CSV

    /// <summary>人可读的明细表（UTF-8 BOM，Excel/WPS 双击即开），父辈信息已冗余展开</summary>
    public static void WriteCsv(string path, DataTable zongpu)
    {
        var byId = new Dictionary<string, DataRow>();
        foreach (DataRow r in zongpu.Rows) byId[r["MEID"].ToString()] = r;

        string Get(DataRow r, string col)
        {
            if (!zongpu.Columns.Contains(col)) return "";
            var v = r[col];
            return v == null || v == DBNull.Value ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        using var sw = new StreamWriter(path, false, new UTF8Encoding(true));   // 带 BOM
        var head = new List<string>
        {
            "序号","姓名","姓","字号","世代","行序","与上关系","父姓名","父世代","母姓名",
            "配偶","生辰农历","卒殁标识","居地","职业","葬地","备注","个人信息","小注","备注1","备注2","备注3",
            "子女数","子女",
        };
        sw.WriteLine(string.Join(",", head.Select(Csv)));

        foreach (DataRow r in SortByClanOrder(zongpu))
        {
            var parent = byId.TryGetValue(Get(r, "UPID"), out var pr) ? pr : null;
            var mother = byId.TryGetValue(Get(r, "MUID"), out var mr) ? mr : null;
            var kids = zongpu.AsEnumerable()
                .Where(x => Get(x, "UPID") == Get(r, "MEID") && x["UPGX"].ToString() != "0")
                .OrderBy(x => Get(x, "UPGX") == "2" ? 1 : 0)      // 先男后女，同性别按行序
                .ThenBy(x => int.TryParse(Get(x, "PaiHang"), out var ph) ? ph : 0)
                .ThenBy(x => int.TryParse(Get(x, "ID"), out var id) ? id : 0)
                .ToList();
            var gx = r["UPGX"].ToString() == "0" ? "配偶" : (r["UPGX"].ToString() == "2" ? "女" : "男");

            var line = new List<string>
            {
                Get(r,"ID"), Get(r,"Ming"), Get(r,"Xing"), Get(r,"ZiHao"), Get(r,"DaiShu"), Get(r,"PaiHang"), gx,
                parent == null ? "" : Get(parent,"Ming"), parent == null ? "" : Get(parent,"DaiShu"),
                mother == null ? "" : Get(mother,"Ming"),
                string.Join(" ", zongpu.AsEnumerable()
                    .Where(x => x["UPID"].ToString() == Get(r,"MEID") && x["UPGX"].ToString() == "0")
                    .Select(x => Get(x,"Ming"))),
                Get(r,"ShengRiB"), Get(r,"MoTxt"), Get(r,"JuDi"), Get(r,"ZhiYe"), Get(r,"ZangDi"),
                Get(r,"JianJie"), Get(r,"GrXX"), Get(r,"XiaoZhu"), Get(r,"Txt1"), Get(r,"Txt2"), Get(r,"Txt3"),
                kids.Count.ToString(), string.Join("、", kids.Select(x => Get(x,"Ming"))),
            };
            sw.WriteLine(string.Join(",", line.Select(Csv)));
        }
    }

    private static string Csv(string v)
    {
        v ??= "";
        return v.Contains(',') || v.Contains('"') || v.Contains('\n')
            ? "\"" + v.Replace("\"", "\"\"") + "\""
            : v;
    }
}
