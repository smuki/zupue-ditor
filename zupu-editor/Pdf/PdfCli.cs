using System.Data;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace ZupuEditor.Pdf;

/// <summary>
/// 命令行模式（原 ZupuPdf 的功能）：当参数带 --json 时由 ZupuEditor.exe 直接导出 PDF，
/// 并可选生成 JSON 存档、CSV 明细、分表数据仓库与数据体检，不打开主窗口。
/// 例：ZupuEditor.exe --json zupu.json --out zupu.pdf --style classic --snapshot archive\zupu.json --csv archive\zupu.csv
/// </summary>
internal static class PdfCli
{
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int dwProcessId);

    public static bool IsCli(string[] args)
    {
        foreach (var a in args)
        {
            if (a == "--json" || (a != null && a.StartsWith("--json=", StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    private sealed class Opt
    {
        public string Out, Root, Zp = "1", Style = "classic";
        public string BodyFont = FontSelector.DefaultKey, NameFont = FontSelector.DefaultKey;
        public string Json, SnapshotFile, CsvFile, InitRepo;
        public int? Base;
        public int Branch = 1;
        public bool Help, NoNotes, Validate, Timestamp;
        public bool ZpExplicit;
        /// <summary>参数解析错误；非空时 Run 直接报错退出，不静默回退默认值。</summary>
        public string Error;

        public static Opt Parse(string[] args)
        {
            var o = new Opt();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i] ?? "";
                string key = arg, inline = null;
                int eq = arg.IndexOf('=');
                if (arg.StartsWith("--", StringComparison.Ordinal) && eq > 2)
                {
                    key = arg.Substring(0, eq);
                    inline = arg.Substring(eq + 1);
                }
                string Value(string name)
                {
                    if (inline != null)
                    {
                        if (inline.Length == 0) { o.Error = "参数 " + name + " 缺少值。"; return null; }
                        return inline;
                    }
                    if (i + 1 >= args.Length || string.IsNullOrEmpty(args[i + 1]) ||
                        args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        o.Error = "参数 " + name + " 缺少值。";
                        return null;
                    }
                    return args[++i];
                }
                bool Flag(string name)
                {
                    if (inline != null) { o.Error = "参数 " + name + " 不接受值。"; return false; }
                    return true;
                }
                int PositiveInt(string name)
                {
                    string v = Value(name);
                    if (v == null) return 0;
                    if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 1)
                    {
                        o.Error = "参数 " + name + " 必须是不小于 1 的整数：" + v;
                        return 0;
                    }
                    return n;
                }
                switch (key)
                {
                    case "--json": o.Json = Value(key); break;
                    case "--snapshot": o.SnapshotFile = Value(key); break;
                    case "--csv": o.CsvFile = Value(key); break;
                    case "--timestamp": if (Flag(key)) o.Timestamp = true; break;
                    case "--init-repo": o.InitRepo = Value(key); break;
                    case "--out": o.Out = Value(key); break;
                    case "--root": o.Root = Value(key); break;
                    case "--zp": { string v = Value(key); if (v != null) { o.Zp = v; o.ZpExplicit = true; } break; }
                    case "--base": { int n = PositiveInt(key); if (o.Error == null) o.Base = n; break; }
                    case "--branch": { int n = PositiveInt(key); if (o.Error == null) o.Branch = n; break; }
                    case "--style": { string v = Value(key); if (v != null) o.Style = v.ToLowerInvariant(); break; }
                    case "--body-font": { string v = Value(key); if (v != null) o.BodyFont = v.ToLowerInvariant(); break; }
                    case "--name-font": { string v = Value(key); if (v != null) o.NameFont = v.ToLowerInvariant(); break; }
                    case "--no-notes": if (Flag(key)) o.NoNotes = true; break;
                    case "--validate": if (Flag(key)) o.Validate = true; break;
                    case "-h": case "--help": if (Flag(key)) o.Help = true; break;
                    default:
                        o.Error = "未知参数：" + arg;
                        break;
                }
                if (o.Error != null) break;
            }
            return o;
        }
    }

    public static int Run(string[] args)
    {
        try
        {
            try { AttachConsole(-1); } catch { }
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }

            var opt = Opt.Parse(args);
            if (!string.IsNullOrEmpty(opt.Error))
            {
                Console.Error.WriteLine("出错：" + opt.Error);
                return 1;
            }
            if (opt.Help || string.IsNullOrEmpty(opt.Json))
            {
                Console.WriteLine(Usage);
                return opt.Help ? 0 : 1;
            }
            if (!File.Exists(opt.Json))
            {
                Console.Error.WriteLine("找不到 JSON 存档：" + opt.Json);
                return 1;
            }

            string jsonText = Snapshot.ReadJsonText(opt.Json);
            string outPath = opt.Out ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(opt.Json)) ?? ".", "zupu.pdf");

            var result = PdfExporter.Export(new PdfExporter.ExportOptions
            {
                JsonPath = opt.Json,
                OutPath = outPath,
                Style = opt.Style,
                BodyFont = opt.BodyFont,
                NameFont = opt.NameFont,
                Root = opt.Root,
                ZpId = opt.Zp ?? "1",
                ZpStrict = opt.ZpExplicit,
                Base = opt.Base,
                Branch = opt.Branch,
                NoNotes = opt.NoNotes,
            });

            DataTable zongpuTable = null, infoTable = null;
            bool needTables = !string.IsNullOrEmpty(opt.CsvFile) || !string.IsNullOrEmpty(opt.InitRepo) || opt.Validate;
            if (needTables) (zongpuTable, infoTable) = Snapshot.FromJson(jsonText);

            // 存档：原样写出刚才出版所用的 JSON 文本（与旧 ZupuPdf --snapshot 一致）
            if (!string.IsNullOrEmpty(opt.SnapshotFile))
            {
                string snapPath = ResolveName(opt.SnapshotFile, opt.Timestamp);
                string dir = Path.GetDirectoryName(Path.GetFullPath(snapPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(snapPath, jsonText.Replace("\r\n", "\n"), new UTF8Encoding(false));
                Console.WriteLine("已生成存档：" + Path.GetFullPath(snapPath));
            }
            if (!string.IsNullOrEmpty(opt.CsvFile))
            {
                string csvPath = ResolveName(opt.CsvFile, opt.Timestamp);
                string dir = Path.GetDirectoryName(Path.GetFullPath(csvPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                Snapshot.WriteCsv(csvPath, zongpuTable);
                Console.WriteLine("已生成明细：" + Path.GetFullPath(csvPath));
            }

            int bad = 0;
            if (opt.Validate)
            {
                var problems = Repo.Validate(zongpuTable);
                if (problems.Count == 0) Console.WriteLine("数据体检：未发现异常。");
                else
                {
                    Console.WriteLine($"数据体检：发现 {problems.Count} 处问题：");
                    foreach (var p in problems) Console.WriteLine("  · " + p);
                    bad = problems.Count;
                }
            }
            if (!string.IsNullOrEmpty(opt.InitRepo))
            {
                Repo.Write(opt.InitRepo, zongpuTable, infoTable, opt.Json);
                Console.WriteLine("已生成数据仓库：" + Path.GetFullPath(opt.InitRepo));
            }

            FileInfo fi = new(outPath);
            Console.WriteLine($"已生成：{outPath}（{fi.Length / 1024} KB，字体：{result.FontLabel}）");
            Console.WriteLine($"  共 {result.People} 人 / {result.Generations} 代 / {result.Pages} 页");
            Console.WriteLine($"  标题：{result.Title}");
            return bad > 0 ? 2 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("出错：" + ex.Message);
            return 1;
        }
    }

    /// <summary>展开存档文件名：{date} 换成今天；--timestamp 时在扩展名前插入到秒的时间戳。</summary>
    private static string ResolveName(string template, bool timestamp)
    {
        var now = DateTime.Now;
        // 同时给了 {date} 与 --timestamp 时只保留带时间的那一个日期，避免出现 20261227_20261227 之类的双日期。
        if (timestamp && template.Contains("{date}"))
            return template.Replace("{date}", now.ToString("yyyyMMdd_HHmmss"));
        string name = template.Replace("{date}", now.ToString("yyyyMMdd"));
        if (!timestamp) return name;
        string dir = Path.GetDirectoryName(name) ?? "";
        string stem = Path.GetFileNameWithoutExtension(name);
        string ext = Path.GetExtension(name);
        return Path.Combine(dir, $"{stem}_{now:yyyyMMdd_HHmmss}{ext}");
    }

    public const string Usage = @"
族谱世系表 PDF 导出（ZupuEditor 命令行模式）
  用法：
    ZupuEditor.exe --json <族谱.json> [--out <输出.pdf>]
                   [--root <名字|ID>] [--base <起始世代>] [--branch <支序号>] [--zp <ZpID>]
                   [--style <classic|modern|traditional|oushi|su|pagoda|biography>]
                   [--body-font <default|simsun|simkai|simhei|msyh|simfang>]
                   [--name-font <default|simsun|simkai|simhei|msyh|simfang>]
                   [--no-notes] [--snapshot <存档.json>] [--csv <明细.csv>]
                   [--init-repo <目录>] [--validate] [--timestamp]

  --json <路径>     族谱 JSON 文件（必填，指定后进入命令行模式，不打开窗口）
  --out <路径>      输出 PDF，默认 <JSON同目录>\zupu.pdf
  --style <样式>    classic=原版表格（默认）、modern=现代阅读版、traditional=传统竖排谱、
                    oushi=欧式五世一表、su=苏式垂珠图、pagoda=宝塔式支系总图、biography=牒记式人物小传
  --body-font/--name-font   正文字体/姓名·简介字体：default（内置子集）、simsun、simkai、simhei、msyh、simfang
  --snapshot <文件> 另存 JSON 存档（{date} 可替换为日期；--timestamp 在扩展名前加时间戳）
  --csv <文件>      另存 CSV 明细表（同样支持 {date}/--timestamp）
  --init-repo <目录> 生成分表数据仓库（供 git 管理）
  --validate        数据体检；发现问题时退出码为 2
  --root/--base/--branch/--zp/--no-notes   导出起点、起始世代、支序号（仅用于标题标注）、谱书信息、是否省略简介
";
}
