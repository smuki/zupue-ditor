# 族谱 · 族谱简易编辑器（ZupuEditor）

**给自家修谱、整理世系、打印族谱用的 Windows 桌面软件。** 打开就能录入，族谱数据保存在自己的电脑里，不需要注册账号、不需要联网、不需要安装数据库；整理好之后可以直接导出可打印的 PDF 谱书，也可以把程序和族谱文件一起放进 U 盘，换台电脑接着用。

> 想使用软件？看下面「快速上手」和「功能介绍」就够了。
> 想自己编译、配置自动构建或使用命令行批量出谱？请跳到文末「开发者与高级用法」。

---

## 我能用它做什么

- **从始祖开始，把一家人整理成一棵世系树**：右键就能添加始祖、配偶、儿子、女儿、兄弟、姐妹，世代和排行由软件自动维护，一眼看清家族脉络。
- **为每位族员建立详细档案**：姓名、字号别称、字辈、排行、生辰与卒殁（公历 + 农历）、葬地、居住地、职业、个人信息、简介、小注等，资料记得全、找得快。
- **填公历，自动算农历**：生辰或卒殁填 `1990-05-12` 这样的日期，自动换算成「一九九〇年四月十八」；也可以手工改成「失考」等备注，不会被覆盖。
- **给整部族谱立档**：姓氏、谱名、版本/榜本、主编人、字辈排行、地名、堂号、族谱简介都能记录和显示。
- **快速找人、整理资料**：按姓名、字号或简介搜索定位；做个人名片、用文本文件批量导入导出资料、统计人数与世代。
- **导出可打印的 PDF 谱书**：7 种排版样式（传统竖排、欧式、苏式、宝塔式、人物小传等），字体已内置，打印或发给族人都不怕缺字。
- **整理与纠错不慌**：支系迁移、重设世代、重排序号、批量删除都有确认步骤，改错了也能用备份找回。
- **数据安全有保障**：每次保存自动生成 `.bak` 备份；文件万一损坏，启动时可一键从备份恢复。

## 先看一个例子：汉高祖刘邦族谱

![族谱世系效果预览](examples/族谱效果预览.png)

仓库自带一份可以直接打开编辑的示例 [刘邦族谱.json](examples/刘邦族谱.json)：以汉高祖刘邦家族为主线，从刘太公刘煓到汉宣帝刘询，收录 **8 代、46 人（含 12 位配偶）**，包含兄弟支系、多位配偶、子女与女儿、爵位与生平简介。另有软件本身导出的印刷版示例 [刘邦族谱-示例.pdf](examples/刘邦族谱-示例.pdf)（原版表格，4 页），可直接查看导出效果。

想亲手体验：

1. 打开软件 → **主菜单 → 打开族谱…** → 选择 `examples/刘邦族谱.json`；
2. 在右侧世系树点选任意族员，左侧即显示其详细档案；试着改一处再点「保存」（软件会自动生成 `.bak`，放心试）；
3. 用左栏搜索框查「刘彻」「吕雉」；或到 **主菜单 → 导出族谱 PDF**，分别选「传统竖排谱」「苏式垂珠图」「宝塔式支系总图」，对比不同谱书样式。

> 示例依据《史记》《汉书》等常见记载整理，为便于演示，部分支系与配偶从略；字辈排行与堂号为演示内容，并非完整历史谱牒。

## 快速上手

### 第一步：下载与启动

