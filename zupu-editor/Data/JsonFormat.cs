using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;

namespace ZupuEditor.Data
{
    /// <summary>
    /// 族谱 JSON（zupu.json，与 archive/zupu_*.json 同格式）的格式常量、字段中英文映射、字段元数据模板、日期转换。
    /// 格式：根对象 = <c>meta</c> + <c>表</c>；<c>表.&lt;表名&gt;</c> = <c>说明</c> + <c>字段</c>（中文键 → {库字段,类型,…}）+ <c>行</c>。
    /// 写出规则与 JSON 快照格式完全一致：空值（NULL／空串／数值 0）省略；「与上关系」「序号」的 0 照常写出；
    /// 只有 CJtime／EDtime 两个真日期字段写 ISO 8601 字符串（其余“年/月”字段是普通文本/数字）。
    /// </summary>
    internal static class JsonFormat
    {
        public const string Format = "zupu-clan-snapshot";
        public const int SchemaVersion = 2;
        public const string RootTables = "表";
        public const string KeyRows = "行";
        public const string KeyFields = "字段";
        public const string KeyDesc = "说明";
        public const string KeyDbField = "库字段";
        public const string KeyType = "类型";
        public const string KeyNullText = "空值";
        public const string KeyNote = "备注";
        public const string MetaFormat = "format";
        public const string MetaSchema = "schemaVersion";
        public const string MetaTime = "导出时间";
        public const string MetaEncoding = "encoding";
        public const string MetaDesc = "说明";
        public const string MetaTool = "工具";
        public const string MetaCounts = "行数";
        public const string CountPeople = "族员";
        public const string CountInfo = "谱书信息";
        public const string EncodingName = "UTF-8 without BOM";
        public const string DefaultDataDesc = "丝连族谱数据文件。数据键名为中文；各表「字段」段给出中文名与原库字段名、类型的对应关系。";
        public const string NullOmittedText = "省略不写（NULL／空串／零值）";

        public static readonly string[] DateFields = { "CJtime", "EDtime" };
    }

    /// <summary>一个字段：中文键 ↔ 数据库列名 + 类型（文本／整数／短整数／双精度小数／定点小数／日期时间）。</summary>
    internal sealed class JsonField
    {
        public string Cn;
        public string Db;
        public string Type;
        public string Note;
        /// <summary>0 有独立语义，照常写出（与上关系=0 配偶；序号=0）。</summary>
        public bool KeepZero;

        public bool IsDate => Type == "日期时间";
    }

    /// <summary>一张表的字段定义（顺序即写出顺序，与快照的「字段」段一致）。</summary>
    internal sealed class JsonTableDef
    {
        public string Name;
        public string Description;
        public JsonField[] Fields;
        private Dictionary<string, JsonField> _byDb;

        public JsonTableDef(string name, string description, JsonField[] fields)
        {
            Name = name;
            Description = description;
            Fields = fields;
            _byDb = new Dictionary<string, JsonField>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in fields) _byDb[f.Db] = f;
        }

