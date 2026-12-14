# 开代理后中文失效（enable_i18n 门控）修复说明

## 现象

开启国际网络（代理/VPN）后启动 Codex：页面 `<html lang>` 是 `zh-CN`、菜单翻译成功，但界面文案仍是英文。

## 根因

Codex 渲染层（`webview.asar`）用 Statsig 动态配置 **72216192** 的 `enable_i18n` 决定是否加载自带中文资源：

```js
M = useDynamicConfig("72216192");
t = M?.get("enable_i18n", !1);      // 门控
U = M?.get("locale_source", "IDE");
```

- 中文语言包**内置在客户端**，不需要联网；
- `compat` 语义是 `value[key] ?? fallback`：键存在时用服务端值，键缺失时才回退默认值；
- 代理下服务端可能下发 `enable_i18n:false`（出口地区不匹配），或请求失败导致配置缺失；
  两种情况下界面都会回退英文，而 `localeOverride` 只影响 `<html lang>`。

因此：**只改默认值（asar 里 `!1`→`!0`）只覆盖"配置缺失"，覆盖不了"值为 false"。**

## 修复（运行时，不改 Codex 文件）

`shared/i18n-bootstrap.js` 在文档脚本运行前预置 `window.__STATSIG__`：

1. 用 Proxy 拦截 `instances[sdkKey] = client` 与 `firstInstance` 赋值；
2. 客户端对象注册的瞬间包一层 `getDynamicConfig/getLayer`，对 `72216192` 返回
   `{enable_i18n:true, locale_source:"SYSTEM"}`，其他配置原样透传；
3. 已存在的客户端（不重启修复）就地补丁，并发出 `values_updated` 让语言 Provider 重渲染；
4. 首次读取时把**服务端原值**写进 `observedEnableI18n`，便于日志判断真实情形。

`src/LocalizationRuntime.cs`：中文路径**不再**因设置服务可用就跳过 bootstrap，
启动与"修复并验证（不重启）"都安装门控补丁。

`shared/locale-verification.js`：`controlsInspected === 0` 判为"未渲染"继续等（最多 15s），
不再把白屏判成"英文/失败"；渲染后再给 6s 等重渲染。

## 自测

```powershell
node tests/i18n-gate.test.cjs        # 零依赖，假 client 验证门控、透传、幂等、重渲染、模拟模式
.\dist\Codex-Zh-Launcher-Windows-x64.exe --self-test
```

### A/B 复现（无需代理）

`CODEX_ZH_SIMULATE_ENGLISH=1` 时脚本返回 `enable_i18n:false`（复现修复前状态），用于对照：

```powershell
$env:CODEX_ZH_SIMULATE_ENGLISH=1; .\Codex-Zh-Launcher-Windows-x64.exe --localize-running
Remove-Item Env:CODEX_ZH_SIMULATE_ENGLISH; .\Codex-Zh-Launcher-Windows-x64.exe --localize-running
```

第一次日志应为 `enMarkers>0`（英文，复现成功），第二次应 `zhMarkers>0` 且 `locale=True`。

## 回滚

只改了两类文件：`shared/i18n-bootstrap.js`、`shared/locale-verification.js`、`src/LocalizationRuntime.cs`、
`src/LocalizationScripts.cs`、`src/Program.cs`。用备份目录覆盖即可回滚，Codex 安装目录未被修改。
