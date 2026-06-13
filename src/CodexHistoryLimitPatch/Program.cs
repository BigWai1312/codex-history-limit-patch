using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

const string DefaultInstallFolderName = "CodexHistoryLimitPatched";

try
{
    var options = Options.Parse(args);
    if (options.ShowHelp)
    {
        PrintHelp();
        return 0;
    }

    if (options.Limit is < 51 or > 999)
    {
        Fail("Limit must be between 51 and 999.");
        return 2;
    }

    var sourceApp = options.SourceApp ?? FindRunningCodexApp() ?? FindKnownCodexApp();
    if (sourceApp is null)
    {
        Fail("Could not find Codex. Start Codex once, then run this tool again, or pass --source-app.");
        return 3;
    }

    if (!Directory.Exists(sourceApp))
    {
        Fail($"Source app folder does not exist: {sourceApp}");
        return 3;
    }

    var installRoot = options.InstallRoot ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        DefaultInstallFolderName,
        $"limit-{options.Limit}");
    var targetApp = Path.Combine(installRoot, "app");
    var targetExe = Path.Combine(targetApp, "Codex.exe");
    var targetAsar = Path.Combine(targetApp, "resources", "app.asar");
    var sourceAsar = Path.Combine(sourceApp, "resources", "app.asar");
    var logDir = Path.Combine(installRoot, "logs");
    var backupDir = Path.Combine(installRoot, "backups");

    Directory.CreateDirectory(installRoot);
    Directory.CreateDirectory(logDir);

    if (options.Write && (!File.Exists(targetExe) || options.Reclone))
    {
        if (Directory.Exists(targetApp))
        {
            Directory.Delete(targetApp, recursive: true);
        }
        CopyDirectory(sourceApp, targetApp);
    }

    var effectiveAsar = options.Write ? targetAsar : sourceAsar;
    var patchReport = PatchAsar(effectiveAsar, options.Limit, backupDir, options.Write);
    var publicLog = WritePublicLog(logDir, options, sourceApp, targetExe, patchReport);
    string? betaLog = null;
    if (options.BetaLog)
    {
        betaLog = WriteBetaLog(logDir, options, sourceApp, targetAsar, patchReport);
    }

    Console.WriteLine(patchReport.AlreadyPatched ? "Codex history limit was already patched." : "Codex history limit patch completed.");
    Console.WriteLine($"Limit: {options.Limit}");
    Console.WriteLine(options.Write ? $"Patched app: {targetExe}" : $"Detected source app: {sourceApp}");
    Console.WriteLine($"Log: {publicLog}");
    if (betaLog is not null)
    {
        Console.WriteLine($"Beta log: {betaLog}");
    }

    if (!options.NoStart && options.Write)
    {
        StartCodex(targetExe, targetApp);
    }

    return 0;
}
catch (Exception ex)
{
    Fail(ex.Message);
    return 1;
}

