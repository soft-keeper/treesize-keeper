# TreesizeKeeper

[![Windows Build](https://github.com/soft-keeper/treesize-keeper/actions/workflows/windows-build.yml/badge.svg)](https://github.com/soft-keeper/treesize-keeper/actions/workflows/windows-build.yml)

**简体中文** | [English](README_EN.md)

面向 Windows 的磁盘空间分析器，使用原生 WPF（C# 9 / .NET Framework 4.8）实现，复刻 TreeSize Free 中文版的核心体验：**快速扫描磁盘或文件夹，以树形表格查看空间占用、占比、文件与文件夹数量，并直接整理磁盘。**

| 项目 | 说明 |
| --- | --- |
| 当前版本 | **1.2.0** |
| 可执行文件 | `dist\TreesizeKeeper.exe`（需与同目录的 `TreesizeKeeper.exe.config` 一起分发） |
| 安装包 | `dist\TreesizeKeeper-Setup-1.2.0.exe`（Inno Setup 安装包，默认使用测试证书签名） |
| 运行环境 | Windows 10 / 11（.NET Framework 4.8 为系统自带组件，无需额外安装运行时） |
| 开发环境 | .NET SDK（本项目使用 .NET SDK 5.0.400 构建，目标框架 `net48`），无任何 NuGet 依赖 |
| 数据与隐私 | 完全离线运行；不上传任何数据；扫描过程只读，不会修改被扫描的文件 |
| 源代码仓库 | <https://github.com/soft-keeper/treesize-keeper> |
| 问题反馈 | <https://github.com/soft-keeper/treesize-keeper/issues> |

> 说明：TreesizeKeeper 是独立实现的兼容/复刻版本，与 JAM Software 无任何关联，不包含其任何代码、图标或其他资源。TreeSize 是 JAM Software 的商标。

---

## 目录

- [界面截图](#界面截图)
- [快速开始](#快速开始)
- [功能总览](#功能总览)
- [删除刷新机制](#删除刷新机制)
- [界面与快捷键](#界面与快捷键)
- [构建](#构建)
- [测试](#测试)
- [目录结构](#目录结构)
- [技术实现要点](#技术实现要点)
- [已知限制与设计边界](#已知限制与设计边界)
- [联系我们](#联系我们)
- [免责声明](#免责声明)

---

## 界面截图

### 主页

![TreesizeKeeper 主页](docs/screenshots/home.png)

### 扫描结果

![TreesizeKeeper 扫描结果](docs/screenshots/scan.png)

### 关于

![TreesizeKeeper 关于](docs/screenshots/about.png)

---

## 快速开始

1. 双击 `dist\TreesizeKeeper.exe` 启动（也可运行 `dist\TreesizeKeeper-Setup-1.2.0.exe` 安装后从开始菜单启动），主页会列出所有可用驱动器（带容量用量条）。
2. 点击任意驱动器卡片即可扫描；点击“选择目录… / 选择文件夹…”可按目录树浏览，并**勾选多个目录同时扫描**。
3. 也可以把文件夹直接拖进窗口，或使用命令行：

   ```bat
   TreesizeKeeper.exe "D:\some\folder"
   TreesizeKeeper.exe "D:\folderA" "E:\folderB"
   ```

4. 扫描完成后：
   - 点击列标题切换排序（默认按“已分配”降序）；
   - 单击行首箭头或双击目录行展开 / 折叠；
   - 右上角筛选框按名称实时过滤（支持 `*` 和 `?`）；
   - 右键表格行可打开、定位、复制路径、查看属性或移到回收站；
   - 通过“主页 / 更多功能”导出 CSV / JSON，或在“视图 / 扫描 / 选项”中调整列、单位、扫描范围。

> 程序把直接位于某个文件夹下的文件聚合为一个 `[N 个文件]` 分组（展开后可见单个文件），行为与原版 TreeSize 一致。

---

## 功能总览

### 扫描与统计

- Win32 `FindFirstFileExW`（`FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH`）直接枚举目录项，多线程工作池（最多 8 个线程）并行扫描，支持随时停止并保留部分结果
- 同时统计：
  - **大小**：逻辑大小（字节精确求和）
  - **已分配**：按所在卷簇大小向上取整；压缩 / 稀疏 / 重解析文件调用 `GetCompressedFileSizeW` 取实际分配值
  - **文件 / 文件夹**：递归计数（文件夹数不含自身）
  - **占上一层 %**：节点大小占父级大小的比例
  - **上次修改**：本地时间
- 真实卷信息：可用空间、总容量、簇大小、文件系统（NTFS / exFAT / ReFS 等）
- 支持本地磁盘、可移动磁盘、网络驱动器与 UNC 路径；支持长路径（`\\?\` 前缀 + 应用清单 `longPathAware`）
- 多目录扫描自动合并嵌套路径；多根目录使用虚拟根节点汇总
- 无权限目录自动跳过并计数；状态栏右下角显示跳过数量，以管理员身份运行可扫描更多系统目录

### 树形表格

- TreeSize 风格布局：名称列内置 **黄色渐变占比条**（长度 = 占父级比例），百分比列内置 **热力蓝灰占比条**
- 右侧列：已分配、文件计数、文件夹计数、占上一层 %、上次修改；名称列显示格式化的“大小前缀 + 名称”
- 任意列排序（名称 / 大小 / 已分配 / 文件 / 文件夹 / 百分比 / 修改时间），排序状态懒计算并按目录缓存
- 展开 / 折叠：展开全部（上限 50,000 行以保护内存）、展开一级、折叠全部、折叠到根
- 筛选：按名称包含匹配，支持 `*`、`?` 通配符；自动展开全部匹配分支并显示祖先；上限 100,000 节点 / 30,000 行，超出时给出截断提示
- 虚拟化行列表（`VirtualizingStackPanel` + 像素滚动 + 容器回收），大目录也能流畅滚动
- 完整键盘支持：方向键、Enter、空格、Delete、Ctrl+C、Ctrl+E、Ctrl+F、Ctrl+O、F5、Esc、Alt+←/→
- Ribbon 大图标按钮统一 82px 高、36px 图标槽与顶部对齐，两行标签使用 `BlockLineHeight` 固定行高，避免“已分配空间 / 文件计数 / 百分比 / 自动单位”等文字被裁剪

### 磁盘整理

- 打开文件 / 文件夹、在资源管理器中显示、仅扫描此文件夹、复制路径 / 完整信息、查看 Windows 属性
- **删除**：默认先确认，然后通过 Shell 移到回收站（可在回收站还原）；扫描根目录与驱动器根目录受保护，不能从应用内删除
- 删除后的刷新是**局部的、保持树形的**：正常删除成功时不会重扫磁盘、也不会重建其他分支（详见[删除刷新机制](#删除刷新机制)）

### 扫描范围与排除

- 包含 / 不包含隐藏文件、系统文件
- 可选的“跟随重解析点（目录联接 / 符号链接）”：仅对重解析目录解析真实目标并记录已访问集合，自动避免环路与重复计数（默认关闭）
- 排除规则（每行一条，也可用分号分隔）：
  - 名称 / 通配符：`node_modules`、`*.tmp`、`Thumbs.db`
  - 相对路径片段：`Windows\WinSxS`、`AppData\Local\Temp`
  - 完整路径前缀：`D:\Temp\build`、`C:\Windows\Logs`
- 排除规则修改后自动按新规则重新扫描当前目录

### 导出与其它

- 导出当前视图为 **CSV**（UTF-8 BOM，可直接用 Excel 打开）或 **JSON**（导出范围为当前表格中可见的行）
- 复制扫描摘要（总大小、已分配、文件 / 文件夹数量、卷空闲空间、用时、排除 / 跳过数量）
- 单位：自动 / 固定 GB / MB / KB（1 KB = 1024 字节）
- 最近扫描记录、窗口位置与大小、列显示、扫描选项、排除规则、排序、单位、删除确认开关均自动保存到
  `%APPDATA%\TreesizeKeeper\settings.json`（未处理异常的诊断日志写入同目录 `error.log`）
- 主页显示驱动器容量卡片（已用比例，>90% 红色、>75% 橙色）与最近扫描
- “帮助 → 关于”展示版本、功能简介、项目主页与问题反馈链接（可直接点击打开）以及免责声明
- 全部界面为中文，匹配 TreeSize Free 中文版布局（文件 / 主页 / 扫描 / 视图 / 选项 / 帮助 / 更多功能）

---

## 删除刷新机制

删除后的刷新统一走一套“**删除前维护 → 删除 → 删除后确认 → 最小代价同步模型与视图**”的流程，比“重扫整个根目录”更轻、更稳：

| 阶段 | 行为 |
| --- | --- |
| 删除前维护 | 校验目标在磁盘上仍然存在、模型上下文（父目录 / 文件分组）完整，并记下所属的真实根节点 |
| 删除 | 通过 `Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory / DeleteFile` 移入回收站；用户取消不当作错误 |
| 删除后确认 | 以**磁盘上的真实存在性**为准（而不是只看 API 是否抛异常），区分“已移除 / 仍存在 / 已不存在”三种结果 |
| 同步模型 | 目标已移除：**只在内存中摘除该节点**，沿父链回退大小、已分配、文件数、文件夹数，刷新父目录修改时间，并重算祖先链上各目录、文件分组及其直接子项的“占上一层 %”；文件分组为空时自动移除、有剩余时重命名并重算。整个过程 **O(树高)**，不读磁盘、不重扫根目录 |
| 局部兜底 | 目标仍存在（被占用 / 部分删除 / 用户取消后仍有残留）：只对这一个目录做原地重扫并拼接回模型（或对单个文件重读元数据并修正父链增量），不波及其它分支 |
| 极端兜底 | 前两步发现模型与磁盘不一致（如目标事前已被外部移走）：仅重扫目标所在的真实根，完成后按下文规则恢复展开状态与选中行 |
| 视图更新 | 只重建可见行；按完整路径恢复所有已展开的目录与 `[N 个文件]` 分组，筛选生效时按原条件重新过滤并就近选中（被删节点的父级或所在文件分组）。**不重建树结构、不丢失展开状态** |

其它刷新入口同样保持树形：

- `F5` / “刷新” 重新扫描同一组根目录后，会按路径恢复刷新前的全部展开分支（含文件分组）和选中行；若原选中项已不存在则回退到首行
- 修改扫描选项、排除规则触发的自动重扫沿用同一规则

> 说明：删除到回收站只是把数据在同一卷内“改名搬家”，扫描根目录的汇总会精确减少被删项的大小（与磁盘重扫结果一致），但卷的可用空间不会因此增加；如需看到回收站占用的变化，可在根目录（如 `C:\`）重新扫描。

---

## 界面与快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl + O` | 选择要扫描的目录 |
| `F5` | 重新扫描当前目录（保留展开状态与选中行） |
| `Esc` | 停止扫描；非扫描状态下清除筛选 |
| `Ctrl + F` | 定位到筛选框 |
| `Ctrl + C` | 复制所选项目的路径 |
| `Ctrl + E` | 导出当前视图为 CSV |
| `Enter` / `空格` | 展开 / 折叠目录；文件则用默认程序打开 |
| `→` / `←` | 展开或进入第一个子项 / 折叠或跳到父级 |
| `Delete` | 将所选项目移到回收站 |
| `Alt + ←` / `Alt + →` | 后退 / 前进到上一个扫描位置 |

表格右键菜单：打开、在资源管理器中显示、仅扫描此文件夹、展开 / 折叠、复制路径、复制完整信息、属性、删除。

---

## 构建

环境：Windows + .NET SDK（本项目使用 .NET SDK 5.0.400 构建，目标框架 `net48`；也可用 Visual Studio 2022 打开 `src\TreesizeKeeper\TreesizeKeeper.csproj` 构建）。

```bat
build.bat
```

或手动执行：

```bat
dotnet build src\TreesizeKeeper\TreesizeKeeper.csproj -c Release
```

输出：

```text
src\TreesizeKeeper\bin\Release\net48\TreesizeKeeper.exe
src\TreesizeKeeper\bin\Release\net48\TreesizeKeeper.exe.config
```

`TreesizeKeeper.exe.config` 启用了 .NET Framework 4.8 的长路径开关，分发时请与 exe 放在一起（`build.bat` 会自动把两者复制到 `dist\`）。

### 构建 Inno Setup 安装包

环境：Windows + [Inno Setup 6](https://jrsoftware.org/isdl.php) + Windows SDK（提供 `signtool.exe`，用于代码签名）。

```bat
build-installer.bat
```

脚本会先调用 `build.bat` 更新 `dist\TreesizeKeeper.exe`，再使用 `installer\TreesizeKeeper.iss` 生成：

```text
dist\TreesizeKeeper-Setup-1.2.0.exe
```

默认使用 `installer\certs\treesizekeeper-test.pfx` 对应用程序（`dist\TreesizeKeeper.exe`）、安装包与卸载程序签名。该证书是随仓库提供的自签名测试证书（密码 `TreesizeKeeper-Test-2026`，详见 `installer\certs\README.md`），仅适用于小范围安装测试，不适合公开发布；在测试机上以管理员身份运行 `installer\certs\trust-test-cert.bat` 可将证书加入本机受信任根与受信任发布者。仅构建未签名安装包可运行 `build-installer.bat --unsigned`。

脚本会自动在 `PATH`、用户目录 `Programs\Inno Setup 6`、`Program Files (x86)` / `Program Files` 中查找 `ISCC.exe`，并从 Windows SDK（Windows Kits）目录查找最新的 `signtool.exe`；可通过环境变量 `TREESIZEKEEPER_CERT_PASSWORD` 覆盖证书密码。

### GitHub Actions 自动构建（Windows）

仓库通过 `.github/workflows/windows-build.yml` 在 GitHub 托管运行器 `windows-latest` 上自动构建 Windows 版本：

- 触发条件：推送到 `main`、提交 Pull Request、推送 `v*` 标签，或在 Actions 页面手动运行 `workflow_dispatch`
- 构建流程：检出代码 → 安装 .NET SDK → 运行 `build.bat` 生成 `dist\TreesizeKeeper.exe` → 生成测试数据并执行 51 项冒烟测试 → 安装 Inno Setup 6 并运行 `build-installer.bat` 生成签名安装包
- 构建产物：在 workflow 运行页面的 Artifacts 中下载 `TreesizeKeeper-windows`（包含 `TreesizeKeeper.exe`、`TreesizeKeeper.exe.config` 与 `TreesizeKeeper-Setup-1.2.0.exe`）
- 发布 Release：推送 `v*` 标签时自动创建 GitHub Release 并附加上述 Windows 构建产物

---

## 测试

`tests\ScannerSmokeTests` 是一个针对扫描引擎、排除规则、排序、格式化、JSON 与导出的冒烟测试控制台程序（共 51 项断言）：

```bat
python tests\create_testdata.py D:\code\temp2\ts_testdata
dotnet run --project tests\ScannerSmokeTests -c Release -- "D:\code\temp2\ts_testdata"
```

测试内容包括：

- 全量扫描与文件系统遍历结果逐项比对（逻辑字节、文件数、文件夹数）
- 目录树回滚汇总一致性（每个目录的子项之和 = 自身值、百分比范围、文件分组）
- 排除规则（名称 / 相对路径 / 绝对路径 / 通配符）与隐藏文件开关
- 多根目录虚拟根、嵌套根去重、取消令牌、格式化、JSON 解析、排序状态
- CSV / JSON 导出与文字摘要

`tests\create_testdata.py` 会生成带隐藏属性、`node_modules`、`*.tmp`、`[60 个文件]` / `[72 个文件]` 分组与 `emptydir` 的确定性测试目录（144 个文件，约 129 MB）。

---

## 目录结构

```text
treesize-keeper/
├─ .editorconfig                 # 统一代码风格（缩进 / 换行 / 编码）
├─ .gitattributes                # 文本 / 二进制属性与换行规则
├─ .github/workflows/windows-build.yml  # GitHub Actions：Windows 构建 / 测试 / 安装包 / Release
├─ .gitignore                    # 忽略 bin/obj、IDE 与临时文件（保留 dist/）
├─ build.bat                     # 一键构建并复制产物到 dist/
├─ build-installer.bat           # 构建并签名 Inno Setup 安装包
├─ README.md                     # 简体中文说明（默认）
├─ README_EN.md                  # English README
├─ dist/                         # 可直接运行的发布产物与安装包
│  ├─ TreesizeKeeper.exe
│  ├─ TreesizeKeeper.exe.config
│  └─ TreesizeKeeper-Setup-1.2.0.exe
├─ docs/screenshots/             # README 界面截图（home.png / scan.png / about.png）
├─ installer/
│  ├─ TreesizeKeeper.iss         # Inno Setup 6 安装脚本
│  └─ certs/                     # 默认测试签名证书、信任脚本与说明
└─ src/TreesizeKeeper/
│  ├─ App.xaml / App.xaml.cs     # 应用入口与全局异常日志
│  ├─ MainWindow.xaml / .xaml.cs # 标题栏、Ribbon、主页、表格、状态栏、全部交互逻辑
│  ├─ Assets/                    # 应用图标（app.ico / app.png）
│  ├─ Models/
│  │  ├─ ScanNode.cs             # 扫描节点（目录 / 文件 / 文件分组 / 虚拟根）
│  │  ├─ TreeSortState.cs        # 排序字段与比较器
│  │  ├─ RowVM.cs                # 虚拟化表格行视图模型
│  │  ├─ ColumnLayout.cs         # 列宽 / 列显示共享状态
│  │  └─ ScanOptions.cs / ScanResult.cs / AppSettings.cs / RangeObservableCollection.cs
│  ├─ Services/
│  │  ├─ NativeMethods.cs        # Win32 P/Invoke（FindFirstFileEx、簇、卷、Shell 图标等）
│  │  ├─ FileScanner.cs          # 扫描引擎（工作池、汇总、文件分组、取消）
│  │  ├─ ExclusionMatcher.cs     # 排除规则匹配
│  │  ├─ PathUtil.cs / VolumeInfo.cs / FormatUtil.cs
│  │  ├─ ShellIcons.cs           # Windows Shell 图标加载与缓存
│  │  ├─ Exporter.cs             # CSV / JSON / 摘要导出
│  │  └─ SettingsService.cs / JsonUtil.cs / PercentToBrushConverter.cs
│  ├─ Dialogs/
│  │  ├─ DirectoryPickerWindow   # 目录选择器（驱动器列表 + 懒加载目录树 + 多选）
│  │  ├─ ExclusionsWindow        # 排除规则与扫描范围
│  │  └─ HelpWindow / AboutWindow（含项目主页与问题反馈链接）
│  ├─ Themes/
│  │  ├─ Icons.xaml              # 矢量图标 Geometry
│  │  └─ Styles.xaml             # Ribbon、表格、按钮、滚动条、菜单等样式
│  ├─ App.config / app.manifest  # 运行时与长路径 / 高 DPI 清单
│  └─ TreesizeKeeper.csproj
└─ tests/
   ├─ ScannerSmokeTests/         # 扫描 / 导出 / 格式化冒烟测试
   └─ create_testdata.py         # 测试数据生成脚本
```

---

## 技术实现要点

- **扫描引擎**：`FindFirstFileExW` 一次调用即可拿到属性、大小、修改时间；每个工作线程分片扫描目录，子目录作为新 Job 放回共享队列；父目录总是先于子目录入队，因此扫描结束后按入队顺序逆序回滚即可得到所有目录的汇总值（O(N)，无需递归收尾）。
- **文件分组**：目录的直接文件在收尾阶段归并为 `[N 个文件]` 节点，参与排序与占比计算，同时保留单文件大小与分配空间。
- **已分配空间**：普通文件按 `ceil(size / cluster) * cluster` 计算；含压缩 / 稀疏 / 重解析属性的文件调用 `GetCompressedFileSizeW` 后再按簇对齐。
- **重解析点安全**：只有在用户显式开启“跟随重解析点”时才递归；对目标目录通过 `GetFinalPathNameByHandleW` 解析真实路径并加入已访问集合，避免 `Application Data` 之类联接造成的环路与重复统计。
- **长路径**：Win32 枚举与文件大小查询全部使用 `\\?\` 扩展路径；`App.config` 启用 .NET 4.8 长路径兼容开关；清单声明 `longPathAware`。
- **删除后的模型同步**：节点摘除 / 原地重扫拼接后调用 `ScanNode.InvalidateSortCache()` 使按目录缓存的排序结果立即失效，并沿祖先链重算百分比；原地重扫产生的节点作为子树拼回时会清除其 `ExplicitPath` 标记，避免被误判为受保护的扫描根。
- **性能取舍**：排序和筛选均按需计算；表格使用像素级虚拟化；筛选与“展开全部”设置节点 / 行数上限并在界面提示，避免超大磁盘场景耗尽内存。
- **无第三方库**：除 .NET Framework 自带程序集（WPF、`Microsoft.VisualBasic` 回收站删除）外无任何 NuGet 依赖，便于离线构建与分发。
- **Ribbon 布局**：大图标按钮统一 82px 高、内容顶部对齐、36px 图标槽；两行标签固定行高 16px，避免不同字体回退 / DPI 下第二行文字被裁剪。

---

## 已知限制与设计边界

- 硬链接文件会在每个路径下分别计入，这是目录级扫描工具的通用行为（未实现基于 MFT / File ID 的去重）。
- 未直接读取 NTFS MFT / USN 日志；超大磁盘的全量扫描速度取决于磁盘目录数量与随机读性能（本机 D:\ 约 615 万文件、78 万文件夹，冷缓存约 40 秒）。
- 重解析点默认显示为 0 字节且不展开；开启跟随后若目标已被访问则同样不再展开，以避免重复计数。
- 筛选上限为 100,000 个节点、30,000 行；展开全部上限为 50,000 行；导出只包含当前可见行（受筛选、折叠、排序影响）。
- 删除操作始终进入回收站（不是永久删除）；受保护的系统目录、其他程序占用的文件可能删除失败，届时会显示系统错误信息。被占用时资源管理器可能弹出“文件夹正在使用（重试 / 取消）”：取消后应用保持原视图并对该分支做一次原地核对，若确实有部分内容被移除会立即反映。
- 扫描非管理员权限下无法读取的目录会被跳过并在状态栏计数。
- 单窗口、单次扫描结果视图；通过后退 / 前进与最近扫描快速切换扫描位置；不提供多标签页与深色主题。
- 1 KB 按 1024 字节计算，与 Windows 资源管理器及 TreeSize 的二进制单位口径一致。
- 设置保存在 `%APPDATA%\TreesizeKeeper\settings.json`（未处理异常的诊断日志写入同目录 `error.log`）；卸载应用不会自动删除该目录。
- 应用内文字为简体中文；README 提供简体中文与 English 两个版本。

---

## 联系我们

- **项目主页**：<https://github.com/soft-keeper/treesize-keeper>
- **问题反馈**：欢迎通过 <https://github.com/soft-keeper/treesize-keeper/issues> 提交 Issue

---

## 免责声明

本软件是独立实现的复刻版本，与 JAM Software 无任何关联，不包含其任何代码、图标或其他资源。TreeSize 是 JAM Software 的商标。
