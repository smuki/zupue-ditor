
namespace ZupuEditor.Pdf;

/// <summary>传统谱书版式：竖排谱、欧式五世一表、苏式垂珠、宝塔总图、牒记小传。</summary>
internal sealed class BookRenderer : IRenderer
{
    private const float W = 595.32f, H = 841.92f;
    private const float Left = 42f, Right = 553f, Top = 112f, Bottom = 786f;
    private static readonly PdfColor Ink = new(0x22, 0x20, 0x1C);
    private static readonly PdfColor Muted = new(0x70, 0x69, 0x60);
    private static readonly PdfColor Rule = new(0xC9, 0xC1, 0xB4);
    private static readonly PdfColor Pale = new(0xF4, 0xF0, 0xE8);
    private static readonly PdfColor Red = new(0x8C, 0x2F, 0x28);

    internal const string StaticText =
        "袁氏世系表家族谱书传统竖排谱欧式五世一表苏式垂珠图宝塔式支系总图人物小传式现代阅读版原版表格" +
        "世代人数页第共支下本世行序姓名简介行引父子女世系图人物索引生平资料续修考" +
        "长子次子三子四子五子六子七子八子九子十子之子女一老二三四五六七八九十未知资料待考生卒待考" +
        "（），。；：！？、—·↑↓◎… 承接育直接先世带后续根在展开圆点长幼排列为同由右向左" +
        "起自至按端全括号内的";

    private sealed class Page
    {
        public List<ShiXingRow> Rows = new();
        public List<SheetRow> Sheet = new();
        public List<(ShiXingRow Row, string Text, bool First)> Columns = new();
        public SuNode SuRoot;
        public string Caption = "";
    }

    private sealed class SuNode
    {
        public ShiXingRow Row;
        public SuNode Parent;
        public List<SuNode> Children = new();
        public int ChildCount;
        public bool Collapsed;
        public float X, Y;
    }

    private sealed class SheetRow
    {
        public int Gen;
        public string GenText;
        public int Part, TotalParts, TotalPeople;
        public List<ShiXingRow> Items = new();
        /// <summary>宝塔式版式按页拆分后的姓名行；其它版式不用。</summary>
        public List<string> Lines;
    }

    private readonly PdfDocument _pdf;
    private readonly PdfTypeface _song, _kai;
    private readonly Dictionary<(string, float, PdfColor), PdfPaint> _paints = new();
    private readonly List<Page> _pages = new();
    private readonly Dictionary<int, int> _rowPages = new();
    private readonly string _style, _title, _subtitle, _band;
    private readonly int _generations, _people;
    private PdfCanvas _canvas;
    private int _pageNo;
    private Page _page;

    public string FontLabel { get; }

    public BookRenderer(string outPath, string requiredChars, string style, string title, string subtitle,
        string band, List<ShiXingRow> rows, int generations, int people)
    {
        var picked = FontSelector.Select(requiredChars + StaticText);
        _song = picked.Song;
        _kai = picked.Kai;
        FontLabel = picked.Label;
        _pdf = PdfDocument.CreatePdf(outPath);
        _style = style;
        _title = title;
        _subtitle = subtitle;
        _band = band;
        _generations = generations;
        _people = people;
        Prepare(rows);
        for (int i = 0; i < _pages.Count; i++)
            foreach (var r in _pages[i].Rows)
                if (!_rowPages.ContainsKey(r.No)) _rowPages[r.No] = i + 1;
    }

    public int PageCount => _pages.Count;

    private void Prepare(List<ShiXingRow> rows)
    {
        if (_style == "traditional") PrepareTraditional(rows);
        else if (_style == "oushi") PrepareOushi(rows);
        else if (_style == "su") PrepareSu(rows);
        else if (_style == "pagoda") PreparePagoda(rows);
        else PrepareBiography(rows);
    }

