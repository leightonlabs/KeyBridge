# KeyBridge

[中文文档](#简介) | Lightweight, Modern Windows Global Shortcut & Key Remapper

## 简介

**KeyBridge** 是一款专为 **Windows 10 / Windows 11** 打造的开源、轻量、免安装的全局按键与快捷键映射工具。  
无需修改系统注册表，单文件即可随身携带至任意 Win10+ 电脑运行，支持将任意单键或组合键（例如小键盘 `Num 1`、`Num 2`、`Num 3` 等）自由映射为 `Ctrl+C`、`Ctrl+V` 或任意自定义快捷键组合。

### 核心特性

- **系统级全局生效**：基于 Windows 低级键盘钩子（`WH_KEYBOARD_LL`）与 `SendInput` 异步分发，不限于浏览器，全面适配浏览器、Office、代码编辑器、资源管理器等各类软件。
- **自由组合映射 & 可视化录制**：点击录制框直接按下任意物理键或组合键，支持 `单键 → 组合键`、`组合键 → 组合键`、`单键 → 单键` 自由配置，内置 `Ctrl+C / Ctrl+V / Ctrl+X / Ctrl+Z / Ctrl+A` 等常用模板。
- **小键盘智能适配（解决 NumLock 痛点）**：支持 3 种小键盘模式——
  - **始终生效（推荐）**：无论 `NumLock` 开关状态如何，物理小键盘均稳定触发映射，同时完全不影响独立方向键与 `Home/End/PgUp/PgDn`。
  - **仅 NumLock 开启时生效**
  - **仅 NumLock 关闭时生效（宏键盘模式）**：开 `NumLock` 正常输数字，关 `NumLock` 瞬间变身复制/粘贴快捷键区。
- **一键全局暂停/恢复**：默认 `Ctrl+Alt+P`（可自定义），随时暂停映射恢复原生按键输入。
- **高适用性与便携设计**：基于 Windows 10/11 系统自带 `.NET Framework 4.8` 构建，**纯原生单文件 EXE（无需安装任何额外运行库）**，支持配置自动便携保存与 JSON 导入导出。
- **现代 Fluent 视觉界面**：支持跟随系统 / 浅色 / 深色主题切换、拟物键帽徽章、高分屏（PerMonitorV2）清晰渲染、系统托盘驻留。
- **可选开机自启**：可在设置中一键开启/关闭开机静默启动到托盘（写入当前用户 `HKCU` 注册表项，无需管理员权限）。
- **远程升级检测**：内置 GitHub Releases 版本检测服务，检测到新版本后展示更新说明并一键跳转至本仓库 Release 页面下载更新。

## 快速使用

1. 前往 [Releases](https://github.com/leightonlabs/KeyBridge/releases) 下载最新版本的 `KeyBridge.exe`。
2. 双击直接运行（无需安装）。
3. 默认已预置常用小键盘映射（`Num 1 → Ctrl+C`、`Num 2 → Ctrl+V`、`Num 3 → Ctrl+X`），你可以直接启用、修改或点击「添加映射」自由录制任意组合。
4. 如需在任务管理器、管理员终端等高权限窗口中生效，可在「通用设置」中点击 **以管理员身份重启**。

## 本地构建

环境要求：Windows 10/11 + .NET SDK（8.0 / 9.0 / 10.0 均可，编译目标为 `net48`）。

```powershell
dotnet build src/KeyBridge/KeyBridge.csproj -c Release
```

构建产物位于 `src/KeyBridge/bin/Release/net48/KeyBridge.exe`（单文件，无额外外部 DLL 依赖）。

## 自动发布（GitHub Actions）

仓库已配置 `.github/workflows/release.yml`。当你更新版本号并推送标签（如 `v1.0.1`）时，GitHub Actions 将自动编译并发布对应版本的 `KeyBridge.exe` 到 GitHub Releases：

```powershell
git tag v1.0.1
git push origin v1.0.1
```

## 开源协议

基于 [MIT License](LICENSE) 开源。
