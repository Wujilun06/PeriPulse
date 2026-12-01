# PeriPulse 基础准备审批记录

2026-12-01。派生项目基于 [PeriRing v0.1.8](https://github.com/echoinzephyr/PeriRing/tree/f50692f8c7515e7aa419e7c102d9061664c282a8)。

## 仓库与许可证

从上游完整克隆，基准提交为 `f50692f8c7515e7aa419e7c102d9061664c282a8`。本地 `upstream` 指向 echoinzephyr/PeriRing，`origin` 指向 Wujilun06/PeriPulse。`main` 用于保存基线，阶段成果在 `feature/peripheral-center-ui` 上审批。

[GPL-3.0 原文](../LICENSE)、[第三方协议来源及版权声明](../THIRD-PARTY-NOTICES.md)、[上游 README 和贡献者署名](../README.md)、[设备支持表](../SUPPORTED-DEVICES.md)及[更新历史](../CHANGELOG.md)均随源码交付。现有发布脚本将许可证及第三方声明列为必需文件。

## 首次基线构建

| 检查项 | 实际结果 |
| --- | --- |
| 系统和工具 | Windows 11 24H2，build 26100，x64。Git 2.55.0.windows.5 |
| .NET | 已有 x64 .NET Desktop Runtime 10.0.12。`dotnet --info` 未发现 SDK |
| 项目配置 | WinUI 3，net10.0-windows10.0.19041.0，Windows App SDK 模块版本 2.6.4 |
| 原版 Release x64 构建 | 在原始提交执行 `.\build.ps1`，退出码 1。脚本第 14 行找不到 Visual Studio Installer 的 vswhere.exe，在执行 MSBuild 前停止 |
| Windows SDK | 默认 Windows Kits 10 目录未发现 Include，尚未验证本机具备可用 SDK |
| 本机自动化和产物 | 没有生成本次构建的 EXE，核心自测、UI 自测、截图和打包均未执行 |

复验需要 .NET 10 x64 SDK，以及 Visual Studio 2026 或 Build Tools 的 WinUI 应用开发组件和 Windows SDK。独立 Build Tools 可选择 `Microsoft.VisualStudio.Workload.UniversalBuildTools` 和 Windows 11 SDK 26100。[微软组件清单](https://learn.microsoft.com/en-us/visualstudio/install/workload-component-id-vs-build-tools?view=vs-2026)

在仓库根目录运行以下命令。

```powershell
dotnet --list-sdks
.\build.ps1
Start-Process .\dist-winui\BatteryDisplay.exe -ArgumentList '--self-test' -Wait
Start-Process .\dist-winui\BatteryDisplay.exe -ArgumentList '--ui-self-test' -Wait
```

检查输出目录的 self-test.json 和 ui-self-test.json。上游另有 GitHub Actions 工作流，可在 Windows runner 验证核心自测和打包。

## 基线修复复验

本机安装了 Visual Studio Build Tools 2026 18.12.1、WinUI 应用开发工作负载和 Windows 11 SDK 10.0.26100.9457。微软签名的安装脚本将 .NET 10.0.404 x64 SDK 安装到 `.dotnet/sdk-local`。构建时使用 x64 MSBuild 18.12.3，确认其解析到本地 .NET 10 SDK。NuGet 成功还原项目指定的 Windows App SDK 2.6.4。[.NET 10 下载页](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

`build.ps1` 的 `vswhere` 查找纳入独立 Build Tools，并在找不到安装时给出提示。使用仓库内 SDK 复现时，可在当前 PowerShell 会话运行以下命令。

```powershell
$env:DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR = (Resolve-Path .dotnet/sdk-local).Path
.\build.ps1
.\tools\Package-Release.ps1
```

| 检查项 | 结果 |
| --- | --- |
| Release x64 构建 | `build.ps1` 成功，生成 `dist-winui/BatteryDisplay.exe` |
| 核心自测 | 从完整 ZIP 解压后运行 `--self-test`，335 项通过，退出码 0 |
| WinUI 自测 | 从完整 ZIP 解压后运行 `--ui-self-test`，41 项通过，退出码 0 |
| 界面预览 | 用相同源码的 .NET CLI 构建及示例数据，在 `.dotnet/baseline-sdk-probe` 生成 8 张截图，查看了设备列表截图 |
| 打包及校验 | 原打包脚本生成完整 ZIP、增量 ZIP、发布清单和 SHA256 文件。三个哈希均复验通过，完整 ZIP 内的许可证和第三方声明与仓库原文一致 |

完整 ZIP 位于 `release/PeriRing-v0.1.8-win-x64.zip`，SHA256 为 `ef264a300c521332457f0e7f1c62aff786e60901371f5675b9d13960b9655c1f`。构建产物和测试输出保存在本机，提交包含构建脚本和本报告。

## 后续改造涉及的入口

| 功能 | 上游实现 |
| --- | --- |
| UI、设置和托盘 | WinUI/FlyoutWindow*.cs、TrayController.cs、TrayMenuWindow.cs、HoverWindow.cs |
| 设备发现和协议 | Providers.cs、DeviceScanner.cs、HidTransport.cs、各型号 Adapter；蓝牙读取复用 Windows 属性和标准 GATT Battery Service |
| 历史、提醒、诊断 | BatteryHistory.cs、BatteryJournal.cs、LowBatteryAlerts.cs、WinUI/BatteryNotifications.cs、DebugService.cs |
| 更新和交付 | UpdateService.cs、AutoUpdate.cs、build.ps1、tools/Package-Release.ps1 |

## 首批设备证据

本阶段只核对源码和上游记录，六台设备均未在本机验证。

| 设备 | 基线证据 |
| --- | --- |
| Viper V3 Pro SE | 1532:00DF 在目录中标为 2.4G，走 RazerAdapter |
| DeathAdder V4 Pro Niko Edition | 1532:00BF 对应基础型号 V4 Pro 的 2.4G 条目，联名版身份和响应待验证 |
| BlackWidow V4 Tenkeyless HyperSpeed | 1532:02D5 和 02D7 均有 Razer 条目，目录未填写 Transport，连接方式待实机确认 |
| MCHOSE G87 第一代 | [上游实测记录](ATK-NORDIC-MCHOSE-G87-VALIDATION.md)。仅匹配 41E4:2001、FF04/0002、输入及输出长度均为 0、Feature 长度 8 的集合，只读 Feature 0x06。上游对返回值 0 按无有效读数处理 |
| 星铁芙宁娜／弱水时砂锆势耳机 | 可尝试 Windows 蓝牙属性与标准 GATT，尚无本机读数 |
| REDMI Buds 8 活力版 | 同样先走通用蓝牙路径；尚无本机广播样本和分耳、充电盒字段验证 |

三款 Razer 的共用入口要求目录协议匹配且 Feature 长度至少 91。响应解析检查报告 ID、状态、命令、长度字段和异或校验。真实接口及休眠恢复仍需逐台检查。
