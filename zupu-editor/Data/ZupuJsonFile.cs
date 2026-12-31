using System;
using System.IO;

namespace ZupuEditor.Data
{
    /// <summary>
    /// 面向“新建族谱”界面的便捷文件助手（不抛异常，返回错误文本）。
    /// 实际创建逻辑在 <see cref="ZupuRepository.CreateNew"/>。
    /// </summary>
    public static class ZupuJsonFile
    {
        /// <summary>
        /// 新建一个空的族谱 JSON 文件。
        /// <list type="bullet">
        /// <item><paramref name="path"/>：目标路径。<b>没有扩展名时自动补 ".json"</b>（如 "D:\族谱\新谱" → "D:\族谱\新谱.json"）；
        /// 父目录不存在会自动创建。</item>
        /// <item>若目标文件已存在则覆盖（旧内容备份为 <c>&lt;file&gt;.bak</c>）。</item>
        /// <item><paramref name="xing"/> / <paramref name="zpMc"/>：谱书信息里的姓 / 谱名；zpMc 为空时用 "家谱"，Xing 为空时留空
        /// （之后可在“族谱信息”里改，或 AddRoot 时传 Xing）。</item>
        /// <item>内容：空族员表（0 人，不自动建族根）+ 一条谱书信息（ZpID="1"）；格式与 archive/zupu_*.json 相同。</item>
        /// </list>
        /// </summary>
        /// <param name="createdPath">成功时为实际创建/覆盖的文件的完整路径；失败时为 null。</param>
        /// <returns>成功返回 <c>null</c>；失败返回可直接显示给用户的错误信息（不抛异常）。</returns>
        public static string CreateNew(string path, out string createdPath, string xing = null, string zpMc = null)
        {
            createdPath = null;
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return "请选择要新建的族谱文件路径。";
                string p = path.Trim().Trim('"');
                if (Path.GetExtension(p).Length == 0) p += ".json";
                string full = Path.GetFullPath(p);
                using (var repo = ZupuRepository.CreateNew(full, xing, zpMc))
                {
                    // 仅创建并立即关闭（文件已落盘）
                }
                createdPath = full;
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
