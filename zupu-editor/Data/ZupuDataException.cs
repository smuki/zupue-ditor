using System;

namespace ZupuEditor.Data
{
    /// <summary>
    /// 族谱数据层的统一业务异常。消息为中文，
    /// <see cref="Exception.InnerException"/> 保留原始异常（如有），便于诊断。
    /// </summary>
    public class ZupuDataException : Exception
    {
        public ZupuDataException(string message) : base(message) { }
        public ZupuDataException(string message, Exception innerException) : base(message, innerException) { }
    }
}
