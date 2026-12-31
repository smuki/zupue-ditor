using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>文本导入 / 导出：把当前族员资料显示为“字段：值”文本，可编辑后应用到当前族员，或与 .txt 文件交换。</summary>
public sealed class TextForm : Form
{
    private Person _person;
    private readonly Func<Person, string> _apply;
    private readonly TextBox _txt;
    private readonly List<FieldDef> _fields = new();

    private sealed class FieldDef
    {
        public string Prop;
        public string LabelKey;
        public string DbName;
        public string[] Aliases;
    }

    public TextForm(Person person, Func<Person, string> apply)
    {
        _person = person;
        _apply = apply;
        Theme.StyleForm(this, Theme.FormBack);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 620);
        MinimumSize = new Size(600, 460);
        Text = Loc.T("text.title");

        DefineFields();

        var hint = new Label
        {
            Text = Loc.T("text.hint"), Location = new Point(16, 12), Size = new Size(ClientSize.Width - 32, 40),
            Font = Theme.Ui(8.5f), ForeColor = Theme.MutedText, BackColor = Color.Transparent, AutoSize = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        Controls.Add(hint);

        _txt = Theme.TextBox(16, 58, ClientSize.Width - 32, ClientSize.Height - 126, multiline: true);
        _txt.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _txt.Font = Theme.Mono(10f);
        _txt.ScrollBars = ScrollBars.Both;
        _txt.WordWrap = false;
        _txt.Text = BuildText(person);
        Controls.Add(_txt);

        int y = ClientSize.Height - 54;
        var btnApply = Theme.DialogButton(Loc.T("text.apply"), 16, y, 140, 34, (s, e) => DoApply(), primary: true);
        btnApply.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        Controls.Add(btnApply);
        var btnImport = Theme.DialogButton(Loc.T("text.import"), 166, y, 130, 34, (s, e) => DoImport());
        btnImport.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        Controls.Add(btnImport);
        var btnExport = Theme.DialogButton(Loc.T("text.export"), 306, y, 130, 34, (s, e) => DoExport());
        btnExport.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        Controls.Add(btnExport);
        var btnClose = Theme.DialogButton(Loc.T("text.close"), ClientSize.Width - 116, y, 100, 34, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        Controls.Add(btnClose);
        AcceptButton = btnApply;
        CancelButton = btnClose;
    }

    private void DefineFields()
    {
        _fields.AddRange(new[]
        {
            new FieldDef { Prop = "Ming", LabelKey = "f.name", DbName = "Ming", Aliases = new[] { "谱名", "姓名", "Name", "名字" } },
            new FieldDef { Prop = "Xing", LabelKey = "f.surname", DbName = "Xing", Aliases = new[] { "姓氏", "姓", "Surname", "Xing" } },
            new FieldDef { Prop = "ZiHao", LabelKey = "f.zihao", DbName = "ZiHao", Aliases = new[] { "字号别称", "字号", "号", "Style name", "Alias", "ZiHao" } },
            new FieldDef { Prop = "ZiBei", LabelKey = "f.zibei", DbName = "ZiBei", Aliases = new[] { "字辈", "Gen. name", "ZiBei" } },
            new FieldDef { Prop = "PaiHang", LabelKey = "f.rank", DbName = "PaiHang", Aliases = new[] { "排行", "Rank", "行序" } },
            new FieldDef { Prop = "DaiShu", LabelKey = "f.generation", DbName = "DaiShu", Aliases = new[] { "世代", "代数", "Generation" } },
            new FieldDef { Prop = "UpGx", LabelKey = "f.relation", DbName = "UPGX", Aliases = new[] { "与上关系", "关系", "Relation" } },
            new FieldDef { Prop = "ShengRiA", LabelKey = "f.birth", DbName = "ShengRiA", Aliases = new[] { "生辰公历", "生辰", "生日", "Born", "Born solar", "Born (solar)" } },
            new FieldDef { Prop = "ShengRiB", LabelKey = "f.birthLunar", DbName = "ShengRiB", Aliases = new[] { "生辰农历", "生农历", "Born lunar", "Born (lunar)" } },
            new FieldDef { Prop = "JuDi", LabelKey = "f.residence", DbName = "JuDi", Aliases = new[] { "居住地", "居地", "Address", "Residence" } },
            new FieldDef { Prop = "MoTxt", LabelKey = "f.death", DbName = "MoTxt", Aliases = new[] { "卒殁标识", "卒殁", "Death note" } },
            new FieldDef { Prop = "MoRiA", LabelKey = "f.deathSolar", DbName = "MoRiA", Aliases = new[] { "卒殁公历", "殁公历", "Died", "Died solar", "Died (solar)" } },
            new FieldDef { Prop = "MoRiB", LabelKey = "f.deathLunar", DbName = "MoRiB", Aliases = new[] { "卒殁农历", "殁农历", "Died lunar", "Died (lunar)" } },
            new FieldDef { Prop = "ZangDi", LabelKey = "f.burial", DbName = "ZangDi", Aliases = new[] { "葬地", "Burial", "Burial place" } },
            new FieldDef { Prop = "ZhiYe", LabelKey = "f.job", DbName = "ZhiYe", Aliases = new[] { "职业", "Job", "Occupation" } },
            new FieldDef { Prop = "GrXX", LabelKey = "f.personal", DbName = "GrXX", Aliases = new[] { "个人信息", "Personal", "Personal info" } },
            new FieldDef { Prop = "XiaoZhu", LabelKey = "f.note", DbName = "XiaoZhu", Aliases = new[] { "小注", "批注", "Note" } },
            new FieldDef { Prop = "JianJie", LabelKey = "f.bio", DbName = "JianJie", Aliases = new[] { "简介", "备注", "Bio", "Biography" } },
            new FieldDef { Prop = "WeiWang", LabelKey = "f.points", DbName = "WeiWang", Aliases = new[] { "贡献积分", "家族积分", "Points" } },
        });
    }

    private string RelationWord(int upgx) => upgx == 0 ? Loc.T("rel.spouse") : (upgx == 2 ? Loc.T("rel.female") : Loc.T("rel.male"));

    private string BuildText(Person p)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# " + Loc.T("text.hint"));
        sb.AppendLine();
        foreach (var f in _fields)
        {
            string val;
            switch (f.Prop)
            {
                case "UpGx": val = RelationWord(p.UpGx); break;
                case "ShengRiA":
                case "MoRiA":
                    {
                        var d = f.Prop == "ShengRiA" ? p.ShengRiA : p.MoRiA;
                        var yr = ZupuStore.FormatDate(d);
                        var tm = ZupuStore.FormatTime(d);
                        val = (yr + (tm.Length > 0 ? " " + tm : "")).Trim();
                        break;
                    }
                case "WeiWang": val = p.WeiWang.ToString("0.##", CultureInfo.InvariantCulture); break;
                case "Ming": val = p.Ming ?? ""; break;
                case "Xing": val = p.Xing ?? ""; break;
                case "ZiHao": val = p.ZiHao ?? ""; break;
                case "ZiBei": val = p.ZiBei ?? ""; break;
                case "PaiHang": val = p.PaiHang.ToString(CultureInfo.InvariantCulture); break;
                case "DaiShu": val = p.DaiShu.ToString(CultureInfo.InvariantCulture); break;
                case "ShengRiB": val = p.ShengRiB ?? ""; break;
                case "JuDi": val = p.JuDi ?? ""; break;
                case "MoTxt": val = p.MoTxt ?? ""; break;
                case "MoRiB": val = p.MoRiB ?? ""; break;
                case "ZangDi": val = p.ZangDi ?? ""; break;
                case "ZhiYe": val = p.ZhiYe ?? ""; break;
                case "GrXX": val = p.GrXX ?? ""; break;
                case "XiaoZhu": val = p.XiaoZhu ?? ""; break;
                case "JianJie": val = p.JianJie ?? ""; break;
                default: val = ""; break;
            }
            sb.AppendLine(Loc.T(f.LabelKey) + ": " + val);
        }
        return sb.ToString();
    }