    private void PrepareTraditional(List<ShiXingRow> rows)
    {
        var page = NewPage();
        int columns = 0;
        foreach (var r in rows)
        {
            string body = r.GenText + "　" + r.Name + "　" + r.Bio;
            var pieces = new List<string>();
            for (int p = 0; p < body.Length;)
            {
                int n = Math.Min(20, body.Length - p);
                // 不在代理对中间切块（扩展区汉字占两个 UTF-16 单元）。
                if (p + n < body.Length && n > 1 && char.IsHighSurrogate(body[p + n - 1]) && char.IsLowSurrogate(body[p + n])) n--;
                pieces.Add(body.Substring(p, n));
                p += n;
            }
            for (int part = 0; part < pieces.Count; part++)
            {
                if (columns == 5) { page = NewPage(); columns = 0; }
                page.Columns.Add((r, pieces[part], part == 0));
                page.Rows.Add(r);
                columns++;
            }
        }
    }

    private const int OushiCols = 7;
    private const float OushiHeaderH = 20f, OushiRowH = 62f;

    private void PrepareOushi(List<ShiXingRow> rows)
    {
        var page = NewPage();
        float used = 0;
        int genInPage = 0, lastGen = -1;
        foreach (var group in rows.GroupBy(r => r.Gen).OrderBy(g => g.Key))
        {
            var chunks = Chunk(group.ToList(), OushiCols);
            for (int ci = 0; ci < chunks.Count; ci++)
            {
                float h = OushiHeaderH + OushiRowH;
                bool newGen = group.Key != lastGen;
                if (page.Sheet.Count > 0 && (used + h > Bottom - Top - 2f || (newGen && genInPage >= 5)))
                { page = NewPage(); used = 0; genInPage = 0; }
                // 每一排都独立成 SheetRow，绝不再把同一世的后几排拼回上一排。
                page.Sheet.Add(new SheetRow
                {
                    Gen = group.Key, GenText = group.First().GenText,
                    Part = ci + 1, TotalParts = chunks.Count, TotalPeople = group.Count(), Items = chunks[ci]
                });
                page.Rows.AddRange(chunks[ci]);
                used += h;
                if (newGen) { genInPage++; lastGen = group.Key; }
            }
        }
    }

    private const int SuMaxLeaves = 14;

