using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ZupuEditor.Pdf;

/// <summary>
/// 面向 git 的族谱数据仓库 + 数据体检。
///
/// 为什么要「文本化主副本」：ZupuData.mdb 是 Access 私有格式（Jet4），二进制、不可 diff、
/// 微软已停止官方支持，多年后很可能打不开；而 JSON 是纯文本，可入 git、可 diff、可手工编辑，
/// 还能在没有 Access、没有软件的机器上重排版。
/// </summary>
internal static class Repo
{
    private static readonly Dictionary<string, string> TableDesc = new()
    {
        ["tb_zongpu"] = "族员主表：每人一条",
        ["tb_zongpu_info"] = "谱书信息：姓氏、谱名、地名、堂号等",
    };

    private static JsonWriterOptions Opts => new()
    {
        Indented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>以 UTF-8 无 BOM、LF 行尾写文件（与 .gitattributes 一致，避免整文件 diff）</summary>
    private static void WriteLf(string path, string content)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        var bytes = new UTF8Encoding(false).GetBytes(content.Replace("\r\n", "\n"));
        fs.Write(bytes, 0, bytes.Length);
    }

    /// <summary>生成适合 git 管理的族谱数据仓库</summary>
    public static void Write(string dir, DataTable zongpu, DataTable info, string sourceFile)
    {
        Directory.CreateDirectory(dir);

        // .gitattributes：固定行尾，避免 Windows/Unix 换行差异导致整文件变更
        WriteLf(Path.Combine(dir, ".gitattributes"),
            "# 文本文件统一按 LF 存储并检出为 LF，避免换行符差异造成整文件 diff\n" +
            "*.json text eol=lf\n*.csv  text eol=lf\n*.md   text eol=lf\n" +
            ".gitattributes text eol=lf\n" +
            "# 二进制不做换行转换\n*.pdf  binary\n*.mdb  binary\n");

        WriteTable(Path.Combine(dir, "tb_zongpu.json"), zongpu, sourceFile);
        WriteTable(Path.Combine(dir, "tb_zongpu_info.json"), info, sourceFile);
        WriteLf(Path.Combine(dir, "fields.md"), FieldDoc(zongpu, info));
        WriteLf(Path.Combine(dir, "README.md"), Readme(zongpu.Rows.Count, info.Rows.Count, sourceFile));
    }

