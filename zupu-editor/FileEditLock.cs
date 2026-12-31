using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ZupuEditor;

/// <summary>
/// 同一族谱文件的编辑锁：用命名 Mutex 防止两个 ZupuEditor 进程同时编辑同一文件。
/// 只覆盖“打开/切换文件”的检查；保存时仍有 SHA-256 冲突检测兜底（第二个实例可以选择继续查看）。
/// </summary>
internal sealed class FileEditLock : IDisposable
{
    private Mutex _mutex;
    private bool _disposed;

    private FileEditLock(Mutex mutex) { _mutex = mutex; }

    /// <summary>尝试获取路径对应的进程间锁；已被其它进程/线程持有时返回 null。</summary>
    public static FileEditLock TryAcquire(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string full;
        try { full = Path.GetFullPath(path); } catch { full = path; }
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant())));
        Mutex mutex = null;
        try
        {
            mutex = new Mutex(false, "Local\\ZupuEditor.Edit." + hash.Substring(0, 32));
            bool owned;
            try { owned = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { owned = true; }
            if (!owned) { mutex.Dispose(); return null; }
            return new FileEditLock(mutex);
        }
        catch
        {
            mutex?.Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _mutex.ReleaseMutex(); } catch { /* 已不属于当前线程时忽略 */ }
        try { _mutex.Dispose(); } catch { }
    }
}
