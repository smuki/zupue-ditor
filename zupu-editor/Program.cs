using System.Drawing;
using System.Text;
using System.Windows.Forms;
using ZupuEditor.Data;
using ZupuEditor.Pdf;

namespace ZupuEditor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }

        // 命令行模式：参数带 --json 时直接导出 PDF（可选存档/CSV/数据仓库/体检），不打开窗口。
        if (PdfCli.IsCli(args))
        {
            Environment.ExitCode = PdfCli.Run(args);
            return;
        }

        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetDefaultFont(Theme.Ui(9.5f));
        }
        catch { }

        // 从网络/压缩包下载的文件会带 Zone.Identifier，导致 Windows 每次启动都弹出“安全警告”。
        // 启动时把程序目录及随包运行时的该标记清掉（第一次启动后即不再提示）。
        UnblockPackage();

        App.Settings = AppSettings.Load();

        string dbArg = null;
        bool settingsArg = false, helpArg = false;
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i] ?? "";
            if (a.Equals("--settings", StringComparison.OrdinalIgnoreCase)) settingsArg = true;
            else if (a.Equals("--help", StringComparison.OrdinalIgnoreCase)) helpArg = true;
            else if (a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase)) { /* 兼容旧参数，忽略 */ }
            else if (a.Equals("--lang", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) i++;
            else if (a.StartsWith("--db=", StringComparison.OrdinalIgnoreCase)) dbArg = a.Substring(5);
            else if (a.Equals("--db", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) dbArg = args[++i];
            else if (!a.StartsWith("--", StringComparison.Ordinal) && dbArg == null) dbArg = a;
        }
        if (settingsArg)
        {
            using var sf = new SettingsForm(App.Settings.FontSize, App.Settings.LineSpacing,
                App.Settings.PdfBodyFont, App.Settings.PdfNameFont);
            if (sf.ShowDialog() == DialogResult.OK)
            {
                App.Settings.FontSize = sf.FontSize;
                App.Settings.LineSpacing = sf.LineSpacing;
                App.Settings.PdfBodyFont = sf.PdfBodyFont;
                App.Settings.PdfNameFont = sf.PdfNameFont;
                App.Settings.Save();
            }
            return;
        }
        if (helpArg)
        {
            using var hf = new HelpForm();
            hf.ShowDialog();
            return;
        }

        string initialDb = dbArg ?? ResolveInitialDb();
        if (dbArg == null)
        {
            // 先确定默认文件位置，再检查可写性；否则“无既有数据 + 程序目录只读/临时目录”时，
            // 这里拿到空串直接返回，后面才补程序目录路径，就会在只读位置新建失败。
            if (string.IsNullOrWhiteSpace(initialDb))
                initialDb = Path.Combine(AppContext.BaseDirectory, "zupu.json");
            initialDb = EnsureWritableDataPath(initialDb);
        }

        Application.ThreadException += (s, e) =>
        {
            MessageBox.Show(e.Exception?.Message ?? "Error", Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            try { MessageBox.Show(e.ExceptionObject?.ToString() ?? "Error", Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
        };

        try
        {
            // 直接进入主界面：自动打开上次/默认的族谱 JSON；若不存在则新建一个空白族谱。
            if (string.IsNullOrWhiteSpace(initialDb))
                initialDb = Path.Combine(AppContext.BaseDirectory, "zupu.json");
            initialDb = Path.GetFullPath(initialDb);
            if (!File.Exists(initialDb))
            {
                using var created = ZupuRepository.CreateNew(initialDb);
            }
            var repo = OpenInitialRepository(initialDb);
            using var store = new ZupuStore(repo);
            store.Reload();
            if (!string.IsNullOrEmpty(store.LockWarning))
            {
                MessageBox.Show(store.LockWarning, "族谱已打开", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return; // 同一族谱只允许一个编辑窗口
            }
            App.Settings.RememberFile(initialDb);
            App.Settings.Save();
            Application.Run(new MainForm(store));
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// 打开启动数据文件；若 JSON 已损坏/无法解析，且存在 .bak，则询问是否用上次备份恢复
    /// （损坏文件保留为 &lt;原名&gt;.corrupt-yyyyMMdd_HHmmss）。
    /// </summary>
    private static ZupuRepository OpenInitialRepository(string path)
    {
        try
        {
            return new ZupuRepository(path);
        }
        catch (Exception ex)
        {
            string bak = path + ".bak";
            if (!File.Exists(bak)) throw;
            var answer = MessageBox.Show(
                "打开族谱文件失败：\n" + path + "\n\n" + ex.Message +
                "\n\n是否用上一次的备份恢复？\n" + bak +
                "\n\n（损坏的当前文件会保留为 .corrupt-时间 文件）",
                "族谱文件无法读取", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1);
            if (answer != DialogResult.Yes) throw;
            string corrupt = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            try
            {
                File.Copy(path, corrupt, true);
                File.Copy(bak, path, true);
                var repo = new ZupuRepository(path);
                MessageBox.Show(
                    "已从备份恢复族谱数据；损坏的原文件保留为：\n" + corrupt,
                    "恢复成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return repo;
            }
            catch (Exception ex2)
            {
                throw new ZupuDataException("从备份恢复失败：" + ex2.Message, ex2);
            }
        }
    }

    /// <summary>清除程序目录下所有文件的 Zone.Identifier（Mark of the Web）。</summary>
    private static void UnblockPackage()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    string ads = f + ":Zone.Identifier";
                    if (File.Exists(ads)) File.Delete(ads);
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// 若默认数据文件在临时目录（例如直接从压缩包运行）或所在目录不可写，
    /// 自动改用 %LOCALAPPDATA%\ZupuEditor\&lt;文件名&gt;，避免“保存不了/保存后丢失”。
    /// </summary>
    private static string EnsureWritableDataPath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(dir)) return full;
            string tempRoot = Path.GetTempPath().TrimEnd('\\', '/');
            bool inTemp = dir.StartsWith(tempRoot + "\\", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(dir, tempRoot, StringComparison.OrdinalIgnoreCase);
            bool writable = true;
            try
            {
                string probe = Path.Combine(dir, ".zupu_write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "x");
                File.Delete(probe);
            }
            catch { writable = false; }
            if (!inTemp && writable) return full;

            string localDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZupuEditor");
            Directory.CreateDirectory(localDir);
            string localFile = Path.Combine(localDir, Path.GetFileName(full));
            if (!File.Exists(localFile) && File.Exists(full))
                File.Copy(full, localFile);
            if (File.Exists(localFile)) return localFile;
            return full;
        }
        catch { return path; }
    }

    /// <summary>
    /// 默认族谱文件（JSON）：上次使用的 → 程序目录 zupu.json → 当前目录 zupu.json
    /// → 各级上级目录的 zupu.json / Bin\zupu.json / dist\ZupuEditor\zupu.json / zupu-data\zupu.json
    /// → 上次使用过的任意现有 .json → 空（由用户选择或新建）。
    /// </summary>
    private static string ResolveInitialDb()
    {
        try
        {
            // 优先沿用上次的族谱 JSON；旧版本留下的 .mdb 路径不再使用（除非下面找不到任何 zupu.json）。
            var last = App.Settings.LastDbPath;
            if (!string.IsNullOrWhiteSpace(last) && File.Exists(last) &&
                last.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return last;
        }
        catch { }
        var candidates = new List<string>();
        try { candidates.Add(Path.Combine(AppContext.BaseDirectory, "zupu.json")); } catch { }
        try { candidates.Add(Path.Combine(Environment.CurrentDirectory, "zupu.json")); } catch { }

        // 程序目录及其上级目录
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            // 最多向上 8 级（足以覆盖 bin\Release\net11.0-windows\win-x86\native → software）；
            // 原先 10 级会一直找到盘根，可能误开 D:\zupu.json 之类与本软件无关的文件。
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "zupu.json"));
                candidates.Add(Path.Combine(dir.FullName, "Bin", "zupu.json"));
                candidates.Add(Path.Combine(dir.FullName, "dist", "ZupuEditor", "zupu.json"));
                candidates.Add(Path.Combine(dir.FullName, "zupu-data", "zupu.json"));
            }
        }
        catch { }
        // 开发/发布目录（从 bin\Release\net11.0-windows 等向上 4~5 级）
        try
        {
            var exeDir = AppContext.BaseDirectory;
            foreach (var rel in new[]
            {
                Path.Combine("..", "..", "..", "..", "zupu.json"),
                Path.Combine("..", "..", "..", "..", "dist", "ZupuEditor", "zupu.json"),
                Path.Combine("..", "..", "..", "..", "..", "zupu.json"),
                Path.Combine("..", "..", "..", "..", "..", "dist", "ZupuEditor", "zupu.json")
            })
            {
                try { candidates.Add(Path.GetFullPath(Path.Combine(exeDir, rel))); } catch { }
            }
        }
        catch { }
        foreach (var c in candidates)
        {
            try { if (File.Exists(c)) return c; } catch { }
        }
        // 兜底：旧版本保存的任意路径（若仍存在）
        try
        {
            var last = App.Settings.LastDbPath;
            if (!string.IsNullOrWhiteSpace(last) && File.Exists(last) &&
                last.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return last;
        }
        catch { }
        return "";
    }
}
