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

## v1.0.2 稳定性修复

升级时先从托盘退出旧版，保留原目录中的 `KeyBridge.config.json`，替换 `KeyBridge.exe` 后启动。程序维持 v1.0.1 的窗口布局、映射规则格式与默认按键。开机自启仍指向原来的 EXE 路径。

- 录制窗口失焦、最小化、隐藏、关闭或等待 15 秒后停止录制。暂停快捷键与映射冲突时给出提示，设置单键开关需要确认。
- 关掉 NumLock 后仍能区分独立导航键和小键盘。长按快捷键保持首次按下时的拦截决定，单键目标仍可重复。
- 模板覆盖原规则前先确认。导入配置先校验并提示替换范围。保留本机主题、开机自启、关闭到托盘和更新设置。
- 保存前一版配置为同目录的 `KeyBridge.config.json.bak`，可通过「导入配置」选择。启动时如果主文件损坏，保留 `.corrupt-…` 原件并尝试恢复备份，无有效备份时暂停映射。
- 键盘监听安装失败可通过原有总开关或托盘重试。发送失败不累计成功次数。开机静默启动同样遵循自动检查更新的设置。

## 本地构建

环境要求：Windows 10/11 + .NET SDK（8.0 / 9.0 / 10.0 均可，编译目标为 `net48`）。

```powershell
dotnet build src/KeyBridge/KeyBridge.csproj -c Release
```

构建产物位于 `src/KeyBridge/bin/Release/net48/KeyBridge.exe`（单文件，无额外外部 DLL 依赖）。

## 回归检查

在 Windows 平台从仓库根目录执行以下命令。测试程序直接引用本次编译的 KeyBridge.exe，使用独立临时配置和模拟按键。命令失败时会返回非零退出码。

```powershell
dotnet build tests/KeyBridge.Tests/KeyBridge.Tests.csproj -c Release
& .\tests\KeyBridge.Tests\bin\Release\net48\KeyBridge.Tests.exe
```

可选的 `--desktop` 检查需要本地交互式 Windows 会话。它在新建的独立桌面上安装并移除真实钩子，然后以模拟输入测试 WPF 窗口的录制、取消、切换焦点和主题加载。测试不会切换当前桌面或发送系统按键。加上 `--check-profile "配置文件路径"` 可单独做旧配置的只读兼容性检查，写入测试使用临时文件。

## 自动发布（GitHub Actions）

仓库已配置 `.github/workflows/release.yml`。发布工作流从 `vX.Y.Z` 标签读取版本，构建后校对程序集、文件及产品版本并运行离线回归检查，全部通过后才会发布。手动构建沿用项目文件中的版本，不发布 Release。标签发布示例如下。

```powershell
git tag v1.0.2
git push origin v1.0.2
```

## 开源协议

基于 [MIT License](LICENSE) 开源。