    private Dictionary<string, string> BuildKeyMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in _fields)
        {
            map[f.DbName] = f.Prop;
            map[f.Prop] = f.Prop;
            foreach (var a in f.Aliases) map[a] = f.Prop;
        }
        return map;
    }

    private Person ParseText(string text, out string error)
    {
        error = null;
        var map = BuildKeyMap();
        // 字段值可能多行（简介/个人信息/小注）：后续没有字段名的行视为上一字段的续行，保留换行。
        var dict = new Dictionary<string, (StringBuilder Text, int Line)>(StringComparer.OrdinalIgnoreCase);
        string current = null;
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].TrimEnd();
            var t = raw.Trim();
            if (t.Length == 0)
            {
                if (current != null) dict[current].Text.Append('\n');
                continue;
            }
            if (t.StartsWith("#", StringComparison.Ordinal) || t.StartsWith("(--", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal)) continue;
            int idx = t.IndexOfAny(new[] { ':', '：' });
            string key = idx > 0 ? t.Substring(0, idx).Trim() : "";
            string val = idx > 0 ? t.Substring(idx + 1).Trim() : "";
            if (idx > 0 && map.TryGetValue(key, out var prop))
            {
                if (dict.ContainsKey(prop))
                {
                    error = Loc.F("text.dup", key);
                    return null;
                }
                dict[prop] = (new StringBuilder(val), i + 1);
                current = prop;
            }
            else if (current != null)
            {
                // 续行（包括正文里自带冒号的内容）追加到当前字段。
                dict[current].Text.Append('\n').Append(raw);
            }
            else if (idx > 0)
            {
                error = Loc.F("text.unknown", i + 1, key);
                return null;
            }
        }
        if (dict.Count == 0)
        {
            error = Loc.T("text.noField");
            return null;
        }
        var p = _person.Clone();
        foreach (var kv in dict)
        {
            var prop = kv.Key;
            var val = kv.Value.Text.ToString();
            int lineNo = kv.Value.Line;
            string bad = null;
            switch (prop)
            {
                case "Ming": p.Ming = val; break;
                case "Xing": p.Xing = val; break;
                case "ZiHao": p.ZiHao = val; break;
                case "ZiBei": p.ZiBei = val; break;
                case "ShengRiB": p.ShengRiB = val; break;
                case "JuDi": p.JuDi = val; break;
                case "MoTxt": p.MoTxt = val; break;
                case "MoRiB": p.MoRiB = val; break;
                case "ZangDi": p.ZangDi = val; break;
                case "ZhiYe": p.ZhiYe = val; break;
                case "GrXX": p.GrXX = val; break;
                case "XiaoZhu": p.XiaoZhu = val; break;
                case "JianJie": p.JianJie = val; break;
                case "PaiHang":
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ph)) bad = val; else p.PaiHang = ph;
                    break;
                case "DaiShu":
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ds)) bad = val; else p.DaiShu = ds;
                    break;
                case "WeiWang":
                    if (!decimal.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal ww)) bad = val; else p.WeiWang = ww;
                    break;
                case "UpGx":
                    {
                        var v = val.Trim().ToLowerInvariant();
                        if (v == "0" || v == "配偶" || v == "配" || v == "spouse" || v == "wife" || v == "husband") p.UpGx = 0;
                        else if (v == "1" || v == "子" || v == "儿子" || v == "子|1" || v == "son" || v == "male") p.UpGx = 1;
                        else if (v == "2" || v == "女" || v == "女儿" || v == "女|2" || v == "daughter" || v == "female") p.UpGx = 2;
                        else bad = val;
                        break;
                    }
                case "ShengRiA":
                    {
                        var d = ParseDateValue(val, out bool ok);
                        if (!ok) bad = val; else p.ShengRiA = d;
                        break;
                    }
                case "MoRiA":
                    {
                        var d = ParseDateValue(val, out bool ok);
                        if (!ok) bad = val; else p.MoRiA = d;
                        break;
                    }
            }
            if (bad != null)
            {
                error = Loc.F("text.badValue", lineNo, prop);
                return null;
            }
        }
        if (string.IsNullOrWhiteSpace(p.Ming))
        {
            error = Loc.T("msg.nameRequired");
            return null;
        }
        return p;
    }

    private static double ParseDateValue(string val, out bool ok)
    {
        ok = true;
        var v = (val ?? "").Trim();
        if (v.Length == 0) return 0;
        var parts = v.Split(new[] { ' ', '\t', 'T' }, StringSplitOptions.RemoveEmptyEntries);
        string year = parts.Length > 0 ? parts[0] : "";
        string time = parts.Length > 1 ? parts[1] : "";
        return ZupuStore.CombineDate(year, time, out ok);
    }

    private void DoApply()
    {
        if (string.IsNullOrWhiteSpace(_txt.Text))
        {
            MessageBox.Show(this, Loc.T("text.empty"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var updated = ParseText(_txt.Text, out string error);
        if (updated == null)
        {
            MessageBox.Show(this, error ?? Loc.T("text.noField"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string ex = null;
        try { ex = _apply?.Invoke(updated); }
        catch (Exception e2) { ex = e2.Message; }
        if (ex != null)
            MessageBox.Show(this, ex, Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        else
        {
            // 以刚应用并保存的内容为新的基准，避免再次“应用”时用打开对话框时的旧对象覆盖。
            _person = updated;
            _txt.Text = BuildText(_person);
            MessageBox.Show(this, Loc.T("text.applied"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void DoExport()
    {
        using var dlg = new SaveFileDialog
        {
            Title = Loc.T("text.exportTitle"),
            Filter = Loc.T("text.filter"),
            FileName = (string.IsNullOrWhiteSpace(_person.Ming) ? "member" : _person.Ming) + ".txt",
            OverwritePrompt = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dlg.FileName, _txt.Text, new UTF8Encoding(false));
            MessageBox.Show(this, Loc.T("text.exported"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("text.writeFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void DoImport()
    {
        using var dlg = new OpenFileDialog
        {
            Title = Loc.T("text.importTitle"),
            Filter = Loc.T("text.filter"),
            CheckFileExists = true,
            Multiselect = false
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var text = ReadTextFile(dlg.FileName);
            _txt.Text = text;
            MessageBox.Show(this, Loc.T("text.imported"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("text.readFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string ReadTextFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            var s = new UTF8Encoding(false, true).GetString(bytes);
            return s.TrimStart('\uFEFF');
        }
        catch
        {
            try
            {
                var enc = Encoding.GetEncoding("GB18030");
                return enc.GetString(bytes);
            }
            catch
            {
                return Encoding.Default.GetString(bytes);
            }
        }
    }
}


