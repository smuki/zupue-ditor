using System.Runtime.CompilerServices;

// 自动化测试工程（software/ZupuEditor.Tests）需要访问 PdfExporter / PdfCli / Snapshot 等 internal 类型。
[assembly: InternalsVisibleTo("ZupuEditor.Tests")]