    private static void WriteTable(string path, DataTable t, string sourceFile)
    {
        // 先写进内存，最后统一按 LF 落盘（Utf8JsonWriter 用 Environment.NewLine，Windows 下是 CRLF）
        var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Opts))
        {
        w.WriteStartObject();
        w.WriteString("表名", t.TableName);
        w.WriteString("说明", TableDesc.TryGetValue(t.TableName, out var d) ? d : t.TableName);
        w.WriteString("encoding", "UTF-8 without BOM");
        w.WriteString("来源文件", Path.GetFileName(sourceFile));
        w.WriteNumber("行数", t.Rows.Count);

        // 字段段：就地写明每个中文键对应的原库字段与类型
        w.WriteStartObject("字段");
        foreach (DataColumn c in t.Columns)
        {
            w.WriteStartObject(Snapshot.Cn(c.ColumnName));
            w.WriteString("库字段", c.ColumnName);
            if (ClanDate.IsDateField(c.ColumnName))
            {
                w.WriteString("类型", "日期时间");
                w.WriteString("表示", "ISO 8601 字符串");
                w.WriteString("库中类型", Snapshot.TypeName(c.DataType));
            }
            else
            {
                w.WriteString("类型", Snapshot.TypeName(c.DataType));
            }
            w.WriteString("空值", "省略不写（NULL／空串／零值）");
            if (Snapshot.FieldNote.TryGetValue(c.ColumnName, out var note)) w.WriteString("备注", note);
            w.WriteEndObject();
        }
        w.WriteEndObject();   // 字段

        w.WriteStartArray("行");
        foreach (DataRow r in Snapshot.SortForStorage(t))
        {
            w.WriteStartObject();
            foreach (DataColumn c in t.Columns)
            {
                object v = r[c];
                // 空值省略：NULL、空字符串、数值 0（语义性的 0 除外）
                if (EmptyValue.ShouldOmit(c.ColumnName, v, c.DataType)) continue;
                string cn = Snapshot.Cn(c.ColumnName);

                // 真日期字段：软件格式 → ISO 8601 字符串（与存档同一套规则）
                if (ClanDate.IsDateField(c.ColumnName))
                {
                    var iso = ClanDate.ToJsonValue(c.ColumnName, v, out _);
                    if (iso == null) continue;          // 值为 0 = 未记录，省略
                    w.WriteString(cn, (string)iso);
                    continue;
                }

                switch (c.DataType.Name)
                {
                    case "Int16": w.WriteNumber(cn, Convert.ToInt16(v)); break;
                    case "Int32": w.WriteNumber(cn, Convert.ToInt32(v)); break;
                    case "Int64": w.WriteNumber(cn, Convert.ToInt64(v)); break;
                    case "Double": w.WriteNumber(cn, Convert.ToDouble(v)); break;
                    case "Single": w.WriteNumber(cn, Convert.ToSingle(v)); break;
                    case "Decimal": w.WriteNumber(cn, Convert.ToDecimal(v)); break;
                    case "Boolean": w.WriteBoolean(cn, Convert.ToBoolean(v)); break;
                    case "DateTime": w.WriteString(cn, Convert.ToDateTime(v).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)); break;
                    default: w.WriteString(cn, Convert.ToString(v, CultureInfo.InvariantCulture)); break;
                }
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();   // 行
        w.WriteEndObject();
        }
        WriteLf(path, Encoding.UTF8.GetString(ms.ToArray()));
    }

    /// <summary>字段说明（Markdown 表格）：中文名 ←→ 原库字段名、类型</summary>
    private static string FieldDoc(DataTable zongpu, DataTable info)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# 字段说明");
        sb.AppendLine();
        sb.AppendLine("JSON 里的键名是中文；下表给出中文名与原 Access 数据库字段名的对应关系，");
        sb.AppendLine("以及字段类型。**类型不可省略**——读回时靠它还原整数/小数的区别。");
        sb.AppendLine();
        sb.AppendLine("数据行里 **NULL／空字符串／数值 0 一律省略不写**（缺省即为空）；");
        sb.AppendLine("但 `与上关系`（0 配偶／1 男／2 女）与 `序号` 的零值有独立语义，照常写出。");
        sb.AppendLine();
        foreach (var t in new[] { zongpu, info })
        {
            sb.AppendLine($"## {t.TableName}（{(TableDesc.TryGetValue(t.TableName, out var d) ? d : t.TableName)}）");
            sb.AppendLine();
            sb.AppendLine("| 中文名 | 原库字段 | 类型 | 说明 |");
            sb.AppendLine("|---|---|---|---|");
            foreach (DataColumn c in t.Columns)
            {
                string note = Snapshot.FieldNote.TryGetValue(c.ColumnName, out var n) ? n : "";
                string ty = ClanDate.IsDateField(c.ColumnName) ? "日期时间（ISO 8601）" : Snapshot.TypeName(c.DataType);
                sb.AppendLine($"| {Snapshot.Cn(c.ColumnName)} | `{c.ColumnName}` | {ty} | {note} |");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Readme(int people, int infos, string sourceFile) => $@"# 族谱数据仓库

本目录是「丝连族谱」数据的**文本化主副本**，用 git 做版本控制。

## 文件

| 文件 | 内容 |
|---|---|
| `tb_zongpu.json` | 族员主表，每人一条（{people} 条，40 列全量，含父/母标识的父子引用） |
| `tb_zongpu_info.json` | 谱书信息（{infos} 条） |
| `fields.md` | 字段对照表：中文名 ←→ 原库字段名、类型 |
| `.gitattributes` | 固定行尾（LF），避免换行差异造成整文件 diff |

族员行统一按 **世代 → 行序 → 序号 → MEID** 排序，同一辈的人按排行稳定排列，减少 git diff 噪音。

**键名是中文**：`""姓名"": ""锦木""`、`""世代"": 12`，打开即懂，不必先看懂 MEID/UPID 这类缩写。
每个表文件顶部的「字段」段写明每个中文键对应的**原库字段名**与**类型**——
类型不能省，读回时靠它区分整数与小数（`WeiWang` 是定点小数、`TreeBn` 是短整数）。

## 编辑须知

1. **只改数据，勿改结构**：字段名与类型不要变动；需要新字段时**追加**在末尾，旧的保留。
2. **编码 UTF-8 无 BOM**，缩进 2 空格，键顺序保持不变（否则整文件 diff）。
3. 改完先跑体检：`ZupuEditor\run.cmd --json zupu.json --validate`（在 software 目录执行）。
4. 出版：`ZupuEditor\run.cmd --json zupu.json --out zupu.pdf`。

## 与软件的关系

* 编辑器（`ZupuEditor`）直接读写 JSON 族谱文件；本目录是可供版本管理的数据副本。
* 本目录由命令行模式的 `--init-repo` 生成；`--snapshot` 生成存档。
* 原 Access `.mdb` 已不再需要；编辑器与命令行模式都只处理 JSON。

## 来源

原始库：`{Path.GetFileName(sourceFile)}`
";

    // ---------------------------------------------------------------- 体检

    /// <summary>数据体检：返回问题清单（空表示无异常）</summary>
    public static List<string> Validate(DataTable t)
    {
        var problems = new List<string>();
        var byId = new Dictionary<string, DataRow>();
        foreach (DataRow r in t.Rows) byId[r["MEID"].ToString()] = r;

        string S(DataRow r, string c) => t.Columns.Contains(c) && r[c] != DBNull.Value ? r[c].ToString() : "";
        int I(DataRow r, string c) => t.Columns.Contains(c) && r[c] != DBNull.Value ? Convert.ToInt32(r[c]) : 0;

        // 1) 孤儿引用
        foreach (DataRow r in t.Rows)
        {
            var up = S(r, "UPID");
            if (up.Length > 0 && !byId.ContainsKey(up))
                problems.Add($"孤儿引用：{S(r, "Ming")}（ID {I(r, "ID")}）的父记录 {up} 不在本表中");
            var mu = S(r, "MUID");
            if (mu.Length > 0 && !byId.ContainsKey(mu))
                problems.Add($"孤儿引用：{S(r, "Ming")} 的母记录 {mu} 不在本表中");
        }

        // 2) 世代断层 / 同辈排行重复
        var kids = new Dictionary<string, List<DataRow>>();
        foreach (DataRow r in t.Rows)
        {
            if (S(r, "UPGX") == "0") continue;
            var up = S(r, "UPID");
            if (!kids.TryGetValue(up, out var l)) kids[up] = l = new List<DataRow>();
            l.Add(r);
        }
        foreach (var kv in kids)
        {
            var parent = byId.TryGetValue(kv.Key, out var p) ? p : null;
            foreach (DataRow r in kv.Value)
            {
                if (parent != null && I(r, "DaiShu") - I(parent, "DaiShu") != 1)
                    problems.Add($"世代断层：{S(r, "Ming")}（第{I(r, "DaiShu")}世）的父 {S(parent, "Ming")} 是第{I(parent, "DaiShu")}世");
            }
            foreach (var dup in kv.Value.GroupBy(x => I(x, "PaiHang")).Where(g => g.Count() > 1))
                problems.Add($"排行重复：{S(parent, "Ming")} 的第 {dup.Key} 行有 {dup.Count()} 个子女");
        }

        // 3) 循环引用
        foreach (DataRow r in t.Rows)
        {
            var up = S(r, "UPID");
            if (up.Length == 0 || !byId.TryGetValue(up, out var p)) continue;
            if (S(p, "UPID") == S(r, "MEID"))
                problems.Add($"循环引用：{S(r, "Ming")} 与 {S(p, "Ming")} 互为父");
        }

        // 4) 同代重名（参照软件的「重名查询」）；“未知/N代未知”等占位名不算重名（与 Clan.IsPlaceholder 同一规则）。
        foreach (var g in t.AsEnumerable()
                     .Where(r => S(r, "UPGX") != "0" && S(r, "Ming").Length > 0 && !Clan.IsPlaceholder(S(r, "Ming")))
                     .GroupBy(r => I(r, "DaiShu") + "|" + S(r, "Ming"))
                     .Where(g => g.Count() > 1))
        {
            var first = (DataRow)g.First();
            problems.Add($"同代重名：第{I(first, "DaiShu")}世「{S(first, "Ming")}」出现 {g.Count()} 次");
        }

        // 5) 族根不唯一
        int roots = t.AsEnumerable().Count(r => S(r, "UPGX") != "0" && (S(r, "UPID").Length == 0 || !byId.ContainsKey(S(r, "UPID"))));
        if (roots > 1) problems.Add($"族根不唯一：表中有 {roots} 位无父族员，导出全谱时只会取其中一位");

        // 6) 姓名为空
        foreach (DataRow r in t.AsEnumerable().Where(r => S(r, "UPGX") != "0" && S(r, "Ming").Length == 0))
            problems.Add($"姓名为空：ID {I(r, "ID")}");

        return problems;
    }
}
