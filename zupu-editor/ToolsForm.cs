using System.Globalization;
using System.Text;
using System.Windows.Forms;
using ZupuEditor.Data;
using ZupuEditor.Pdf;

namespace ZupuEditor;

/// <summary>工具动作：备份数据文件、导出名册 CSV、重排序号、清空族员、数据统计、导出 PDF。由主菜单直接调用，不显示工具窗口。</summary>
public sealed class ToolsForm : Form
{
    public sealed record StyleChoice(string Key, string Name, string Description);
    public static readonly StyleChoice[] Choices =
    {
        new("classic", "原版表格", "保留软件经典五列表格，适合存档和核对"),
        new("traditional", "传统竖排谱", "从右向左竖排，按人物分栏，接近旧式谱牒"),
        new("oushi", "欧式五世一表", "世代横向分格，同代由右向左，五世分页"),
        new("su", "苏式垂珠图", "世代竖向展开，用连线表示父子血脉"),
        new("pagoda", "宝塔式支系总图", "一页总览各世人物和支系，适合卷首"),
        new("biography", "牒记式人物小传", "以人物为单位记录生平、子女和行引"),
        new("modern", "现代阅读版", "大姓名、宽松行距，适合家族纪念册")
    };

    private readonly ZupuStore _store;
    private readonly Action _onDataChanged;

    public ToolsForm(ZupuStore store, Action onDataChanged)
    {
        _store = store;
        _onDataChanged = onDataChanged;
    }

    // =====================================================================================
    // 导出世系表 PDF（内置渲染：直接从当前 JSON 生成，不再依赖 ZupuPdf.exe）
    // =====================================================================================

