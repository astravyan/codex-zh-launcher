# Codex 汉化启动器（Codex Chinese Launcher）

一键让 **Codex Desktop（Windows）** 以简体中文启动的轻量启动器。免安装、无后台常驻，双击即用。

<p>
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D6">
  <img alt="license" src="https://img.shields.io/badge/license-MIT-green">
  <img alt="lang" src="https://img.shields.io/badge/UI-%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-red">
</p>

## 功能

- 双击即以简体中文启动 Codex Desktop
- 自动识别 **Microsoft Store 版**与**便携版**
- 语言设置生效后就地套用**中文菜单**，无需重启 Codex
- Codex 已在运行时**就地汉化**，不会要求你先把它关掉
- `--detect` / `--diagnose` 随时自查环境与失败原因
- 单文件 Win32 程序，不修改 Codex 任何安装文件，不联网

## 使用方法

1. 到 [Releases](../../releases) 下载 `Codex-Zh-Launcher-Min-x64.exe`
2. 双击运行（首次会启动 Codex 并切换为中文）
3. 之后每次双击即可

命令行参数：

| 参数 | 作用 |
|---|---|
| `--launch-zh` | 以中文启动（双击时的默认行为） |
| `--launch-en` | 以英文启动 |
| `--localize-running` | 对已在运行的 Codex 就地汉化 |
| `--detect` | 显示检测到的 Codex 安装信息 |
| `--diagnose` | 打印日志路径、完整性级别、Store 查询结果等诊断信息 |
| `--set-path <exe>` | 手动指定便携版 Codex.exe |
| `--clear-path` | 清除手动指定的路径 |
| `--self-test` | 内置自检 |
| `--quiet` | 失败时不弹窗 |

## 从源码构建

只需要 Windows 自带的 .NET Framework 编译器（无需安装 SDK / Visual Studio）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
# 产物：dist\Codex-Zh-Launcher-Min-x64.exe
```

Git Bash 用户可用 `bash build.sh`。

### 目录结构

```
src/         C# 源码（Win32 程序 + 本地调试协议客户端）
shared/      注入到渲染进程的脚本与菜单词条（编译时嵌入 exe）
dist/        构建产物（不入库）
build.ps1    构建脚本（csc.exe）
build.sh     构建脚本（bash 版）
```

## 工作原理

通过 Codex 渲染进程的本地调试端口（仅监听 `127.0.0.1`）写入官方 `localeOverride` 设置，
并在菜单快照返回时替换为中文词条；需要时注入随附的 i18n 资源。启动器不改动 Codex 的安装文件。

## 常见问题

- **提示「未检测到 Codex Desktop」**：确认已安装 Codex Desktop；先运行 `--diagnose` 查看 `store_result`。
- **`--diagnose` 显示 `exe_integrity=low` 或 `Get-AppxPackage 拒绝访问`**：程序被放在带低完整性标签的目录
  （某些沙箱/受限目录），把它移到普通目录（如 `D:\Codex-Zh-Launcher\`）再运行。
- **杀毒软件告警**：本项目为自行编译的未签名 exe，可按上面的命令从源码编译核对。
- **日志在哪**：`%LOCALAPPDATA%\CodexZhLauncher\logs\launcher.log`（主路径不可写时落在 exe 同目录）。

## 免责声明

本项目为第三方非官方工具，与 OpenAI 无关；仅在本机修改界面语言与菜单显示，不修改 Codex 程序文件，不收集任何数据。
使用本工具产生的一切后果由使用者自行承担。

## 许可证

[MIT](LICENSE)
