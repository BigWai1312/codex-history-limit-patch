# Codex 历史列表上限补丁

一个 Windows 小工具，用来创建 Codex 桌面端的本地补丁克隆版，让原生「最近对话」列表显示超过默认上限的历史会话。

它不是脚本浮层，也不是运行时 DOM 补丁。工具会复制你本机已经安装的 Codex 到用户可写目录，然后只修改这个克隆版。

## 它做了什么

工具会：

1. 自动寻找本机 Codex 桌面端安装目录。
2. 把 Codex 复制到用户目录下的可写位置。
3. 动态识别当前版本里的历史请求上限和显示裁剪上限。
4. 把这两个值改成你指定的数字。
5. 更新 ASAR 内对应文件的完整性 hash。
6. 启动补丁后的 Codex 克隆版。

工具不会固定假设原始上限一定是 `50`。如果别人已经改过，或者以后 Codex 官方把数字改成 `100`、`200` 等，它会先识别当前数字，再改成你传入的 `--limit`。

## 兼容性

已测试环境：

- Windows 11
- Microsoft Store 版 Codex 桌面端 `26.608.1337.0` 和 `26.609.4994.0`
- .NET 9 SDK / Runtime 环境

预期适配相近版本的 Codex 桌面端，但前提是前端实现里仍然存在类似结构：

- `webview/assets/app-server-manager-signals-*.js`
- `listRecentThreads({limit:<数字>,cursor:this.nextRecentConversationCursor})`
- `replaceThreadSummaries(...),<变量>=<变量>.slice(0,<数字>)`

如果 Codex 后续重构了这段逻辑，工具会报错停止，而不是乱猜位置。

## 下载

在 GitHub Release 下载：

```text
CodexHistoryLimitPatch-v0.1.0-win-x64.zip
```

解压后不要只单独拿 `.exe` 运行。当前版本还需要同目录下的：

- `CodexHistoryLimitPatch.dll`
- `CodexHistoryLimitPatch.deps.json`
- `CodexHistoryLimitPatch.runtimeconfig.json`

当前发行版依赖目标电脑安装 .NET 9 Runtime 或 SDK。

## 使用方法

先关闭正在运行的 Codex / Codex++，然后在解压目录打开 PowerShell：

```powershell
.\CodexHistoryLimitPatch.exe --limit 200
```

改成其它数字：

```powershell
.\CodexHistoryLimitPatch.exe --limit 300
```

支持范围：

```text
51-999
```

只检测，不修改：

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --dry-run
```

只生成/修改克隆版，不自动启动：

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --no-start
```

删除旧克隆，重新从当前 Codex 安装目录复制并修改：

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --reclone
```

内测详细日志：

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --beta-log
```

`--beta-log` 会记录内部细节，比如 ASAR 目标路径、检测到的旧上限、替换摘要和 hash。如果你不想公开补丁方法，不建议让普通用户开启或上传这个日志。

## 输出位置

默认补丁版 Codex 会放在：

```text
%LOCALAPPDATA%\CodexHistoryLimitPatched\limit-<数字>\app\Codex.exe
```

日志会写到：

```text
%LOCALAPPDATA%\CodexHistoryLimitPatched\limit-<数字>\logs
```

## 常见问题

### 启动后还是旧 Codex？

通常是因为原来的 Codex 没有完全关闭。Codex 有单实例锁，如果旧实例还在，启动补丁版可能只是把请求转发给旧窗口。

处理方式：关闭 Codex / Codex++ 后重新运行工具。

### 更新 Codex 后还有效吗？

Codex 更新后建议重新运行一次工具。如果怀疑克隆版还是旧版本，加 `--reclone`：

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --reclone
```

### 能不能直接修改 Microsoft Store 安装目录？

不建议。`C:\Program Files\WindowsApps` 通常由 Windows 保护，普通用户无法可靠写入。所以工具采用「复制一份到用户目录再修改」的方式。

## 从源码构建

```powershell
dotnet build .\src\CodexHistoryLimitPatch\CodexHistoryLimitPatch.csproj -c Release --configfile .\src\CodexHistoryLimitPatch\NuGet.Config
```

## 免责声明

这是非官方社区工具，与 OpenAI 没有关联，也不受 OpenAI 支持或背书。Codex 是 OpenAI 或其权利方的产品。

本项目不包含、不分发 Codex 应用本体。工具只会在用户自己的电脑上，基于用户已经安装的 Codex 创建本地克隆并进行修改。

请自行承担使用风险。Codex 更新可能导致工具失效。工具会尝试自动发现更新后的 Store 包路径，但如果前端实现被重构，仍然需要更新工具。修改本地应用克隆也可能不符合你所在组织的软件使用政策。运行前建议先阅读源码。