    public void ExportPdf(string style = null)
    {
        if (string.IsNullOrEmpty(style)) style = "classic";
        string src = _store.DatabasePath;
        if (string.IsNullOrEmpty(src) || !File.Exists(src))
        {
            MessageBox.Show(this, Loc.T("msg.pdfNeedData"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string stem = "zupu";
        try
        {
            var fn = Path.GetFileNameWithoutExtension(src);
            if (!string.IsNullOrWhiteSpace(fn)) stem = fn;
        }
        catch { }
        string styleName = Choices.FirstOrDefault(c => c.Key == style)?.Name ?? "原版表格";
        using var dlg = new SaveFileDialog
        {
            Title = Loc.T("msg.pdfTitle") + " - " + styleName,
            Filter = Loc.T("msg.pdfFilter"),
            FileName = stem + "_" + styleName + ".pdf",
            DefaultExt = "pdf",
            AddExtension = true,
            OverwritePrompt = true
        };
        try
        {
            var dir = Path.GetDirectoryName(src);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                dlg.InitialDirectory = CanWriteDirectory(dir) ? dir : FindFallbackDir();
        }
        catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string outPdf = dlg.FileName;
        var oldCursor = Cursor;
        Cursor = Cursors.WaitCursor;
        try
        {
            Application.DoEvents();
            string error = ExportToFile(src, outPdf, style,
                PdfFontOptions.Normalize(App.Settings.PdfBodyFont),
                PdfFontOptions.Normalize(App.Settings.PdfNameFont), out string actualPath,
                fb => MessageBox.Show(this,
                    Loc.F("msg.pdfFallbackOverwrite", fb), Loc.T("notice"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes);
            if (string.IsNullOrEmpty(error))
            {
                if (actualPath == null) return; // 回退位置同名文件，用户选了“不覆盖”
                string msg = Loc.F("msg.pdfDone", actualPath);
                if (!string.Equals(actualPath, outPdf, StringComparison.OrdinalIgnoreCase))
                    msg += "\n\n" + Loc.F("msg.pdfFallback", outPdf);
                MessageBox.Show(this, msg, Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
                MessageBox.Show(this, Loc.F("msg.pdfFail", error), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.pdfFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = oldCursor;
        }
    }

    /// <summary>
    /// 导出 PDF。先在进程内直接写；若目标位置对当前进程不可写（例如编辑器在受限工作区内
    /// 调试，写不到工作区外的 data/ 或用户目录），改存到编辑器所在的 software 目录（或程序目录）。
    /// 返回 null 表示成功，actualPath 为最终文件；否则返回错误文本。
    /// </summary>
    internal static string ExportToFile(string jsonPath, string outPdf, string style, string bodyFont, string nameFont, out string actualPath,
        Func<string, bool> confirmFallbackOverwrite = null)
    {
        actualPath = outPdf;
        try
        {
            PdfExporter.Export(jsonPath, outPdf, style, bodyFont, nameFont);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            try
            {
                string fbDir = FindFallbackDir();
                if (!CanWriteDirectory(fbDir)) return ex.Message;
                string fb = Path.Combine(fbDir, Path.GetFileName(outPdf));
                if (string.Equals(Path.GetFullPath(fb), Path.GetFullPath(outPdf), StringComparison.OrdinalIgnoreCase)) return ex.Message;
                if (File.Exists(fb) && confirmFallbackOverwrite != null && !confirmFallbackOverwrite(fb))
                {
                    actualPath = null; // 明确区分“用户取消覆盖”与“导出失败”
                    return null;
                }
                PdfExporter.Export(jsonPath, fb, style, bodyFont, nameFont);
                actualPath = fb;
                return null;
            }
            catch (Exception ex2)
            {
                return ex.Message + "\n（改存 " + FindFallbackDir() + " 也失败：" + ex2.Message + "）";
            }
        }
    }

    /// <summary>编辑器旁的可写回退目录：优先 ZupuEditor 的上一级（即 software 或解压目录），否则程序目录。</summary>
    private static string FindFallbackDir()
    {
        try
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null)
            {
                if (string.Equals(d.Name, "ZupuEditor", StringComparison.OrdinalIgnoreCase) && d.Parent != null)
                    return d.Parent.FullName;
                d = d.Parent;
            }
        }
        catch { }
        return AppContext.BaseDirectory;
    }

    /// <summary>试写并删除一个探针文件，判断目录当前进程是否可写。</summary>
    private static bool CanWriteDirectory(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            string probe = Path.Combine(dir, ".zupu_pdf_write_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    public void Backup()
    {
        string src = _store.DatabasePath;
        // 备份文件名沿用当前族谱文件名：<name>_backup_<时间>.json
        string stem = "zupu";
        string ext = ".json";
        try
        {
            var fn = Path.GetFileName(src);
            if (!string.IsNullOrEmpty(fn))
            {
                stem = Path.GetFileNameWithoutExtension(fn);
                var e = Path.GetExtension(fn);
                if (!string.IsNullOrEmpty(e)) ext = e;
            }
        }
        catch { }
        using var dlg = new SaveFileDialog
        {
            Title = Loc.T("msg.backupTitle"),
            Filter = Loc.T("msg.backupFilter"),
            FileName = stem + "_backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ext,
            DefaultExt = ext.TrimStart('.'),
            AddExtension = true,
            OverwritePrompt = true
        };
        try
        {
            var dir = Path.GetDirectoryName(src);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        }
        catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (string.Equals(Path.GetFullPath(dlg.FileName), Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, Loc.T("msg.backupSameFile"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            File.Copy(src, dlg.FileName, true);
            MessageBox.Show(this, Loc.F("msg.backupDone", dlg.FileName), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.backupFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public void ExportCsv()
    {
        using var dlg = new SaveFileDialog
        {
            Title = Loc.T("msg.csvTitle"),
            Filter = Loc.T("msg.csvFilter"),
            FileName = "zupu_roster_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv",
            OverwritePrompt = true
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", new[]
            {
                Loc.T("f.id"), Loc.T("f.name"), Loc.T("f.surname"), Loc.T("f.zihao"), Loc.T("f.generation"), Loc.T("f.zibei"),
                Loc.T("f.rank"), Loc.T("f.relation"), Loc.T("f.birth"), Loc.T("f.birthLunar"), Loc.T("f.residence"),
                Loc.T("f.death"), Loc.T("f.deathSolar"), Loc.T("f.deathLunar"), Loc.T("f.burial"), Loc.T("f.job"),
                Loc.T("f.personal"), Loc.T("f.note"), Loc.T("f.bio"), Loc.T("f.points"), Loc.T("f.meid")
            }.Select(CsvEscape)));
            foreach (var p in _store.People.OrderBy(p => p.Id))
            {
                var rel = p.IsSpouse ? Loc.T("rel.spouse") : (p.UpGx == 2 ? Loc.T("rel.female") : Loc.T("rel.male"));
                sb.AppendLine(string.Join(",", new[]
                {
                    p.Id.ToString(CultureInfo.InvariantCulture), p.Ming ?? "", p.Xing ?? "", p.ZiHao ?? "", p.DaiShu.ToString(CultureInfo.InvariantCulture),
                    p.ZiBei ?? "", p.PaiHang.ToString(CultureInfo.InvariantCulture), rel,
                    CsvDateTime(p.ShengRiA), p.ShengRiB ?? "", p.JuDi ?? "", p.MoTxt ?? "",
                    CsvDateTime(p.MoRiA), p.MoRiB ?? "", p.ZangDi ?? "", p.ZhiYe ?? "",
                    p.GrXX ?? "", p.XiaoZhu ?? "", p.JianJie ?? "", p.WeiWang.ToString("0.##", CultureInfo.InvariantCulture), p.Meid ?? ""
                }.Select(CsvEscape)));
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            MessageBox.Show(this, Loc.F("msg.csvDone", dlg.FileName), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.csvFail", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>名册里的公历日期：有“时分”时一并导出（原 CSV 只导出年份）。</summary>
    private static string CsvDateTime(double value)
    {
        string d = ZupuStore.FormatDate(value);
        string t = ZupuStore.FormatTime(value);
        return t.Length > 0 ? d + " " + t : d;
    }

    private static string CsvEscape(string s)
    {
        s ??= "";
        // 防止 Excel 把以 = + - @ 开头的姓名/备注当成公式执行。
        if (s.Length > 0 && "=+-@\t\r".IndexOf(s[0]) >= 0) s = "'" + s;
        if (s.Contains('"') || s.Contains(',') || s.Contains('\n') || s.Contains('\r'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    public void Renumber()
    {
        if (MessageBox.Show(this, Loc.T("msg.renumberConfirm"), Loc.T("confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            int n = _store.Repo.RenumberIds();
            _store.Reload();
            _onDataChanged?.Invoke();
            MessageBox.Show(this, Loc.F("msg.renumberDone", n), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.saveFailed", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public void ClearAll()
    {
        if (!InputForm.AskOK(this, Loc.T("tools.clear"), Loc.T("msg.clearConfirm"))) return;
        try
        {
            int n = _store.Repo.ClearPeople();
            _store.Reload();
            _onDataChanged?.Invoke();
            MessageBox.Show(this, Loc.F("msg.clearDone", n), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.F("msg.saveFailed", ex.Message), Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public void ShowStats()
    {
        var info = _store.Info;
        var roots = _store.Roots().Count();
        int maxGen = _store.People.Count == 0 ? 0 : _store.People.Max(p => p.DaiShu);
        MessageBox.Show(this,
            Loc.F("tools.statsText", _store.People.Count, roots, maxGen, info?.ZpMc ?? "", info?.Txt2 ?? "", _store.DatabasePath),
            Loc.T("tools.statsTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