static PatchReport PatchAsar(string asarPath, int limit, string backupDir, bool write)
{
    if (!File.Exists(asarPath))
    {
        throw new FileNotFoundException("app.asar was not found.", asarPath);
    }

    var archive = AsarArchive.Read(asarPath);
    var target = archive.FindPatchTarget();
    if (target is null)
    {
        throw new InvalidOperationException("Could not find a compatible Codex history limit target.");
    }

    var beforeHash = Sha256Hex(target.Body);
    var headerHash = target.Entry?["integrity"]?["hash"]?.GetValue<string>();
    if (!string.IsNullOrWhiteSpace(headerHash) && !string.Equals(headerHash, beforeHash, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("ASAR integrity check failed before patching.");
    }

    var patch = PatchText(target.Text, limit);
    var patchedBody = Encoding.UTF8.GetBytes(patch.Text);
    if (patchedBody.Length != target.Body.Length)
    {
        throw new InvalidOperationException("Patched file size changed unexpectedly.");
    }

    var afterHash = Sha256Hex(patchedBody);
    var report = new PatchReport(
        asarPath,
        target.Path,
        limit,
        write,
        patch.AlreadyPatched,
        target.Body.Length,
        beforeHash,
        afterHash,
        patch.Replacements,
        patch.DetectedRequestLimit,
        patch.DetectedDisplayLimit,
        null);

    if (!write || patch.AlreadyPatched)
    {
        return report;
    }

    Directory.CreateDirectory(backupDir);
    var backupPath = Path.Combine(backupDir, $"app.asar.{DateTimeOffset.Now:yyyyMMdd-HHmmss}.bak");
    File.Copy(asarPath, backupPath, overwrite: false);

        System.Buffer.BlockCopy(patchedBody, 0, archive.Buffer, target.ContentOffset, patchedBody.Length);
    if (target.Entry?["integrity"] is JsonObject integrity)
    {
        integrity["hash"] = afterHash;
        if (integrity["blocks"] is JsonArray blocks && blocks.Count == 1)
        {
            blocks[0] = afterHash;
        }
    }

    archive.WriteHeader();
    File.WriteAllBytes(asarPath, archive.Buffer);

    return report with { BackupPath = backupPath };
}

static PatchResult PatchText(string original, int limit)
{
    var limitText = limit.ToString();
    var recentLimitRegex = new Regex(@"listRecentThreads\(\{limit:(\d{1,4}),cursor:this\.nextRecentConversationCursor\}\)", RegexOptions.CultureInvariant);
    var sliceRegex = new Regex(@"replaceThreadSummaries\((?<summaryVar>[A-Za-z_$][\w$]*)\),(?<outVar>[A-Za-z_$][\w$]*)=(?<dataVar>[A-Za-z_$][\w$]*)\.slice\(0,(?<limit>\d{1,4})\)", RegexOptions.CultureInvariant);
    var recentLimitMatches = recentLimitRegex.Matches(original);
    var sliceMatches = sliceRegex.Matches(original)
        .Where(match => match.Groups["limit"].Success)
        .ToArray();

    if (recentLimitMatches.Count != 1)
    {
        throw new InvalidOperationException($"Expected exactly one recent list limit, found {recentLimitMatches.Count}.");
    }
    if (sliceMatches.Length != 1)
    {
        throw new InvalidOperationException($"Expected exactly one recent display slice limit, found {sliceMatches.Length}.");
    }

    var currentRequestLimit = int.Parse(recentLimitMatches[0].Groups[1].Value);
    var currentDisplayLimit = int.Parse(sliceMatches[0].Groups["limit"].Value);
    var replacements = new Dictionary<string, int>
    {
        [$"request_limit:{currentRequestLimit}->{limit}"] = 1,
        [$"display_limit:{currentDisplayLimit}->{limit}"] = 1
    };

    if (currentRequestLimit == limit && currentDisplayLimit == limit)
    {
        return new PatchResult(original, true, replacements, currentRequestLimit, currentDisplayLimit);
    }

    var patched = recentLimitRegex.Replace(original, $"listRecentThreads({{limit:{limitText},cursor:this.nextRecentConversationCursor}})", 1);
    patched = sliceRegex.Replace(
        patched,
        match => $"replaceThreadSummaries({match.Groups["summaryVar"].Value}),{match.Groups["outVar"].Value}={match.Groups["dataVar"].Value}.slice(0,{limitText})",
        1);

    var delta = Encoding.UTF8.GetByteCount(patched) - Encoding.UTF8.GetByteCount(original);
    if (delta > 0)
    {
        const string sourceMap = "\n//# sourceMappingURL=";
        var index = patched.LastIndexOf(sourceMap, StringComparison.Ordinal);
        if (index < delta)
        {
            throw new InvalidOperationException("Could not keep ASAR offsets stable.");
        }
        patched = patched.Remove(index - delta, delta);
    }
    else if (delta < 0)
    {
        throw new InvalidOperationException("Patch unexpectedly shrank the target file.");
    }

    return new PatchResult(patched, false, replacements, currentRequestLimit, currentDisplayLimit);
}

static string WritePublicLog(string logDir, Options options, string sourceApp, string targetExe, PatchReport report)
{
    var logPath = Path.Combine(logDir, $"patch-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log");
    var lines = new List<string>
    {
        $"time={DateTimeOffset.Now:O}",
        $"limit={options.Limit}",
        $"mode={(options.Write ? "write" : "dry-run")}",
        $"source_app={sourceApp}",
        $"patched_app={targetExe}",
        $"result={(report.AlreadyPatched ? "already_patched" : "patched_or_ready")}",
        $"detected_request_limit={report.DetectedRequestLimit}",
        $"detected_display_limit={report.DetectedDisplayLimit}",
        $"backup={(report.BackupPath ?? "")}"
    };
    File.WriteAllLines(logPath, lines, Encoding.UTF8);
    return logPath;
}

static string WriteBetaLog(string logDir, Options options, string sourceApp, string targetAsar, PatchReport report)
{
    var logPath = Path.Combine(logDir, $"beta-patch-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log");
    var lines = new List<string>
    {
        $"time={DateTimeOffset.Now:O}",
        $"source_app={sourceApp}",
        $"asar={targetAsar}",
        $"target_path={report.TargetPath}",
        $"limit={options.Limit}",
        $"byte_size={report.ByteSize}",
        $"before_hash={report.BeforeHash}",
        $"after_hash={report.AfterHash}",
        $"already_patched={report.AlreadyPatched}",
        $"detected_request_limit={report.DetectedRequestLimit}",
        $"detected_display_limit={report.DetectedDisplayLimit}",
        $"backup={report.BackupPath ?? ""}"
    };
    foreach (var (needle, count) in report.Replacements)
    {
        lines.Add($"replacement={needle},count={count}");
    }
    File.WriteAllLines(logPath, lines, Encoding.UTF8);
    return logPath;
}

static string? FindRunningCodexApp()
{
    foreach (var process in Process.GetProcessesByName("Codex"))
    {
        try
        {
            var path = process.MainModule?.FileName;
            if (path is null) continue;
            if (path.Contains(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(@"\app\Codex.exe", StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetDirectoryName(path);
            }
        }
        catch
        {
            // Some protected child processes do not expose MainModule.
        }
    }
    return null;
}

static string? FindKnownCodexApp()
{
    var appx = FindCodexAppFromAppxPackage();
    if (appx is not null)
    {
        return appx;
    }

    return FindCodexAppFromWindowsApps();
}

static string? FindCodexAppFromAppxPackage()
{
    try
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add("(Get-AppxPackage -Name OpenAI.Codex | Sort-Object Version -Descending | Select-Object -First 1 -ExpandProperty InstallLocation)");
        using var process = Process.Start(psi);
        if (process is null) return null;
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit(5000);
        if (string.IsNullOrWhiteSpace(output)) return null;
        var app = Path.Combine(output, "app");
        return File.Exists(Path.Combine(app, "resources", "app.asar")) ? app : null;
    }
    catch
    {
        return null;
    }
}

static string? FindCodexAppFromWindowsApps()
{
    const string windowsApps = @"C:\Program Files\WindowsApps";
    try
    {
        if (!Directory.Exists(windowsApps)) return null;
        return Directory.EnumerateDirectories(windowsApps, "OpenAI.Codex_*__2p2nqsd0c76g0", SearchOption.TopDirectoryOnly)
            .Select(dir => Path.Combine(dir, "app"))
            .Where(app => File.Exists(Path.Combine(app, "resources", "app.asar")))
            .OrderByDescending(app => File.GetLastWriteTimeUtc(Path.Combine(app, "resources", "app.asar")))
            .FirstOrDefault();
    }
    catch
    {
        return null;
    }
}

static void CopyDirectory(string sourceDir, string targetDir)
{
    Directory.CreateDirectory(targetDir);
    foreach (var directory in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
    {
        Directory.CreateDirectory(Path.Combine(targetDir, Path.GetRelativePath(sourceDir, directory)));
    }
    foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
    {
        var target = Path.Combine(targetDir, Path.GetRelativePath(sourceDir, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, overwrite: true);
    }
}

static void StartCodex(string exePath, string workingDirectory)
{
    Process.Start(new ProcessStartInfo
    {
        FileName = exePath,
        WorkingDirectory = workingDirectory,
        UseShellExecute = true
    });
}

static string Sha256Hex(byte[] bytes)
{
    return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

static void PrintHelp()
{
    Console.WriteLine("""
CodexHistoryLimitPatch

Usage:
  CodexHistoryLimitPatch.exe --limit 200
  CodexHistoryLimitPatch.exe --limit 300 --no-start
  CodexHistoryLimitPatch.exe --limit 200 --source-app "C:\Program Files\WindowsApps\OpenAI.Codex_VERSION_x64__PACKAGE\app"

Options:
  --limit N        Conversation history limit, 51-999. Default: 200
  --source-app P   Source Codex app folder.
  --install-root P Patched clone output folder.
  --dry-run        Do not modify files.
  --no-start       Do not start patched Codex after patching.
  --reclone        Delete and recreate the patched clone.
  --beta-log       Write detailed internal patch log.
  --help           Show help.
""");
}

static void Fail(string message)
{
    Console.Error.WriteLine($"Error: {message}");
}

sealed record Options(
    int Limit,
    string? SourceApp,
    string? InstallRoot,
    bool Write,
    bool NoStart,
    bool Reclone,
    bool BetaLog,
    bool ShowHelp)
{
    public static Options Parse(string[] args)
    {
        var limit = AppDefaults.DefaultLimit;
        string? sourceApp = null;
        string? installRoot = null;
        var write = true;
        var noStart = false;
        var reclone = false;
        var betaLog = false;
        var showHelp = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--limit":
                case "-l":
                    limit = int.Parse(RequireValue(args, ref i, arg));
                    break;
                case "--source-app":
                    sourceApp = RequireValue(args, ref i, arg);
                    break;
                case "--install-root":
                    installRoot = RequireValue(args, ref i, arg);
                    break;
                case "--dry-run":
                    write = false;
                    noStart = true;
                    break;
                case "--no-start":
                    noStart = true;
                    break;
                case "--reclone":
                    reclone = true;
                    break;
                case "--beta-log":
                    betaLog = true;
                    break;
                case "--help":
                case "-h":
                    showHelp = true;
                    break;
                default:
                    if (int.TryParse(arg, out var positionalLimit))
                    {
                        limit = positionalLimit;
                    }
                    else
                    {
                        throw new ArgumentException($"Unknown argument: {arg}");
                    }
                    break;
            }
        }

        return new Options(limit, sourceApp, installRoot, write, noStart, reclone, betaLog, showHelp);
    }

    private static string RequireValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"{option} requires a value.");
        }
        index++;
        return args[index];
    }
}