    private void PrepareSu(List<ShiXingRow> rows)
    {
        // 苏式垂珠图不按固定人数切行。先建立全谱父子关系，再按支系拆页；
        // 每页是一棵完整的父子子树，父辈居中于子女上方，兄弟按长幼从右向左排。
        var byNo = rows.ToDictionary(r => r.No);
        var kids = rows.ToDictionary(r => r.No, _ => new List<ShiXingRow>());
        foreach (var r in rows)
            if (r.Up.HasValue && byNo.ContainsKey(r.Up.Value) && r.Up.Value != r.No) kids[r.Up.Value].Add(r);

        SuNode Build(ShiXingRow r, HashSet<int> allowed, SuNode parent)
        {
            var n = new SuNode { Row = r, Parent = parent, ChildCount = kids[r.No].Count };
            foreach (var c in kids[r.No])
                if (allowed.Contains(c.No)) n.Children.Add(Build(c, allowed, n));
            return n;
        }
        int Descendants(ShiXingRow r)
        {
            int total = 1;
            foreach (var c in kids[r.No]) total += Descendants(c);
            return total;
        }
        int Leaves(SuNode n) => n.Children.Count == 0 ? 1 : n.Children.Sum(Leaves);

        // 某一代超过 8 人时，把上一代作为支系根拆开，避免横向挤压和跨行错连。
        var overloaded = rows.GroupBy(r => r.Gen).OrderBy(g => g.Key).FirstOrDefault(g => g.Count() > 8);
        if (overloaded == null)
        {
            var all = rows.Select(r => r.No).ToHashSet();
            var root = rows.FirstOrDefault(r => !r.Up.HasValue || !byNo.ContainsKey(r.Up.Value) || !all.Contains(r.Up.Value)) ?? rows[0];
            AddSuPage(Build(root, all, null), "", rows.Count);
            return;
        }

        int pivot = overloaded.Key - 1;
        var overviewRows = rows.Where(r => r.Gen <= pivot).ToList();
        var overviewSet = overviewRows.Select(r => r.No).ToHashSet();
        var overviewRoot = overviewRows.FirstOrDefault(r => r.Gen == overviewRows.Min(x => x.Gen)) ?? overviewRows[0];
        var ov = Build(overviewRoot, overviewSet, null);
        // 起始/结束世代按数值取，避免中文世代字符串按当前区域比较（如 zh-CN 会把“八世”排到“一世”前）。
        AddSuPage(ov, "先世总图 · 自" + overviewRoot.GenText + "至" + overviewRows.First(x => x.Gen == pivot).GenText, overviewRows.Count);

        foreach (var pivotRow in rows.Where(r => r.Gen == pivot && r.Down.HasValue).OrderBy(r => r.No))
        {
            var desc = Descendants(pivotRow);
            if (desc <= 1) continue;
            var set = new HashSet<int>();
            void Collect(ShiXingRow r) { set.Add(r.No); foreach (var c in kids[r.No]) Collect(c); }
            Collect(pivotRow);
            int LeavesRow(ShiXingRow r) => kids[r.No].Count == 0 ? 1 : kids[r.No].Sum(LeavesRow);
            SuNode Shallow(ShiXingRow r, SuNode parent)
            {
                var n = new SuNode { Row = r, Parent = parent, ChildCount = kids[r.No].Count, Collapsed = true };
                return n;
            }

            // 分页遵循“末端分支预算”：每页最多 14 个末端。
            // 子女过多时，父辈在每页顶部重复出现并各领一组子女，仍画父—子连线；
            // 单个子女的子树本身超过预算时，才另起“父支 → 子支”的续页。
            void AddFragments(ShiXingRow top, string captionBase)
            {
                var big = kids[top.No].Where(c => LeavesRow(c) > SuMaxLeaves).Select(c => c.No).ToHashSet();
                SuNode Sub(ShiXingRow r, SuNode parent)
                {
                    var n = new SuNode { Row = r, Parent = parent, ChildCount = kids[r.No].Count };
                    foreach (var c in kids[r.No]) n.Children.Add(big.Contains(c.No) ? Shallow(c, n) : Sub(c, n));
                    return n;
                }

                var groups = new List<List<ShiXingRow>>();
                var cur = new List<ShiXingRow>();
                int used = 0;
                foreach (var c in kids[top.No])
                {
                    int cost = big.Contains(c.No) ? 1 : LeavesRow(c);
                    if (cur.Count > 0 && used + cost > SuMaxLeaves) { groups.Add(cur); cur = new List<ShiXingRow>(); used = 0; }
                    cur.Add(c); used += cost;
                }
                if (cur.Count > 0) groups.Add(cur);
                if (groups.Count == 0) groups.Add(new List<ShiXingRow>());

                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var root = new SuNode { Row = top, ChildCount = kids[top.No].Count };
                    foreach (var c in groups[gi])
                        root.Children.Add(big.Contains(c.No) ? Shallow(c, root) : Sub(c, root));
                    string cap = captionBase + (groups.Count > 1 ? " · 续" + (gi + 1) : "");
                    AddSuPage(root, cap, Descendants(top));
                }
                foreach (var c in kids[top.No].Where(c => big.Contains(c.No)).OrderBy(c => c.No))
                    AddFragments(c, top.Name + "支 → " + c.Name + "支下");
            }

            AddFragments(pivotRow, pivotRow.GenText + " " + pivotRow.Name + "支下 · 共" + desc + "人");
        }
    }

    private void AddSuPage(SuNode root, string caption, int rowCount)
    {
        var page = NewPage();
        page.SuRoot = root;
        page.Caption = caption;
        var stack = new Stack<SuNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            page.Rows.Add(n.Row);
            foreach (var c in n.Children) stack.Push(c);
        }
    }

    private const float PagodaTopY = Top + 28f;
    private const float PagodaBottomY = Bottom - 16f;

    /// <summary>宝塔总图按“姓名(行号)”整块换行，尽量不把一个姓名/行号拆到两行。</summary>
    private static List<string> PagodaLines(IEnumerable<ShiXingRow> items)
    {
        const int maxChars = 43;
        var lines = new List<string>();
        var cur = new System.Text.StringBuilder();
        foreach (var r in items)
        {
            string token = r.Name + "(" + r.No + ")";
            int add = token.Length + (cur.Length > 0 ? 1 : 0);
            if (cur.Length > 0 && cur.Length + add > maxChars)
            {
                lines.Add(cur.ToString());
                cur.Clear();
            }
            if (cur.Length > 0) cur.Append('　');
            cur.Append(token);
        }
        if (cur.Length > 0) lines.Add(cur.ToString());
        return lines;
    }

    private static float PagodaRowHeight(int lineCount) => Math.Max(24f, lineCount * 11.5f + 10f);

    private void PreparePagoda(List<ShiXingRow> rows)
    {
        // 宝塔总图原先每世最多画 2 行、且整谱只排一页，人数多的世代会被静默截断。
        // 现在按每世实际需要的行数排版，超出一页时自动分页（同一世代可续到下一页）。
        var page = NewPage();
        float used = 0;
        float avail = PagodaBottomY - PagodaTopY;
        int maxLines = Math.Max(1, (int)Math.Floor((avail - 10f) / 11.5f));
        foreach (var group in rows.GroupBy(r => r.Gen))
        {
            var items = group.ToList();
            var lines = PagodaLines(items);
            int pos = 0;
            bool first = true;
            while (pos < lines.Count)
            {
                int can = maxLines;
                if (page.Sheet.Count > 0)
                {
                    int room = (int)Math.Floor((avail - used - 10f) / 11.5f);
                    if (room < 1) { page = NewPage(); used = 0; room = maxLines; }
                    can = Math.Min(maxLines, room);
                }
                int take = Math.Min(lines.Count - pos, can);
                page.Sheet.Add(new SheetRow
                {
                    Gen = group.Key,
                    GenText = first ? group.First().GenText : "",
                    Items = items,
                    Lines = lines.GetRange(pos, take),
                });
                if (first) page.Rows.AddRange(items);
                used += PagodaRowHeight(take);
                pos += take;
                first = false;
            }
        }
    }

    private void PrepareBiography(List<ShiXingRow> rows)
    {
        // 单条简介超过一页时按行拆成多页小传（续页姓名后加“（续）”），
        // 避免原先整条 > 可用高度时被 DrawBiography 的 break 直接跳过、留下空白页并丢掉该人。
        const int MaxBioLines = 35;   // 35 × 17 + 72 = 667pt，小于正文可用高度约 674pt
        var page = NewPage();
        float used = 0;
        foreach (var r in rows)
        {
            var lines = Wrap(r.Bio, 34);
            if (lines.Count == 0) lines.Add("");
            bool split = lines.Count > MaxBioLines;
            for (int start = 0; start < lines.Count; start += MaxBioLines)
            {
                int take = Math.Min(MaxBioLines, lines.Count - start);
                var chunk = lines.GetRange(start, take);
                ShiXingRow row;
                if (!split)
                    row = r;
                else
                {
                    bool firstChunk = start == 0;
                    row = new ShiXingRow
                    {
                        No = r.No, Person = r.Person, Gen = r.Gen, GenText = r.GenText, Order = r.Order,
                        Name = firstChunk ? r.Name : r.Name + "（续）",
                        Bio = string.Join("\n", chunk), Up = r.Up, Down = r.Down,
                    };
                }
                float h = Math.Max(150f, chunk.Count * 17f + 72f);
                if (used + h > 610f && page.Rows.Count > 0) { page = NewPage(); used = 0; }
                page.Rows.Add(row);
                used += h;
            }
        }
    }

    private Page NewPage() { var p = new Page(); _pages.Add(p); return p; }
    private static List<List<T>> Chunk<T>(List<T> source, int size)
    {
        var result = new List<List<T>>();
        for (int i = 0; i < source.Count; i += size) result.Add(source.GetRange(i, Math.Min(size, source.Count - i)));
        return result;
    }

    public void RenderAll()
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            BeginPage(i + 1);
            DrawFrame();
            DrawTitle(_title);
            if (_style == "traditional") DrawTraditional();
            else if (_style == "oushi") DrawOushi();
            else if (_style == "su") DrawSu();
            else if (_style == "pagoda") DrawPagoda();
            else DrawBiography();
            EndPage();
        }
    }

    private PdfPaint Paint(string font, float size, PdfColor color)
    {
        var key = (font, size, color);
        if (_paints.TryGetValue(key, out var p)) return p;
        p = new PdfPaint { Typeface = font == "kai" ? _kai : _song, TextSize = size, Color = color, IsAntialias = true };
        return _paints[key] = p;
    }

    private float Measure(string text, string font, float size) => Paint(font, size, Ink).MeasureText(text);

    private void Text(string text, float x, float y, float size, string font = "song", PdfColor? color = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var p = Paint(font, size, color ?? Ink);
        _canvas.DrawText(text, x, y - p.FontMetrics.Ascent, p);
    }

    private void Center(string text, float cx, float y, float size, string font = "song", PdfColor? color = null)
        => Text(text, cx - Measure(text, font, size) / 2, y, size, font, color);

    /// <summary>竖排实际占用格数：按码点计（代理对算 1 格），\r 不计，\n 算 1 格（与 VText 的行进一致）。</summary>
    private static int VerticalLength(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int n = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r') continue;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            n++;
        }
        return n;
    }

    private void VText(string text, float x, float y, float size, string font = "song", PdfColor? color = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var p = Paint(font, size, color ?? Ink);
        float baseline = y - p.FontMetrics.Ascent;
        for (int i = 0; i < text.Length;)
        {
            char ch = text[i];
            if (ch == '\r') { i++; continue; }
            if (ch == '\n') { baseline += size * 1.18f; i++; continue; }   // 换行只占位，不画成 NUL 字形
            int len = 1;
            if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) len = 2;
            string piece = text.Substring(i, len);
            // x 是栏中线：竖排每个字/标点按自身宽度居中，避免大字姓名、窄数字箭头整体偏向栏右侧。
            float w = p.MeasureText(piece);
            _canvas.DrawText(piece, x - w / 2f, baseline, p);
            baseline += size * 1.18f;
            i += len;
        }
    }

    private void Rect(float x, float y, float w, float h, PdfColor color)
    {
        using var p = new PdfPaint { Color = color, Style = PdfPaintStyle.Fill };
        _canvas.DrawRect(x, y, w, h, p);
    }

    private void Line(float x1, float y1, float x2, float y2, float width = 0.6f, PdfColor? color = null)
    {
        using var p = new PdfPaint { Color = color ?? Rule, Style = PdfPaintStyle.Stroke, StrokeWidth = width };
        _canvas.DrawLine(x1, y1, x2, y2, p);
    }

    private static List<string> Wrap(string text, int chars)
    {
        var result = new List<string>();
        foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
        {
            if (para.Length == 0) { result.Add(""); continue; }
            int pos = 0;
            while (pos < para.Length)
            {
                int take = Math.Min(chars, para.Length - pos);
                if (take < para.Length - pos)
                {
                    bool punct = false;
                    int min = Math.Max(chars / 2, take - 8);
                    for (int i = pos + take - 1; i >= pos + min; i--)
                        if ("，。；：！？、".Contains(para[i])) { take = i - pos + 1; punct = true; break; }
                    // 尽量不把年份、数字、英文字母从中间劈开（如 1977 不能拆成 1 / 977）。
                    int cut = pos + take;
                    if (!punct && cut < para.Length && IsTokenChar(para[cut - 1]) && IsTokenChar(para[cut]))
                    {
                        int s = cut - 1;
                        while (s > pos && IsTokenChar(para[s - 1])) s--;
                        if (s > pos) take = s - pos;
                    }
                }
                // 不在代理对中间换行（扩展区汉字占两个 UTF-16 单元）。
                int safeCut = pos + take;
                if (safeCut < para.Length && safeCut > pos + 1 &&
                    char.IsHighSurrogate(para[safeCut - 1]) && char.IsLowSurrogate(para[safeCut])) take--;
                result.Add(para.Substring(pos, take));
                pos += take;
            }
        }
        return result.Count == 0 ? new List<string> { "" } : result;
    }

    private static bool IsTokenChar(char c) => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private string Ref(int? no)
    {
        if (!no.HasValue) return "";
        return _rowPages.TryGetValue(no.Value, out int page) ? no + "·P" + page : no.ToString();
    }

    public void BeginPage(int pageNo)
    {
        _pageNo = pageNo;
        _page = _pages[pageNo - 1];
        _canvas = _pdf.BeginPage(W, H);
    }

    public void EndPage() => _pdf.EndPage();

    public void DrawFrame()
    {
        Line(Left, 88, Right, 88, 0.7f);
        Line(Left, 800, Right, 800, 0.5f);
    }

    public void DrawHeader() { }
    public void DrawTableRules() { }
    public void DrawRows(List<ShiXingRow> rows, float startY) { }

    public void DrawTitle(string title)
    {
        string sub = _page.Caption.Length > 0 ? _page.Caption : _subtitle;
        if (_pageNo == 1)
        {
            Center(_title, W / 2, 28, 24);
            Center(sub, W / 2, 62, 10, color: Muted);
        }
        else
        {
            Text(_title, Left, 31, 12);
            Text(sub, Right - Measure(sub, "song", 8.5f), 35, 8.5f, color: Red);
        }
    }

    public void DrawBand(string bandTitle, string bandTang)
    {
        Text(_band + "　" + bandTang, Left, 813, 8, color: Muted);
        string page = $"第 {_pageNo} 页 / 共 {_pages.Count} 页";
        Text(page, Right - Measure(page, "song", 8), 813, 8, color: Muted);
    }

    private void DrawTraditional()
    {
        int count = _page.Columns.Count;
        float cw = (Right - Left) / Math.Max(1, count);
        for (int i = 0; i < count; i++)
        {
            var (r, body, first) = _page.Columns[i];
            float x = Right - (i + 1) * cw + cw / 2;
            if (i > 0) Line(x + cw / 2, Top, x + cw / 2, Bottom, 0.45f);
            if (first)
            {
                // 世代名也竖排（不再横排在栏顶）；后续姓名/行引/正文按实际竖排高度顺延。
                VText(r.GenText, x, Top + 4, 10, "song", Red);
                float nameY = Top + 4 + VerticalLength(r.GenText) * 10f * 1.18f + 8f;
                // 竖排行进与 VText 的实现一致（每字步进 = 字号 × 1.18）。
                float nameStep = 17f * 1.18f, refStep = 7.5f * 1.18f;
                VText(r.Name, x, nameY, 17, "kai");
                string refs = (r.Up.HasValue ? "↑" + Ref(r.Up) : "") + (r.Down.HasValue ? "　↓" + Ref(r.Down) : "");
                float refsY = nameY + VerticalLength(r.Name) * nameStep + 8;
                VText(refs, x, refsY, 7.5f, color: Muted);
                // 正文必须在姓名和行引之后开始，否则行引（尤其 ↑↓ 同时存在时）会压在正文上。
                float bodyY = Math.Max(Top + 82 + VerticalLength(r.Name) * 18, refsY + VerticalLength(refs) * refStep + 8);
                // 传统竖排：姓名用楷体，正文改用宋体（更接近旧谱印刷体，小字更清楚）。
                VText(body.Substring(Math.Min(body.Length, r.GenText.Length + 1 + r.Name.Length + 1)), x, bodyY, 9.2f, "song");
            }
            else
            {
                // “续”也竖排；续栏仍保留“姓名 + 续”标识。 
                VText("续", x, Top + 4, 10, "song", Red);
                string subName = r.Name + "　续";
                float nameY = Top + 4 + 10f * 1.18f + 8f;
                VText(subName, x, nameY, 11, "kai");
                // 续栏同样按实际姓名长度顺延正文，避免长姓名压住正文。
                float bodyY = Math.Max(Top + 82, nameY + VerticalLength(subName) * 11f * 1.18f + 8);
                VText(body, x, bodyY, 9.2f, "song");
            }
        }
    }

    private void DrawOushi()
    {
        float y = Top;
        foreach (var sr in _page.Sheet)
        {
            float h = OushiHeaderH + OushiRowH;
            if (y + h > Bottom + 2f) break;
            string part = sr.TotalParts > 1 ? "　第" + sr.Part + "/" + sr.TotalParts + "排" : "";
            Rect(Left, y, Right - Left, OushiHeaderH, Pale);
            Text(sr.GenText + part + "　本世 " + sr.TotalPeople + " 人", Left + 8, y + 4, 9, color: Red);
            string order = "同世由右向左";
            Text(order, Right - Measure(order, "song", 7.5f) - 7, y + 5, 7.5f, color: Muted);
            y += OushiHeaderH;

            int cols = sr.Items.Count;
            float cw = (Right - Left) / Math.Max(1, cols);
            for (int i = 0; i < cols; i++)
            {
                var r = sr.Items[i];
                float x = Right - (i + 1) * cw;
                float cx = x + cw / 2;
                float nameSize = 12f;
                while (nameSize > 8.5f && Measure(r.Name, "kai", nameSize) > cw - 7f) nameSize -= 0.5f;
                Center(r.Name, cx, y + 4, nameSize, "kai");
                Center("行" + r.No, cx, y + 21.5f, 7.5f, color: Muted);

                int chars = Math.Max(5, (int)((cw - 8f) / 7.2f));
                var lines = Wrap(r.Bio, chars);
                string l1 = lines[0];
                string l2 = "";
                if (lines.Count > 1)
                {
                    l2 = lines[1];
                    if (lines.Count > 2)
                    {
                        while (l2.Length > 1 && Measure(l2 + "…", "kai", 7.2f) > cw - 5f) l2 = l2.Substring(0, l2.Length - 1);
                        l2 += "…";
                    }
                }
                Center(l1, cx, y + 33.5f, 7.2f, "kai");
                if (l2.Length > 0) Center(l2, cx, y + 44.5f, 7.2f, "kai");
                Line(x, y, x, y + OushiRowH, 0.35f);
            }
            Line(Left, y, Left, y + OushiRowH, 0.5f);
            Line(Right, y, Right, y + OushiRowH, 0.5f);
            Line(Left, y + OushiRowH, Right, y + OushiRowH, 0.7f);
            y += OushiRowH;
        }
    }

    private void DrawSu()
    {
        var root = _page.SuRoot;
        if (root == null) return;
        int leaves = 0;
        int maxDepth = 0;
        void Count(SuNode n, int d)
        {
            maxDepth = Math.Max(maxDepth, d);
            if (n.Children.Count == 0) { leaves++; return; }
            foreach (var c in n.Children) Count(c, d + 1);
        }
        Count(root, 0);
        leaves = Math.Max(1, leaves);
        float usable = Right - Left - 8f;
        float cw = usable / leaves;
        float cursor = Right - 4f;
        void Place(SuNode n)
        {
            if (n.Children.Count == 0)
            {
                n.X = cursor - cw / 2;
                cursor -= cw;
                return;
            }
            foreach (var c in n.Children) Place(c);
            n.X = (n.Children[0].X + n.Children[n.Children.Count - 1].X) / 2;
        }
        Place(root);

        float areaTop = Top + 18f;
        float areaH = Bottom - areaTop - 28f;
        // 人少时放大卡片与世代间距，人越多越紧凑；整棵树在可用区域内垂直居中。
        float baseH = maxDepth <= 2 ? 88f : maxDepth == 3 ? 72f : 46f;
        float nodeH = Math.Min(baseH, areaH / (maxDepth + 1) * 0.80f);
        float step = maxDepth == 0 ? 0 : Math.Min(190f, (areaH - nodeH) / maxDepth);
        float treeH = maxDepth * step + nodeH;
        float top = areaTop + (areaH - treeH) / 2f;

        void SetY(SuNode n, int d)
        {
            n.Y = top + d * step;
            foreach (var c in n.Children) SetY(c, d + 1);
        }
        SetY(root, 0);

        // 先画血脉连线：父辈底部垂珠 → 水平分叉 → 各子女顶部，全部正交不斜穿。
        void Links(SuNode n)
        {
            if (n.Children.Count == 0) return;
            float py = n.Y + nodeH;
            float mid = py + Math.Max(10f, (step - nodeH) / 2f);
            Line(n.X, py, n.X, mid, 0.9f, Red);
            using var dot = new PdfPaint { Color = Red, Style = PdfPaintStyle.Fill, IsAntialias = true };
            _canvas.DrawCircle(n.X, py, 2.4f, dot);
            if (n.Children.Count > 1)
            {
                Line(n.Children[0].X, mid, n.Children[n.Children.Count - 1].X, mid, 0.9f, Red);
            }
            foreach (var c in n.Children)
            {
                Line(c.X, mid, c.X, c.Y, 0.9f, Red);
                using var cd = new PdfPaint { Color = Red, Style = PdfPaintStyle.Fill, IsAntialias = true };
                _canvas.DrawCircle(c.X, c.Y, 2.2f, cd);
                Links(c);
            }
        }
        Links(root);

        void Cards(SuNode n)
        {
            float cardW = Math.Clamp(cw - 6f, 28f, 126f);
            float x = n.X - cardW / 2f;
            Line(x, n.Y, x + cardW, n.Y, 0.6f);
            Line(x, n.Y + nodeH, x + cardW, n.Y + nodeH, 0.6f);
            Line(x, n.Y, x, n.Y + nodeH, 0.6f);
            Line(x + cardW, n.Y, x + cardW, n.Y + nodeH, 0.6f);
            float nameSize = Math.Clamp(cardW / 5.2f, 9.5f, 20f);
            while (nameSize > 7.5f && Measure(n.Row.Name, "kai", nameSize) > cardW - 8f) nameSize -= 0.5f;
            string sub = n.Collapsed ? "续页" : (n.ChildCount > 0 ? "育" + n.ChildCount : "");
            float subSize = Math.Clamp(nodeH * 0.15f, 6.8f, 11f);
            float nameBlock = nameSize * 1.08f;
            float total = sub.Length > 0 ? nameBlock + 4f + subSize : nameBlock;
            float nameY = n.Y + Math.Max(4f, (nodeH - total) / 2f);
            Center(n.Row.Name, n.X, nameY, nameSize, "kai");
            if (sub.Length > 0) Center(sub, n.X, nameY + nameBlock + 4f, subSize, color: Muted);
            foreach (var c in n.Children) Cards(c);
        }
        Cards(root);

        string note = _pageNo == 1 && _page.Caption.StartsWith("先世")
            ? "先世总图：带子女的支系根在后续支系页展开"
            : "同父子女按长幼从右向左排列 · 线端圆点为父子承接 · 育N为直接子女数";
        Center(note, W / 2, Bottom - 6f, 8f, color: Muted);
    }

    private void DrawPagoda()
    {
        Center("支系总图", W / 2, Top, 14, color: Red);
        float y = PagodaTopY;
        for (int i = 0; i < _page.Sheet.Count; i++)
        {
            var sr = _page.Sheet[i];
            var lines = sr.Lines ?? PagodaLines(sr.Items);
            if (i > 0) Line(Left + 44, y - 6, Right, y - 6, 0.4f);
            if (!string.IsNullOrEmpty(sr.GenText)) Text(sr.GenText, Left, y + 3, 9, color: Red);
            for (int k = 0; k < lines.Count; k++) Text(lines[k], Left + 58, y + 2 + k * 11.5f, 8.5f, "kai");
            y += PagodaRowHeight(lines.Count);
        }
        Center("全谱 " + _generations + " 代 · " + _people + " 人 · 括号内为行号", W / 2, Bottom - 4, 8, color: Muted);
    }

    private void DrawBiography()
    {
        float y = Top;
        foreach (var r in _page.Rows)
        {
            var lines = Wrap(r.Bio, 34);
            float h = Math.Max(150f, lines.Count * 17f + 72f);
            if (y + h > Bottom) break;
            Rect(Left, y, 3, 48, Red);
            Text(r.Name, Left + 14, y, 19, "kai");
            Text(r.GenText + "　行 " + r.No + "　" + r.Order, Left + 14 + Measure(r.Name, "kai", 19) + 18, y + 7, 9, color: Muted);
            string refs = (r.Up.HasValue ? "↑" + Ref(r.Up) : "") + (r.Down.HasValue ? "　↓" + Ref(r.Down) : "");
            Text(refs, Right - Measure(refs, "song", 8), y + 8, 8, color: Muted);
            Line(Left + 14, y + 52, Right, y + 52, 0.5f);
            for (int i = 0; i < lines.Count; i++) Text(lines[i], Left + 14, y + 62 + i * 17, 10, "kai");
            y += h;
        }
    }

    public void Dispose()
    {
        _pdf.Close();
        _song?.Dispose();
        _kai?.Dispose();
        foreach (var p in _paints.Values) p.Dispose();
    }
}
