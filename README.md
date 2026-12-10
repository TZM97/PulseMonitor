# Pulse 性能监视器

一个面向 Windows 10 / 11 x64 的便携式实时性能监视器。界面采用 macOS 风格：居中标题栏、圆角卡片和柔和渐变背景，窗口按钮沿用 Windows 习惯放在右上角，并提供浅色 / 深色两套外观。

## 功能

- **关闭到系统托盘**：点关闭按钮或 Alt+F4 不会退出，窗口收进任务栏右下角托盘，CPU / GPU / 内存 / 网络继续在后台采样；单击或双击托盘图标重新打开，右键托盘菜单选“退出 Pulse”才真正结束。第一次收进托盘时右下角会弹出提示；程序同一时间只运行一个实例，重复启动会把已有窗口叫到前台。
- **macOS 风格界面**：居中标题、圆角卡片、系统字体、浅色 / 深色主题（`Ctrl+T` 或标题栏按钮切换，自动记住选择）；最小化 / 最大化 / 关闭按钮位于右上角，操作方式与普通 Windows 窗口一致。
- **真实应用图标**：进程列表从每个程序自己的 exe 中读取 Windows 图标，和资源管理器 / 任务栏显示的一致，不再用首字母占位。
- **CPU / GPU / 内存**：实时占用率、环形仪表、走势曲线。
- **网络**：系统实时上下行速率；右上角卡片显示**历史累计总下载 / 总上传**，累计值跨启动保留。
- **进程列表**：应用图标、名称、PID、CPU、GPU、内存、内存占比、实时下载/上传、状态；支持搜索和表头排序。
- **外设**：键盘、鼠标连接类型；有线显示“有线连接”；蓝牙与兼容的罗技 HID++ 无线设备读取电量。
- **会话记录**：收进托盘或退出时自动在 `PulseData` 中生成 CSV 和 TXT 摘要（同名文件覆盖为最新内容）；累计网络总量写入 `network_totals.txt`。
- **高 DPI**：PerMonitorV2、ClearType，窗口按当前显示器工作区自动调整，字号和行高已放大。

## 系统要求

- Windows 10 / 11，64 位。
- .NET Framework 4.8（Windows 10 1903+ / Windows 11 自带）。
- 编译不需要 .NET SDK：使用系统自带的 `csc.exe`。
- 运行时需要管理员权限：读取“每个进程”的实时流量依赖 ETW 内核事件。

## 编译

在仓库根目录运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Admin -OutputDir build
```

输出：

```text
build\PulseMonitor.exe
```

`-Admin` 会嵌入 `requireAdministrator` 清单；去掉该参数则生成普通权限版本（进程流量不可用）。

也可以直接运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

生成 `build\PulseMonitor.exe`（普通权限）。正式分发建议使用 `-Admin`。

## 目录结构

```text
src/                 C# / WPF 源码
assets/              图标与图标生成脚本
lib/                 TraceEvent 第三方程序集
docs/                使用说明
app.admin.manifest   管理员权限清单
app.asinvoker.manifest
build.ps1            编译脚本
```

## 数据与隐私

- 程序不联网、不上传遥测。
- 应用图标只从本机 exe 的资源中读取并显示，不写盘、不上传。
- 运行数据仅写入程序旁的 `PulseData` 文件夹；如果该目录不可写，则写入“文档\PulseData”。
- 会话摘要只记录数据文件名，不写完整本地路径；`PulseData` 仍可能包含进程名和硬件信息，公开分享前请先确认。
- `PulseData`、编译输出、本地截图和压缩包均已加入 `.gitignore`，不会进入 Git 仓库。
- 代码中出现的 `VID_046D`、`VID_24AE` 等是外设厂商/产品识别码，用于选择连接类型和电量读取方式，不包含设备序列号或用户身份信息。

## 第三方组件

- [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) — MIT License，用于读取 ETW 网络事件。
- 详细许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## License

本项目源代码采用 MIT License，详见 [LICENSE](LICENSE)。
