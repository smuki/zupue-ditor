using System;

namespace ZupuEditor.Data
{
    /// <summary>
    /// 一条族员记录，对应 Access 表 <c>tb_zongpu</c> 的全部 40 列（列名 → PascalCase 属性）。
    /// 字符串属性为 <c>null</c> 表示数据库 NULL，<c>""</c> 表示空串（原库两种都有，逐格保留）。
    /// </summary>
    public sealed class Person
    {
        // ---- 技术字段 ----
        /// <summary>MEID：记录唯一标识，形如 {XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX}（大写、带花括号）。</summary>
        public string Meid { get; set; }
        /// <summary>UPID：父/母（树上的“上级”）记录的 MEID。族根为 ""；配偶行的 UPID 为其依附者。</summary>
        public string Upid { get; set; }
        /// <summary>ID：整数序号（新增时取 MAX(ID)+1；编辑/迁移/重建世代均不改 ID）。</summary>
        public int Id { get; set; }

        // ---- 人名 ----
        /// <summary>Ming：姓名。</summary>
        public string Ming { get; set; }
        /// <summary>ZiHao：字号。</summary>
        public string ZiHao { get; set; }
        /// <summary>DaiShu：世代（族根 = 1，子女 = 上级 + 1，配偶 = 依附者 + 1；原库约定：配偶行与子女同为“上级+1”）。</summary>
        public int DaiShu { get; set; }
        /// <summary>ZiBei：字辈。</summary>
        public string ZiBei { get; set; }
        /// <summary>PaiHang：同父/母子女中的排行（1..n，男女混排，按出生次序）；配偶恒为 0。</summary>
        public int PaiHang { get; set; }
        /// <summary>UPGX：与上关系。0 = 配偶，1 = 男，2 = 女。</summary>
        public int UpGx { get; set; }
        /// <summary>MUID：另一亲（对子女即母亲）的 MEID；配偶行与族根为 null。</summary>
        public string Muid { get; set; }

        // ---- 生卒 / 生平 ----
        /// <summary>ShengRiA：生辰公历（年，double）。</summary>
        public double ShengRiA { get; set; }
        /// <summary>ShengRiB：生辰农历文本（如 "1977年八月"）。</summary>
        public string ShengRiB { get; set; }
        /// <summary>JuDi：居地。</summary>
        public string JuDi { get; set; }
        /// <summary>MoTxt：卒（文本）。</summary>
        public string MoTxt { get; set; }
        /// <summary>MoRiA：卒年（公历，double）。</summary>
        public double MoRiA { get; set; }
        /// <summary>MoRiB：卒（农历文本）。</summary>
        public string MoRiB { get; set; }
        /// <summary>ZangDi：葬地。</summary>
        public string ZangDi { get; set; }
        /// <summary>ZhiYe：职业。</summary>
        public string ZhiYe { get; set; }
        /// <summary>GrXX：个人信息（自由文本）。</summary>
        public string GrXX { get; set; }
        /// <summary>JianJie：备注（自由文本）。</summary>
        public string JianJie { get; set; }
        /// <summary>XueYuan：学源。</summary>
        public int XueYuan { get; set; }
        /// <summary>WeiWang：威望（定点小数）。</summary>
        public decimal WeiWang { get; set; }
        /// <summary>Qx：权限。</summary>
        public int Qx { get; set; }
        /// <summary>Pwd：成员密码。</summary>
        public string Pwd { get; set; }
        /// <summary>TreeBn：树标记（短整数）。</summary>
        public short TreeBn { get; set; }
        /// <summary>BiaoJi：标记（自由文本）。</summary>
        public string BiaoJi { get; set; }
        /// <summary>Xing：姓（子女继承上级的姓；配偶为娘家姓，可为 null）。</summary>
        public string Xing { get; set; }
        /// <summary>XiaoZhu：小注（自由文本）。</summary>
        public string XiaoZhu { get; set; }
        /// <summary>UNID：通用标识。</summary>
        public string UNID { get; set; }
        /// <summary>EDinfo：编辑者信息，约定为 "创建者;最后修改者"（如 "VbsUser;VbsUser"）。</summary>
        public string EDinfo { get; set; }
        /// <summary>CJtime：创建时间，格式 yyyymmdd.hhmmss 的 double（如 20260223.191333）；未知为 0。</summary>
        public double CJtime { get; set; }
        /// <summary>EDtime：最后修改时间，格式同 CJtime；从未修改过为 0。</summary>
        public double EDtime { get; set; }
        /// <summary>BiaoQian：标签。</summary>
        public string BiaoQian { get; set; }
        /// <summary>TreeBn2：树标记 2（可空）。</summary>
        public int? TreeBn2 { get; set; }
        /// <summary>zz：辅助短整数（可空）。</summary>
        public short? Zz { get; set; }
        /// <summary>Txt1：备注 1。</summary>
        public string Txt1 { get; set; }
        /// <summary>Txt2：备注 2。</summary>
        public string Txt2 { get; set; }
        /// <summary>Txt3：备注 3。</summary>
        public string Txt3 { get; set; }
        /// <summary>Num1：数值 1（可空）。</summary>
        public int? Num1 { get; set; }
        /// <summary>Num2：数值 2（可空）。</summary>
        public double? Num2 { get; set; }

