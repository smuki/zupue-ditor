using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>族谱简易编辑器主窗口：顶部工具条 + 左侧族员资料 + 右侧世系树，布局对照原软件。</summary>
public sealed class MainForm : Form
{
    private readonly ZupuStore _store;
    private readonly Dictionary<Control, string> _texts = new();
    private readonly List<(ToolTip Tip, Control C, string Key)> _tips = new();
    private readonly HashSet<Button> _iconButtons = new();
    private readonly ToolTip _tip = new() { AutoPopDelay = 9000, InitialDelay = 350, ReshowDelay = 100 };

    // 顶部
    private Panel _top;
    private Label _lblStatus;
    private Button _btnFile, _btnSave;
    private TextBox _txtFind; // 左栏搜索框：输入即过滤右侧族谱树
    private Panel _searchSeparator; // 搜索框下方的分隔线
    private ContextMenuStrip _fileMenu, _treeMenu;
    private ToolStripMenuItem _recentMenu;

    // 左栏
    private Panel _left;
    private Label _lblEdtime, _lblGen, _lblName, _lblSurname, _lblZihao, _lblRelation, _lblRank, _lblPoints, _lblZibei;
    private Label _lblParent, _lblBirth, _lblBirthLunar, _lblResidence, _lblDeath, _lblDeathYear, _lblDeathLunar, _lblBurial, _lblJob, _lblPersonal, _lblNote, _lblBio;
    private TextBox _txtEdtime, _txtGen, _txtName, _txtSurname, _txtRank, _txtPoints, _txtBirth, _txtBirthTime, _txtDeathYear, _txtDeathTime, _txtPersonal, _txtNote, _txtBio;
    private ComboBox _cboZihao, _cboRelation, _cboZibei, _cboParent, _cboBirthLunar, _cboResidence, _cboDeath, _cboDeathLunar, _cboBurial, _cboJob;

    // 树
    private TreeView _tree;

    // 状态
    private Person _current;
    private ZupuInfo _info;
    private bool _loading;
    private bool _dirty;
    private List<string> _parentMeids = new();
    private const int PanelWidth = 330;
    private const int TopHeight = 60;

    public MainForm(ZupuStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        Theme.StyleForm(this, Theme.FormBack);
        Text = Loc.T("app.title");
        // 默认窗口调小一些：1200×800（原 1360×920）；最小仍 1180×760，保证左栏简介区至少约 80px。
        ClientSize = new Size(1200, 800);
        MinimumSize = new Size(1180, 760);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        DoubleBuffered = true;

        BuildTop();
        BuildLeft();
        BuildTree();

        _loading = true;
        LoadAll(null);
        _loading = false;

        RegisterBindings();
        ApplyTexts();
        ApplyDisplaySettings();
        FormClosing += OnClosing;
        KeyDown += OnKeyDown;
        Shown += (s, e) =>
        {
            _tree.Focus();
            if (_tree.Nodes.Count > 0 && _tree.SelectedNode == null)
            {
                var first = _tree.Nodes[0];
                if (first.Tag is Person) _tree.SelectedNode = first;
            }
        };
    }

    // =====================================================================================
    // 界面构建
    // =====================================================================================

