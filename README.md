# 工具箱 Gongjuxiang

一款面向 Windows 10 / 11 x64 的离线桌面工具。可以记录账号、保存并切换系统设置，在音频输出设备改变时提醒静音。文件保险箱与性能监测按需拖入安装。

**工具箱 1.1.4 + 性能监测 v5**　[构建说明](构建说明.md) · [使用手册](src/使用说明.txt) · [扩展开发](EXTENSIONS.md) · [数据保护](SECURITY.md)

![安装性能监测后的工具箱主界面](docs/home.png)

## 更新性能监测

v5 支持透明背景和独立文字描边开关，也可为指定游戏设置自动无边框。进入「性能监测 → 悬浮窗」，勾选「透明背景」后就能关闭「文字描边」。

使用配套的 1.1.4 主程序时，直接拖入同一发布者的新版性能监测 ZIP。旧版用户先升级主程序。自行构建时请使用同一次构建配套的主程序和扩展，独立构建的签名身份不同。GitHub Actions 生成的包仅供测试，不用于更新既有安装。

## 从源码运行

在 Windows x64 上准备 .NET Framework 4.8、Windows PowerShell 5.1 和已启用的 Windows Defender 防火墙。将仓库完整下载到本地，在根目录打开 PowerShell。审阅脚本后运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

构建使用系统自带的 C# 编译器，无需下载 NuGet 包。上面的执行策略参数只用于本次进程。构建和测试编译无需管理员权限。

1. 将 `dist/Gongjuxiang-win-x64.zip` 完整解压到固定的本机目录，保留 `packages` 和 `examples`。
2. 首次启动前运行 **配置断网.exe**。确认 Windows 管理员提示，为同目录主程序配置入站、出站阻止规则。移动目录后需要重新配置。
3. 以普通用户运行 **工具箱.exe**。关闭主窗口后程序留在托盘，选择「退出工具箱」可完全退出。
4. 按需将 `dist/文件保险箱.zip` 或 `dist/性能监测.zip` 原样拖入主窗口。性能监测安装后默认关闭，打开卡片勾选启用并保存。

已有安装的用户请先备份，阅读[使用手册中的升级与回退说明](src/使用说明.txt)。不同构建的主程序和采样组件必须配套使用。

## 功能与源码

| 功能 | 入口 | 主要实现 |
| --- | --- | --- |
| 账户文档、密码库与解锁提示 | 主界面 | [Vault](src/Vault.cs)、[PasswordBook](src/PasswordBook.cs)、[AccessUI](src/AccessUI.cs) |
| 设置方案 | 主界面 | [系统设置](src/Profiles.cs)、[显示](src/DisplayProfile.cs)、[电源](src/PowerProfile.cs) |
| 声音预警 | 主界面与托盘 | [Audio](src/Audio.cs) |
| 文件保险箱 | 可选扩展 | [文件操作](src/SafeFiles.cs)、[存档](src/SafeArchive.cs)、[右键菜单](src/SafeShell.cs)、[还原](src/RestoreBatch.cs) |
| 性能监测 | 可选扩展 | [模块入口](src/MetricsModule.cs)、[硬件采样](src/PerfSensors.cs)、[帧率](src/PerfFrames.cs)、[界面](src/PerfPanel.cs) |
| 出门清单、温度换算 | 示例扩展 | [清单](src/manifests/departure.json)、[换算](src/manifests/temperature.json) |

设置方案仅覆盖程序支持的项目。帧率采样可能需要当次 Windows 授权，温度读数取决于本机硬件和驱动。请先用副本体验文件保险箱，保留独立备份。**卸载请使用托盘的「安全卸载工具箱」或系统卸载入口。**

## 验证和发布

- 默认构建会编译拖放测试、检查功能包并生成 `dist/SHA256SUMS.txt`。在交互式 Windows 桌面运行 `.\build.ps1 -TestUI` 还可执行隔离的拖放测试。
- [Windows 构建工作流](.github/workflows/build.yml) 在推送或拉取请求时编译并上传构建产物，未配置自动发布。在线工作流需要 GitHub 服务，本地应用与本地编译均可离线使用。
- 发布源码使用仓库本身。发布可运行版本可将全新构建生成的 `dist` 内各文件附到 GitHub Release。主程序包需解压，扩展包直接拖入。请勿分发测试目录或本机用户数据。

## 授权与依赖

本仓库尚未指定开源许可证。第三方依赖与系统接口见[组件与许可说明](src/组件与许可.txt)。
