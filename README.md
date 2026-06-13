# Codex History Limit Patch

[中文说明](./README.zh-CN.md)

A small Windows utility that creates a patched local clone of the Codex desktop app so the native recent conversation list can show more than the default history limit.

This project does not inject a floating panel, does not patch the sidebar DOM at runtime, and does not distribute Codex binaries. It only patches your local copy after you run the tool on your own machine.

## What It Does

Codex desktop currently limits the native recent conversation list inside its frontend bundle. This tool:

1. Finds the local Codex desktop app folder.
2. Copies the app into a writable user folder.
3. Dynamically detects the current request limit and display slice limit.
4. Updates both values to the number you choose.
5. Updates the ASAR integrity hash for the patched file.
6. Starts the patched Codex clone.

The tool does not assume the original value is always `50`. If a user already patched it, or a future Codex build changes the number, the tool first detects the current value and then applies the requested limit.

## Repository Name

Recommended GitHub repository name:

```text
codex-history-limit-patch
```

## Compatibility

Tested on:

- Windows 11
- Microsoft Store Codex desktop `26.608.1337.0` and `26.609.4994.0`
- .NET 9 SDK/runtime environment

Expected to work on nearby Codex desktop builds where the frontend still contains:

- `webview/assets/app-server-manager-signals-*.js`
- `listRecentThreads({limit:<number>,cursor:this.nextRecentConversationCursor})`
- `replaceThreadSummaries(...),<var>=<var>.slice(0,<number>)`

If Codex changes this implementation, the tool should stop with an error rather than guessing.

## Download

Use the latest GitHub Release and download:

```text
CodexHistoryLimitPatch-v0.1.0-win-x64.zip
```

Extract all files into one folder. Do not run the `.exe` alone without the accompanying `.dll`, `.deps.json`, and `.runtimeconfig.json` files unless a future self-contained build is provided.

## Usage

Close Codex / Codex++ first. Then open PowerShell in the extracted folder:

```powershell
.\CodexHistoryLimitPatch.exe --limit 200
```

Choose a different limit:

```powershell
.\CodexHistoryLimitPatch.exe --limit 300
```

Supported range:

```text
51-999
```

Dry run only:

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --dry-run
```

Patch but do not start Codex:

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --no-start
```

Recreate the patched clone from the current installed Codex app:

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --reclone
```

Internal detailed log:

```powershell
.\CodexHistoryLimitPatch.exe --limit 300 --beta-log
```

`--beta-log` records internal details such as the ASAR target path, detected old limits, replacement summary, and hashes. Do not enable it for public support logs if you do not want to disclose patch details.

## Output Location

By default, patched Codex is placed under:

```text
%LOCALAPPDATA%\CodexHistoryLimitPatched\limit-<number>\app\Codex.exe
```

Logs are written to:

```text
%LOCALAPPDATA%\CodexHistoryLimitPatched\limit-<number>\logs
```

## Build From Source

```powershell
dotnet build .\src\CodexHistoryLimitPatch\CodexHistoryLimitPatch.csproj -c Release --configfile .\src\CodexHistoryLimitPatch\NuGet.Config
```

The current release is framework-dependent and requires .NET 9 Runtime or SDK on the target machine.

## Disclaimer

This is an unofficial community tool. It is not affiliated with, endorsed by, or supported by OpenAI. Codex is a product of OpenAI or its respective rights holders.

This project does not include or redistribute Codex application files. The tool only operates on a Codex installation already present on the user's own computer and creates a local patched clone for that user.

Use at your own risk. Codex updates may break this tool. The tool now tries to discover updated Store package paths automatically, but frontend implementation changes can still require a new release. Modifying local application files or clones may violate your organization's software policy. Review the source code before running it.