    private void BuildTop()
    {
        _top = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(ClientSize.Width, TopHeight),
            BackColor = Theme.HeaderBack,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        _top.Paint += (s, e) =>
        {
            using var pen = new Pen(Color.FromArgb(208, 211, 216));
            e.Graphics.DrawLine(pen, 0, _top.Height - 1, _top.Width, _top.Height - 1);
        };
        Controls.Add(_top);

        // 菜单与保存之间不再画分组竖线，直接留 8px 间距。

        // 去掉左上角“族谱 / 简易编制工具”文字后，按钮和菜单整体从左侧开始排成一行。
        int x = 8, y1 = 10, bw = 56, bh = 34;
        // 主菜单（☰ 图标）：原“文件/更多”的全部功能都在这个菜单里，不再是单纯的文件菜单。
        _btnFile = AddIconTool(_top, "tb.file", "\uE700", x, y1, bw, bh, (s, e) => ShowFileMenu()); x += bw;
        _tips.Add((_tip, _btnFile, "tb.file.tip"));
        _btnSave = AddIconTool(_top, "tb.save", "\uE74E", x, y1, bw, bh, (s, e) => SaveClicked(), true); x += bw;

        // 统一“文件”菜单：原文件/更多两个菜单合并，按功能分组。
        _fileMenu = new ContextMenuStrip { Font = Theme.Ui(9.5f), ShowImageMargin = false };
        AddFileItem("menu.open", () => OpenClicked());
        AddFileItem("menu.new", () => NewClicked());
        AddFileItem("menu.saveAs", () => SaveAsClicked());
        _recentMenu = new ToolStripMenuItem(Loc.T("menu.recent")) { Font = Theme.Ui(9.5f) };
        _fileMenu.Items.Add(_recentMenu);
        _fileMenu.Items.Add(new ToolStripSeparator());
        AddFileItem("tools.backup", () => RunTool(t => t.Backup()));
        var exportMenu = new ToolStripMenuItem(Loc.T("tools.exportPdf")) { Font = Theme.Ui(9.5f) };
        foreach (var choice in ToolsForm.Choices)
        {
            var item = new ToolStripMenuItem(choice.Name + "…") { Tag = choice.Key, ToolTipText = choice.Description };
            item.Click += (s, e) => RunTool(t => t.ExportPdf(choice.Key));
            exportMenu.DropDownItems.Add(item);
        }
        _fileMenu.Items.Add(exportMenu);
        AddFileItem("tools.exportCsv", () => RunTool(t => t.ExportCsv()));
        _fileMenu.Items.Add(new ToolStripSeparator());
        AddFileItem("menu.genealogy", () => GenealogyClicked());
        AddFileItem("menu.generations", () => GenerationsClicked());
        AddFileItem("menu.messages", () => MessagesClicked());
        AddFileItem("menu.text", () => TextClicked());
        _fileMenu.Items.Add(new ToolStripSeparator());
        AddFileItem("tools.renumber", () => RunTool(t => t.Renumber()));
        AddFileItem("tools.clear", () => RunTool(t => t.ClearAll()));
        AddFileItem("tools.stats", () => RunTool(t => t.ShowStats()));
        _fileMenu.Items.Add(new ToolStripSeparator());
        AddFileItem("menu.settings", () => SettingsClicked());
        AddFileItem("menu.help", () => HelpClicked());
        _fileMenu.Items.Add(new ToolStripSeparator());
        AddFileItem("menu.exit", () => Close());

        _lblStatus = new Label
        {
            Text = "", AutoSize = false, Size = new Size(400, 24), Location = new Point(ClientSize.Width - 16 - 400, 15),
            TextAlign = ContentAlignment.MiddleRight, Font = Theme.Ui(9f), ForeColor = Theme.MutedText, BackColor = Color.Transparent,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        _top.Controls.Add(_lblStatus);

        RebuildRecentMenu();
    }

    /// <summary>重建“最近打开”子菜单：只列出仍然存在的文件，最新在前。</summary>
    private void RebuildRecentMenu()
    {
        if (_recentMenu == null) return;
        _recentMenu.DropDownItems.Clear();
        var existing = new List<string>();
        foreach (var f in App.Settings.RecentFiles ?? new List<string>())
        {
            try { if (!string.IsNullOrWhiteSpace(f) && File.Exists(f)) existing.Add(f); } catch { }
        }
        if (existing.Count == 0)
        {
            _recentMenu.DropDownItems.Add(new ToolStripMenuItem(Loc.T("menu.recent.none")) { Enabled = false });
            return;
        }
        foreach (var f in existing)
        {
            string path = f;
            var item = new ToolStripMenuItem(path) { ToolTipText = path };
            item.Click += (s, e) => OpenRecentClicked(path);
            _recentMenu.DropDownItems.Add(item);
        }
        _recentMenu.DropDownItems.Add(new ToolStripSeparator());
        var clear = new ToolStripMenuItem(Loc.T("menu.recent.clear"));
        clear.Click += (s, e) =>
        {
            App.Settings.RecentFiles?.Clear();
            App.Settings.Save();
            RebuildRecentMenu();
        };
        _recentMenu.DropDownItems.Add(clear);
    }

    private void OpenRecentClicked(string path)
    {
        if (!ConfirmLeaveCurrent()) return;
        if (!File.Exists(path))
        {
            App.Settings.RemoveRecentFile(path);
            App.Settings.Save();
            RebuildRecentMenu();
            MessageBox.Show(this, Loc.F("msg.recentMissing", path), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        OpenDataFile(path);
    }

    private Button AddTool(Control parent, string key, int x, int y, int w, int h, EventHandler click, bool primary = false)
    {
        var b = Theme.ToolButton(Loc.T(key), x, y, w, h, click, primary);
        parent.Controls.Add(b);
        _texts[b] = key;
        return b;
    }

    private void AddFileItem(string key, Action action)
    {
        var item = new ToolStripMenuItem(Loc.T(key));
        item.Click += (s, e) => action();
        _fileMenu.Items.Add(item);
    }

    private void ShowFileMenu()
    {
        if (_fileMenu == null) return;
        _fileMenu.Show(_btnFile, new Point(0, _btnFile.Height));
    }

    /// <summary>图标按钮：文字改成图标字体字符，完整名称放到提示与 AccessibleName 中。</summary>
    private Button AddIconTool(Control parent, string key, string glyph, int x, int y, int w, int h, EventHandler click, bool primary = false)
    {
        var b = Theme.ToolButton(glyph, x, y, w, h, click, primary);
        try { b.Font = new Font("Segoe MDL2 Assets", 12.5f); } catch { }
        b.AccessibleName = Loc.T(key);
        parent.Controls.Add(b);
        _iconButtons.Add(b);
        return b;
    }

    private void BuildLeft()
    {
        _left = new Panel
        {
            Location = new Point(4, TopHeight + 4),
            Size = new Size(PanelWidth, ClientSize.Height - TopHeight - 12),
            BackColor = Theme.PanelBack,
            BorderStyle = BorderStyle.FixedSingle,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left,
            AutoScroll = false
        };
        Controls.Add(_left);

        // 左栏统一网格：标签从 x=8 开始；第一列输入框统一 x=82；成对字段的第二列输入框统一 x=202。
        // 搜索框与普通输入框同尺寸（x=82、宽 240、高 24），下方留 16px 间隔再开始“姓名”行。
        // 行距 Rh=32：输入框高 24，行与行之间留 8px 空隙（原 Rh=27 只有 3px，太挤）。
        const int Lx = 8, Cx = 82, Cw = 240, Rh = 32, Y0 = 8;
        const int SearchH = 24, SearchGap = 16;
        int Row(int i) => i == 0 ? Y0 : Y0 + SearchH + SearchGap + (i - 1) * Rh;

        // 左栏最上方：搜索框（与普通输入框同尺寸/同高度；输入即过滤右侧族谱树；回车定位第一个结果，Esc 清空）
        AddLabel(_left, "f.search", Lx, Row(0), 66);
        _txtFind = Theme.TextBox(Cx, Row(0), Cw, SearchH);
        _txtFind.PlaceholderText = Loc.T("tb.search");
        _txtFind.TextChanged += (s, e) => SearchTextChanged();
        _txtFind.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SearchEnter(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; _txtFind.Clear(); _tree.Focus(); }
        };
        _left.Controls.Add(_txtFind);
        // 搜索框下方的分隔线：搜索框底 32 → 线 40 → 姓名行顶 48，线距搜索框 8px、距姓名行 7px。
        _searchSeparator = new Panel
        {
            Name = "searchSeparator",
            Location = new Point(8, Row(0) + SearchH + 8),
            Size = new Size(PanelWidth - 16, 1),
            BackColor = Color.FromArgb(204, 209, 216),
            TabStop = false
        };
        _left.Controls.Add(_searchSeparator);

        // 行 0：世代（MEID / ID 号已隐藏，只显示世代）
        _lblGen = AddLabel(_left, "f.genShort", Lx, Row(1), 66);
        _txtGen = Theme.TextBox(Cx, Row(1), 60, 24);
        _left.Controls.Add(_txtGen);
        _lblGen.Visible = false;
        _txtGen.Visible = false;

        // 行 1：谱名 / 姓氏
        _lblName = AddLabel(_left, "f.name", Lx, Row(1), 62);
        _txtName = Theme.TextBox(Cx, Row(1), 150, 24);
        _left.Controls.Add(_txtName);
        _lblSurname = AddLabel(_left, "f.surname", 236, Row(1), 42);
        _txtSurname = Theme.TextBox(280, Row(1), 42, 24);
        _left.Controls.Add(_txtSurname);

        // 行 2：字号别称
        _lblZihao = AddLabel(_left, "f.zihao", Lx, Row(2), 66);
        _cboZihao = Theme.Combo(Cx, Row(2), Cw, editable: true);
        _left.Controls.Add(_cboZihao);

        // 行 3：与上关系 / 排行；与“姓名 / 姓氏”行对齐：第一列 x=82 宽 150，第二列标签 x=236、输入框 x=280 宽 42。
        _lblRelation = AddLabel(_left, "f.relation", Lx, Row(3), 66);
        _cboRelation = Theme.Combo(Cx, Row(3), 150, editable: false);
        _left.Controls.Add(_cboRelation);
        // “排行”文字实测宽约 35px，标签宽 42 可完整显示；右缘 278，不压 x=280 的输入框。
        _lblRank = AddLabel(_left, "f.rank", 236, Row(3), 42);
        _txtRank = Theme.TextBox(280, Row(3), 42, 24);
        _left.Controls.Add(_txtRank);

        // 行 4：贡献积分 / 字辈；同样按姓名/姓氏两列对齐。
        _lblPoints = AddLabel(_left, "f.points", Lx, Row(4), 66);
        _txtPoints = Theme.TextBox(Cx, Row(4), 150, 24);
        _left.Controls.Add(_txtPoints);
        _lblZibei = AddLabel(_left, "f.zibei", 236, Row(4), 42);
        _cboZibei = Theme.Combo(280, Row(4), 42, editable: true);
        _cboZibei.DropDownWidth = 140; // 输入框与“姓氏”同宽 42，下拉列表加宽以便查看较长的字辈值
        _left.Controls.Add(_cboZibei);

        // 行 5：母(父)
        _lblParent = AddLabel(_left, "f.parent", Lx, Row(5), 66);
        _cboParent = Theme.Combo(Cx, Row(5), Cw, editable: false);
        _left.Controls.Add(_cboParent);

        // 行 6：生辰公历（界面不再显示“时分”；保留隐藏控件以沿用旧数据里的时间）
        _lblBirth = AddLabel(_left, "f.birth", Lx, Row(6), 66);
        _txtBirth = Theme.TextBox(Cx, Row(6), Cw, 24);
        _txtBirth.PlaceholderText = Loc.T("f.dateHint");
        _tips.Add((_tip, _txtBirth, "f.dateTip"));
        _left.Controls.Add(_txtBirth);
        _txtBirthTime = Theme.TextBox(202, Row(6), 60, 24);
        _txtBirthTime.Visible = false;
        _txtBirthTime.TabStop = false;
        _left.Controls.Add(_txtBirthTime);

        // 行 7：生辰农历
        _lblBirthLunar = AddLabel(_left, "f.birthLunar", Lx, Row(7), 66);
        _cboBirthLunar = Theme.Combo(Cx, Row(7), Cw, editable: true);
        _tips.Add((_tip, _cboBirthLunar, "f.lunarTip"));
        _left.Controls.Add(_cboBirthLunar);

        // 行 8：居住地
        _lblResidence = AddLabel(_left, "f.residence", Lx, Row(8), 66);
        _cboResidence = Theme.Combo(Cx, Row(8), Cw, editable: true);
        _left.Controls.Add(_cboResidence);

        // 行 9：卒殁标识
        _lblDeath = AddLabel(_left, "f.death", Lx, Row(9), 66);
        _cboDeath = Theme.Combo(Cx, Row(9), Cw, editable: true);
        _left.Controls.Add(_cboDeath);

        // 行 10：卒殁公历（界面不再显示“时分”；保留隐藏控件以沿用旧数据里的时间）
        _lblDeathYear = AddLabel(_left, "f.deathSolar", Lx, Row(10), 66);
        _txtDeathYear = Theme.TextBox(Cx, Row(10), Cw, 24);
        _txtDeathYear.PlaceholderText = Loc.T("f.dateHint");
        _tips.Add((_tip, _txtDeathYear, "f.dateTip"));
        _left.Controls.Add(_txtDeathYear);
        _txtDeathTime = Theme.TextBox(202, Row(10), 60, 24);
        _txtDeathTime.Visible = false;
        _txtDeathTime.TabStop = false;
        _left.Controls.Add(_txtDeathTime);

        // 行 11：卒殁农历
        _lblDeathLunar = AddLabel(_left, "f.deathLunar", Lx, Row(11), 66);
        _cboDeathLunar = Theme.Combo(Cx, Row(11), Cw, editable: true);
        _tips.Add((_tip, _cboDeathLunar, "f.lunarTip"));
        _left.Controls.Add(_cboDeathLunar);

        // 行 12：葬地
        _lblBurial = AddLabel(_left, "f.burial", Lx, Row(12), 66);
        _cboBurial = Theme.Combo(Cx, Row(12), Cw, editable: true);
        _left.Controls.Add(_cboBurial);

        // 行 13：职业
        _lblJob = AddLabel(_left, "f.job", Lx, Row(13), 66);
        _cboJob = Theme.Combo(Cx, Row(13), Cw, editable: true);
        _left.Controls.Add(_cboJob);

        // 行 14：个人信息
        _lblPersonal = AddLabel(_left, "f.personal", Lx, Row(14), 66);
        _txtPersonal = Theme.TextBox(Cx, Row(14), Cw, 24);
        _left.Controls.Add(_txtPersonal);

        // 行 15：小注
        _lblNote = AddLabel(_left, "f.note", Lx, Row(15), 66);
        _txtNote = Theme.TextBox(Cx, Row(15), Cw, 24);
        _left.Controls.Add(_txtNote);

        // 底部：更新时间固定在左栏最下方
        int bottomY = _left.ClientSize.Height - 8 - 24;
        _lblEdtime = AddLabel(_left, "f.edtime", Lx, bottomY, 66);
        _lblEdtime.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _txtEdtime = Theme.TextBox(Cx, bottomY, Cw, 24, readOnly: true);
        _txtEdtime.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _left.Controls.Add(_txtEdtime);

        // 行 16：简介（多行，填满小注与更新时间之间的剩余高度）
        int bioY = Row(16);
        _lblBio = AddLabel(_left, "f.bio", Lx, bioY, 66);
        _txtBio = Theme.TextBox(Cx, bioY, Cw, 120, multiline: true);
        _txtBio.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
        _txtBio.Size = new Size(Cw, Math.Max(80, bottomY - 10 - bioY));
        _left.Controls.Add(_txtBio);

        // 修改跟踪
        foreach (var t in new[] { _txtGen, _txtName, _txtSurname, _txtRank, _txtPoints, _txtBirth, _txtBirthTime, _txtDeathYear, _txtDeathTime, _txtPersonal, _txtNote, _txtBio })
            t.TextChanged += (s, e) => MarkDirty();
        foreach (var c in new[] { _cboZihao, _cboRelation, _cboZibei, _cboParent, _cboBirthLunar, _cboResidence, _cboDeath, _cboDeathLunar, _cboBurial, _cboJob })
        {
            c.TextChanged += (s, e) => MarkDirty();
            c.SelectedIndexChanged += (s, e) => MarkDirty();
        }
        _txtEdtime.TabStop = false;

        // 公历填到年-月-日时自动换算农历；只到年/年月时保留农历（可手填“失考”等备注）。
        _txtBirth.TextChanged += (s, e) => { if (!_loading) AutoFillLunarFromSolar(_txtBirth, _cboBirthLunar, overwrite: true); };
        _txtDeathYear.TextChanged += (s, e) => { if (!_loading) AutoFillLunarFromSolar(_txtDeathYear, _cboDeathLunar, overwrite: true); };
    }

    /// <summary>公历（年-月-日）→ 农历自动填充；overwrite=false 时仅农历为空才填。</summary>
    private void AutoFillLunarFromSolar(TextBox solarBox, ComboBox lunarBox, bool overwrite)
    {
        if (solarBox == null || lunarBox == null) return;
        if (!ZupuStore.TrySolarTextToLunar(solarBox.Text, out string lunar)) return;
        if (!overwrite && !string.IsNullOrWhiteSpace(lunarBox.Text)) return;
        if (!string.Equals(lunarBox.Text, lunar, StringComparison.Ordinal)) lunarBox.Text = lunar;
    }

    private Label AddLabel(Control parent, string key, int x, int y, int w)
    {
        var l = Theme.Label(Loc.T(key), x, y, w, 24);
        parent.Controls.Add(l);
        _texts[l] = key;
        return l;
    }

    private void BuildTree()
    {
        _tree = new TreeView
        {
            Location = new Point(338, TopHeight + 4),
            Size = new Size(ClientSize.Width - 346, ClientSize.Height - TopHeight - 12),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            BackColor = Theme.TreeBack,
            ForeColor = Theme.TextColor,
            BorderStyle = BorderStyle.FixedSingle,
            HideSelection = false,
            FullRowSelect = false,
            ShowLines = true,
            ShowPlusMinus = true,
            ShowRootLines = true,
            HotTracking = true,
            Indent = 22,
            LineColor = Color.FromArgb(170, 175, 182),
            Font = Theme.Ui(12f),
            ItemHeight = 28
        };
        _tree.AfterSelect += TreeAfterSelect;

        // 树形组件右键菜单：新增族员、迁移支系、名片、删除当前族员统一走这里。
        _treeMenu = new ContextMenuStrip { Font = Theme.Ui(9.5f), ShowImageMargin = false };
        AddTreeItem("tb.addRoot", () => AddRootClicked());
        AddTreeItem("tb.addSpouse", () => AddSpouseClicked());
        AddTreeItem("tb.addBrother", () => AddSiblingClicked(false));
        AddTreeItem("tb.addSister", () => AddSiblingClicked(true));
        AddTreeItem("tb.addSon", () => AddChildClicked(false));
        AddTreeItem("tb.addDaughter", () => AddChildClicked(true));
        _treeMenu.Items.Add(new ToolStripSeparator());
        AddTreeItem("menu.migrate", () => MigrateClicked());
        AddTreeItem("menu.card", () => CardClicked());
        _treeMenu.Items.Add(new ToolStripSeparator());
        AddTreeItem("menu.treeDelete", () => DeleteClicked());
        // 右键菜单：先选中鼠标下的节点，再弹出菜单；点空白处保留当前选中项。
        _tree.ContextMenuStrip = _treeMenu;
        _treeMenu.Opening += (s, e) =>
        {
            var pt = _tree.PointToClient(Cursor.Position);
            var node = _tree.GetNodeAt(pt);
            if (node != null && !ReferenceEquals(_tree.SelectedNode, node))
                _tree.SelectedNode = node;
        };
        Controls.Add(_tree);
    }

    private void AddTreeItem(string key, Action action)
    {
        var item = new ToolStripMenuItem(Loc.T(key));
        item.Click += (s, e) => action();
        _treeMenu.Items.Add(item);
    }

    // =====================================================================================
    // 语言与显示
    // =====================================================================================

    private void RegisterBindings()
    {
        // 工具栏的 _texts 已在 AddTool 中登记；这里补充其余文字类控件。
        _tips.Add((_tip, _txtFind, "tb.find.tip"));
        _tips.Add((_tip, _btnSave, "tb.save.tip"));
    }

    private void ApplyTexts()
    {
        // 只改显示，不应把表单标记为“已修改”，也不应清除已有的未保存标记。
        bool wasLoading = _loading;
        bool wasDirty = _dirty;
        _loading = true;
        try
        {
            UpdateWindowTitle();
            foreach (var kv in _texts) kv.Key.Text = Loc.T(kv.Value);
            foreach (var (tip, c, key) in _tips) tip.SetToolTip(c, Loc.T(key));
        if (_txtFind != null) _txtFind.PlaceholderText = Loc.T("tb.search");
        if (_txtBirth != null) _txtBirth.PlaceholderText = Loc.T("f.dateHint");
        if (_txtDeathYear != null) _txtDeathYear.PlaceholderText = Loc.T("f.dateHint");
            LayoutTopButtons();
            ApplyRelationItems();
            RebuildParentCombo();
            // 树节点文本随语言切换
            RebuildTree(_current?.Meid);
        }
        finally
        {
            _loading = wasLoading;
            _dirty = wasDirty;
        }
        UpdateStatus();
    }

    /// <summary>按功能分组排布工具条：菜单、保存（两者之间不画竖线，只留 8px 间距）。</summary>
    private void LayoutTopButtons()
    {
        int x = 8;
        // 菜单组：文件（已合并原“更多”菜单的全部功能）
        foreach (var b in new[] { _btnFile })
        {
            bool icon = _iconButtons.Contains(b);
            int w = icon ? 42 : Math.Max(48, TextRenderer.MeasureText(b.Text, b.Font).Width + 16);
            b.Location = new Point(x, 10);
            b.Size = new Size(w, 34);
            x += w;
        }
        x += 8;
        // 编辑组：保存（删除已移到世系树右键菜单）；菜单与保存之间不再有分割线
        foreach (var b in new[] { _btnSave })
        {
            bool icon = _iconButtons.Contains(b);
            int w = icon ? 42 : Math.Max(48, TextRenderer.MeasureText(b.Text, b.Font).Width + 16);
            b.Location = new Point(x, 10);
            b.Size = new Size(w, 34);
            x += w;
        }
    }

    private void ApplyRelationItems()
    {
        int sel = _cboRelation.SelectedIndex;
        bool wasLoading = _loading;
        _loading = true;
        _cboRelation.Items.Clear();
        _cboRelation.Items.AddRange(new object[] { Loc.T("rel.spouse"), Loc.T("rel.male"), Loc.T("rel.female") });
        _cboRelation.SelectedIndex = sel >= 0 && sel < 3 ? sel : -1;
        _loading = wasLoading;
    }

    private void ApplyDisplaySettings()
    {
        int size = Math.Clamp(App.Settings.FontSize, 8, 24);
        int space = Math.Clamp(App.Settings.LineSpacing, 1, 5);
        try
        {
            _tree.Font = Theme.Ui(size);
            _tree.ItemHeight = Math.Max(20, _tree.Font.Height + space * 4);
            _txtBio.Font = Theme.Ui(size >= 14 ? 11f : 9.5f);
        }
        catch { }
    }

    // =====================================================================================
    // 加载与树
    // =====================================================================================

    private void LoadAll(string selectMeid)
    {
        // 调用方负责 _loading 标记；这里只负责数据与界面刷新。
        _store.Reload();
        _info = _store.Info;
        BuildComboHistory();
        _current = null;
        RebuildTree(selectMeid);
        UpdateStatus();
    }

    // 各下拉字段的默认候选：按给定顺序固定排在历史值之前，仅用于下拉列表，不改变存储/导出语义。
    // 默认项不套用历史值的 @@ 过滤，故字号的“@@承嗣(招赘女)”原样保留（与 PDF 隐藏 @@ 标记的规则互不影响）。
    private static readonly string[] ZihaoDefaults = { "字某某", "号某某", "小名某某", "[继配]", "[适]", "@@承嗣(招赘女)", "[赘]", "入继", "出继", "养子", "养女", "入嗣", "出嗣", "入祧", "出祧", "入赘", "出赘", "内婚", "转房" };
    private static readonly string[] DeathDefaults = { "殁于", "卒于", "故于", "殇于", "殁年", "~生殁年失考", "~生殁葬均失考" };
    private static readonly string[] DeathLunarDefaults = { "失考", "待考", "未详", "无考" };
    private static readonly string[] BurialDefaults = { "未详", "~夫妻同葬于某地" };
    private static readonly string[] JobDefaults = { "务农", "经商", "公务员", "工程师", "艺术家", "自由职业" };

    private void BuildComboHistory()
    {
        var people = _store.People;
        FillCombo(_cboZihao, people.Select(p => p.ZiHao), ZihaoDefaults);
        FillCombo(_cboBirthLunar, people.Select(p => p.ShengRiB));
        FillCombo(_cboResidence, people.Select(p => p.JuDi));
        FillCombo(_cboDeath, people.Select(p => p.MoTxt), DeathDefaults);
        FillCombo(_cboDeathLunar, people.Select(p => p.MoRiB), DeathLunarDefaults);
        FillCombo(_cboBurial, people.Select(p => p.ZangDi), BurialDefaults);
        FillCombo(_cboJob, people.Select(p => p.ZhiYe), JobDefaults);
        var zb = new List<string>();
        if (_info != null && !string.IsNullOrWhiteSpace(_info.ZiBeiPaiHang))
        {
            foreach (var part in _info.ZiBeiPaiHang.Split(new[] { ';', '；', ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = part.Trim();
                if (t.Length > 0) zb.Add(t);
            }
        }
        zb.AddRange(people.Select(p => p.ZiBei));
        FillCombo(_cboZibei, zb);
    }

    private void FillCombo(ComboBox cbo, IEnumerable<string> values, IReadOnlyList<string> defaults = null)
    {
        var cur = cbo.Text;
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // 默认项固定在最前（按给定顺序），不参与历史值排序，但参与去重。
        if (defaults != null)
        {
            foreach (var d in defaults)
            {
                if (string.IsNullOrWhiteSpace(d)) continue;
                var t = d.Trim();
                if (seen.Add(t)) list.Add(t);
            }
        }
        var history = new List<string>();
        foreach (var v in values)
        {
            if (string.IsNullOrWhiteSpace(v)) continue;
            var t = v.Trim();
            if (t.StartsWith("@@", StringComparison.Ordinal)) continue;
            if (seen.Contains(t)) continue;
            seen.Add(t);
            history.Add(t);
        }
        history.Sort(StringComparer.CurrentCulture);
        list.AddRange(history);
        bool wasLoading = _loading;
        _loading = true;
        cbo.BeginUpdate();
        cbo.Items.Clear();
        foreach (var v in list) cbo.Items.Add(v);
        cbo.EndUpdate();
        cbo.Text = cur;
        _loading = wasLoading;
    }

    private string MarkerOf(Person p)
        => p.IsSpouse ? Loc.T("tree.marker.spouse") : (p.UpGx == 2 ? Loc.T("tree.marker.female") : Loc.T("tree.marker.male"));

    private string NodeText(Person p)
    {
        var name = string.IsNullOrWhiteSpace(p.Ming) ? Loc.T("tree.noname") : p.Ming;
        return MarkerOf(p) + " " + name + " (" + p.PaiHang + ")";
    }

    private void RebuildTree(string selectMeid)
    {
        string query = (_txtFind?.Text ?? "").Trim();
        var (visible, matches) = PersonSearch.FilterTree(_store.People, query, selectMeid);
        bool filtering = visible != null;
        _tree.BeginUpdate();
        try
        {
            _tree.Nodes.Clear();
            if (_store.People.Count == 0)
            {
                var empty = new TreeNode(Loc.T("tree.empty")) { Tag = null, ForeColor = Theme.MutedText };
                _tree.Nodes.Add(empty);
                return;
            }
            if (filtering && visible.Count == 0)
            {
                var none = new TreeNode(Loc.T("search.noResult")) { Tag = null, ForeColor = Theme.MutedText };
                _tree.Nodes.Add(none);
                return;
            }
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in _store.Roots())
                AddNode(null, r, visited, visible, matches);
            foreach (var p in _store.People.OrderBy(p => p.Id))
                if (!visited.Contains(p.Meid)) AddNode(null, p, visited, visible, matches);
            foreach (TreeNode n in _tree.Nodes)
                if (n.Tag is Person)
                {
                    // 过滤时把匹配路径全部展开，直接看到结果；未过滤时保持原来的只看顶层。
                    if (filtering) n.ExpandAll(); else n.Expand();
                }
        }
        finally
        {
            _tree.EndUpdate();
        }
        if (!string.IsNullOrEmpty(selectMeid)) SelectNode(selectMeid);
    }

    private TreeNode AddNode(TreeNode parent, Person p, HashSet<string> visited, HashSet<string> visible = null, HashSet<string> matches = null)
    {
        if (p == null || string.IsNullOrEmpty(p.Meid) || !visited.Add(p.Meid)) return null;
        if (visible != null && !visible.Contains(p.Meid)) return null;
        var node = new TreeNode(NodeText(p)) { Tag = p };
        if (matches != null && matches.Contains(p.Meid)) node.ForeColor = Theme.Accent; // 直接命中的节点用强调色
        if (parent == null) _tree.Nodes.Add(node); else parent.Nodes.Add(node);
        foreach (var c in _store.ChildrenOf(p.Meid)) AddNode(node, c, visited, visible, matches);
        return node;
    }

    /// <summary>搜索框内容变化：实时过滤右侧族谱树（不自动切换左栏，避免输入过程中反复触发保存询问）。</summary>
    private void SearchTextChanged()
    {
        if (_tree == null || _loading) return;
        bool was = _loading;
        _loading = true;
        try
        {
            bool empty = string.IsNullOrWhiteSpace(_txtFind.Text);
            RebuildTree(empty ? _current?.Meid : null);
        }
        finally { _loading = was; }
    }

    /// <summary>回车：定位并选中第一个匹配的族员（会按正常切人流程处理未保存修改，并加载左栏）。</summary>
    private void SearchEnter()
    {
        string q = _txtFind.Text.Trim();
        if (q.Length == 0) return;
        var hit = _store.People.Where(p => PersonSearch.Match(p, q, 0)).OrderBy(p => p.Id).FirstOrDefault();
        if (hit == null) return;
        if (_current != null && string.Equals(_current.Meid, hit.Meid, StringComparison.OrdinalIgnoreCase))
        {
            _tree.Focus();
            return;
        }
        if (!ConfirmLeaveCurrent()) return;
        var fresh = _store.Find(hit.Meid);
        if (fresh == null) return;
        SelectNode(fresh.Meid);
        LoadCurrent(fresh);
        _tree.Focus();
    }

    /// <summary>切换族谱文件时清空搜索框（避免新族谱仍套用旧关键字）。</summary>
    private void ClearSearchText()
    {
        if (_txtFind == null || _txtFind.Text.Length == 0) return;
        bool was = _loading;
        _loading = true;
        try { _txtFind.Text = ""; } finally { _loading = was; }
    }

    private TreeNode FindNode(string meid)
    {
        if (string.IsNullOrEmpty(meid)) return null;
        TreeNode Walk(TreeNode n)
        {
            if (n.Tag is Person p && string.Equals(p.Meid, meid, StringComparison.OrdinalIgnoreCase)) return n;
            foreach (TreeNode c in n.Nodes)
            {
                var r = Walk(c);
                if (r != null) return r;
            }
            return null;
        }
        foreach (TreeNode n in _tree.Nodes)
        {
            var r = Walk(n);
            if (r != null) return r;
        }
        return null;
    }

    private void SelectNode(string meid)
    {
        var node = FindNode(meid);
        if (node == null) return;
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            var p = node.Parent;
            while (p != null) { p.Expand(); p = p.Parent; }
            _tree.SelectedNode = node;
            node.EnsureVisible();
        }
        finally { _loading = wasLoading; }
    }

    private void TreeAfterSelect(object sender, TreeViewEventArgs e)
    {
        if (_loading) return;
        var p = e.Node?.Tag as Person;
        if (p == null)
        {
            if (_current == null) return;
            _loading = true;
            try { _tree.SelectedNode = e.Node; } finally { _loading = false; }
            return;
        }
        if (_current != null && string.Equals(_current.Meid, p.Meid, StringComparison.OrdinalIgnoreCase))
            return;
        if (_dirty)
        {
            var r = MessageBox.Show(this, Loc.T("msg.confirmSave"), Loc.T("notice"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel)
            {
                bool was = _loading;
                _loading = true;
                try { SelectNode(_current?.Meid); } finally { _loading = was; }
                return;
            }
            if (r == DialogResult.Yes)
            {
                if (!SaveCurrent(true))
                {
                    bool was = _loading;
                    _loading = true;
                    try { SelectNode(_current?.Meid); } finally { _loading = was; }
                    return;
                }
                // SaveCurrent 已重建树并重新选中了旧当前人；这里要把树选中项也切到用户点的新节点，
                // 否则会出现“树高亮旧人、左栏显示新人”，后续删除/迁移会作用到错误的人。
                var fresh = _store.Find(p.Meid);
                if (fresh != null) { SelectNode(fresh.Meid); LoadCurrent(fresh); }
                return;
            }
        }
        LoadCurrent(p);
    }

    private void LoadCurrent(Person p)
    {
        _current = p;
        _loading = true;
        try
        {
            if (p == null)
            {
                ClearFields();
            }
            else
            {
                _txtEdtime.Text = p.EDtime > 0 ? ZupuStore.FormatStamp(p.EDtime) : ZupuStore.FormatStamp(p.CJtime);
                _txtGen.Text = p.DaiShu.ToString(CultureInfo.InvariantCulture);
                _txtName.Text = p.Ming ?? "";
                _txtSurname.Text = p.Xing ?? "";
                _cboZihao.Text = p.ZiHao ?? "";
                _cboRelation.SelectedIndex = p.UpGx == 0 ? 0 : (p.UpGx == 2 ? 2 : 1);
                _txtRank.Text = p.PaiHang.ToString(CultureInfo.InvariantCulture);
                _txtPoints.Text = p.WeiWang.ToString("0.##", CultureInfo.InvariantCulture);
                _cboZibei.Text = p.ZiBei ?? "";
                RebuildParentCombo();
                _txtBirth.Text = ZupuStore.FormatDate(p.ShengRiA);
                _txtBirthTime.Text = ZupuStore.FormatTime(p.ShengRiA);
                _cboBirthLunar.Text = p.ShengRiB ?? "";
                _cboResidence.Text = p.JuDi ?? "";
                _cboDeath.Text = p.MoTxt ?? "";
                _txtDeathYear.Text = ZupuStore.FormatDate(p.MoRiA);
                _txtDeathTime.Text = ZupuStore.FormatTime(p.MoRiA);
                _cboDeathLunar.Text = p.MoRiB ?? "";
                // 已有完整公历但农历为空时补算；已有农历内容（含“失考”等备注）不覆盖。
                AutoFillLunarFromSolar(_txtBirth, _cboBirthLunar, overwrite: false);
                AutoFillLunarFromSolar(_txtDeathYear, _cboDeathLunar, overwrite: false);
                _cboBurial.Text = p.ZangDi ?? "";
                _cboJob.Text = p.ZhiYe ?? "";
                _txtPersonal.Text = p.GrXX ?? "";
                _txtNote.Text = p.XiaoZhu ?? "";
                _txtBio.Text = p.JianJie ?? "";
            }
        }
        finally
        {
            _loading = false;
        }
        _dirty = false;
        UpdateStatus();
    }


    private void ClearFields()
    {
        foreach (var t in new[] { _txtEdtime, _txtGen, _txtName, _txtSurname, _txtRank, _txtPoints, _txtBirth, _txtBirthTime, _txtDeathYear, _txtDeathTime, _txtPersonal, _txtNote, _txtBio })
            t.Text = "";
        foreach (var c in new[] { _cboZihao, _cboRelation, _cboZibei, _cboParent, _cboBirthLunar, _cboResidence, _cboDeath, _cboDeathLunar, _cboBurial, _cboJob })
        {
            if (c == _cboRelation) c.SelectedIndex = -1; else c.Text = "";
        }
    }

    private void RebuildParentCombo()
    {
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            string want = _current?.Muid ?? "";
            var items = new List<string> { Loc.T("combo.none") };
            _parentMeids = new List<string> { "" };
            if (_current != null)
            {
                // 母（父）只取“上一级”的配偶行：当前人物的 UPID 指向父/母主行，候选是挂在其名下的配偶行
                // （UpGx==0 且 UPID==当前 UPID），按 Id 排序；不再列出所有同辈人。
                // 族根（UPID 为空）与配偶行（UpGx==0，MUID 语义为空）没有普通候选。
                if (_current.UpGx != 0 && !string.IsNullOrWhiteSpace(_current.Upid))
                {
                    foreach (var p in _store.People.OrderBy(p => p.Id))
                    {
                        if (p.UpGx != 0) continue;
                        if (string.Equals(p.Meid, _current.Meid, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!string.Equals(p.Upid, _current.Upid, StringComparison.OrdinalIgnoreCase)) continue;
                        items.Add((string.IsNullOrWhiteSpace(p.Ming) ? Loc.T("tree.noname") : p.Ming) + "  ·  " + Loc.T("f.generation") + " " + p.DaiShu);
                        _parentMeids.Add(p.Meid);
                    }
                }
                // 兼容旧数据里已有的跨辈/失效值：不静默清空，作为“（原值）”保留在末尾。
                if (!string.IsNullOrEmpty(want) && !_parentMeids.Skip(1).Any(m => string.Equals(m, want, StringComparison.OrdinalIgnoreCase)))
                {
                    var old = _store.Find(want);
                    if (old != null)
                    {
                        items.Add((string.IsNullOrWhiteSpace(old.Ming) ? Loc.T("tree.noname") : old.Ming) + "  ·  " + Loc.T("f.generation") + " " + old.DaiShu + Loc.T("combo.original"));
                        _parentMeids.Add(old.Meid);
                    }
                }
            }
            _cboParent.Items.Clear();
            _cboParent.Items.AddRange(items.Cast<object>().ToArray());
            int idx = 0;
            for (int i = 1; i < _parentMeids.Count; i++)
                if (string.Equals(_parentMeids[i], want, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            _cboParent.SelectedIndex = idx;
        }
        finally { _loading = wasLoading; }
    }

    private void MarkDirty()
    {
        if (_loading) return;
        if (_current == null) return;
        _dirty = true;
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (!IsHandleCreated && _lblStatus == null) return;
        try
        {
            var n = _store.People.Count;
            // 当前人物左侧编辑区已显示，右上角只保留人数与未保存标记。
            _lblStatus.Text = Loc.F("status.count", n) + (_dirty ? "  *" : "");
        }
        catch { }
    }

    // =====================================================================================
    // 保存 / 切换
    // =====================================================================================

    private bool SaveCurrent(bool showSuccess)
    {
        if (_current == null)
        {
            MessageBox.Show(this, Loc.T("msg.selectPerson"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        var name = _txtName.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, Loc.T("msg.nameRequired"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtName.Focus();
            return false;
        }
        if (!int.TryParse(_txtRank.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rank))
        {
            MessageBox.Show(this, Loc.T("msg.rankNumber"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtRank.Focus();
            return false;
        }
        if (_cboRelation.SelectedIndex < 0)
        {
            MessageBox.Show(this, Loc.T("msg.relationRequired"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _cboRelation.Focus();
            return false;
        }
        if (!int.TryParse(_txtGen.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gen) || gen < 0)
        {
            MessageBox.Show(this, Loc.T("msg.genNumber"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtGen.Focus();
            return false;
        }
        decimal points = 0;
        string pt = _txtPoints.Text.Trim();
        if (pt.Length > 0 && !decimal.TryParse(pt, NumberStyles.Number, CultureInfo.InvariantCulture, out points) &&
            !decimal.TryParse(pt, NumberStyles.Number, CultureInfo.CurrentCulture, out points))
        {
            MessageBox.Show(this, Loc.T("msg.pointsNumber"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtPoints.Focus();
            return false;
        }
        double birth = ZupuStore.CombineDate(_txtBirth.Text, _txtBirthTime.Text, out bool ok1);
        if (!ok1)
        {
            MessageBox.Show(this, Loc.T("msg.dateInvalid"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtBirth.Focus();
            return false;
        }
        double death = ZupuStore.CombineDate(_txtDeathYear.Text, _txtDeathTime.Text, out bool ok2);
        if (!ok2)
        {
            MessageBox.Show(this, Loc.T("msg.dateInvalid"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtDeathYear.Focus();
            return false;
        }
        // 界面只有时分；未改动时分文本时保留原数据里的秒，避免加载→保存即损失精度。
        birth = ZupuStore.PreserveSeconds(_current.ShengRiA, birth, _txtBirthTime.Text);
        death = ZupuStore.PreserveSeconds(_current.MoRiA, death, _txtDeathTime.Text);
        int relation = _cboRelation.SelectedIndex;
        if (relation == 0 && _store.ChildrenOf(_current.Meid).Count > 0)
        {
            MessageBox.Show(this, Loc.T("msg.spouseChildren"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _cboRelation.Focus();
            return false;
        }

        var updated = _current.Clone();
        updated.Ming = name;
        updated.Xing = _txtSurname.Text.Trim();   // 允许清空姓氏
        updated.ZiHao = _cboZihao.Text.Trim();
        updated.UpGx = relation == 0 ? 0 : (relation == 2 ? 2 : 1);
        updated.PaiHang = rank;
        updated.DaiShu = gen;
        updated.WeiWang = points;
        updated.ZiBei = _cboZibei.Text.Trim();
        int pi = _cboParent.SelectedIndex;
        updated.Muid = pi > 0 && pi < _parentMeids.Count ? _parentMeids[pi] : null;
        if (updated.UpGx == 0) updated.PaiHang = rank;
        updated.ShengRiA = birth;
        updated.ShengRiB = NullIfEmpty(_cboBirthLunar.Text);
        updated.JuDi = NullIfEmpty(_cboResidence.Text);
        updated.MoTxt = NullIfEmpty(_cboDeath.Text);
        updated.MoRiA = death;
        updated.MoRiB = NullIfEmpty(_cboDeathLunar.Text);
        updated.ZangDi = NullIfEmpty(_cboBurial.Text);
        updated.ZhiYe = NullIfEmpty(_cboJob.Text);
        updated.GrXX = NullIfEmpty(_txtPersonal.Text);
        updated.XiaoZhu = NullIfEmpty(_txtNote.Text);
        updated.JianJie = NullIfEmpty(_txtBio.Text);

        Cursor = Cursors.WaitCursor;
        try
        {
            var saved = _store.Repo.SavePerson(updated);
            _loading = true;
            try
            {
                _store.Reload();
                _info = _store.Info;
                BuildComboHistory();
                RebuildTree(saved.Meid);
                var fresh = _store.Find(saved.Meid);
                _current = fresh;
                _loading = false;
                if (fresh != null) LoadCurrent(fresh);
                else { _current = null; ClearFields(); }
            }
            finally { _loading = false; }
            if (showSuccess)
                MessageBox.Show(this, Loc.T("msg.saveSuccess"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.saveFailed", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally { Cursor = Cursors.Default; }
    }

    private static string NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? "" : s.Trim();

    private void SaveClicked() => SaveCurrent(true);

    /// <summary>在切换当前人 / 离开当前人之前处理未保存修改。返回 false 表示用户取消。</summary>
    private bool ConfirmLeaveCurrent()
    {
        if (!_dirty || _current == null) return true;
        var r = MessageBox.Show(this, Loc.T("msg.confirmSave"), Loc.T("notice"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.Yes) return SaveCurrent(false);
        // “否”表示丢弃左栏未保存的内容：立即用磁盘上的当前记录回填界面，而不是只清 _dirty。
        // 否则之后如果用户取消对话框或执行只读工具，界面仍残留旧修改，再切人/保存会产生静默丢失或误写回。
        _dirty = false;
        var fresh = _current != null ? _store.Find(_current.Meid) : null;
        if (fresh != null) LoadCurrent(fresh);
        return true;
    }

    private void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (_dirty && _current != null)
        {
            var r = MessageBox.Show(this, Loc.T("msg.confirmSave"), Loc.T("notice"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) { e.Cancel = true; return; }
            if (r == DialogResult.Yes) { if (!SaveCurrent(false)) e.Cancel = true; }
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.S) { e.Handled = true; if (SaveCurrent(true)) return; }
        else if (e.Control && e.KeyCode == Keys.F) { e.Handled = true; FocusSearchBox(); }
        else if (e.KeyCode == Keys.F5) { e.Handled = true; ReloadClicked(); }
    }

    // =====================================================================================
    // 工具栏动作
    // =====================================================================================

    private void DeleteClicked()
    {
        if (_tree.SelectedNode?.Tag is not Person p)
        {
            MessageBox.Show(this, Loc.T("msg.deleteSelect"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!ConfirmLeaveCurrent()) return;
        var fresh = _store.Find(p.Meid) ?? p;
        int count = _store.BranchCount(fresh.Meid);
        bool branch = count > 1;
        if (branch)
        {
            if (!InputForm.AskOK(this, Loc.T("msg.deleteBranchTitle"), Loc.F("msg.deleteBranch", count))) return;
        }
        else
        {
            if (MessageBox.Show(this, Loc.T("msg.deleteConfirm"), Loc.T("confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
        }
        var parentId = fresh.Upid;
        Cursor = Cursors.WaitCursor;
        try
        {
            if (branch) _store.Repo.DeleteBranch(fresh.Meid);
            else _store.Repo.DeletePerson(fresh.Meid, cascade: false);
            _current = null; _dirty = false;
            _loading = true;
            try
            {
                _store.Reload();
                _info = _store.Info;
                BuildComboHistory();
                string select = null;
                if (!string.IsNullOrEmpty(parentId) && _store.Find(parentId) != null) select = parentId;
                RebuildTree(select);
                if (select == null)
                {
                    var first = _tree.Nodes.Count > 0 ? _tree.Nodes[0] : null;
                    if (first?.Tag is Person fp) { select = fp.Meid; SelectNode(select); }
                }
                var next = select != null ? _store.Find(select) : null;
                _loading = false;
                if (next != null) LoadCurrent(next); else { _current = null; ClearFields(); UpdateStatus(); }
            }
            finally { _loading = false; }
            MessageBox.Show(this, Loc.T("msg.deleteDone"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.deleteFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { Cursor = Cursors.Default; }
    }

    private void AddRootClicked()
    {
        if (!ConfirmLeaveCurrent()) return;
        var roots = _store.Roots().OrderBy(r => r.DaiShu).ThenBy(r => r.Id).ToList();
        bool hasRoot = roots.Count > 0;
        if (hasRoot)
        {
            if (!InputForm.AskOK(this, Loc.T("msg.addRootTitle"), Loc.T("msg.addRoot"))) return;
        }
        var name = InputForm.Ask(this, Loc.T("tb.addRoot"), Loc.T("msg.addRootName"), "", required: true);
        if (name == null) return;
        var rank = InputForm.AskInt(this, Loc.T("tb.addRoot"), Loc.T("msg.addRootRank"), "1", 0, 9999);
        if (rank == null) return;
        try
        {
            int oldGen = hasRoot ? roots.Min(r => r.DaiShu) : 2;
            // 不预设 Xing：让 AddRoot 按谱书信息推断（如“袁氏”→“袁”），而不是把带“氏”的谱书姓直接写进成员姓。
            var draft = new Person { Ming = name.Trim(), PaiHang = rank.Value, UpGx = 1, DaiShu = oldGen - 1 };
            var added = _store.Repo.AddRoot(draft);
            // 与原软件“增加根祖”一致：新根祖插在旧根祖之上（新根世代 = 旧根世代-1），
            // 旧根祖（以及多根情况下的所有旧根）改挂到新根祖名下。
            // 即使没有旧根，也把用户输入的排行写回（AddRoot 默认取 1）。
            _store.Repo.UpdatePerson(added.Meid, p => { p.PaiHang = rank.Value; if (hasRoot) p.DaiShu = oldGen - 1; });
            if (hasRoot)
            {
                foreach (var r in roots)
                {
                    var oldRoot = r;
                    _store.Repo.UpdatePerson(oldRoot.Meid, p => { p.Upid = added.Meid; });
                }
            }
            AfterAdd(added, Loc.T("msg.addRootDone"), null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.addFailed", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private Person AddAnchor()
    {
        if (_current == null) return null;
        if (_current.IsSpouse)
        {
            var a = _store.Find(_current.Upid);
            if (a != null) return a;
        }
        return _store.Find(_current.Meid) ?? _current;
    }

    private void AddSpouseClicked()
    {
        if (!ConfirmLeaveCurrent()) return;
        if (_current == null)
        {
            MessageBox.Show(this, Loc.T("msg.addSpouseSelect"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var anchor = AddAnchor();
        if (anchor == null) { MessageBox.Show(this, Loc.T("msg.addSpouseSelect"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        var name = InputForm.Ask(this, Loc.T("tb.addSpouse"), Loc.T("msg.enterSpouseName"), "", required: true);
        if (name == null) return;
        try
        {
            var draft = new Person { Ming = name.Trim(), UpGx = 0 };
            var added = _store.Repo.AddSpouse(anchor.Meid, draft);
            AfterAdd(added, Loc.F("msg.addDone", Loc.T("word.spouse")), null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.addFailed", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void AddSiblingClicked(bool sister)
    {
        if (!ConfirmLeaveCurrent()) return;
        if (_current == null)
        {
            MessageBox.Show(this, Loc.T("msg.selectPerson"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var anchor = AddAnchor();
        if (anchor == null || string.IsNullOrEmpty(anchor.Upid))
        {
            MessageBox.Show(this, Loc.T("msg.siblingRoot"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var word = Loc.T(sister ? "word.sister" : "word.brother");
        var name = InputForm.Ask(this, Loc.T(sister ? "tb.addSister" : "tb.addBrother"), Loc.F("msg.enterName", word), "", required: true);
        if (name == null) return;
        try
        {
            var added = _store.Repo.AddSibling(anchor.Meid, sister, new Person { Ming = name.Trim() });
            AfterAdd(added, Loc.F("msg.addDone", word), null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.addFailed", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void AddChildClicked(bool daughter)
    {
        if (!ConfirmLeaveCurrent()) return;
        if (_current == null)
        {
            MessageBox.Show(this, Loc.T("msg.selectPerson"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        // 注意：不要把配偶行先解析成依附者。AddChild 支持传入配偶行，
        // 会挂到夫妻名下并把该配偶记作孩子的 MUID；预先 AddAnchor 会丢失“当前选中的是哪位配偶”，
        // 导致第二/第三位配偶的子女被记到第一位配偶名下。
        var parent = _store.Find(_current.Meid) ?? _current;
        var word = Loc.T(daughter ? "word.daughter" : "word.son");
        var name = InputForm.Ask(this, Loc.T(daughter ? "tb.addDaughter" : "tb.addSon"), Loc.F("msg.enterName", word), "", required: true);
        if (name == null) return;
        try
        {
            var added = _store.Repo.AddChild(parent.Meid, daughter, new Person { Ming = name.Trim() });
            AfterAdd(added, Loc.F("msg.addDone", word), null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.addFailed", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void AfterAdd(Person added, string doneMessage, string selectMeid)
    {
        _current = null; _dirty = false;
        _loading = true;
        try
        {
            _store.Reload();
            _info = _store.Info;
            BuildComboHistory();
            RebuildTree(added?.Meid ?? selectMeid);
        }
        finally { _loading = false; }
        var fresh = added != null ? _store.Find(added.Meid) : null;
        if (fresh != null) { LoadCurrent(fresh); SelectNode(fresh.Meid); }
        if (!string.IsNullOrEmpty(doneMessage))
            MessageBox.Show(this, doneMessage, Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void MigrateClicked()
    {
        if (_current == null || _tree.SelectedNode?.Tag is not Person)
        {
            MessageBox.Show(this, Loc.T("msg.migrateSelect"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!ConfirmLeaveCurrent()) return;
        var source = _store.Find(_current.Meid) ?? _current;
        // 配偶行不能单独迁移；选中配偶时按原软件语义迁移其依附者（连同配偶与后代）。
        if (source.IsSpouse)
        {
            var anchor = _store.Find(source.Upid);
            if (anchor != null) source = anchor;
        }
        using var dlg = new MigrateForm(_store, source);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var targetMeid = dlg.TargetMeid;
        var targetName = targetMeid == null ? Loc.T("word.root") : _store.NameOf(targetMeid);
        if (targetMeid != null && string.Equals(targetMeid, source.Meid, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, Loc.T("msg.migrateSame"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, Loc.F("msg.migrateConfirm", source.Ming, targetName), Loc.T("confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        Cursor = Cursors.WaitCursor;
        try
        {
            _store.Repo.MoveBranch(source.Meid, targetMeid);
            _current = null; _dirty = false;
            _loading = true;
            try
            {
                _store.Reload();
                _info = _store.Info;
                BuildComboHistory();
                RebuildTree(source.Meid);
            }
            finally { _loading = false; }
            var fresh = _store.Find(source.Meid);
            if (fresh != null) LoadCurrent(fresh);
            MessageBox.Show(this, Loc.T("msg.migrateDone"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.migrateFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { Cursor = Cursors.Default; }
    }

    private void GenerationsClicked()
    {
        if (!ConfirmLeaveCurrent()) return;
        if (_store.People.Count == 0)
        {
            MessageBox.Show(this, Loc.T("msg.noDataRebuild"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        int cur = _store.MinRootGeneration();
        var val = InputForm.AskInt(this, Loc.T("msg.rebuildTitle"), Loc.T("msg.rebuildInput"), cur.ToString(CultureInfo.InvariantCulture), 0, 9999);
        if (val == null) return;
        if (MessageBox.Show(this, Loc.T("msg.rebuildConfirm"), Loc.T("msg.rebuildTitle"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        Cursor = Cursors.WaitCursor;
        try
        {
            var keep = _current?.Meid;
            // 即使输入值等于当前根世代也要真正重算：树里可能存在世代/排行不规范的数据。
            int changed = _store.RebuildGenerations(val.Value);
            _current = null;
            _loading = true;
            try
            {
                _store.Reload();
                _info = _store.Info;
                BuildComboHistory();
                RebuildTree(keep);
            }
            finally { _loading = false; }
            var fresh = keep != null ? _store.Find(keep) : null;
            if (fresh != null) LoadCurrent(fresh);
            MessageBox.Show(this, changed == 0 ? Loc.T("msg.rebuildSame") : Loc.T("msg.rebuildDone"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.rebuildFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { Cursor = Cursors.Default; }
    }

    // =====================================================================================
    // 打开 / 新建族谱（主界面主菜单入口）
    // =====================================================================================

    private string CurrentDataDir()
    {
        try
        {
            var dir = Path.GetDirectoryName(_store.DatabasePath);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
        }
        catch { }
        return AppContext.BaseDirectory;
    }

    private void OpenClicked()
    {
        if (!ConfirmLeaveCurrent()) return;
        using var dlg = new OpenFileDialog
        {
            Title = Loc.T("msg.openTitle"),
            Filter = Loc.T("msg.openFilter"),
            CheckFileExists = true,
            Multiselect = false
        };
        try { dlg.InitialDirectory = CurrentDataDir(); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        OpenDataFile(dlg.FileName);
    }

    private void NewClicked()
    {
        if (!ConfirmLeaveCurrent()) return;
        using var dlg = new SaveFileDialog
        {
            Title = Loc.T("msg.newTitle"),
            Filter = Loc.T("msg.openFilter"),
            FileName = Loc.T("msg.newDefaultName"),
            DefaultExt = "json",
            AddExtension = true,
            OverwritePrompt = true
        };
        try { dlg.InitialDirectory = CurrentDataDir(); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!EnsureFileEditable(dlg.FileName)) return;
        string err = ZupuJsonFile.CreateNew(dlg.FileName, out string createdPath);
        if (!string.IsNullOrEmpty(err))
        {
            MessageBox.Show(this, Loc.F("msg.newFail", err), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (OpenDataFile(createdPath))
            MessageBox.Show(this, Loc.F("msg.newDone", createdPath), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>新建/另存为前先确认目标文件没有被另一个 ZupuEditor 窗口占用（同文件只允许一个编辑窗口）。</summary>
    private bool EnsureFileEditable(string path)
    {
        using var probe = FileEditLock.TryAcquire(path);
        if (probe != null) return true;
        MessageBox.Show(this,
            "该族谱文件已在另一个 ZupuEditor 窗口中打开：\n" + path + "\n\n请先关闭已打开的窗口。",
            Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    /// <summary>切换到另一个 JSON 族谱文件；先试读校验，成功后才替换当前数据。</summary>
    private bool OpenDataFile(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            using (var probe = new ZupuRepository())
            {
                probe.Open(full);
                probe.LoadPeople();
            }
            _store.Open(full);
            ClearSearchText();

            App.Settings.RememberFile(full);
            App.Settings.Save();
            RebuildRecentMenu();

            _dirty = false;
            _current = null;
            _loading = true;
            try
            {
                _store.Reload();
                _info = _store.Info;
                BuildComboHistory();
                RebuildTree(null);
            }
            finally { _loading = false; }

            var first = _tree.Nodes.Count > 0 ? _tree.Nodes[0] : null;
            if (first?.Tag is Person p) { SelectNode(p.Meid); LoadCurrent(p); }
            else { ClearFields(); UpdateStatus(); }
            _tree.Refresh();
            UpdateWindowTitle();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.openFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void SaveAsClicked()
    {
        if (!ConfirmLeaveCurrent()) return;
        string src = _store.DatabasePath;
        if (string.IsNullOrEmpty(src) || !File.Exists(src))
        {
            MessageBox.Show(this, Loc.T("msg.pdfNeedData"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using var dlg = new SaveFileDialog
        {
            Title = Loc.T("msg.saveAsTitle"),
            Filter = Loc.T("msg.openFilter"),
            FileName = Path.GetFileName(src),
            DefaultExt = "json",
            AddExtension = true,
            OverwritePrompt = true
        };
        try { dlg.InitialDirectory = CurrentDataDir(); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string target = Path.GetFullPath(dlg.FileName);
        string fullSrc = Path.GetFullPath(src);
        if (string.Equals(target, fullSrc, StringComparison.OrdinalIgnoreCase)) return;
        if (!EnsureFileEditable(target)) return;
        try
        {
            File.Copy(fullSrc, target, true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.saveAsFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (OpenDataFile(target))
            MessageBox.Show(this, Loc.F("msg.saveAsDone", target), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void UpdateWindowTitle()
    {
        try
        {
            // 标题栏显示当前 JSON 族谱文件的完整路径（不再只显示文件名）。
            string fullPath = _store.DatabasePath ?? "";
            try { if (!string.IsNullOrWhiteSpace(fullPath)) fullPath = Path.GetFullPath(fullPath); } catch { }
            Text = Loc.T("app.title") + (string.IsNullOrEmpty(fullPath) ? "" : " — " + fullPath);
        }
        catch { Text = Loc.T("app.title"); }
    }

    private void FocusSearchBox()
    {
        // Ctrl+F：把焦点放到左栏搜索框（直接过滤右侧族谱树）。
        _txtFind.Focus();
        _txtFind.SelectAll();
    }

    private void CardClicked()
    {
        if (_current == null)
        {
            MessageBox.Show(this, Loc.T("msg.selectPerson"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dlg = new CardForm(_store.Find(_current.Meid) ?? _current);
        dlg.ShowDialog(this);
    }

    /// <summary>从主菜单直接执行工具动作。</summary>
    private void RunTool(Action<ToolsForm> action)
    {
        if (!ConfirmLeaveCurrent()) return;
        using var dlg = new ToolsForm(_store, ReloadAfterTools);
        action(dlg);
    }

    private void ReloadAfterTools()
    {
        _dirty = false;
        _current = null;
        _loading = true;
        try
        {
            _store.Reload();
            _info = _store.Info;
            BuildComboHistory();
            RebuildTree(null);
        }
        finally { _loading = false; }
        var first = _tree.Nodes.Count > 0 ? _tree.Nodes[0] : null;
        if (first?.Tag is Person p) { SelectNode(p.Meid); LoadCurrent(p); }
        else { _current = null; ClearFields(); UpdateStatus(); }
        _tree.Refresh();
    }

    private void MessagesClicked()
    {
        using var dlg = new MessagesForm(_store, _current);
        dlg.ShowDialog(this);
    }

    private void GenealogyClicked()
    {
        if (!ConfirmLeaveCurrent()) return;
        using var dlg = new GenealogyInfoForm(_store);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _store.Reload();
            _info = _store.Info;
            BuildComboHistory();
            // 重新取当前人（旧 _current 是 Reload 前的对象）：既保持与仓库一致，也不会把未保存内容丢掉
            // （进入本对话框前已通过 ConfirmLeaveCurrent 处理）。
            if (_current != null)
            {
                var fresh = _store.Find(_current.Meid);
                if (fresh != null) LoadCurrent(fresh);
            }
            UpdateStatus();
        }
    }

    private void SettingsClicked()
    {
        using var dlg = new SettingsForm(App.Settings.FontSize, App.Settings.LineSpacing,
            App.Settings.PdfBodyFont, App.Settings.PdfNameFont);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        App.Settings.FontSize = dlg.FontSize;
        App.Settings.LineSpacing = dlg.LineSpacing;
        App.Settings.PdfBodyFont = dlg.PdfBodyFont;
        App.Settings.PdfNameFont = dlg.PdfNameFont;
        App.Settings.Save();
        ApplyDisplaySettings();
    }

    private void HelpClicked()
    {
        using var dlg = new HelpForm();
        dlg.ShowDialog(this);
    }

    private void ReloadClicked()
    {
        if (_dirty && _current != null)
        {
            if (MessageBox.Show(this, Loc.T("msg.reloadUnsaved"), Loc.T("confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
        }
        var keep = _current?.Meid;
        Cursor = Cursors.WaitCursor;
        try
        {
            // 先从磁盘探测/重新打开，失败时保留当前界面与未保存标记，不把仓库留在半关闭状态。
            string path = _store.DatabasePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                throw new FileNotFoundException("族谱文件不存在：" + path, path);
            using (var probe = new ZupuRepository())
            {
                probe.Open(path);
                probe.LoadPeople();
            }
            _store.Open(path);
            _dirty = false;
            _current = null;
            _loading = true;
            try
            {
                _store.Reload();
                _info = _store.Info;
                BuildComboHistory();
                RebuildTree(keep);
            }
            finally { _loading = false; }
            var fresh = keep != null ? _store.Find(keep) : null;
            if (fresh == null)
            {
                var first = _tree.Nodes.Count > 0 ? _tree.Nodes[0] : null;
                if (first?.Tag is Person p) fresh = p;
            }
            if (fresh != null) { SelectNode(fresh.Meid); LoadCurrent(fresh); }
            else { _current = null; ClearFields(); UpdateStatus(); }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.reloadFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { Cursor = Cursors.Default; }
    }

    private void TextClicked()
    {
        if (_current == null)
        {
            MessageBox.Show(this, Loc.T("text.needPerson"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!ConfirmLeaveCurrent()) return;
        var person = _store.Find(_current.Meid) ?? _current;
        using var dlg = new TextForm(person, updated =>
        {
            try
            {
                // 复用保存校验：把文本值写回界面，再走统一的保存流程。
                bool was = _loading;
                _loading = true;
                try
                {
                    var f = _store.Find(updated.Meid) ?? updated;
                    _current = f;
                    _txtName.Text = updated.Ming ?? "";
                    _txtSurname.Text = updated.Xing ?? "";
                    _cboZihao.Text = updated.ZiHao ?? "";
                    _cboRelation.SelectedIndex = updated.UpGx == 0 ? 0 : (updated.UpGx == 2 ? 2 : 1);
                    _txtRank.Text = updated.PaiHang.ToString(CultureInfo.InvariantCulture);
                    _txtGen.Text = updated.DaiShu.ToString(CultureInfo.InvariantCulture);
                    _txtPoints.Text = updated.WeiWang.ToString("0.##", CultureInfo.InvariantCulture);
                    _cboZibei.Text = updated.ZiBei ?? "";
                    _cboBirthLunar.Text = updated.ShengRiB ?? "";
                    _cboResidence.Text = updated.JuDi ?? "";
                    _cboDeath.Text = updated.MoTxt ?? "";
                    _cboDeathLunar.Text = updated.MoRiB ?? "";
                    _cboBurial.Text = updated.ZangDi ?? "";
                    _cboJob.Text = updated.ZhiYe ?? "";
                    _txtPersonal.Text = updated.GrXX ?? "";
                    _txtNote.Text = updated.XiaoZhu ?? "";
                    _txtBio.Text = updated.JianJie ?? "";
                    _txtBirth.Text = ZupuStore.FormatDate(updated.ShengRiA);
                    _txtBirthTime.Text = ZupuStore.FormatTime(updated.ShengRiA);
                    _txtDeathYear.Text = ZupuStore.FormatDate(updated.MoRiA);
                    _txtDeathTime.Text = ZupuStore.FormatTime(updated.MoRiA);
                    _dirty = true;
                }
                finally { _loading = was; }
                if (!SaveCurrent(false)) return Loc.T("msg.saveFailed").Replace("{0}", "");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        });
        dlg.ShowDialog(this);
    }
}

