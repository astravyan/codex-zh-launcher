# 一键中文启动器（Codex-Zh-OneClick.exe）

双击即可，不打开任何工具界面：**等待旧进程退净 → 自动修复中文门控 → 直接进入简体中文 Codex**。
与五页工作台是两个独立产物，共用同一份汉化引擎与 `shared/*.js`。图标使用项目 `launcher/app.ico`。

## 行为（v1.1.3 检测策略）

| 场景 | 行为 |
|---|---|
| Codex 未运行 | 静默启动并汉化；成功且无需修复时**零窗口** |
| Codex 正在退出（托盘关闭后的残留进程） | **先等最多 25 秒**让它退干净，然后正常冷启动；期间不弹窗 |
| Codex 已运行且接口可用 | 直连修复（不重启）；成功时静默 |
| 接口查询/附加瞬时失败 | 每轮重试 3 次（间隔 1 秒）再判定，不再一次失败就弹窗 |
| 等满 25 秒仍是"别人的活动会话" | 才弹一次确认框；确认后关闭并重启 |
| 本启动器启动的会话失效（自更新/单实例接管） | 直接重启，不询问 |
| 实测到代理把 `enable_i18n` 关掉（读到 false） | 修复后用**托盘气泡**提示，不抢焦点、不阻塞 |
| 首屏慢（代理/冷启动） | 静默再等约 40 秒重试，不急着报错 |
| 最终仍非中文 | 弹窗给原因（未渲染／仍是英文）+ 日志路径 |

`--auto-restart` 可让"别人的会话"也直接重启（不再询问），设置持久化到
`%LOCALAPPDATA%\CodexZhLauncher\logs\oneclick-settings.json`；`--ask` 恢复询问。
会话状态（pid/端口/启动时间）记录在 `%LOCALAPPDATA%\CodexZhLauncher\logs\oneclick-session.json`，用于区分"自己的会话"与"别人的会话"。

日志：`%LOCALAPPDATA%\CodexZhLauncher\logs\launcher.log`（`launcher.*` 为启动器状态）。

## 构建

```powershell
powershell -ExecutionPolicy Bypass -File launcher/build-launcher.ps1
# 产物：dist\Codex-Zh-OneClick.exe（图标内嵌 launcher/app.ico，不需要 Resource Hacker）
```

只编译 `src` 的引擎文件加 `launcher/LauncherProgram.cs`，**不包含** MainWindow 等五页界面代码。

## 自检与排查

```powershell
Codex-Zh-OneClick.exe --check                      # 只检测，不启动
Codex-Zh-OneClick.exe --no-dialogs --verbose       # 无弹窗，打印每一步
Codex-Zh-OneClick.exe --test-notice                # 看一眼托盘气泡的样子
Codex-Zh-OneClick.exe --explain-repair "<detail>"  # 给定 locale.detail，打印是否该弹修复提示
Codex-Zh-OneClick.exe --auto-restart / --ask       # 切换"无接口时是否总是自动重启"
```

`CODEX_ZH_SIMULATE_ENGLISH=1` 可复现"修复前"状态用于对照。