1. 下载可执行程序（二选一）：
   - **从 [Actions 自动构建](https://github.com/smuki/zupue-ditor/actions) 直接下载**（每次推送代码自动生成，进入最新一次成功运行，在页面底部 Artifacts 中下载）：
     - `ZupuEditor-native-x86` / `ZupuEditor-native-x64`：内含**免运行时的单文件 `ZupuEditor-native-win-x86.exe` / `ZupuEditor-native-win-x64.exe`**，下载后直接双击即可，**推荐**；
     - `ZupuEditor-win-x86`：普通版压缩包，需要电脑已安装 32 位 .NET 11 桌面运行时。
   - **从 [Releases](https://github.com/smuki/zupue-ditor/releases) 下载**：每次推送代码后会自动更新「自动构建（最新版）」（`auto-build` 预发布），上述 `.exe` 与 `.zip` 直接挂在 Release 页面，无需进 Actions 找 Artifacts；正式版本标签 `v*` 的 Release 会长期保留。
2. 单文件版直接双击 `.exe`；压缩包版先解压再双击 `ZupuEditor.exe`。无需安装、无需登录，直接进主界面。
3. 第一次启动会自动新建一份空白族谱 `zupu.json`，不用自己建文件。

### 第二步：认识界面

| 区域 | 用途 |
| --- | --- |
| **顶部工具条** | ☰「主菜单」集中了打开/新建/导出/备份/配置等全部功能；旁边是「保存」按钮和当前人数状态 |
| **左侧资料栏** | 显示并编辑当前选中族员的各项资料；最上方是「搜索族员…」输入框 |
| **右侧世系树** | 按世代和排行展示全体族人；在树上点**鼠标右键**可新增、迁移、删除、查看名片 |

### 第三步：录入第一位族员

1. 在右侧世系树空白处**点右键 → 新增始祖**，输入姓名、排行等资料，点顶部「保存」。
2. 选中这位始祖，右键选择「新增配偶」「新增儿子」或「新增女儿」，把家人依次添进去。
3. 软件会自动维持亲属关系：配偶挂在家长名下、与子女同辈；配偶名下不能再加配偶或子女；始祖没有兄弟姐妹。
4. 改完资料记得点「保存」。如果还没保存就点了别人，软件会先提醒你，避免白填。

## 功能介绍

### 族人增删查改

- **新增亲属**：在世系树中右键选中某人，可新增其配偶、兄弟、姐妹、儿子、女儿；空白处右键可「新增始祖」（需要输入大写 `OK` 防误操作）。
- **搜索族人**：左栏顶部输入姓名、字号或简介等关键词，右侧树会即时过滤；按回车定位第一个结果，按 Esc 清空搜索。
- **删除**：右键删除单个族员；若其名下还有后人，会提示批量删除人数并要求输入大写 `OK` 确认。
- **迁移支系**：把某位族人连同配偶和全部后代一起迁到另一位族人名下，世代和排行自动重算，适合修谱时纠正支系归属。
- **其他整理**：重设根祖世代（后辈世代随之增减）、按现有顺序重排序号、清空全部族员、数据统计、消息 / 操作记录。
- **文本导入 / 导出**：以「字段：值」每行一项的格式导出族员资料，改好后再导入，或与其他文本文件交换内容。
- **个人名片**：查看某位族人的简要资料，并可一键复制为文本，方便发到家族群。

### 族员档案都记些什么

| 类别 | 字段 |
| --- | --- |
| 基本身份 | 姓名、姓氏、字号别称、世代、排行、与上关系（配 / 子 / 女）、字辈、母(父)、贡献积分 |
| 生卒生平 | 生辰公历 / 农历、居住地、卒殁标识 / 公历 / 农历、葬地、职业 |
| 补充资料 | 个人信息、小注、简介、更新时间等 |

- **公历与农历**：公历可以只填年份（`1990`）、年-月（`1990-05`）或年-月-日（`1990-05-12`），也支持 `1990年5月12日`；填写后自动换算出农历（如 `1990-05-12` → 一九九〇年四月十八），仍可手工修改。
- **常用值自动记忆**：字号别称、卒殁标识、卒殁农历、葬地、职业、居住地等下拉框会收集之前填过的内容，下次直接挑选，不用重复输入。
- 姓名不能为空，排行需填数字；保存时软件会帮你检查。

### 族谱信息与外观设置

- **主菜单 → 族谱信息…**：填写姓氏、谱名、版本 / 榜本、主编人、字辈排行（用英文半角分号 `;` 分隔）、地名、堂号、族谱简介。
- **主菜单 → 配置…**：调整世系树的字号和行距，立即生效；选择导出 PDF 的正文字体与姓名/简介字体。默认使用内置宋体/楷体子集（PDF 体积小、不依赖系统字体）；也可以选宋体、楷体、黑体、微软雅黑、仿宋，PDF 会相应变大。设置可随时「恢复默认」。

### 导出 PDF 谱书与名册

**主菜单 → 导出族谱 PDF** 中提供 7 种版式，按家族需要挑选：

| 版式 | 特点与适用场景 |
| --- | --- |
| 原版表格 | 经典五列表格，适合存档和逐条核对 |
| 传统竖排谱 | 从右向左竖排、按人物分栏，接近旧式谱牒 |
| 欧式五世一表 | 世代横向分格、同代由右向左，五世分页 |
| 苏式垂珠图 | 世代竖向展开，用连线表示父子血脉 |
| 宝塔式支系总图 | 一页总览各世人物和支系，适合放在卷首 |
| 牒记式人物小传 | 以人物为单位记录生平、子女和行引 |
| 现代阅读版 | 大姓名、宽松行距，适合做成家族纪念册 |

- **导出名册（CSV）**：导出族员明细表，可用 Excel / WPS 打开排序、筛选或打印名单。
- **备份族谱文件…**：随时把当前族谱另存一份，建议重要修改前先备份。
- **数据统计 / 消息**：查看族员总数、根祖数、最大世代、谱名、堂号、文件路径及最近操作记录。

### 数据放在哪里，会不会丢

- 族谱就是一个 `zupu.json` 文件，默认放在程序所在文件夹（或上次打开的位置），可以随意复制、备份、发给家人；软件会记住最近打开的 10 个文件。
- 若程序放在临时目录或所在文件夹不可写，数据会自动转到 `%LOCALAPPDATA%\ZupuEditor\`，防止「保存了却找不到」。
- **每次保存都会自动生成 `.bak` 备份**。如果族谱文件损坏打不开，启动时软件会询问是否用备份恢复；损坏的原文件会保留为 `.corrupt-时间`，不会直接丢弃。
- 同一份族谱同时只允许打开一个编辑窗口，避免两处修改互相覆盖。
- 从网络下载的程序首次运行若弹出 Windows 安全警告，软件会自动清除该标记，之后不再提示。

### 使用小问答

- **需要联网、注册或付费账号吗？** 不需要，所有录入和导出都在本机完成。
- **能把软件连同族谱放 U 盘随身用吗？** 可以。把 `ZupuEditor.exe` 和 `zupu.json` 放在同一个文件夹即可；用单文件原生版连运行环境都不用装。
- **导出 PDF 会有生僻字显示不出来吗？** 默认内置宋体/楷体子集覆盖常用汉字；遇到罕见字可在「配置」里改选系统字体。
- **一家人想分头整理怎么办？** 把 `zupu.json` 放网盘或定期互传即可；注意不要两个人同时编辑同一份文件，编辑前先沟通、勤备份。

---

# 开发者与高级用法

[![Build](https://github.com/smuki/zupue-ditor/actions/workflows/build.yml/badge.svg)](https://github.com/smuki/zupue-ditor/actions/workflows/build.yml)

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

该脚本会还原依赖、以 Release 构建托管版，并把可直接分发的压缩包输出到 `dist\ZupuEditor-win-x86.zip`。加 `-NativeAot` 可同时生成免运行时的单文件原生版：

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

产物位于 `zupu-editor\dist-native\win-x86\ZupuEditor.exe`（或 `win-x64`）；需本机安装 Visual Studio 的「使用 C++ 的桌面开发」/ Build Tools（MSVC 链接器）。

### 手动 csc 构建

`zupu-editor\build.ps1` / `build.cmd` 提供绕过 MSBuild、直接调用 Roslyn `csc.dll` 的备用构建方式，适用于 MSBuild 命名管道不可用的特殊环境；产物与 `dotnet build` 一致。

### 运行要求与启动参数

| 方式 | 运行要求 |
| --- | --- |
| 托管构建（`ZupuEditor.exe` / `ZupuEditor.dll`） | Windows 10/11 + **32 位 .NET 11 桌面运行时**（`Microsoft.WindowsDesktop.App 11.0`）；程序集为 32 位，不能用 64 位运行时直接运行 |
| Native AOT 单文件（`ZupuEditor.exe`） | Windows 10/11，**无需安装 .NET 运行时** |

```bat
ZupuEditor.exe [族谱.json]                 :: 打开指定 JSON 族谱
ZupuEditor.exe --settings                  :: 打开配置窗口
ZupuEditor.exe --help                      :: 打开使用说明窗口
ZupuEditor.exe --json zupu.json ...        :: 命令行导出模式（见下文）
```

## 命令行导出 PDF

传入 `--json` 参数时直接进入无界面批处理模式，适合自动化出谱与定期归档：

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

- **托管构建**：`windows-latest` 上使用 .NET 11 SDK 构建托管版并检查运行文件齐全，产出 `ZupuEditor-win-x86.zip`（需 32 位 .NET 11 桌面运行时）。
- **Native AOT 构建**：矩阵构建 `win-x86` 与 `win-x64` 免运行时单文件，并验证 exe 可直接导出 PDF；同时产出**独立 `.exe`** 与 `.zip`：`ZupuEditor-native-win-x86.exe`、`ZupuEditor-native-win-x64.exe`（不需要安装 .NET 运行时）。
- **每次构建自动发布**：推送到 `main`（或手动触发）构建成功后，自动把全部 `.exe` 与 `.zip` 更新到 [Releases](https://github.com/smuki/zupue-ditor/releases) 的「自动构建（最新版）」（tag `auto-build`，预发布），可直接下载可执行文件。
- **标签发布**：推送 `v*` 标签（如 `v1.0.0`）时，自动把全部 `.exe` 与 `.zip` 创建为正式版 GitHub Release 并生成更新说明。

打标签发布：

```bash
git tag v1.0.0
git push origin v1.0.0
```

Artifacts 保留 30 天；Release 中的交付物长期保留（每次推送会覆盖 `auto-build` 中的同名文件，正式版 `v*` 不会被覆盖）。

## 目录结构

```text
.
├── README.md                       # 本文档
├── examples/                       # 刘邦族谱示例（JSON 数据、预览图、导出 PDF）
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

## 许可

项目暂未附带 LICENSE 文件；如需开源授权，请由仓库所有者添加相应协议。
