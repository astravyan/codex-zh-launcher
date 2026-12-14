# Codex 中文启动器（Codex Chinese Launcher）

一键让 **Codex Desktop（Windows）** 以简体中文启动的外部启动器(大肥鱼牌）。双击即用，不修改 Codex 安装文件。

<p>
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D6">
  <img alt="license" src="https://img.shields.io/badge/license-MIT-green">
  <img alt="lang" src="https://img.shields.io/badge/UI-%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-red">
</p>

> **v1.1.3** 修复连接国际网络（代理/VPN）后汉化失效。修复版基于 [shibaweidu/codex-desktop-zh](https://github.com/shibaweidu/codex-desktop-zh) v0.8.3 的汉化引擎，按其 MIT 许可保留原版权声明并注明修改。

## 下载

从 [GitHub Releases](https://github.com/astravyan/codex-zh-launcher/releases/latest) 下载：

| 文件 | 说明 |
|---|---|
| `Codex-Zh-OneClick.exe` | 一键启动器本体（Windows 10/11 x64） |
| `codex-zh-launcher-1.1.3-source.zip` | 与本版本 `v1.1.3` 标签一致的完整源码 |

每个附件的 SHA-256 见对应 Release 说明。本版本只发布 Windows 一键启动器，不发布旧版 `Codex-Zh-Launcher-Min-x64.exe`、五页工作台或 macOS 包。

## 它能做什么

- 双击直接进入**简体中文 Codex**；正常时零窗口、无托盘常驻。
- 自动检测并修复**代理/VPN 把中文门控关掉**导致的中文失效：在页面脚本运行前预置 `__STATSIG__` 并包装 Statsig 客户端，把动态配置 `72216192.enable_i18n` 强制为 `true`；Codex 已运行时也可就地补丁。
- Codex 已运行时优先**就地汉化**；确实需要重启且会话来自其他启动方式时，会先等最多 25 秒并只询问一次。
- 托盘气泡提示“已自动修复”；只有需要关闭别人的活动会话或最终失败才使用模态弹窗。
- 不改 `app.asar`、不改 Codex 安装文件、不收集数据。

## 使用方法

1. 确认已安装 Codex Desktop（Windows）。
2. 双击 `Codex-Zh-OneClick.exe`。首次运行会检测、修复并启动中文界面。
3. 之后每次双击即可；正常时不会出现任何窗口。

常用参数：

| 参数 | 作用 |
|---|---|
| `--check` | 只检查环境并打印状态（codex/version/running/gate/log） |
| `--no-dialogs --verbose` | 关闭弹窗并输出每一步，便于排查 |
| `--exe <path>` | 指定便携版 Codex.exe |
| `--auto-restart` / `--ask` | 对“别人的活动会话”总是自动重启 / 恢复询问（持久化） |
| `--test-notice` | 预览托盘气泡 |
| `--explain-repair "<locale.detail>"` | 判断某条 locale.detail 是否会提示“已修复” |

完整行为说明见 [docs/ONECLICK.md](docs/ONECLICK.md)，门控修复说明见 [docs/I18N-GATE.md](docs/I18N-GATE.md)。

## v1.1.3 修复要点

- **代理下中文失效**：根因是 Statsig 动态配置 `72216192.enable_i18n` 在代理下可能为 `false` 或缺失（本地中文资源其实已内置）。现在在页面脚本运行前拦截客户端注册并强制门控为 `true`；已运行会话也会补丁并广播更新触发重渲染。
- **慢首屏误判**：验证区分“未渲染”与“语言不符”，按短快照轮询，避免把空白页判成英文/失败。
- **弹窗误判**：退出残留先等 25 秒；附加失败重试 3 次；记录自己启动的会话，只有“别人的活动会话”才弹确认。
- 仓库、更新检查与反馈链接改为 `astravyan/codex-zh-launcher`，版本号统一为 `1.1.3`。

## 从源码构建

只需要 Windows 自带的 .NET Framework 编译器（无需安装 SDK 或 Visual Studio）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File launcher/build-launcher.ps1
# 产物：dist\Codex-Zh-OneClick.exe
```

门控回归测试（零依赖）：

```powershell
node tests/i18n-gate.test.cjs
```

仓库同时保留了上游五页工作台的源码（可用 `build.ps1` 构建）和 macOS 源码，但本仓库的 Release 不发布它们，也未在本机重新验收 macOS。

## 目录结构

```text
launcher/    一键启动器入口与构建脚本（launcher/LauncherProgram.cs、build-launcher.ps1）
src/         C# 汉化引擎与检测代码
shared/      注入到渲染进程的脚本与菜单词条（编译时嵌入 exe）
tests/       i18n-gate.test.cjs 等测试
docs/        ONECLICK.md、I18N-GATE.md 及上游历史文档
dist/        构建产物（不入库，通过 Releases 分发）
```

## 工作原理

启动器通过 Codex 渲染进程的本地回环调试端口（仅 `127.0.0.1`）写入官方 `localeOverride` 设置，并在需要时注入 `shared/*.js`：补中文菜单、预置 Statsig 门控为开启，再按可见界面文字校验是否真的变成中文。运行时修改只作用于当前 Codex 进程，不写 Codex 安装目录。

## 日志

```text
%LOCALAPPDATA%\CodexZhLauncher\logs\launcher.log
```

`--check` 也会打印实际日志路径。

## 常见问题

- **提示未检测到 Codex Desktop**：先确认已安装；便携版用 `--exe "路径\Codex.exe"`。可先运行 `--check` 看检测结果。
- **代理下首屏很慢/空白**：代理关闭或网络慢时 Codex 自己可能迟迟不渲染；启动器会静默等待重试约 40 秒，再如实报告“未渲染”。
- **杀毒软件告警**：本项目是自行编译的未签名 exe，可从本仓库源码按上面的命令重新构建核对。
- **想恢复英文界面**：在 Codex 自身的设置里切换界面语言即可。

## 上游与许可

本仓库 v1.1.3 的汉化引擎与工程基础来自 [shibaweidu/codex-desktop-zh](https://github.com/shibaweidu/codex-desktop-zh) v0.8.3（MIT License）。本版本在其上加入 i18n 门控修复、检测优化与一键启动器，并调整了版本号和仓库链接。`docs/` 中标注 v0.8.x 的验收/发布记录为上游历史文档，仅作参考。

本项目为第三方非官方工具，与 OpenAI、Microsoft 无关；Codex、OpenAI 等商标归各自权利人所有。

## 许可证

[MIT](LICENSE)