sealed class AsarArchive
{
    private readonly int _headerEnd;
    private readonly int _jsonLength;
    public byte[] Buffer { get; }
    public int DataStart { get; }
    public JsonObject Header { get; }

    private AsarArchive(byte[] buffer, int dataStart, int headerEnd, int jsonLength, JsonObject header)
    {
        Buffer = buffer;
        DataStart = dataStart;
        _headerEnd = headerEnd;
        _jsonLength = jsonLength;
        Header = header;
    }

    public static AsarArchive Read(string path)
    {
        var buffer = File.ReadAllBytes(path);
        if (buffer.Length < 16)
        {
            throw new InvalidOperationException("Invalid ASAR file.");
        }
        var headerSize = BitConverter.ToUInt32(buffer, 4);
        var jsonLength = checked((int)BitConverter.ToUInt32(buffer, 12));
        var headerText = Encoding.UTF8.GetString(buffer, 16, jsonLength);
        var header = JsonNode.Parse(headerText)?.AsObject()
            ?? throw new InvalidOperationException("Invalid ASAR header.");
        return new AsarArchive(buffer, checked(8 + (int)headerSize), 16 + jsonLength, jsonLength, header);
    }

    public PatchTarget? FindPatchTarget()
    {
        foreach (var (filePath, entry) in Walk(Header))
        {
            if (!filePath.StartsWith("webview/assets/app-server-manager-signals-", StringComparison.Ordinal) ||
                !filePath.EndsWith(".js", StringComparison.Ordinal))
            {
                continue;
            }

            var size = entry["size"]?.GetValue<int>() ?? 0;
            var offsetText = entry["offset"]?.GetValue<string>();
            if (size <= 0 || !long.TryParse(offsetText, out var offset))
            {
                continue;
            }

            var contentOffset = checked(DataStart + (int)offset);
            var body = new byte[size];
            System.Buffer.BlockCopy(Buffer, contentOffset, body, 0, size);
            var text = Encoding.UTF8.GetString(body);
            if (text.Contains("getRecentConversationDiscoveryLimit", StringComparison.Ordinal) &&
                text.Contains("onExpandedThreadHistoryLoaded", StringComparison.Ordinal) &&
                text.Contains("listRecentThreads({limit:", StringComparison.Ordinal) &&
                text.Contains(".slice(0,", StringComparison.Ordinal))
            {
                return new PatchTarget(filePath, entry, contentOffset, body, text);
            }
        }
        return null;
    }