        public JsonField ByDb(string db) => db != null && _byDb.TryGetValue(db, out var f) ? f : null;
    }

    /// <summary>四张表的内置字段映射（tb_zongpu 40 列 / tb_zongpu_info 14 列 / tb_yh 15 列 / tb_CaoZuoRj 7 列）。</summary>
    internal static class JsonTables
    {
        public const string TbPeople = "tb_zongpu";
        public const string TbInfo = "tb_zongpu_info";
        public const string TbUsers = "tb_yh";
        public const string TbLogs = "tb_CaoZuoRj";

        public static readonly JsonTableDef People = new JsonTableDef(TbPeople, "族员主表：每人一条", new[]
        {
            F("唯一标识", "MEID", "文本", "族员唯一标识（UUID）"),
            F("父标识", "UPID", "文本", "父的 MEID；无父为空"),
            F("序号", "ID", "整数", null, keepZero: true),
            F("姓名", "Ming", "文本"),
            F("字号", "ZiHao", "文本", "字号；@@ 开头为系统标记，不显示"),
            F("世代", "DaiShu", "整数"),
            F("字辈", "ZiBei", "文本"),
            F("行序", "PaiHang", "整数"),
            F("与上关系", "UPGX", "整数", "配偶 / 子 / 女（中文；旧文件 0 配偶、1 子、2 女 兼容读入）", keepZero: true),
            F("母标识", "MUID", "文本", "母的 MEID；未指定为空"),
            F("生辰公历", "ShengRiA", "双精度小数", "生辰（公历数字）"),
            F("生辰农历", "ShengRiB", "文本", "生辰（农历文本）"),
            F("居地", "JuDi", "文本"),
            F("卒殁标识", "MoTxt", "文本", "卒殁语；~ 开头为标记"),
            F("殁公历", "MoRiA", "双精度小数", "殁年（公历数字）"),
            F("殁农历", "MoRiB", "文本", "殁年（农历文本）"),
            F("葬地", "ZangDi", "文本", "葬地；~ 开头为完整标记句，PDF 去掉 ~ 且不加“葬”前缀"),
            F("职业", "ZhiYe", "文本"),
            F("个人信息", "GrXX", "文本"),
            F("备注", "JianJie", "文本"),
            F("学源", "XueYuan", "整数"),
            F("贡献积分", "WeiWang", "定点小数", "贡献积分总额，明细在 tb_zongpu_ww 表"),
            F("权限", "Qx", "整数"),
            F("密码", "Pwd", "文本"),
            F("树标记", "TreeBn", "短整数"),
            F("标记", "BiaoJi", "文本"),
            F("姓", "Xing", "文本"),
            F("小注", "XiaoZhu", "文本"),
            F("通用标识", "UNID", "文本"),
            F("编辑信息", "EDinfo", "文本"),
            F("创建时间", "CJtime", "日期时间", "创建时间（原库为 YYYYMMDD.HHMMSS 数值，本存档转 ISO 8601）"),
            F("更新时间", "EDtime", "日期时间", "更新时间（原库为 YYYYMMDD.HHMMSS 数值，本存档转 ISO 8601）"),
            F("标记前", "BiaoQian", "文本"),
            F("树标记2", "TreeBn2", "整数"),
            F("辅助标记", "zz", "短整数"),
            F("备注1", "Txt1", "文本"),
            F("备注2", "Txt2", "文本"),
            F("备注3", "Txt3", "文本"),
            F("数值1", "Num1", "整数"),
            F("数值2", "Num2", "双精度小数"),
        });

        public static readonly JsonTableDef Info = new JsonTableDef(TbInfo, "谱书信息：姓氏、谱名、地名、堂号等", new[]
        {
            F("谱书标识", "ZpID", "文本"),
            F("姓", "Xing", "文本"),
            F("谱名", "zpMc", "文本"),
            F("版本", "BangBen", "文本"),
            F("创建日期", "CjRq", "文本"),
            F("修改日期", "XgRq", "文本"),
            F("主编人", "CjR", "文本"),
            F("用户标识", "YhID", "整数"),
            F("字辈排行", "ZiBeiPaiHang", "文本"),
            F("族谱简介", "ZpJianJie", "文本"),
            F("序号", "ID", "整数", null, keepZero: true),
            F("地名", "txt1", "文本"),
            F("堂号", "txt2", "文本"),
            F("堂号2", "txt3", "文本"),
        });

        // 可选表：归档快照里没有；若历史 JSON 中出现，则按同样的中文格式读写并原样保留。
        public static readonly JsonTableDef Users = new JsonTableDef(TbUsers, "用户账号：登录名与权限", new[]
        {
            F("用户标识", "YhID", "整数"),
            F("用户名", "YhMC", "文本"),
            F("密码", "PWD", "文本", "密码的 MD5 十六进制串"),
            F("可新增", "IsAdd", "整数", "Access 布尔：-1 真 / 0 假"),
            F("可修改", "IsEdit", "整数", "Access 布尔：-1 真 / 0 假"),
            F("可删除", "IsDel", "整数", "Access 布尔：-1 真 / 0 假"),
            F("可查看", "IsLook", "整数", "Access 布尔：-1 真 / 0 假"),
            F("其它权限", "IsOther", "文本"),
            F("管理员", "IsAdmin", "整数", "1 = 管理员"),
            F("谱书标识", "ZpUid", "文本"),
            F("数值1", "shuzi01", "整数"),
            F("数值2", "shuzi02", "整数"),
            F("文本1", "txt01", "文本"),
            F("文本2", "txt02", "文本"),
            F("组标识", "zuID", "整数"),
        });

        public static readonly JsonTableDef Logs = new JsonTableDef(TbLogs, "操作日志", new[]
        {
            F("序号", "ID", "整数", null, keepZero: true),
            F("成员标识", "Meid", "文本"),
            F("描述", "miaosu", "文本"),
            F("日期", "rq", "整数", "yyyyMMdd 整数"),
            F("类型", "czlx", "整数", "1 新增、2 修改、3 删除、4 迁移、5 重建世代、6 清空、7 谱书信息、8 用户、9 其它"),
            F("用户标识", "yhid", "整数"),
            F("IP地址", "IpDZ", "文本"),
        });

        private static JsonField F(string cn, string db, string type, string note = null, bool keepZero = false)
            => new JsonField { Cn = cn, Db = db, Type = type, Note = note, KeepZero = keepZero };

        /// <summary>生成「字段」段里一项的元数据（与 archive 快照的写法一致）。</summary>
        public static JsonObject FieldMeta(JsonField f)
        {
            var o = new JsonObject();
            o[JsonFormat.KeyDbField] = f.Db;
            o[JsonFormat.KeyType] = f.Type;
            if (f.IsDate)
            {
                o["表示"] = "ISO 8601 字符串";
                o["库中类型"] = "双精度小数";
            }
            o[JsonFormat.KeyNullText] = JsonFormat.NullOmittedText;
            if (!string.IsNullOrEmpty(f.Note)) o[JsonFormat.KeyNote] = f.Note;
            return o;
        }
    }

    /// <summary>软件日期格式（yyyymmdd.hhmmss 的 double）↔ ISO 8601 字符串。与 Pdf/ClanDate.cs 完全一致。</summary>
    internal static class JsonDate
    {
        private const string SoftwareFormat = "yyyyMMdd.HHmmss";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>软件格式 → ISO 8601；0 或非法返回 null（写出时省略）。</summary>
        public static string SoftwareToIso(double v)
        {
            if (v <= 0) return null;
            double dayPart = Math.Floor(v);
            double frac = v - dayPart;
            long hms = (long)Math.Round(frac * 1_000_000d, MidpointRounding.AwayFromZero);
            if (hms < 0 || hms >= 86_400_000L) return null;
            string ymd = ((long)dayPart).ToString("00000000", Inv);
            if (ymd.Length != 8) return null;
            string hh = (hms / 10000).ToString("00", Inv);
            string mm = ((hms / 100) % 100).ToString("00", Inv);
            string ss = (hms % 100).ToString("00", Inv);
            if (!DateTime.TryParseExact(ymd + hh + mm + ss, "yyyyMMddHHmmss", Inv, DateTimeStyles.None, out var dt))
                return null;
            return dt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", Inv);
        }

        /// <summary>ISO 8601 → 软件格式 double；空/非法返回 0。</summary>
        public static double IsoToSoftware(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return 0;
            if (!DateTimeOffset.TryParse(iso, Inv, DateTimeStyles.None, out var dto)) return 0;
            var local = dto.ToLocalTime();
            double dayPart = local.Year * 10000 + local.Month * 100 + local.Day;
            double frac = (local.Hour * 10000 + local.Minute * 100 + local.Second) / 1000000d;
            return dayPart + frac;
        }

        public static string NowIso() => DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", Inv);

        public static double NowStamp() => double.Parse(DateTime.Now.ToString(SoftwareFormat, Inv), Inv);
    }
}
