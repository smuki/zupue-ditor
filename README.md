# 族谱 · 族谱简易编辑器（ZupuEditor）

一个运行于 Windows 的本地族谱录入、世系树浏览与谱书 PDF 排版导出工具。数据以纯 JSON 文件保存在本地，无需数据库、无需安装、无需账号密码；内置宋体/楷体字体子集，导出 PDF 时中文显示稳定，也可打包为免运行时的单文件原生程序。

[![Build](https://github.com/smuki/zupue-ditor/actions/workflows/build.yml/badge.svg)](https://github.com/smuki/zupue-ditor/actions/workflows/build.yml)

## 功能特性

### 族谱编辑
- **世系树浏览与搜索**：右侧树状展示世代、排行与亲属关系；顶部搜索框可按姓名/字号/简介实时过滤并定位族员。
- **族员增删改**：右键菜单新增始祖、配偶、兄弟、姐妹、儿子、女儿；支持删除单个节点或整条支系（批量删除需输入 `OK` 确认）、支系迁移（自动重算世代与排行）、重设根祖世代、重排序号、清空族谱。
- **完整资料字段**：姓名、姓氏、字号别称、世代、排行、与上关系、字辈、生辰/卒殁公历与农历、葬地、居住地、职业、个人信息、简介、小注、贡献积分、图片名片等；公历填年 / 年-月 / 年-月-日时自动换算农历（手填农历不会被覆盖）。
- **谱书信息**：姓氏、谱名、版本/榜本、创建与修改日期、主编人、字辈排行（分号分隔）、地名、堂号、简介。
- **辅助工具**：个人名片（可复制文本）、文本导入/导出（`字段：值` 格式）、消息与操作记录、数据统计、界面字号/行距与 PDF 字体配置、内置使用说明。

### 导出与备份
- **PDF 谱书导出**：7 种版式 —— 原版表格 `classic`、现代阅读版 `modern`、传统竖排谱 `traditional`、欧式五世一表 `oushi`、苏式垂珠图 `su`、宝塔式支系总图 `pagoda`、牒记式人物小传 `biography`；字体可选内置宋体/楷体子集（体积最小）或系统宋体/楷体/黑体/微软雅黑/仿宋。
- **CSV 名册**、**JSON 存档**、**分表数据仓库**（便于用 Git 管理谱书数据）、**数据体检**。
- **安全机制**：保存时自动生成 `.bak` 备份，启动时若 JSON 损坏可提示从备份恢复（损坏文件保留为 `.corrupt-时间`）；同一族谱文件同时只允许一个编辑窗口打开；首次启动自动清除下载文件的 `Zone.Identifier` 安全警告标记。

### 命令行模式（无界面批处理）
传入 `--json` 参数时直接进入 PDF 导出模式，不打开窗口，适合自动化出谱与定期归档。

## 运行环境

| 方式 | 运行要求 |
| --- | --- |
| 托管构建（`ZupuEditor.exe` / `ZupuEditor.dll`） | Windows 10/11 + **32 位 .NET 11 桌面运行时**（`Microsoft.WindowsDesktop.App 11.0`）；x86 程序也可用 64 位运行时通过 `dotnet ZupuEditor.dll` 运行 |
| Native AOT 单文件（`ZupuEditor.exe`） | Windows 10/11，**无需安装 .NET 运行时** |
| 本地构建 | .NET 11 SDK；构建 Native AOT 还需 Visual Studio 的「使用 C++ 的桌面开发」/ Build Tools（MSVC 链接器） |

## 快速开始

1. 从 [Releases](https://github.com/smuki/zupue-ditor/releases) 下载发布包并解压，或按下方步骤自行构建。
2. 双击 `ZupuEditor.exe` 启动（或在构建目录运行 `run.cmd`）。
3. 首次启动会自动新建空白族谱 `zupu.json`；在右侧世系树空白处右键选择「新增始祖」即可开始录入。

启动参数：

```bat
ZupuEditor.exe [族谱.json]                 :: 打开指定 JSON 族谱
ZupuEditor.exe --settings                  :: 打开配置窗口
ZupuEditor.exe --help                      :: 打开使用说明窗口
ZupuEditor.exe --json zupu.json ...        :: 命令行导出模式（见下文）
```

**数据文件在哪里**：默认使用上次打开的 `zupu.json`，否则依次查找程序目录、当前目录及上级目录中的 `zupu.json`。若程序位于临时目录或目录不可写，会自动改用 `%LOCALAPPDATA%\ZupuEditor\`。设置保存在程序目录 `ZupuEditor.settings.json`（不可写时退回 `%LOCALAPPDATA%\ZupuEditor\settings.json`）。

## 构建

### 一键构建（推荐）

在仓库根目录执行：

```bat
build.cmd
```

或在 PowerShell 中：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

该脚本会还原依赖、以 Release/x86 构建托管版，并把可直接分发的压缩包输出到 `dist\ZupuEditor-win-x86.zip`。加 `-NativeAot` 可同时生成免运行时的单文件原生版：

```powershell
.\build.ps1 -NativeAot            # 同时构建 win-x86 原生 exe
.\build.ps1 -NativeAot -Architecture x64
```

### 直接使用 dotnet CLI

```bash
dotnet restore zupu-editor/ZupuEditor.csproj
dotnet build zupu-editor/ZupuEditor.csproj -c Release
# 产物：zupu-editor/bin/Release/net11.0-windows/ZupuEditor.exe
```

### Native AOT 单文件（免 .NET 运行时）

```bat
zupu-editor\build-native.cmd
zupu-editor\build-native.cmd -Architecture x64
```

产物位于 `zupu-editor\dist-native\win-x86\ZupuEditor.exe`（或 `win-x64`）。

### 手动 csc 构建

`zupu-editor\build.ps1` / `build.cmd` 提供绕过 MSBuild、直接调用 Roslyn `csc.dll` 的备用构建方式，适用于 MSBuild 命名管道不可用的特殊环境；产物与 `dotnet build` 一致。

## 命令行导出 PDF

```bat
ZupuEditor.exe --json <族谱.json> [--out <输出.pdf>]
               [--root <名字|ID>] [--base <起始世代>] [--branch <支序号>] [--zp <ZpID>]
               [--style <classic|modern|traditional|oushi|su|pagoda|biography>]
               [--body-font <default|simsun|simkai|simhei|msyh|simfang>]
               [--name-font <default|simsun|simkai|simhei|msyh|simfang>]
               [--no-notes] [--snapshot <存档.json>] [--csv <明细.csv>]
               [--init-repo <目录>] [--validate] [--timestamp]
```

| 参数 | 说明 |
| --- | --- |
| `--json <路径>` | **必填**，族谱 JSON 文件；指定后进入命令行模式，不打开窗口 |
| `--out <路径>` | 输出 PDF，默认 `<JSON 同目录>\zupu.pdf` |
| `--style <样式>` | `classic` 原版表格（默认）、`modern` 现代阅读版、`traditional` 传统竖排谱、`oushi` 欧式五世一表、`su` 苏式垂珠图、`pagoda` 宝塔式支系总图、`biography` 牒记式人物小传 |
| `--body-font` / `--name-font` | 正文字体 / 姓名·简介字体：`default`（内置子集）、`simsun`、`simkai`、`simhei`、`msyh`、`simfang` |
| `--root` / `--base` / `--branch` / `--zp` / `--no-notes` | 导出起点、起始世代、支序号（标题标注）、谱书信息、省略简介 |
| `--snapshot <文件>` | 另存 JSON 存档；`{date}` 会替换为日期，`--timestamp` 在扩展名前附加时间戳 |
| `--csv <文件>` | 另存 CSV 明细表（同样支持 `{date}` / `--timestamp`） |
| `--init-repo <目录>` | 生成分表数据仓库，便于用 Git 管理族谱数据 |
| `--validate` | 数据体检；发现异常时退出码为 `2` |

示例：

```bat
ZupuEditor.exe --json zupu.json --out zupu.pdf --style oushi --validate
ZupuEditor.exe --json zupu.json --out archive\zupu.pdf --style classic --snapshot "archive\zupu_{date}.json" --csv "archive\zupu_{date}.csv" --timestamp
```

## 数据格式

族谱文件（如 `zupu.json`）为 UTF-8（无 BOM）JSON，格式标识 `zupu-clan-snapshot`、`schemaVersion: 2`。根对象由 `meta` 与 `表` 组成，每张表包含「说明」「字段」（中文键 ↔ 原库字段名/类型）和「行」：

| 表名 | 含义 |
| --- | --- |
| `tb_zongpu` | 族员主表（每人一条，含 40 列字段） |
| `tb_zongpu_info` | 谱书信息（谱名、姓氏、堂号、字辈等） |
| `tb_yh` | 用户账号与权限 |
| `tb_CaoZuoRj` | 操作日志 |

空值（NULL / 空串 / 数值 0）默认省略；「与上关系」「序号」的 `0` 具有业务语义，照常写出。可通过命令行 `--init-repo` 生成分表数据仓库，方便版本控制与协作。

## 自动构建（GitHub Actions）

`.github/workflows/build.yml` 在推送到 `main`、提交 PR 或手动触发时自动执行：

- **托管构建**：`windows-latest` 上使用 .NET 11 SDK 构建 `Release|x86`，运行命令行冒烟测试，产出 `ZupuEditor-win-x86.zip`。
- **Native AOT 构建**：矩阵构建 `win-x86` 与 `win-x64` 免运行时单文件，产出 `ZupuEditor-native-win-x86.zip` / `ZupuEditor-native-win-x64.zip`。
- **标签发布**：推送 `v*` 标签（如 `v1.0.0`）时，自动把全部压缩包创建为 GitHub Release 并生成更新说明。

打标签发布：

```bash
git tag v1.0.0
git push origin v1.0.0
```

构建产物在 Actions 运行页的 Artifacts 中下载，保留 30 天；Release 中的包长期保留。

## 目录结构

```text
.
├── README.md                       # 本文档
├── build.cmd / build.ps1           # 根目录一键构建与打包脚本
├── .github/workflows/build.yml     # GitHub Actions 自动构建与发布
└── zupu-editor/
    ├── ZupuEditor.csproj           # .NET 11 WinForms 工程（x86，PDFsharp）
    ├── Program.cs / MainForm.cs    # 入口与主界面
    ├── *Form.cs / Theme.cs         # 各功能对话框与主题
    ├── Data/                       # JSON 数据模型、仓储与格式定义
    ├── Pdf/                        # PDF 排版引擎、字体处理、命令行导出
    ├── Pdf/fonts/                  # 内置宋体/楷体子集与字体工具
    ├── assets/                     # 程序图标
    ├── build*.cmd / build*.ps1     # 工程内构建脚本
    └── run.cmd                     # 以 32 位 .NET 运行时启动
```

## 常见问题

- **启动时提示需要 .NET 运行时？** 托管版需要安装 [.NET 11 桌面运行时（x86）](https://dotnet.microsoft.com/download/dotnet/11.0)；不想装运行时请下载 Native AOT 版的单文件 exe。
- **族谱数据会丢吗？** 每次保存都会生成 `.bak` 备份；若 JSON 损坏，启动时可选择从备份恢复。建议定期使用「备份族谱文件」另存副本。
- **能多台电脑协作吗？** 数据是单个 JSON 文件，可配合网盘或 Git（使用 `--init-repo` 分表仓库）共享；同一文件不允许两个编辑窗口同时打开，协作前请先沟通。

## 许可

项目暂未附带 LICENSE 文件；如需开源授权，请由仓库所有者添加相应协议。