    public void WriteHeader()
    {
        var json = Header.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        var bytes = Encoding.UTF8.GetBytes(json);
        if (bytes.Length > _jsonLength)
        {
            throw new InvalidOperationException("ASAR header grew too large.");
        }
        Array.Copy(bytes, 0, Buffer, 16, bytes.Length);
        Array.Fill(Buffer, (byte)0x20, 16 + bytes.Length, _headerEnd - (16 + bytes.Length));
    }

    private static IEnumerable<(string Path, JsonObject Entry)> Walk(JsonObject node, string prefix = "")
    {
        if (node["files"] is not JsonObject files)
        {
            yield break;
        }
        foreach (var (name, child) in files)
        {
            if (child is not JsonObject childObject)
            {
                continue;
            }
            var current = string.IsNullOrEmpty(prefix) ? name : $"{prefix}/{name}";
            if (childObject["files"] is JsonObject)
            {
                foreach (var item in Walk(childObject, current))
                {
                    yield return item;
                }
            }
            else
            {
                yield return (current, childObject);
            }
        }
    }
}

sealed record PatchTarget(string Path, JsonObject Entry, int ContentOffset, byte[] Body, string Text);
sealed record PatchResult(
    string Text,
    bool AlreadyPatched,
    Dictionary<string, int> Replacements,
    int DetectedRequestLimit,
    int DetectedDisplayLimit);
sealed record PatchReport(
    string AsarPath,
    string TargetPath,
    int Limit,
    bool Write,
    bool AlreadyPatched,
    int ByteSize,
    string BeforeHash,
    string AfterHash,
    Dictionary<string, int> Replacements,
    int DetectedRequestLimit,
    int DetectedDisplayLimit,
    string? BackupPath);

static class AppDefaults
{
    public const int DefaultLimit = 200;
}
