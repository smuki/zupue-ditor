using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>
/// 新建 JSON 族谱文件：写入由本软件的本地数据层 ZupuEditor.Data 完成（默认谱名“家谱”、姓为空，保存时自动备份 .bak）。
/// 这里只做路径规范化、目录创建与错误信息包装，供主界面「新建族谱…」调用。
/// </summary>
public static class ZupuJsonFile
{
    /// <summary>
    /// 新建一个空白族谱 JSON。成功返回 null 并通过 createdPath 返回最终路径；失败返回错误消息。
    /// 实际实现：<c>ZupuEditor.Data.ZupuJsonFile.CreateNew(path, out createdPath, xing, zpMc)</c>。
    /// 默认谱名“家谱”、姓为空（之后可在「族谱」中修改）。
    /// </summary>
    public static string CreateNew(string path, out string createdPath)
    {
        createdPath = null;
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return Loc.T("new.err.createPath");
            path = Path.GetFullPath(path.Trim().Trim('"'));
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += ".json";
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var err = ZupuEditor.Data.ZupuJsonFile.CreateNew(path, out string finalPath);
            if (!string.IsNullOrEmpty(err)) return err;
            createdPath = string.IsNullOrEmpty(finalPath) ? path : finalPath;
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
