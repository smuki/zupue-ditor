using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZupuEditor.Data
{
    /// <summary>操作日志类型（tb_CaoZuoRj.czlx）。</summary>
    public static class OperationType
    {
        public const short Create = 1;
        public const short Edit = 2;
        public const short Delete = 3;
        public const short Move = 4;
        public const short Rebuild = 5;
        public const short Clear = 6;
        public const short Info = 7;
    }

    /// <summary>
    /// 族谱数据仓库（JSON 后端）——新版 族谱精简版 的默认数据层。
    /// <para>
    /// 读写单个 JSON 文件（如 <c>zupu.json</c> / <c>archive/zupu_YYYYMMDD_HHMMSS.json</c>），格式与
    /// 编辑器内置 PDF 导出（Pdf/ 目录）读取的格式一致：<c>meta</c> + <c>表.tb_zongpu</c> + <c>表.tb_zongpu_info</c>（中文键、<c>字段</c> 段给出
    /// 中文名↔库字段/类型；日期 CJtime/EDtime 用 ISO 8601；空值省略）。不需要 Access / Jet / 32 位进程。
    /// </para>
    /// <para>
    /// 每次写操作都会**立即**原子保存：先写
    /// <c>&lt;file&gt;.tmp</c>，再用原子替换落盘，并把上一版保留为 <c>&lt;file&gt;.bak</c>；同时更新
    /// <c>meta.行数</c>（不再更新 <c>meta.导出时间</c>；旧文件的该键保存时移除）。任何一步失败都会回滚内存状态，文件保持原样。
    /// </para>
    /// <para>
    /// JSON 语义与 Access 版的差别：字符串缺省一律为 <c>""</c>（没有 null）；空串与 NULL 在文件里都省略；
    /// 空值/0 写出时省略（<c>与上关系</c>、<c>序号</c> 的 0 照常写出）；CJtime/EDtime 为 0 时省略（读回 0）。
    /// 未知的顶层键、meta 键、表、行内键在保存时会原样保留。
    /// </para>
    /// </summary>
    public sealed class ZupuRepository : IDisposable
    {
        /// <summary>写入 EDinfo 的编辑者名字，默认 "VbsUser"（与原库历史数据一致）。</summary>
        public const string DefaultEditorName = "VbsUser";
        /// <summary>每次保存保留的旧版份数：.bak（最近一版）+ .bak.1 … .bak.{BackupGenerations}。</summary>
        public const int BackupGenerations = 4;
        /// <summary>新增成员未给姓名时的占位名。</summary>
        public const string DefaultNewName = "新成员";
        /// <summary>新建族谱的默认谱名（CreateNew 未指定 zpMc 时）。</summary>
        public const string DefaultInfoZpMc = "家谱";
        /// <summary>新建族谱的默认版本号。</summary>
        public const string DefaultInfoBangBen = "1";
        /// <summary>新建族谱的谱书标识。</summary>
        public const string DefaultInfoZpId = "1";

        private readonly object _gate = new object();
        private bool _open;
        private string _path;
        /// <summary>最后一次读入/写出时的文件内容 SHA-256；保存前比对以发现其它程序/实例的修改。</summary>
        private string _diskHash;
        private JsonObject _root;
        private JsonObject _tables;
        private TableState _peopleTable, _infoTable, _usersTable, _logsTable;
        private List<Person> _people;
        private List<ZupuInfo> _infos;
        private List<User> _users;
        private List<OperationLog> _logs;
        private Dictionary<string, Dictionary<string, JsonNode>> _personExtras;
        private Dictionary<string, Dictionary<string, JsonNode>> _infoExtras;
        private Dictionary<string, Dictionary<string, JsonNode>> _userExtras;
        private Dictionary<string, Dictionary<string, JsonNode>> _logExtras;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>编辑者名字；写入 EDinfo 的 "创建者;最后修改者" 后半段。默认 "VbsUser"。</summary>
        public string EditorName { get; set; } = DefaultEditorName;

        /// <summary>操作日志里的操作用户编号（tb_CaoZuoRj.yhid，0 = 未指定）。</summary>
        public int CurrentUserId { get; set; }

        /// <summary>
        /// 是否在每次写操作时追加会话内操作日志（供编辑器“消息”查看；不写入 JSON，旧文件里的 tb_CaoZuoRj 在保存时移除）。
        /// 默认 false，与原库日志表为空一致。
        /// </summary>
        public bool EnableOperationLog { get; set; }
        /// <summary>会话内操作日志最多保留条数（0 = 不限制）；默认 500，避免长时间运行时无限增长。</summary>
        public int MaxOperationLogs { get; set; } = 500;

        /// <summary>当前族谱 JSON 文件的绝对路径（未打开时为 null）。</summary>
        public string DatabasePath { get { lock (_gate) { return _path; } } }

        public ZupuRepository() { }

        /// <summary>创建并打开 JSON 族谱文件。</summary>
        public ZupuRepository(string path)
        {
            Open(path);
        }

        // =====================================================================================
        // 打开 / 关闭 / 新建
        // =====================================================================================

        /// <summary>
        /// 打开一个 JSON 族谱文件（单个合并文件，格式同 <c>archive/zupu_*.json</c> / <c>zupu.json</c>）。
        /// 任何扩展名都可，但内容必须是合法的快照格式 JSON。
        /// <list type="bullet">
        /// <item>文件不存在 → <see cref="FileNotFoundException"/>（消息“族谱文件不存在：…”）</item>
        /// <item>JSON 语法错误 / 不是族谱文件（meta.format 不是 zupu-clan-snapshot、缺少「表」/tb_zongpu/「行」等）→ <see cref="ZupuDataException"/>（含原因与路径）</item>
        /// </list>
        /// 打开只读取文件，不写盘；若该仓库已打开别的文件会先关闭。
        /// </summary>
        public void Open(string path)
        {
            lock (_gate)
            {
                // 先在临时仓库里完整读入并校验，成功后再一次性替换当前状态；
                // 这样换文件失败（损坏/被占用/被改）时，原仓库仍保持打开可用。
                var tmp = new ZupuRepository();
                tmp.OpenCore(path);

                CloseCore();
                _root = tmp._root;
                _tables = tmp._tables;
                _peopleTable = tmp._peopleTable;
                _infoTable = tmp._infoTable;
                _usersTable = tmp._usersTable;
                _logsTable = tmp._logsTable;
                _people = tmp._people;
                _infos = tmp._infos;
                _users = tmp._users;
                _logs = tmp._logs;
                _personExtras = tmp._personExtras;
                _infoExtras = tmp._infoExtras;
                _userExtras = tmp._userExtras;
                _logExtras = tmp._logExtras;
                _path = tmp._path;
                _open = tmp._open;
                _diskHash = tmp._diskHash;
            }
        }

        /// <summary>真正读取文件并装载文档（供 Open 的原子切换与 CreateNew 使用）。</summary>
        private void OpenCore(string path)
        {
            {
                if (string.IsNullOrWhiteSpace(path))
                    throw new ArgumentException("族谱文件路径不能为空。", nameof(path));
                string full;
                try { full = Path.GetFullPath(path); }
                catch (Exception ex) { throw new ZupuDataException("族谱文件路径无效：" + path + "（" + ex.Message + "）", ex); }
                if (!File.Exists(full))
                    throw new FileNotFoundException("族谱文件不存在：" + full, full);

                byte[] bytes;
                try { bytes = File.ReadAllBytes(full); }
                catch (Exception ex) { throw new ZupuDataException("无法读取族谱文件：" + full + "（" + ex.Message + "）", ex); }
                string text = DecodeJsonBytes(bytes, full);

                JsonObject root;
                try { root = JsonNode.Parse(text) as JsonObject; }
                catch (Exception ex) when (ex is JsonException || ex is ArgumentException)
                {
                    throw new ZupuDataException("不是有效的 JSON 族谱文件：" + full + "（" + ex.Message + "）" + ExtensionHint(full), ex);
                }
                if (root == null)
                    throw new ZupuDataException("不是有效的 JSON 族谱文件：" + full + "（根节点必须是 JSON 对象）" + ExtensionHint(full));

                CloseCore();
                try { LoadDocument(root, full); }
                catch (ZupuDataException) { CloseCore(); throw; }
                catch (Exception ex) { CloseCore(); throw new ZupuDataException("读取族谱文件失败：" + full + "（" + ex.Message + "）", ex); }
                _path = full;
                _open = true;
                _diskHash = Sha256Hex(bytes);
            }
        }

        /// <summary>
        /// JSON 解码：UTF-8（BOM/无 BOM）优先，非法 UTF-8 时回退 GB18030（旧中文工具另存的文件）；
        /// UTF-16 BOM 也兼容读入。保存时一律写回 UTF-8（无 BOM，由上层格式约定）。
        /// </summary>
        private static string DecodeJsonBytes(byte[] bytes, string path)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return StrictUtf8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try { return StrictUtf8.GetString(bytes); }
            catch (DecoderFallbackException)
            {
                try
                {
                    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                    return Encoding.GetEncoding("GB18030").GetString(bytes);
                }
                catch (Exception ex)
                {
                    throw new ZupuDataException("族谱文件编码无法识别（应为 UTF-8 或 GB18030）：" + path, ex);
                }
            }
        }

        private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

        private static string ExtensionHint(string path)
        {
            string ext = "";
            try { ext = Path.GetExtension(path) ?? ""; } catch { }
            if (string.Equals(ext, ".mdb", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".accdb", StringComparison.OrdinalIgnoreCase))
                return "；提示：这是 Access 数据库文件，本程序只支持 JSON 族谱文件（zupu.json / archive/zupu_*.json）。";
            return "";
        }

        /// <summary>关闭当前文件（可再次 Open / CreateNew）。</summary>
        public void Close()
        {
            lock (_gate) { CloseCore(); }
        }

        private void CloseCore()
        {
            _open = false;
            _path = null;
            _diskHash = null;
            _root = null;
            _tables = null;
            _peopleTable = _infoTable = _usersTable = _logsTable = null;
            _people = null;
            _infos = null;
            _users = null;
            _logs = null;
            _personExtras = _infoExtras = _userExtras = _logExtras = null;
        }

        /// <summary>关闭文件。</summary>
        public void Dispose() => Close();

        /// <summary>
        /// 新建一个空的族谱 JSON 文件并返回已打开的仓库。
        /// <para>
        /// <paramref name="path"/>：目标文件路径（原样使用，不自动加扩展名；父目录不存在会自动创建）。
        /// 若文件已存在会被覆盖（旧内容先备份为 <c>&lt;file&gt;.bak</c>）。
        /// </para>
        /// <para>
        /// 初始内容：合法快照（meta.format=zupu-clan-snapshot、schemaVersion=2、行数 族员=0/谱书信息=1）；
        /// <c>tb_zongpu</c> 0 行；<c>tb_zongpu_info</c> 1 行：<c>ZpID="1"</c>、<c>Xing</c>=<paramref name="xing"/>（默认 ""）、
        /// <c>zpMc</c>=<paramref name="zpMc"/>（默认 "家谱"）、<c>BangBen="1"</c>、其余为空。<b>不自动创建族根</b>——
        /// 随后可调用 <c>repo.AddRoot(new Person { Ming = "始祖", Xing = info.Xing })</c>，或由界面点“+始祖”。
        /// </para>
        /// </summary>
        public static ZupuRepository CreateNew(string path, string xing = null, string zpMc = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("族谱文件路径不能为空。", nameof(path));
            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception ex) { throw new ZupuDataException("族谱文件路径无效：" + path + "（" + ex.Message + "）", ex); }
            var repo = new ZupuRepository();
            try
            {
                repo.CreateNewCore(full, xing, zpMc);
                return repo;
            }
            catch
            {
                repo.Dispose();
                throw;
            }
        }

        private void CreateNewCore(string full, string xing, string zpMc)
        {
            var meta = new JsonObject
            {
                [JsonFormat.MetaFormat] = JsonFormat.Format,
                [JsonFormat.MetaSchema] = JsonFormat.SchemaVersion,
                // 不写 meta.导出时间：导出/保存时间不记录到 JSON。
                [JsonFormat.MetaEncoding] = JsonFormat.EncodingName,
                [JsonFormat.MetaDesc] = JsonFormat.DefaultDataDesc,
                [JsonFormat.MetaTool] = new JsonObject { ["名称"] = "ZupuEditor", ["版本"] = "1.0" },
                [JsonFormat.MetaCounts] = new JsonObject { [JsonFormat.CountPeople] = 0, [JsonFormat.CountInfo] = 1 },
            };
            var tables = new JsonObject
            {
                [JsonTables.TbPeople] = BuildEmptyTableNode(JsonTables.People),
                [JsonTables.TbInfo] = BuildEmptyTableNode(JsonTables.Info),
            };
            var root = new JsonObject { ["meta"] = meta, [JsonFormat.RootTables] = tables };

            CloseCore();
            LoadDocument(root, full);
            var info = new ZupuInfo
            {
                ZpID = DefaultInfoZpId,
                Xing = xing == null ? "" : xing.Trim(),
                ZpMc = string.IsNullOrWhiteSpace(zpMc) ? DefaultInfoZpMc : zpMc.Trim(),
                BangBen = DefaultInfoBangBen,
                CjRq = "",
                XgRq = "",
                CjR = "",
                YhID = 0,
                ZiBeiPaiHang = "",
                ZpJianJie = "",
                ID = 0,
                Txt1 = "",
                Txt2 = "",
                Txt3 = "",
            };
            _infos.Add(info);
            _path = full;
            _open = true;
            try { SaveCore(); }
            catch { CloseCore(); throw; }
        }

        private static JsonObject BuildEmptyTableNode(JsonTableDef def)
        {
            var flds = new JsonObject();
            foreach (var f in def.Fields) flds[f.Cn] = JsonTables.FieldMeta(f);
            return new JsonObject
            {
                [JsonFormat.KeyDesc] = def.Description,
                [JsonFormat.KeyFields] = flds,
                [JsonFormat.KeyRows] = new JsonArray(),
            };
        }

        private void EnsureOpen()
        {
            if (!_open || _root == null) throw new ZupuDataException("族谱文件尚未打开，请先调用 Open(path) 或 CreateNew(path)。");
        }

        // =====================================================================================
        // 文档装载
        // =====================================================================================

        private sealed class TableState
        {
            public JsonTableDef Def;
            public string Name => Def.Name;
            public JsonObject Node;
            public bool Exists;
            public Dictionary<string, PropertyInfo> PropByDb;
            public Dictionary<string, string> DbByCn;   // 文件里的中文键（或库字段名）→ 库字段名
            public Dictionary<string, string> CnByDb;   // 库字段名 → 写出用的中文键（优先沿用文件里的写法）
        }

        private void LoadDocument(JsonObject root, string path)
        {
            if (root["meta"] is JsonObject meta &&
                meta.TryGetPropertyValue(JsonFormat.MetaFormat, out var fmtNode) &&
                fmtNode is JsonValue fv && fv.TryGetValue<string>(out var fmt) &&
                !string.Equals(fmt, JsonFormat.Format, StringComparison.Ordinal))
            {
                throw new ZupuDataException("不是族谱 JSON 文件：" + path + "（meta.format=" + fmt + "，期望 " + JsonFormat.Format + "）");
            }
            if (root[JsonFormat.RootTables] is not JsonObject tables)
                throw new ZupuDataException("不是族谱 JSON 文件：" + path + "（缺少「表」段；需要 schemaVersion 2 快照格式）");

            var peopleTable = LoadTable(tables, JsonTables.People, typeof(Person), required: true);
            var infoTable = LoadTable(tables, JsonTables.Info, typeof(ZupuInfo), required: false);
            var usersTable = LoadTable(tables, JsonTables.Users, typeof(User), required: false);
            var logsTable = LoadTable(tables, JsonTables.Logs, typeof(OperationLog), required: false);

            // 行的附加键（未知键）按规范化后的 MEID 归档，保证加载时统一 MEID 格式后仍能原样写回。
            var people = ReadRows<Person>(peopleTable, RowsOf(peopleTable, "tb_zongpu", required: true), p => NormMeid(p.Meid) ?? "", out var pExtras);
            var infos = ReadRows<ZupuInfo>(infoTable, RowsOf(infoTable, "tb_zongpu_info", required: false), i => i.ZpID ?? "", out var iExtras);
            var users = ReadRows<User>(usersTable, RowsOf(usersTable, "tb_yh", required: false), u => u.YhID.ToString(Inv), out var uExtras);
            var logs = ReadRows<OperationLog>(logsTable, RowsOf(logsTable, "tb_CaoZuoRj", required: false), l => l.ID.ToString(Inv), out var lExtras);

            // 统一字符串缺省：JSON 里省略的字符串读作 ""（快照读取规则）。
            // MEID/UPID/MUID 统一规范为 {大写GUID}：手工编辑/外部工具产生的小写或无花括号标识
            // 若不在读取时归一，保存时查询用的规范化 MEID 会匹配不到原值，导致“能打开但无法保存/删除”。
            foreach (var p in people)
            {
                NormalizePerson(p);
                string meid = NormMeid(p.Meid) ?? "";
                if (meid.Length == 0)
                {
                    // 空 MEID 的行原先保留在数据里但在树中不可见、无法编辑；读取时补一个新 UUID，
                    // 并把该行未知键的附加数据一并改挂到新 MEID 下。
                    meid = NewMeid();
                    if (pExtras.TryGetValue("", out var ex))
                    {
                        pExtras[meid] = ex;
                        pExtras.Remove("");
                    }
                }
                p.Meid = meid;
                p.Upid = string.IsNullOrWhiteSpace(p.Upid) ? "" : NormMeid(p.Upid);
                p.Muid = string.IsNullOrWhiteSpace(p.Muid) ? "" : NormMeid(p.Muid);
            }
            foreach (var i in infos) NormalizeInfo(i);
            foreach (var u in users) NormalizeUser(u);
            foreach (var l in logs) NormalizeLog(l);

            _root = root;
            _tables = tables;
            _peopleTable = peopleTable;
            _infoTable = infoTable;
            _usersTable = usersTable;
            _logsTable = logsTable;
            _people = people;
            _infos = infos;
            _users = users;
            _logs = logs;
            _personExtras = pExtras;
            _infoExtras = iExtras;
            _userExtras = uExtras;
            _logExtras = lExtras;
        }

        private static JsonArray RowsOf(TableState st, string name, bool required)
        {
            if (st.Node == null) return required ? throw new ZupuDataException("族谱 JSON 缺少表：" + name) : new JsonArray();
            if (st.Node.TryGetPropertyValue(JsonFormat.KeyRows, out var rn) && rn is JsonArray arr) return arr;
            if (required) throw new ZupuDataException("族谱 JSON 表 " + name + " 缺少「行」数组（需要 schemaVersion 2 快照格式）");
            return new JsonArray();
        }

        private static TableState LoadTable(JsonObject tables, JsonTableDef def, Type modelType, bool required)
        {
            JsonObject t = null;
            if (tables.TryGetPropertyValue(def.Name, out var node) && node is JsonObject to) t = to;
            if (t == null && required)
                throw new ZupuDataException("族谱 JSON 缺少表：" + def.Name + "（需要 schemaVersion 2 快照格式）");

            var st = new TableState { Def = def, Node = t, Exists = t != null };
            st.PropByDb = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in def.Fields)
            {
                var prop = modelType.GetProperty(f.Db, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop != null) st.PropByDb[f.Db] = prop;
            }
            st.DbByCn = new Dictionary<string, string>(StringComparer.Ordinal);
            st.CnByDb = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 文件里的「字段」段：中文键 → 库字段名（以后者为准）
            if (t != null && t.TryGetPropertyValue(JsonFormat.KeyFields, out var fn) && fn is JsonObject flds)
            {
                foreach (var kv in flds)
                {
                    if (kv.Value is JsonObject fo &&
                        fo.TryGetPropertyValue(JsonFormat.KeyDbField, out var dv) &&
                        dv is JsonValue jvf && jvf.TryGetValue<string>(out var db) &&
                        !string.IsNullOrEmpty(db))
                    {
                        st.DbByCn[kv.Key] = db;
                        if (def.ByDb(db) != null && !st.CnByDb.ContainsKey(db)) st.CnByDb[db] = kv.Key;
                    }
                }
            }
            // 内置中文键 + 库字段名兜底（无「字段」段或字段段不全时仍可读；缺的字段写出时补进「字段」）
            foreach (var f in def.Fields)
            {
                if (!st.DbByCn.ContainsKey(f.Cn)) st.DbByCn[f.Cn] = f.Db;
                st.DbByCn[f.Db] = f.Db;
                if (!st.CnByDb.ContainsKey(f.Db)) st.CnByDb[f.Db] = f.Cn;
            }
            return st;
        }

        private static List<T> ReadRows<T>(TableState st, JsonArray rows, Func<T, string> keyOf, out Dictionary<string, Dictionary<string, JsonNode>> extras) where T : class, new()
        {
            extras = new Dictionary<string, Dictionary<string, JsonNode>>(StringComparer.OrdinalIgnoreCase);
            var list = new List<T>();
            int rowIndex = 0;
            foreach (var n in rows)
            {
                rowIndex++;
                if (n is not JsonObject ro)
                    throw new ZupuDataException("族谱 JSON 表 " + st.Name + " 的「行」第 " + rowIndex + " 项不是对象。");
                var obj = new T();
                Dictionary<string, JsonNode> ex = null;
                foreach (var kv in ro)
                {
                    string where = st.Name + " 第 " + rowIndex + " 行「" + kv.Key + "」";
                    if (!st.DbByCn.TryGetValue(kv.Key, out var db))
                    {
                        (ex ??= new Dictionary<string, JsonNode>(StringComparer.Ordinal))[kv.Key] = kv.Value?.DeepClone();
                        continue;
                    }
                    var field = st.Def.ByDb(db);
                    if (field == null || !st.PropByDb.TryGetValue(field.Db, out var prop))
                    {
                        // 文件里有、模型里没有的字段：按原中文键保留
                        (ex ??= new Dictionary<string, JsonNode>(StringComparer.Ordinal))[kv.Key] = kv.Value?.DeepClone();
                        continue;
                    }
                    prop.SetValue(obj, FromJsonNode(prop.PropertyType, field, kv.Value, where));
                }
                string key = keyOf(obj) ?? "";
                if (ex != null && ex.Count > 0)
                {
                    if (!extras.TryGetValue(key, out var bag))
                        extras[key] = bag = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
                    foreach (var kv in ex) bag[kv.Key] = kv.Value;
                }
                list.Add(obj);
            }
            return list;
        }

        private static JsonArray WriteRows<T>(TableState st, IEnumerable<T> items, Func<T, string> keyOf, Dictionary<string, Dictionary<string, JsonNode>> extras)
        {
            var arr = new JsonArray();
            foreach (var item in items)
            {
                var row = new JsonObject();
                foreach (var f in st.Def.Fields)
                {
                    if (!st.PropByDb.TryGetValue(f.Db, out var prop)) continue;
                    object v = prop.GetValue(item);
                    var node = ToJsonNode(v, prop.PropertyType, f);
                    if (node == null) continue;
                    row[st.CnByDb.TryGetValue(f.Db, out var cn) ? cn : f.Cn] = node;
                }
                string key = keyOf(item) ?? "";
                if (extras != null && extras.TryGetValue(key, out var ex))
                    foreach (var kv in ex) if (!row.ContainsKey(kv.Key)) row[kv.Key] = kv.Value?.DeepClone();
                arr.Add(row);
            }
            return arr;
        }

        // ---- JSON 值 ↔ CLR 值 ----

        private static bool IsNullNode(JsonNode n) => n == null || (n is JsonValue jv && jv.GetValueKind() == JsonValueKind.Null);

        private static long ReadLong(JsonNode n, string where)
        {
            if (n is JsonValue v)
            {
                if (v.TryGetValue<long>(out var l)) return l;
                if (v.TryGetValue<int>(out var i)) return i;
                if (v.TryGetValue<double>(out var d)) return checked((long)Math.Round(d, MidpointRounding.AwayFromZero));
                if (v.TryGetValue<decimal>(out var m)) return (long)decimal.Truncate(m);
                if (v.TryGetValue<string>(out var s) && long.TryParse(s.Trim(), NumberStyles.Integer, Inv, out var p)) return p;
            }
            throw new ZupuDataException("族谱 JSON 中 " + where + " 应为整数，实际为 " + (n?.ToJsonString() ?? "null"));
        }

        private static double ReadDouble(JsonNode n, string where)
        {
            if (n is JsonValue v)
            {
                if (v.TryGetValue<double>(out var d)) return d;
                if (v.TryGetValue<long>(out var l)) return l;
                if (v.TryGetValue<int>(out var i)) return i;
                if (v.TryGetValue<decimal>(out var m)) return (double)m;
                if (v.TryGetValue<string>(out var s) && double.TryParse(s.Trim(), NumberStyles.Float, Inv, out var p)) return p;
            }
            throw new ZupuDataException("族谱 JSON 中 " + where + " 应为数字，实际为 " + (n?.ToJsonString() ?? "null"));
        }

        private static decimal ReadDecimal(JsonNode n, string where)
        {
            if (n is JsonValue v)
            {
                if (v.TryGetValue<decimal>(out var m)) return m;
                if (v.TryGetValue<long>(out var l)) return l;
                if (v.TryGetValue<int>(out var i)) return i;
                if (v.TryGetValue<double>(out var d)) return Convert.ToDecimal(d, Inv);
                if (v.TryGetValue<string>(out var s) && decimal.TryParse(s.Trim(), NumberStyles.Float, Inv, out var p)) return p;
            }
            throw new ZupuDataException("族谱 JSON 中 " + where + " 应为数字，实际为 " + (n?.ToJsonString() ?? "null"));
        }

        private static object MissingValue(Type pt)
        {
            if (pt == typeof(string)) return "";
            if (pt == typeof(int)) return 0;
            if (pt == typeof(short)) return (short)0;
            if (pt == typeof(double)) return 0d;
            if (pt == typeof(decimal)) return 0m;
            if (pt == typeof(bool)) return false;
            if (pt == typeof(int?)) return null;
            if (pt == typeof(short?)) return null;
            if (pt == typeof(double?)) return null;
            return null;
        }

        private static object FromJsonNode(Type pt, JsonField f, JsonNode node, string where)
        {
            if (IsNullNode(node)) return MissingValue(pt);

            if (f.IsDate)
            {
                double d;
                if (node is JsonValue dv && dv.TryGetValue<string>(out var s)) d = JsonDate.IsoToSoftware(s);
                else d = ReadDouble(node, where);
                if (pt == typeof(double)) return d;
                if (pt == typeof(double?)) return d == 0 ? (double?)null : d;
                return d;
            }
            if (pt == typeof(string))
            {
                if (node is JsonValue sv && sv.TryGetValue<string>(out var str)) return str;
                return node.ToJsonString();
            }
            // 与上关系：JSON 用中文（配偶/子/女）保存；旧文件里的 0/1/2 仍可读入。
            if (f.Db == "UPGX")
            {
                if (node is JsonValue gv && gv.TryGetValue<string>(out var gs))
                {
                    var t = (gs ?? "").Trim();
                    if (t == "配偶" || t == "妻" || t == "夫") return 0;
                    if (t == "女" || t == "女儿") return 2;
                    if (t == "子" || t == "男" || t == "儿子") return 1;
                    if (int.TryParse(t, NumberStyles.Integer, Inv, out int gi)) return Math.Clamp(gi, 0, 2);
                    return 1;
                }
                return Math.Clamp(checked((int)ReadLong(node, where)), 0, 2);
            }
            if (pt == typeof(int)) return checked((int)ReadLong(node, where));
            if (pt == typeof(int?)) return checked((int)ReadLong(node, where));
            if (pt == typeof(short)) return checked((short)ReadLong(node, where));
            if (pt == typeof(short?)) return checked((short)ReadLong(node, where));
            if (pt == typeof(double)) return ReadDouble(node, where);
            if (pt == typeof(double?)) return ReadDouble(node, where);
            if (pt == typeof(decimal)) return ReadDecimal(node, where);
            if (pt == typeof(bool))
            {
                if (node is JsonValue bv)
                {
                    if (bv.TryGetValue<bool>(out var b)) return b;
                    if (bv.TryGetValue<long>(out var l)) return l != 0;
                }
                return false;
            }
            throw new ZupuDataException("族谱 JSON 中 " + where + " 的类型无法映射到 " + pt.Name);
        }

        /// <summary>CLR 值 → JSON 值；返回 null 表示省略不写（空串/0/空值/0 时间）。</summary>
        private static JsonNode ToJsonNode(object value, Type pt, JsonField f)
        {
            if (f.IsDate)
            {
                double d = value == null ? 0d : Convert.ToDouble(value, Inv);
                if (d <= 0) return null;
                var iso = JsonDate.SoftwareToIso(d);
                return iso == null ? null : JsonValue.Create(iso);
            }
            if (pt == typeof(string))
            {
                string s = value as string;
                return string.IsNullOrEmpty(s) ? null : JsonValue.Create(s);
            }
            // 与上关系：写出中文，便于直接阅读 JSON；内部仍用 0/1/2。
            if (f.Db == "UPGX")
            {
                int i = value == null ? 1 : Convert.ToInt32(value, Inv);
                return JsonValue.Create(i == 0 ? "配偶" : (i == 2 ? "女" : "子"));
            }
            if (pt == typeof(int))
            {
                int i = (int)value;
                return (i == 0 && !f.KeepZero) ? null : JsonValue.Create(i);
            }
            if (pt == typeof(int?))
            {
                if (value == null) return null;
                int i = (int)value;
                return (i == 0 && !f.KeepZero) ? null : JsonValue.Create(i);
            }
            if (pt == typeof(short))
            {
                short s = (short)value;
                return (s == 0 && !f.KeepZero) ? null : JsonValue.Create((int)s);
            }
            if (pt == typeof(short?))
            {
                if (value == null) return null;
                short s = (short)value;
                return (s == 0 && !f.KeepZero) ? null : JsonValue.Create((int)s);
            }
            if (pt == typeof(double))
            {
                double d = (double)value;
                return d == 0d ? null : JsonValue.Create(d);
            }
            if (pt == typeof(double?))
            {
                if (value == null) return null;
                double d = (double)value;
                return d == 0d ? null : JsonValue.Create(d);
            }
            if (pt == typeof(decimal))
            {
                decimal m = (decimal)value;
                return m == 0m ? null : JsonValue.Create(m);
            }
            if (pt == typeof(bool))
            {
                bool b = (bool)value;
                return b ? JsonValue.Create(true) : (f.KeepZero ? JsonValue.Create(false) : null);
            }
            throw new ZupuDataException("字段 " + f.Db + " 的类型无法写出：" + pt.Name);
        }

        // ---- 字符串缺省统一为 "" ----

        private static void NormalizeStrings(object target)
        {
            if (target == null) return;
            foreach (var prop in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (prop.PropertyType != typeof(string) || !prop.CanRead || !prop.CanWrite) continue;
                if (prop.GetValue(target) == null) prop.SetValue(target, "");
            }
        }

        private static void NormalizePerson(Person p) => NormalizeStrings(p);
        private static void NormalizeInfo(ZupuInfo i) => NormalizeStrings(i);
        private static void NormalizeUser(User u) => NormalizeStrings(u);
        private static void NormalizeLog(OperationLog l) => NormalizeStrings(l);

        // =====================================================================================
        // 保存（原子写 + .bak + meta 维护）
        // =====================================================================================

        private sealed class StateSnapshot
        {
            public List<Person> People;
            public List<ZupuInfo> Infos;
            public List<User> Users;
            public List<OperationLog> Logs;
            public JsonObject Root;
        }

        private StateSnapshot CaptureState()
        {
            return new StateSnapshot
            {
                People = _people.Select(p => p.Clone()).ToList(),
                Infos = _infos.Select(i => i.Clone()).ToList(),
                Users = _users.Select(u => u.Clone()).ToList(),
                Logs = _logs.Select(l => l.Clone()).ToList(),
                Root = _root == null ? null : (JsonObject)_root.DeepClone(),
            };
        }

        private void RestoreState(StateSnapshot s)
        {
            _people = s.People;
            _infos = s.Infos;
            _users = s.Users;
            _logs = s.Logs;
            if (!ReferenceEquals(_root, s.Root) && s.Root != null)
            {
                _root = s.Root;
                _tables = _root[JsonFormat.RootTables] as JsonObject;
                RebindTableNodes();
            }
            else if (_root == null && s.Root != null)
            {
                _root = s.Root;
                _tables = _root[JsonFormat.RootTables] as JsonObject;
                RebindTableNodes();
            }
        }

        private void RebindTableNodes()
        {
            if (_tables == null) return;
            foreach (var st in new[] { _peopleTable, _infoTable, _usersTable, _logsTable })
            {
                if (st == null) continue;
                st.Node = _tables.TryGetPropertyValue(st.Def.Name, out var n) ? n as JsonObject : null;
                st.Exists = st.Node != null;
            }
        }

        /// <summary>执行一次写操作：body 改内存 → SaveCore 落盘；任一步失败则恢复内存状态并原样抛出。</summary>
        private T Mutate<T>(Func<T> body, Func<T, bool> saveIf = null)
        {
            lock (_gate)
            {
                EnsureOpen();
                var snap = CaptureState();
                try
                {
                    T result = body();
                    if (saveIf == null || saveIf(result)) SaveCore();
                    return result;
                }
                catch
                {
                    try { RestoreState(snap); } catch { /* 恢复失败时保留原始异常 */ }
                    throw;
                }
            }
        }

        private void SaveCore()
        {
            if (_root == null) throw new ZupuDataException("族谱文件尚未打开。");

            // 写入前检查磁盘内容是否自上次读取/保存后被其它程序或另一个实例改动过；
            // 有改动则拒绝覆盖，提示用户先重载（F5 或重新打开），避免静默丢失对方修改。
            if (_diskHash != null && _path != null)
            {
                byte[] current;
                try { current = File.ReadAllBytes(_path); }
                catch (Exception ex)
                {
                    throw new ZupuDataException("保存前无法读取族谱文件以确认是否被其他程序修改：" + _path + "（" + ex.Message + "）", ex);
                }
                if (!string.Equals(Sha256Hex(current), _diskHash, StringComparison.OrdinalIgnoreCase))
                    throw new ZupuDataException("族谱文件已被其他程序或另一个实例修改。请先按 F5 重载（或重新打开文件）后再保存，以免覆盖对方的修改。");
            }

            // meta：只更新行数；不再记录“导出时间”，旧文件里的该键保存时移除（其它键原样保留）。
            if (_root["meta"] is not JsonObject meta)
            {
                meta = new JsonObject();
                _root["meta"] = meta;
            }
            meta.Remove(JsonFormat.MetaTime);
            if (meta[JsonFormat.MetaCounts] is not JsonObject counts)
            {
                counts = new JsonObject();
                meta[JsonFormat.MetaCounts] = counts;
            }
            counts[JsonFormat.CountPeople] = _people.Count;
            counts[JsonFormat.CountInfo] = _infos.Count;

            // 写盘顺序固定为「世代 → 行序 → 序号」，让 git diff 中同一辈的人按排行稳定排列。
            WriteTable(_peopleTable, _people.OrderBy(p => p.DaiShu).ThenBy(p => p.PaiHang).ThenBy(p => p.Id).ThenBy(p => p.Meid, StringComparer.Ordinal).ToList(), p => p.Meid ?? "", _personExtras);
            WriteTable(_infoTable, _infos.OrderBy(i => i.ZpID ?? "", StringComparer.Ordinal).ToList(), i => i.ZpID ?? "", _infoExtras);
            if (_usersTable.Exists || _users.Count > 0)
                WriteTable(_usersTable, _users.OrderBy(u => u.YhID).ToList(), u => u.YhID.ToString(Inv), _userExtras);
            // 操作日志只保留在当前会话内存中供“消息”查看，不写入 JSON；保存时同时移除旧文件里的 tb_CaoZuoRj 表。
            _tables.Remove(JsonTables.Logs.Name);

            string json = _root.ToJsonString(WriteOptions).Replace("\r\n", "\n");
            AtomicWrite(_path, json);
            _diskHash = Sha256Hex(Utf8NoBom.GetBytes(json));
        }

        private void WriteTable<T>(TableState st, IList<T> items, Func<T, string> keyOf, Dictionary<string, Dictionary<string, JsonNode>> extras)
        {
            if (st.Node == null)
            {
                st.Node = new JsonObject();
                _tables[st.Def.Name] = st.Node;
                st.Exists = true;
            }
            if (!st.Node.ContainsKey(JsonFormat.KeyDesc)) st.Node[JsonFormat.KeyDesc] = st.Def.Description;
            if (st.Node[JsonFormat.KeyFields] is not JsonObject flds)
            {
                flds = new JsonObject();
                st.Node[JsonFormat.KeyFields] = flds;
            }
            foreach (var f in st.Def.Fields)
            {
                string cn = st.CnByDb.TryGetValue(f.Db, out var c) ? c : f.Cn;
                // 与上关系改为中文值后，同步更新已有文件里的「字段」说明。
                if (!flds.ContainsKey(cn) || f.Db == "UPGX") flds[cn] = JsonTables.FieldMeta(f);
            }
            st.Node[JsonFormat.KeyRows] = WriteRows(st, items, keyOf, extras);
        }

        /// <summary>
        /// 原子写文件：同目录临时文件 → 原子替换；已有文件先保留为上一版到 <c>&lt;file&gt;.bak</c>。
        /// 目标文件被其它程序短暂占用时做几次小重试。
        /// </summary>
        private static void AtomicWrite(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, Utf8NoBom);

            if (!File.Exists(path))
            {
                File.Move(tmp, path);
                return;
            }

            string bak = path + ".bak";
            // 轮转历史备份：旧 .bak → .bak.1 → … → .bak.4（超出份数的最旧一份丢弃），
            // 下一次原子替换再生成新的 .bak；这样连续保存不会只剩一个上一版。
            // 轮转失败不阻止本次保存（至少仍会覆盖生成一个 .bak）。
            try { RotateBackups(bak); } catch { /* best effort */ }
            Exception last = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    // 先删旧 .bak（ReplaceFile 的备份参数在部分系统上不接受已存在的备份文件）
                    if (File.Exists(bak)) File.Delete(bak);
                    try
                    {
                        File.Replace(tmp, path, bak, ignoreMetadataErrors: true);
                    }
                    catch
                    {
                        // 兜底：非原子的复制+改名（目标可能被占用/文件系统不支持 Replace）
                        File.Copy(path, bak, overwrite: true);
                        File.Move(tmp, path, overwrite: true);
                    }
                    return;
                }
                catch (IOException ex) { last = ex; System.Threading.Thread.Sleep(60); }
                catch (UnauthorizedAccessException ex) { last = ex; System.Threading.Thread.Sleep(60); }
            }
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw new ZupuDataException("保存族谱文件失败：" + path + "（" + (last?.Message ?? "未知错误") + "）", last);
        }

        /// <summary>把 &lt;file&gt;.bak 轮转为 .bak.1 … .bak.N，为本次保存腾出新的 .bak。</summary>
        private static void RotateBackups(string bak)
        {
            if (!File.Exists(bak)) return;
            string oldest = bak + "." + BackupGenerations;
            if (File.Exists(oldest)) File.Delete(oldest);
            for (int i = BackupGenerations - 1; i >= 1; i--)
            {
                string src = bak + "." + i;
                string dst = bak + "." + (i + 1);
                if (!File.Exists(src)) continue;
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(src, dst);
            }
            string first = bak + ".1";
            if (File.Exists(first)) File.Delete(first);
            File.Move(bak, first);
        }

        // =====================================================================================
        // 读取族员
        // =====================================================================================

        /// <summary>读取全部族员（40 列全量），按 ID 升序；返回的是副本（修改后需 SavePerson/UpdatePerson 才落盘）。</summary>
        public List<Person> LoadPeople()
        {
            lock (_gate)
            {
                EnsureOpen();
                return _people.OrderBy(p => p.Id).Select(p => p.Clone()).ToList();
            }
        }

        private Person FindPersonCore(string meid)
        {
            string id = NormMeid(meid);
            if (id == null) return null;
            foreach (var p in _people)
                if (string.Equals(p.Meid, id, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        private Person RequirePersonCore(string meid)
        {
            var p = FindPersonCore(meid);
            if (p == null) throw new ZupuDataException("找不到成员：MEID=" + (meid ?? "<null>"));
            return p;
        }

        // =====================================================================================
        // 保存（新增 / 修改）
        // =====================================================================================

        /// <summary>
        /// 保存一条成员记录（全部 40 列）。每次调用立即保存文件（原子替换 + .bak）。
        /// <para><b>新增</b>（isNew = true）：MEID 为空则生成新 UUID；ID 取 MAX(ID)+1；CJtime=当前时间；EDtime=0；
        /// EDinfo="EditorName;"；ZiHao/ZiBei 为空则写 ""；Ming 为空则用 "新成员"；UpGx 非 0/1/2→1。
        /// 关系字段（UpGx/Upid/Muid/DaiShu/PaiHang）按传入值写入——需要自动维护关系请用 AddRoot/AddSpouse/AddChild/AddSibling。</para>
        /// <para><b>修改</b>（isNew = false）：按 MEID 定位已有行；整行写入调用方给的 40 列，强制保留原 ID、CJtime；
        /// EDtime=当前时间；EDinfo="原创建者;EditorName"。请先 Load/Get 得到完整 Person 再改；只改少量字段可用
        /// <see cref="UpdatePerson"/>（保证不丢其余列）。</para>
        /// </summary>
        public Person SavePerson(Person person, bool isNew = false)
        {
            if (person == null) throw new ArgumentNullException(nameof(person));
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() => isNew ? InsertNewCore(person) : UpdateRowCore(person));
            }
        }

        /// <summary>
        /// 只改部分字段的安全编辑：读取整行 → 执行 mutate → 整行保存（其余 39 列原样保留）。立即落盘。
        /// 例：<c>repo.UpdatePerson(meid, p =&gt; { p.Ming = "新名"; p.JuDi = "新居"; });</c>
        /// </summary>
        public Person UpdatePerson(string meid, Action<Person> mutate)
        {
            if (mutate == null) throw new ArgumentNullException(nameof(mutate));
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    var existing = RequirePersonCore(meid);
                    var p = existing.Clone();
                    mutate(p);
                    return UpdateRowCore(p);
                });
            }
        }

        private Person InsertNewCore(Person person)
        {
            var p = person.Clone();
            p.Meid = string.IsNullOrWhiteSpace(p.Meid) ? NewMeid() : NormMeid(p.Meid);
            if (FindPersonCore(p.Meid) != null) throw new ZupuDataException("MEID 已存在：" + p.Meid);
            p.Upid = string.IsNullOrWhiteSpace(p.Upid) ? "" : NormMeid(p.Upid);
            p.Muid = string.IsNullOrWhiteSpace(p.Muid) ? "" : NormMeid(p.Muid);
            p.Id = NextIdCore();
            p.CJtime = JsonDate.NowStamp();
            p.EDtime = 0;
            p.EDinfo = EditorName + ";";
            if (string.IsNullOrEmpty(p.Ming)) p.Ming = DefaultNewName;
            if (p.UpGx != 0 && p.UpGx != 1 && p.UpGx != 2) p.UpGx = 1;
            NormalizePerson(p);   // 字符串缺省统一为 ""（ZiHao/ZiBei 也在此变 ""）
            _people.Add(p);
            LogOp("新增成员 " + p.Ming, OperationType.Create, p.Meid);
            return p.Clone();
        }

        private Person UpdateRowCore(Person person)
        {
            string meid = NormMeid(person.Meid);
            if (meid == null) throw new ZupuDataException("修改成员时必须提供 MEID。");
            int idx = -1;
            for (int i = 0; i < _people.Count; i++)
                if (string.Equals(_people[i].Meid, meid, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            if (idx < 0) throw new ZupuDataException("要修改的成员不存在：MEID=" + meid);
            var existing = _people[idx];

            var e = person.Clone();
            e.Meid = existing.Meid;
            e.Upid = string.IsNullOrWhiteSpace(e.Upid) ? "" : NormMeid(e.Upid);
            e.Muid = string.IsNullOrWhiteSpace(e.Muid) ? "" : NormMeid(e.Muid);
            e.Id = existing.Id;                 // 保留原序号
            e.CJtime = existing.CJtime;         // 保留创建时间
            e.EDtime = JsonDate.NowStamp();
            e.EDinfo = CreatorOf(existing.EDinfo) + ";" + EditorName;
            NormalizePerson(e);
            _people[idx] = e;
            LogOp("修改成员 " + e.Ming, OperationType.Edit, e.Meid);
            return e.Clone();
        }

        // =====================================================================================
        // 关系化新增（全部立即保存）
        // =====================================================================================

        /// <summary>
        /// 新增族根：UPGX=1，UPID=""，MUID=""，DaiShu=1，PaiHang 续排（空库为 1）。未给 Xing 时尝试从谱书信息
        /// （ZpID="1"）的 Xing 去掉末尾“氏”推断（如 “袁氏”→ “袁”）。立即保存。
        /// </summary>
        public Person AddRoot(Person draft = null)
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    var p = NewPersonShell(draft);
                    p.UpGx = 1;
                    p.Upid = "";
                    p.Muid = "";
                    p.DaiShu = 1;
                    p.PaiHang = NextRootPaiHangCore();
                    if (string.IsNullOrEmpty(p.Xing)) p.Xing = GuessXing();
                    NormalizePerson(p);
                    _people.Add(p);
                    LogOp("新增成员 " + p.Ming, OperationType.Create, p.Meid);
                    return p.Clone();
                });
            }
        }

        /// <summary>
        /// 给某人增加配偶：UPGX=0，UPID=anchor.MEID，MUID=""，<b>DaiShu=anchor.DaiShu+1</b>（原库约定：配偶行与子女同为
        /// “上级+1”），PaiHang=0。若 anchor 是第一个配偶（此前没有配偶行），则把 anchor 名下 MUID 为空的子女的 MUID
        /// 设为新配偶的 MEID（认母）；第二配偶不覆盖已有母亲。若传入的是配偶行，则把新配偶加到其依附者名下。立即保存。
        /// </summary>
        public Person AddSpouse(string anchorMeid, Person draft = null)
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    var anchor = RequirePersonCore(anchorMeid);
                    if (anchor.UpGx == 0)
                    {
                        var a = FindPersonCore(anchor.Upid);
                        if (a != null) anchor = a;
                    }
                    bool firstSpouse = FirstSpouseMeidCore(anchor.Meid) == null;

                    var p = NewPersonShell(draft);
                    p.UpGx = 0;
                    p.Upid = anchor.Meid;
                    p.Muid = "";
                    p.DaiShu = anchor.DaiShu + 1;
                    p.PaiHang = 0;
                    NormalizePerson(p);
                    _people.Add(p);

                    if (firstSpouse)
                    {
                        foreach (var c in _people)
                        {
                            if (c.UpGx == 0) continue;
                            if (!string.Equals(Key(c.Upid), anchor.Meid, StringComparison.OrdinalIgnoreCase)) continue;
                            if (string.IsNullOrEmpty(c.Muid)) c.Muid = p.Meid;
                        }
                    }
                    LogOp("为 " + anchor.Ming + " 增加配偶 " + p.Ming, OperationType.Create, p.Meid);
                    return p.Clone();
                });
            }
        }

        /// <summary>
        /// 给某人生育子女：UPGX=1(男)/2(女)，UPID=父/母（anchor），MUID=另一亲（anchor 的首位配偶，或 otherParentMeid），
        /// DaiShu=anchor.DaiShu+1，PaiHang=该父/母现有子女最大 PaiHang+1；Xing 未给则继承 anchor.Xing。
        /// 若传入的是配偶行，则子女挂到该配偶的依附者（夫妻）名下，MUID 为该配偶。立即保存。
        /// </summary>
        public Person AddChild(string parentMeid, bool female = false, Person draft = null, string otherParentMeid = null)
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    var anchor = RequirePersonCore(parentMeid);
                    Person attach = anchor;
                    string other = null;
                    if (anchor.UpGx == 0)
                    {
                        var a = FindPersonCore(anchor.Upid);
                        if (a != null) { attach = a; other = anchor.Meid; }
                    }
                    if (other == null)
                    {
                        if (!string.IsNullOrWhiteSpace(otherParentMeid))
                            other = RequirePersonCore(otherParentMeid).Meid;
                        else
                            other = FirstSpouseMeidCore(attach.Meid);
                    }
                    if (other != null && other.Equals(attach.Meid, StringComparison.OrdinalIgnoreCase)) other = null;

                    var p = NewPersonShell(draft);
                    p.UpGx = female ? 2 : 1;
                    p.Upid = attach.Meid;
                    p.Muid = other ?? "";
                    p.DaiShu = attach.DaiShu + 1;
                    p.PaiHang = NextPaiHangCore(attach.Meid, null);
                    if (string.IsNullOrEmpty(p.Xing)) p.Xing = attach.Xing;
                    NormalizePerson(p);
                    _people.Add(p);
                    LogOp("为 " + attach.Ming + " 增加子女 " + p.Ming + (female ? "（女）" : "（男）"), OperationType.Create, p.Meid);
                    return p.Clone();
                });
            }
        }

        /// <summary>
        /// 给某人增加兄弟姐妹：与目标同父/母（UPID、MUID 相同），DaiShu 相同，PaiHang 续排；Xing 未给则继承目标。
        /// 目标是族根时，新成员作为另一个族根加入。若传入配偶行，则给其依附者增加兄弟姐妹。立即保存。
        /// </summary>
        public Person AddSibling(string personMeid, bool female = false, Person draft = null)
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    var person = RequirePersonCore(personMeid);
                    Person target = person;
                    if (person.UpGx == 0)
                    {
                        var a = FindPersonCore(person.Upid);
                        if (a != null) target = a;
                    }
                    var p = NewPersonShell(draft);
                    p.UpGx = female ? 2 : 1;
                    string parentId = Key(target.Upid);
                    if (parentId.Length == 0 || FindPersonCore(parentId) == null)
                    {
                        p.Upid = "";
                        p.Muid = "";
                        p.DaiShu = 1;
                        p.PaiHang = NextRootPaiHangCore();
                    }
                    else
                    {
                        p.Upid = parentId;
                        p.Muid = target.Muid ?? "";
                        p.DaiShu = target.DaiShu;
                        p.PaiHang = NextPaiHangCore(parentId, null);
                    }
                    if (string.IsNullOrEmpty(p.Xing)) p.Xing = target.Xing;
                    NormalizePerson(p);
                    _people.Add(p);
                    LogOp("为 " + target.Ming + " 增加兄弟姐妹 " + p.Ming + (female ? "（女）" : "（男）"), OperationType.Create, p.Meid);
                    return p.Clone();
                });
            }
        }

        // =====================================================================================
        // 删除
        // =====================================================================================

        /// <summary>
        /// 删除成员（默认级联）。立即保存并返回删除行数。
        /// <para><b>cascade = true</b>：删除本人 + 所有后代（沿 UPID 链）+ 各自配偶行；存活成员中 MUID 指向被删者的清空（""）。</para>
        /// <para><b>cascade = false</b>：只删除本人及其配偶行；直系子女挂到本人的父/母（UPID）下、PaiHang 续排，
        /// DaiShu 保持不变（可能需要随后调用 <see cref="RebuildGenerations"/>）；MUID 指向被删者的清空（""）。</para>
        /// </summary>
        public int DeletePerson(string meid, bool cascade = true)
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() => DeleteCore(meid, cascade), n => n > 0);
            }
        }

        private int DeleteCore(string meid, bool cascade)
        {
            var target = RequirePersonCore(meid);
            var all = _people.ToList();
            if (cascade)
            {
                var byParent = all.Where(x => Key(x.Upid).Length > 0)
                                  .ToLookup(x => Key(x.Upid), StringComparer.OrdinalIgnoreCase);
                var deleted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var stack = new Stack<string>();
                stack.Push(target.Meid);
                while (stack.Count > 0)
                {
                    string cur = stack.Pop();
                    if (!deleted.Add(cur)) continue;
                    foreach (var c in byParent[cur]) stack.Push(c.Meid);
                }
                _people.RemoveAll(x => deleted.Contains(x.Meid));
                foreach (var s in _people)
                    if (!string.IsNullOrEmpty(s.Muid) && deleted.Contains(s.Muid)) s.Muid = "";
                LogOp("删除分支 " + target.Ming + "（删除 " + deleted.Count + " 行）", OperationType.Delete, target.Meid);
                return deleted.Count;
            }
            else
            {
                var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { target.Meid };
                foreach (var s in _people)
                    if (s.UpGx == 0 && Key(s.Upid).Equals(target.Meid, StringComparison.OrdinalIgnoreCase))
                        removed.Add(s.Meid);
                var children = _people.Where(x => x.UpGx != 0 && Key(x.Upid).Equals(target.Meid, StringComparison.OrdinalIgnoreCase))
                                      .OrderBy(x => x.PaiHang).ThenBy(x => x.Id).ToList();
                var childIds = new HashSet<string>(children.Select(c => c.Meid), StringComparer.OrdinalIgnoreCase);

                _people.RemoveAll(x => removed.Contains(x.Meid));

                string newUpid = Key(target.Upid);
                if (newUpid.Length > 0 && FindPersonCore(newUpid) == null) newUpid = "";
                foreach (var c in children)
                {
                    string muid = c.Muid;
                    if (!string.IsNullOrEmpty(muid) && removed.Contains(muid)) muid = "";
                    int ph = NextPaiHangCore(newUpid, null);
                    c.Upid = newUpid;
                    c.PaiHang = ph;
                    c.Muid = muid;
                }
                foreach (var s in _people)
                {
                    if (childIds.Contains(s.Meid)) continue;
                    if (!string.IsNullOrEmpty(s.Muid) && removed.Contains(s.Muid)) s.Muid = "";
                }
                LogOp("删除成员 " + target.Ming + (removed.Count > 1 ? "（含配偶）" : ""), OperationType.Delete, target.Meid);
                return removed.Count;
            }
        }

        /// <summary>递归删除某成员及其全部后代（等于 DeletePerson(meid, true)）。立即保存并返回删除行数。</summary>
        public int DeleteBranch(string meid) => DeletePerson(meid, true);

        // =====================================================================================
        // 迁移
        // =====================================================================================

        /// <summary>
        /// 迁移分支：把 meid（及其全部后代）改挂到 newParentMeid 名下。立即保存。
        /// <list type="bullet">
        /// <item>newParentMeid 为 null/""：迁移为族根（UPID=""，MUID=""，DaiShu=1，PaiHang 排在族根末尾）。</item>
        /// <item>否则挂到 newParent 名下：UPID=newParent.MEID，MUID=newParent 的首位配偶（若 newParent 本身是配偶行，
        /// 则挂到其依附者名下、MUID 为该配偶），目标 DaiShu=newParent.DaiShu+1。</item>
        /// <item>整棵子树的 DaiShu 按同一差值平移；目标 PaiHang = 新兄弟姐妹中最大 PaiHang+1（可用 newPaiHang 指定）。</item>
        /// <item>不能挂到自己或自己的后代下面（抛 <see cref="ZupuDataException"/>）；配偶行不能单独迁移。</item>
        /// </list>
        /// 返回被迁移的行数（含后代/配偶）。
        /// </summary>
        public int MoveBranch(string meid, string newParentMeid, int? newPaiHang = null)
        {
            lock (_gate)
            {
                EnsureOpen();
                var target = RequirePersonCore(meid);
                if (target.UpGx == 0)
                    throw new ZupuDataException("配偶行不能单独迁移；请对本人调用 MoveBranch。");
                return Mutate(() =>
                {
                    Person newAnchor = null;
                    string muid = "";
                    if (!string.IsNullOrWhiteSpace(newParentMeid))
                    {
                        var np = RequirePersonCore(newParentMeid);
                        if (np.UpGx == 0)
                        {
                            var a = FindPersonCore(np.Upid);
                            if (a == null) throw new ZupuDataException("目标配偶行没有有效的依附者：MEID=" + np.Meid);
                            newAnchor = a;
                            muid = np.Meid;
                        }
                        else
                        {
                            newAnchor = np;
                            muid = FirstSpouseMeidCore(np.Meid) ?? "";
                        }
                    }

                    var byParent = _people.Where(x => Key(x.Upid).Length > 0)
                                          .ToLookup(x => Key(x.Upid), StringComparer.OrdinalIgnoreCase);
                    var subtree = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var stack = new Stack<string>();
                    stack.Push(target.Meid);
                    while (stack.Count > 0)
                    {
                        string cur = stack.Pop();
                        if (!subtree.Add(cur)) continue;
                        foreach (var c in byParent[cur]) stack.Push(c.Meid);
                    }
                    if (newAnchor != null && subtree.Contains(newAnchor.Meid))
                        throw new ZupuDataException("不能把分支迁移到它自己或它的后代下面：" + newAnchor.Ming + "（MEID=" + newAnchor.Meid + "）");
                    if (newAnchor != null && newAnchor.Meid.Equals(target.Meid, StringComparison.OrdinalIgnoreCase))
                        throw new ZupuDataException("不能把成员迁移到自己下面：" + target.Ming);

                    string newUpid = newAnchor == null ? "" : newAnchor.Meid;
                    int newDai = newAnchor == null ? 1 : newAnchor.DaiShu + 1;
                    int delta = newDai - target.DaiShu;
                    int ph = newPaiHang ?? NextPaiHangCore(newUpid, target.Meid);
                    if (ph <= 0) ph = 1;

                    target.Upid = newUpid;
                    target.Muid = muid;
                    target.DaiShu = newDai;
                    target.PaiHang = ph;

                    int moved = 1;
                    foreach (var x in _people)
                    {
                        if (!subtree.Contains(x.Meid)) continue;
                        if (x.Meid.Equals(target.Meid, StringComparison.OrdinalIgnoreCase)) continue;
                        x.DaiShu += delta;
                        moved++;
                    }
                    LogOp("迁移分支 " + target.Ming + " → " + (newAnchor == null ? "族根" : newAnchor.Ming) + "（" + moved + " 行）", OperationType.Move, target.Meid);
                    return moved;
                });
            }
        }

        // =====================================================================================
        // 世代 / 序号维护
        // =====================================================================================

        /// <summary>
        /// 重建世代与排行：从族根（UPID 为空或指向不存在的记录）按树 BFS：
        /// 族根 DaiShu=1、PaiHang 依次 1..n；子女 DaiShu=上级+1、PaiHang 按现有 (PaiHang, ID) 顺序重排为 1..n；
        /// 配偶 DaiShu=依附者+1（原库约定）、PaiHang=0。循环/游离节点按族根处理。不修改 ID、UPID、MUID。
        /// 事务式保存；返回实际改动的行数（幂等：再次调用返回 0 且不写盘）。
        /// </summary>
        public int RebuildGenerations()
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    var all = _people;
                    var origDai = new int[all.Count];
                    var origPai = new int[all.Count];
                    for (int i = 0; i < all.Count; i++) { origDai[i] = all[i].DaiShu; origPai[i] = all[i].PaiHang; }

                    var byMeid = new Dictionary<string, Person>(StringComparer.OrdinalIgnoreCase);
                    foreach (var x in all)
                        if (!string.IsNullOrEmpty(x.Meid)) byMeid[x.Meid] = x;

                    var kids = all.Where(x => x.UpGx != 0 && Key(x.Upid).Length > 0)
                                  .ToLookup(x => Key(x.Upid), StringComparer.OrdinalIgnoreCase);
                    var spouses = all.Where(x => x.UpGx == 0 && Key(x.Upid).Length > 0)
                                     .ToLookup(x => Key(x.Upid), StringComparer.OrdinalIgnoreCase);
                    var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var queue = new Queue<Person>();
                    int rootRank = 0;

                    Action drain = () =>
                    {
                        while (queue.Count > 0)
                        {
                            var n = queue.Dequeue();
                            int rank = 0;
                            foreach (var k in kids[n.Meid].OrderBy(x => x.PaiHang).ThenBy(x => x.Id))
                            {
                                if (!visited.Add(k.Meid)) continue;
                                k.DaiShu = n.DaiShu + 1;
                                k.PaiHang = ++rank;
                                queue.Enqueue(k);
                            }
                            foreach (var s in spouses[n.Meid].OrderBy(x => x.Id))
                            {
                                if (!visited.Add(s.Meid)) continue;
                                s.DaiShu = n.DaiShu + 1;   // 原库约定：配偶行世代 = 依附者 + 1
                                s.PaiHang = 0;
                                queue.Enqueue(s);
                            }
                        }
                    };

                    var roots = all.Where(x => Key(x.Upid).Length == 0 || !byMeid.ContainsKey(Key(x.Upid)))
                                   .OrderBy(x => x.PaiHang).ThenBy(x => x.Id).ToList();
                    foreach (var r in roots)
                    {
                        if (!visited.Add(r.Meid)) continue;
                        r.DaiShu = 1;
                        r.PaiHang = ++rootRank;
                        queue.Enqueue(r);
                        drain();
                    }
                    foreach (var x in all.Where(x => !visited.Contains(x.Meid))
                                         .OrderBy(x => x.DaiShu).ThenBy(x => x.PaiHang).ThenBy(x => x.Id).ToList())
                    {
                        if (!visited.Add(x.Meid)) continue;
                        x.DaiShu = 1;
                        x.PaiHang = ++rootRank;
                        queue.Enqueue(x);
                        drain();
                    }

                    int changed = 0;
                    for (int i = 0; i < all.Count; i++)
                    {
                        var x = all[i];
                        if (x.DaiShu == origDai[i] && x.PaiHang == origPai[i]) continue;
                        changed++;
                    }
                    LogOp("重建世代/排行：更新 " + changed + " 人", OperationType.Rebuild, null);
                    return changed;
                }, changed => changed > 0);
            }
        }

        /// <summary>
        /// 把 ID 按现有 ID 升序重排为 1..N（保持相对顺序；不改变 MEID/关系/其它字段）。一般无需调用：新增时 ID 本来就取
        /// MAX+1。返回被改动的行数；已连续时返回 0 且不写盘。
        /// </summary>
        public int RenumberIds()
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    var ordered = _people.OrderBy(x => x.Id).ThenBy(x => x.CJtime).ThenBy(x => x.Meid, StringComparer.OrdinalIgnoreCase).ToList();
                    int changed = 0;
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        int want = i + 1;
                        if (ordered[i].Id == want) continue;
                        ordered[i].Id = want;
                        changed++;
                    }
                    LogOp("重排序号：更新 " + changed + " 人", OperationType.Rebuild, null);
                    return changed;
                }, changed => changed > 0);
            }
        }

        /// <summary>清空 tb_zongpu 全部成员（危险操作；不清谱书信息/用户/日志）。立即保存并返回删除行数；空库时返回 0 且不写盘。</summary>
        public int ClearPeople()
        {
            lock (_gate)
            {
                EnsureOpen();
                return Mutate(() =>
                {
                    int n = _people.Count;
                    _people.Clear();
                    LogOp("清空族员表：删除 " + n + " 行", OperationType.Clear, null);
                    return n;
                }, n => n > 0);
            }
        }

        // =====================================================================================
        // 谱书信息（tb_zongpu_info）
        // =====================================================================================

        /// <summary>读取一条谱书信息（默认 ZpID="1"）；不存在返回 null。</summary>
        public ZupuInfo LoadInfo(string zpId = "1")
        {
            lock (_gate)
            {
                EnsureOpen();
                return FindInfoCore(zpId)?.Clone();
            }
        }

        private ZupuInfo FindInfoCore(string zpId)
        {
            string id = (zpId ?? "").Trim();
            if (id.Length == 0) return null;
            foreach (var i in _infos)
                if (string.Equals((i.ZpID ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase)) return i;
            return null;
        }

        /// <summary>
        /// 保存谱书信息：按 ZpID 更新全部 13 个字段；不存在则新增一行。整行写入（先 LoadInfo 再改），ZpID 不能为空。
        /// 立即保存（meta.行数.谱书信息 同步更新）。
        /// </summary>
        public void SaveInfo(ZupuInfo info)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));
            lock (_gate)
            {
                EnsureOpen();
                Mutate(() =>
                {
                    var copy = info.Clone();
                    NormalizeInfo(copy);
                    string zpId = (copy.ZpID ?? "").Trim();
                    if (zpId.Length == 0) throw new ZupuDataException("谱书信息 ZpID 不能为空。");
                    copy.ZpID = zpId;
                    int idx = -1;
                    for (int i = 0; i < _infos.Count; i++)
                        if (string.Equals((_infos[i].ZpID ?? "").Trim(), zpId, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                    if (idx >= 0) _infos[idx] = copy; else _infos.Add(copy);
                    LogOp("保存谱书信息 ZpID=" + zpId + "（" + (copy.ZpMc ?? "") + "）", OperationType.Info, null);
                    return true;
                });
            }
        }

        // =====================================================================================
        // 用户表（tb_yh，可选表）
        // 登录功能已移除；若历史 JSON 中有该表，读写时按原样保留（见 LoadDocument / SaveCore）。
        // =====================================================================================

        // =====================================================================================
        // 操作日志（tb_CaoZuoRj，可选表）
        // =====================================================================================

        /// <summary>读取操作日志（按 ID 倒序，最新在前）；max &lt;= 0 表示不限条数。未写过日志时返回空列表。</summary>
        public List<OperationLog> GetOperationLog(int max = 500)
        {
            lock (_gate)
            {
                EnsureOpen();
                IEnumerable<OperationLog> q = _logs.OrderByDescending(l => l.ID);
                if (max > 0) q = q.Take(max);
                return q.Select(l => l.Clone()).ToList();
            }
        }

        private void LogOp(string description, short czlx, string meid)
        {
            if (!EnableOperationLog) return;
            InsertLogCore(description, czlx, meid);
        }

        private void InsertLogCore(string description, short czlx, string meid)
        {
            int id = _logs.Count == 0 ? 1 : _logs.Max(l => l.ID) + 1;
            _logs.Add(new OperationLog
            {
                ID = id,
                Meid = meid ?? "",
                Miaosu = description ?? "",
                Rq = NowDateInt(),
                Czlx = czlx,
                YhID = CurrentUserId,
                IpDZ = "",
            });
            if (MaxOperationLogs > 0 && _logs.Count > MaxOperationLogs)
            {
                foreach (var old in _logs.OrderBy(l => l.ID).Take(_logs.Count - MaxOperationLogs).ToList())
                    _logs.Remove(old);
            }
        }

        // =====================================================================================
        // 工具
        // =====================================================================================

        private static int NowDateInt() => int.Parse(DateTime.Now.ToString("yyyyMMdd", Inv), Inv);

        private static string NewMeid() => "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";

        private static string Key(string s) => (s ?? "").Trim();

        /// <summary>规范化 MEID：去空白、补花括号、转大写；空则 null。</summary>
        internal static string NormMeid(string meid)
        {
            if (string.IsNullOrWhiteSpace(meid)) return null;
            string s = meid.Trim().ToUpperInvariant();
            if (!s.StartsWith("{", StringComparison.Ordinal)) s = "{" + s;
            if (!s.EndsWith("}", StringComparison.Ordinal)) s = s + "}";
            return s;
        }

        /// <summary>EDinfo 的创建者部分（第一个分号之前；无分号则整串）。</summary>
        private static string CreatorOf(string edinfo)
        {
            if (edinfo == null) return "";
            int i = edinfo.IndexOf(';');
            return i >= 0 ? edinfo.Substring(0, i) : edinfo;
        }

        private int NextIdCore()
        {
            int max = 0;
            foreach (var p in _people) if (p.Id > max) max = p.Id;
            return max + 1;
        }

        private int NextRootPaiHangCore()
        {
            int max = 0; bool any = false;
            foreach (var p in _people)
            {
                if (Key(p.Upid).Length != 0) continue;
                if (!any || p.PaiHang > max) { max = p.PaiHang; any = true; }
            }
            return any ? max + 1 : 1;
        }

        /// <summary>某父/母名下子女（UPGX&lt;&gt;0）的最大 PaiHang + 1；可排除某个 MEID（迁移时排除自身）。</summary>
        private int NextPaiHangCore(string parentMeid, string excludeMeid)
        {
            string parent = Key(parentMeid);
            int max = 0; bool any = false;
            foreach (var x in _people)
            {
                if (x.UpGx == 0) continue;
                if (!string.Equals(Key(x.Upid), parent, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(excludeMeid) && string.Equals(x.Meid, excludeMeid, StringComparison.OrdinalIgnoreCase)) continue;
                if (!any || x.PaiHang > max) { max = x.PaiHang; any = true; }
            }
            return any ? max + 1 : 1;
        }

        /// <summary>某人的首位配偶（UPGX=0 且 UPID=该人，按 ID 最小）；没有则 null。</summary>
        private string FirstSpouseMeidCore(string anchorMeid)
        {
            if (string.IsNullOrEmpty(anchorMeid)) return null;
            string best = null; int bestId = int.MaxValue;
            foreach (var x in _people)
            {
                if (x.UpGx != 0) continue;
                if (!string.Equals(Key(x.Upid), anchorMeid, StringComparison.OrdinalIgnoreCase)) continue;
                if (x.Id < bestId) { bestId = x.Id; best = x.Meid; }
            }
            return best;
        }

        /// <summary>新建记录的外壳：克隆草稿并填好技术字段（MEID/ID/CJtime/EDtime/EDinfo/默认空串）。</summary>
        private Person NewPersonShell(Person draft)
        {
            var p = draft != null ? draft.Clone() : new Person();
            p.Meid = NewMeid();
            p.Id = NextIdCore();
            p.CJtime = JsonDate.NowStamp();
            p.EDtime = 0;
            p.EDinfo = EditorName + ";";
            if (string.IsNullOrEmpty(p.Ming)) p.Ming = DefaultNewName;
            NormalizePerson(p);
            return p;
        }

        /// <summary>从谱书信息推断族根姓氏：Xing="袁氏" → "袁"。</summary>
        private string GuessXing()
        {
            try
            {
                var info = FindInfoCore(DefaultInfoZpId);
                string x = info == null ? "" : (info.Xing ?? "").Trim();
                if (x.Length == 0) return "";
                if (x.Length > 1 && x.EndsWith("氏", StringComparison.Ordinal)) x = x.Substring(0, x.Length - 1);
                return x;
            }
            catch
            {
                return "";
            }
        }
    }
}
