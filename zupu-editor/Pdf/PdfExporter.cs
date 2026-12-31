using System.Data;
using System.Text;

namespace ZupuEditor.Pdf;

/// <summary>把当前族谱 JSON 导出为世系表 PDF（原 ZupuPdf 的 7 种版式，现已内置到编辑器）。</summary>
internal static class PdfExporter
{
    public sealed class ExportResult
    {
        public string FontLabel = "";
        public int Pages;
        public int People;
        public int Generations;
        public string Title = "";
    }

    public static readonly string[] Styles = { "classic", "modern", "traditional", "oushi", "su", "pagoda", "biography" };

    public sealed class ExportOptions
    {
        public string JsonPath;
        public string OutPath;
        public string Style = "classic";
        public string BodyFont = FontSelector.DefaultKey;
        public string NameFont = FontSelector.DefaultKey;
        public string Root;
        public string ZpId = "1";
        public int? Base;
        public int Branch = 1;
        public bool NoNotes;
        /// <summary>true 时显式指定的 --zp 找不到就报错，而不是回退到第一条谱书信息。</summary>
        public bool ZpStrict;
    }

    public static ExportResult Export(string jsonPath, string outPath, string style, string bodyFont, string nameFont)
        => Export(new ExportOptions { JsonPath = jsonPath, OutPath = outPath, Style = style, BodyFont = bodyFont, NameFont = nameFont });