        /// <summary>是否配偶行（UPGX = 0）。</summary>
        public bool IsSpouse => UpGx == 0;
        /// <summary>浅拷贝（全部为值类型/字符串，等同深拷贝）。</summary>
        public Person Clone() => (Person)MemberwiseClone();

        public override string ToString() => $"{Ming} (ID={Id}, 世={DaiShu}, UPGX={UpGx})";
    }

    /// <summary>谱书信息，对应 <c>tb_zongpu_info</c>（14 列）。</summary>
    public sealed class ZupuInfo
    {
        /// <summary>ZpID：谱书编号（文本主键，如 "1"、"2"）。</summary>
        public string ZpID { get; set; }
        /// <summary>Xing：姓氏（如 "袁氏"）。</summary>
        public string Xing { get; set; }
        /// <summary>zpMc：谱名。</summary>
        public string ZpMc { get; set; }
        /// <summary>BangBen：版本/榜本。</summary>
        public string BangBen { get; set; }
        /// <summary>CjRq：创建日期。</summary>
        public string CjRq { get; set; }
        /// <summary>XgRq：修改日期。</summary>
        public string XgRq { get; set; }
        /// <summary>CjR：创建人。</summary>
        public string CjR { get; set; }
        /// <summary>YhID：所属用户。</summary>
        public int YhID { get; set; }
        /// <summary>ZiBeiPaiHang：字辈派行（分号分隔）。</summary>
        public string ZiBeiPaiHang { get; set; }
        /// <summary>ZpJianJie：谱书简介。</summary>
        public string ZpJianJie { get; set; }
        /// <summary>ID：序号。</summary>
        public int ID { get; set; }
        /// <summary>txt1：地名 / 版心文字 1。</summary>
        public string Txt1 { get; set; }
        /// <summary>txt2：堂号 / 版心文字 2。</summary>
        public string Txt2 { get; set; }
        /// <summary>txt3：版心文字 3。</summary>
        public string Txt3 { get; set; }

        /// <summary>浅拷贝（全部为值类型/字符串，等同深拷贝）。</summary>
        public ZupuInfo Clone() => (ZupuInfo)MemberwiseClone();
    }

    /// <summary>用户账号，对应 <c>tb_yh</c>（15 列）。</summary>
    public sealed class User
    {
        /// <summary>YhID：用户编号。</summary>
        public int YhID { get; set; }
        /// <summary>YhMC：用户名（登录名）。</summary>
        public string YhMC { get; set; }
        /// <summary>PWD：密码的 MD5 十六进制串（原库为大写）。</summary>
        public string PWD { get; set; }
        /// <summary>IsAdd：允许新增（Access 布尔，-1 = 真）。</summary>
        public int IsAdd { get; set; }
        /// <summary>IsEdit：允许修改（Access 布尔，-1 = 真）。</summary>
        public int IsEdit { get; set; }
        /// <summary>IsDel：允许删除（Access 布尔，-1 = 真）。</summary>
        public int IsDel { get; set; }
        /// <summary>IsLook：允许查看（Access 布尔，-1 = 真）。</summary>
        public int IsLook { get; set; }
        /// <summary>IsOther：其它权限（文本）。</summary>
        public string IsOther { get; set; }
        /// <summary>IsAdmin：是否管理员（1 = 是）。</summary>
        public int IsAdmin { get; set; }
        /// <summary>ZpUid：关联谱书。</summary>
        public string ZpUid { get; set; }
        /// <summary>shuzi01：数值 1。</summary>
        public int Shuzi01 { get; set; }
        /// <summary>shuzi02：数值 2。</summary>
        public int Shuzi02 { get; set; }
        /// <summary>txt01：文本 1。</summary>
        public string Txt01 { get; set; }
        /// <summary>txt02：文本 2。</summary>
        public string Txt02 { get; set; }
        /// <summary>zuID：组编号。</summary>
        public int ZuID { get; set; }

        /// <summary>是否管理员（IsAdmin != 0）。</summary>
        public bool IsAdminUser => IsAdmin != 0;
        /// <summary>浅拷贝（全部为值类型/字符串，等同深拷贝）。</summary>
        public User Clone() => (User)MemberwiseClone();
        public override string ToString() => $"{YhMC} (YhID={YhID}{(IsAdminUser ? ", 管理员" : "")})";
    }

    /// <summary>操作日志，对应 <c>tb_CaoZuoRj</c>（原库为空表，由 <see cref="ZupuRepository.EnableOperationLog"/> 开启后写入）。</summary>
    public sealed class OperationLog
    {
        /// <summary>ID：序号。</summary>
        public int ID { get; set; }
        /// <summary>Meid：相关成员 MEID。</summary>
        public string Meid { get; set; }
        /// <summary>miaosu：操作描述。</summary>
        public string Miaosu { get; set; }
        /// <summary>rq：日期（yyyyMMdd 整数）。</summary>
        public int Rq { get; set; }
        /// <summary>czlx：操作类型代码（1 新增、2 修改、3 删除、4 迁移、5 重建世代、6 清空、7 谱书信息、8 用户、9 其它）。</summary>
        public short Czlx { get; set; }
        /// <summary>yhid：操作用户编号（0 = 未指定）。</summary>
        public int YhID { get; set; }
        /// <summary>IpDZ：IP 地址（可空）。</summary>
        public string IpDZ { get; set; }

        /// <summary>浅拷贝（全部为值类型/字符串，等同深拷贝）。</summary>
        public OperationLog Clone() => (OperationLog)MemberwiseClone();
    }
}