    public static ExportResult Export(ExportOptions o)
    {
        if (o == null) throw new ArgumentNullException(nameof(o));
        if (string.IsNullOrWhiteSpace(o.JsonPath) || !File.Exists(o.JsonPath))
            throw new FileNotFoundException("找不到族谱 JSON：" + o.JsonPath, o.JsonPath);
        if (string.IsNullOrWhiteSpace(o.OutPath))
            throw new ArgumentException("请选择 PDF 输出路径。");
        string style = o.Style;
        if (!Styles.Contains(style)) throw new ArgumentException("未知样式：" + style + "（可选 " + string.Join(" / ", Styles) + "）");
        if (!FontSelector.IsKnown(o.BodyFont)) throw new ArgumentException("未知正文字体：" + o.BodyFont);
        if (!FontSelector.IsKnown(o.NameFont)) throw new ArgumentException("未知姓名/简介字体：" + o.NameFont);
        // 输出与输入同路径会直接用 PDF 覆盖族谱 JSON（CLI 的 --out 与 GUI 的另存为都可能发生）。
        try
        {
            string fullJson = Path.GetFullPath(o.JsonPath), fullOut = Path.GetFullPath(o.OutPath);
            if (string.Equals(fullJson, fullOut, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("输出 PDF 不能与输入 JSON 同路径（会覆盖族谱数据）：" + fullOut);
        }
        catch (ArgumentException) { throw; }
        catch { /* 路径无法规范化时交给后续 IO 错误处理 */ }
        FontSelector.Configure(o.BodyFont, o.NameFont);

        bool modern = style == "modern";
        bool book = style != "classic" && !modern;

        string jsonText = Snapshot.ReadJsonText(o.JsonPath);
        var (zongpuTable, infoTable) = Snapshot.FromJson(jsonText);

        var people = new List<Person>();
        foreach (DataRow r in zongpuTable.Rows) people.Add(Person.From(r));
        if (people.Count == 0) throw new InvalidOperationException("族谱数据中没有族员，无法导出 PDF。");

        ClanInfo info = new();
        {
            DataRow pick = null;
            foreach (DataRow r in infoTable.Rows)
                if (Convert.ToString(r["ZpID"]) == o.ZpId) { pick = r; break; }
            if (pick == null && o.ZpStrict && infoTable.Rows.Count > 0)
                throw new InvalidOperationException("找不到 ZpID=" + o.ZpId + " 的谱书信息（可用：" +
                    string.Join(" / ", infoTable.Rows.Cast<DataRow>().Select(r => Convert.ToString(r["ZpID"]))) + "）");
            pick ??= infoTable.Rows.Count > 0 ? infoTable.Rows[0] : null;
            if (pick != null) info = ClanInfo.From(pick);
        }
        var clan = new Clan(people);

        // ---------- 谱书信息（版心文字） ----------
        string bandTitle = (info.Txt1.Length > 0 ? info.Txt1 : "某地")
                        + (info.Xing.Length > 0 ? info.Xing : "某氏")
                        + (info.ZpMc.Length > 0 ? info.ZpMc : "族谱");
        string bandTang = info.Txt2.Length > 0 ? info.Txt2 : (info.Txt3.Length > 0 ? info.Txt3 : "某某堂");

        // ---------- 起点：默认全谱，取族根；也可用 --root 指定姓名/ID ----------
        Person root = null;
        if (!string.IsNullOrEmpty(o.Root))
        {
            root = people.FirstOrDefault(p => p.Id.ToString() == o.Root)
                 ?? people.FirstOrDefault(p => p.Ming == o.Root)
                 ?? people.FirstOrDefault(p => p.Ming.Contains(o.Root));
            if (root == null) throw new InvalidOperationException("找不到起点：" + o.Root);
        }
        else
        {
            var roots = people.Where(p => p.UpGx != 0 && clan.ById(p.Upid) == null)
                              .OrderBy(p => p.DaiShu).ThenBy(p => p.Id).ToList();
            if (roots.Count > 0) root = roots[0];
            else
            {
                // 没有族根则退回到「支」：父辈有多个子女、有实际姓名、后代最多的人
                var size = new Dictionary<string, int>();
                int Sub(Person p)
                {
                    if (size.TryGetValue(p.Meid, out int v)) return v;
                    int n = 0;
                    foreach (var c in clan.Kids(p.Meid)) n += (Clan.IsPlaceholder(c.Ming) ? 0 : 1) + Sub(c);
                    size[p.Meid] = n;
                    return n;
                }
                foreach (var p in people)
                {
                    if (p.UpGx == 0 || Clan.IsPlaceholder(p.Ming)) continue;
                    var parent = clan.ById(p.Upid);
                    if (parent == null || clan.Kids(parent.Meid).Count < 2) continue;
                    if (root == null || Sub(p) > Sub(root)) root = p;
                }
                if (root == null) root = people.FirstOrDefault(p => p.UpGx != 0);
            }
        }
        if (root == null) throw new InvalidOperationException("未找到可导出的族员。");

        // 起始世代：全谱按族根本身世代，分支按「支」惯例（第2世起）；--base 可覆盖
        int baseGen = o.Base ?? (clan.ById(root.Upid) != null ? 2 : root.DaiShu);

        var rows = BuildRows(clan, root, baseGen, notes: !o.NoNotes, includeRank: !modern);
        int gens = rows.Count == 0 ? 0 : rows.Max(r => r.Gen) - rows.Min(r => r.Gen) + 1;
        var genCounts = rows.GroupBy(r => r.Gen).ToDictionary(g => g.Key, g => g.Count());
        string title = $"{root.Ming}({o.Branch})支下第{baseGen}世{gens}代{rows.Count}人";

        // ---------- 分页 ----------
        // classic/modern 的单条简介若超过一页容量，按行拆成若干续行（姓名加“（续）”）来分页，
        // 避免整行高过页面时冲出页底被裁掉。书版式各有自己的分页逻辑，仍用原始 rows。
        var paginationRows = (modern || style == "classic") ? SplitLongRows(rows, modern) : rows;
        var pages = new List<List<ShiXingRow>>();
        var cur = new List<ShiXingRow>();
        float used = 0;
        foreach (var r in paginationRows)
        {
            float h = modern ? ModernRenderer.RowHeight(r.Bio) : Renderer.RowHeight(r.Bio);
            if (modern)
            {
                float cap = pages.Count == 0 ? 610f : 706f;
                // 本行若落在当前页，会因“新页首行/新世代”而多画 30pt 色带，容量判断必须把这 30pt 算进去。
                bool needBand = cur.Count == 0 || r.Gen != cur[^1].Gen;
                float total = h + (needBand ? ModernRenderer.GenerationBandHeight : 0f);
                if (used + total > cap && cur.Count > 0)
                {
                    pages.Add(cur); cur = new List<ShiXingRow>(); used = 0;
                    total = h + ModernRenderer.GenerationBandHeight;   // 换页后本行成为新页首行，同样要画色带
                }
                cur.Add(r); used += total;
            }
            else
            {
                float cap = 748.3f - (pages.Count == 0 ? 103.7f : 65.8f);
                if (used + h > cap && cur.Count > 0) { pages.Add(cur); cur = new List<ShiXingRow>(); used = 0; }
                cur.Add(r); used += h;
            }
        }
        if (cur.Count > 0) pages.Add(cur);

        var rowPages = new Dictionary<int, int>();
        for (int i = 0; i < pages.Count; i++)
            foreach (var row in pages[i])
                if (!rowPages.ContainsKey(row.No)) rowPages[row.No] = i + 1;   // 续行不覆盖该人的首页页码

        string outDir = Path.GetDirectoryName(Path.GetFullPath(o.OutPath));
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

        string surname = info.Xing.Length > 0 ? info.Xing : "某";
        string modernTitle = surname + (surname.EndsWith("氏") ? "" : "氏") + "世系表";
        string modernSubtitle = root.Ming + "支下 · 自" + Clan.CnNum(baseGen) + "世至" + Clan.CnNum(baseGen + gens - 1) + "世 · 共" + Clan.CnNum(rows.Count) + "人";

        // 收集所有会进 PDF 的字符，供字体子集覆盖检查
        var usedText = new StringBuilder();
        foreach (var row in rows)
        {
            usedText.Append(row.GenText).Append(row.Order).Append(row.Name).Append(row.Bio);
            usedText.Append(row.No);
        }
        usedText.Append(title).Append(bandTitle).Append(bandTang).Append(Renderer.StaticText);
        if (modern)
            usedText.Append(modernTitle).Append(modernSubtitle).Append(ModernRenderer.StaticText);
        if (book) usedText.Append(BookRenderer.StaticText);
        for (int c = 0x20; c < 0x7f; c++) usedText.Append((char)c);

        string fontLabel;
        int pageCount;
        if (book)
        {
            string styleName = style switch
            {
                "traditional" => "传统竖排谱",
                "oushi" => "欧式五世一表",
                "su" => "苏式垂珠图",
                "pagoda" => "宝塔式支系总图",
                _ => "人物小传式"
            };
            using var br = new BookRenderer(o.OutPath, usedText.ToString(), style,
                surname + (surname.EndsWith("氏") ? "" : "氏") + styleName,
                root.Ming + "支下 · " + Clan.CnNum(baseGen) + "世起 · " + rows.Count + "人",
                bandTitle, rows, gens, rows.Count);
            fontLabel = br.FontLabel;
            br.RenderAll();
            pageCount = br.PageCount;
        }
        else
        {
            using IRenderer r = modern
                ? new ModernRenderer(o.OutPath, usedText.ToString(), pages.Count, rowPages, genCounts, modernTitle, modernSubtitle, bandTitle, gens, rows.Count)
                : new Renderer(o.OutPath, usedText.ToString(), rowPages);
            fontLabel = r.FontLabel;
            for (int i = 0; i < pages.Count; i++)
            {
                int pageNo = i + 1;
                r.BeginPage(pageNo);
                r.DrawFrame();
                r.DrawHeader();
                r.DrawTableRules();
                if (pageNo == 1) r.DrawTitle(title);
                // 文字基线以样例 PDF 的字框上沿为准（行顶 = 表格顶线）
                float startY = modern ? (pageNo == 1 ? 166f : 74f) : (pageNo == 1 ? 103.7f : 65.8f) + (pageNo >= 3 ? 19f : 0f);
                r.DrawRows(pages[i], startY);
                r.DrawBand(bandTitle, bandTang);
                r.EndPage();
            }
            pageCount = pages.Count;
        }
        if (!File.Exists(o.OutPath)) throw new IOException("PDF 未生成：" + o.OutPath);

        return new ExportResult
        {
            FontLabel = fontLabel,
            Pages = pageCount,
            People = rows.Count,
            Generations = gens,
            Title = title,
        };
    }

    /// <summary>把超长简介的“行”按分页容量拆成若干续行，保持同一行号/姓名/行引，仅供分页和绘制使用。</summary>
    private static List<ShiXingRow> SplitLongRows(List<ShiXingRow> rows, bool modern)
    {
        // 经典版每行 18.95pt（首/续页可用高度约 644/682pt），现代版每行 18pt+16pt（可用约 610/706pt，
        // 另加最多 30pt 世代带）；取 30 / 26 行可保证任一分块连同世代带都小于对应的最小可用高度。
        int maxLines = modern ? 26 : 30;
        var result = new List<ShiXingRow>(rows.Count);
        foreach (var r in rows)
        {
            var lines = modern ? ModernRenderer.WrapText(r.Bio) : Renderer.WrapText(r.Bio, Renderer.WrapChars);
            if (lines.Count <= maxLines) { result.Add(r); continue; }
            for (int start = 0; start < lines.Count; start += maxLines)
            {
                int take = Math.Min(maxLines, lines.Count - start);
                result.Add(new ShiXingRow
                {
                    No = r.No, Person = r.Person, Gen = r.Gen, GenText = r.GenText, Order = r.Order,
                    Name = start == 0 ? r.Name : r.Name + "（续）",
                    Bio = string.Join("\n", lines.GetRange(start, take)), Up = r.Up, Down = r.Down,
                });
            }
        }
        return result;
    }

    /// <summary>组装世系表行（原 ZupuPdf 的 BuildRows）。</summary>
    private static List<ShiXingRow> BuildRows(Clan clan, Person root, int baseGen, bool notes, bool includeRank)
    {
        var ordered = new List<Person> { root };
        var index = new Dictionary<string, int> { [root.Meid] = 1 };

        // 逐代向下收集：同代按「父」在上一代的顺序分组，组内先男后女
        var level = new List<Person> { root };
        while (level.Count > 0)
        {
            var next = new List<Person>();
            foreach (var p in level)
            {
                foreach (var c in clan.DisplayKids(p.Meid))
                {
                    ordered.Add(c);
                    index[c.Meid] = ordered.Count;
                    next.Add(c);
                }
            }
            level = next;
        }

        var result = new List<ShiXingRow>();
        foreach (var p in ordered)
        {
            var parent = clan.ById(p.Upid);
            int? up = (parent != null && index.TryGetValue(parent.Meid, out int pu)) ? pu : null;
            var firstChild = clan.DisplayKids(p.Meid).FirstOrDefault();
            int? down = (firstChild != null && index.TryGetValue(firstChild.Meid, out int dc)) ? dc : null;
            int gen = baseGen + (p.DaiShu - root.DaiShu);
            result.Add(new ShiXingRow
            {
                No = result.Count + 1,
                Person = p,
                Gen = gen,
                GenText = Clan.CnNum(gen) + "世",
                Order = clan.RelationText(p),
                Name = p.Ming,
                Bio = clan.BioText(p, notes, includeRank),
                Up = up,
                Down = down,
            });
        }
        return result;
    }
}
