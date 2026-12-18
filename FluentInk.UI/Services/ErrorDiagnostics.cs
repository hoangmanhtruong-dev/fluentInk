using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FluentInk.InkEngine;

namespace FluentInk.UI.Services;

internal sealed record FriendlyError(
    string Title,
    string Summary,
    string Suggestion,
    string Code,
    string TechnicalDetails,
    string? LogPath
);

internal static class ErrorDiagnostics
{
    public static string LogsFolder =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FluentInk",
            "logs"
        );

    public static string LifecycleLogPath => Path.Combine(LogsFolder, "lifecycle.log");

    private static readonly Lock s_lifecycleLock = new();

    public static void WriteLifecycleEvent(string message)
    {
        if (Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR") != null)
            return;
        try
        {
            lock (s_lifecycleLock)
            {
                Directory.CreateDirectory(LogsFolder);
                if (File.Exists(LifecycleLogPath) && new FileInfo(LifecycleLogPath).Length > 256 * 1024)
                {
                    var prev = LifecycleLogPath + ".prev";
                    File.Move(LifecycleLogPath, prev, overwrite: true);
                }
                string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [PID:{Environment.ProcessId}] {message}{Environment.NewLine}";
                File.AppendAllText(LifecycleLogPath, line, Encoding.UTF8);
            }
        }
        catch { }
    }

    public static FriendlyError Classify(Exception ex, string? context = null, bool writeLog = true)
    {
        var root = Unwrap(ex);
        var (code, titleKey, bodyKey, tipKey) = root switch
        {
            UnauthorizedAccessException or System.Security.SecurityException =>
                ("ERR-PERM", "Err.PermTitle", "Err.PermBody", "Err.PermTip"),
            FileNotFoundException or DirectoryNotFoundException =>
                ("ERR-NOTFOUND", "Err.NotFoundTitle", "Err.NotFoundBody", "Err.NotFoundTip"),
            IOException =>
                ("ERR-IO", "Err.IoTitle", "Err.IoBody", "Err.IoTip"),
            CryptographicException =>
                ("ERR-CRYPTO", "Err.CryptoTitle", "Err.CryptoBody", "Err.CryptoTip"),
            GraphicsDeviceLostException =>
                ("ERR-GPU", "Err.GpuTitle", "Err.GpuBody", "Err.GpuTip"),
            FormatException or InvalidDataException or System.Text.Json.JsonException =>
                ("ERR-FORMAT", "Err.FormatTitle", "Err.FormatBody", "Err.FormatTip"),
            OutOfMemoryException =>
                ("ERR-MEM", "Err.MemTitle", "Err.MemBody", "Err.MemTip"),
            TimeoutException =>
                ("ERR-TIMEOUT", "Err.TimeoutTitle", "Err.TimeoutBody", "Err.TimeoutTip"),
            _ => ("ERR-UNEXPECTED", "Err.UnexpectedTitle", "Err.UnexpectedBody", "Err.UnexpectedTip"),
        };

        string rawMessage = string.IsNullOrWhiteSpace(root.Message) ? root.GetType().Name : root.Message.Trim();
        string? logPath = writeLog ? WriteCrashLog(ex, context ?? code) : null;

        var tech = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(context))
            tech.AppendLine($"Context: {context}");
        tech.AppendLine($"Code: {code}");
        tech.AppendLine($"Time (UTC): {DateTimeOffset.UtcNow:O}");
        tech.AppendLine($"Version: {typeof(ErrorDiagnostics).Assembly.GetName().Version}");
        tech.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})");
        tech.AppendLine();
        tech.AppendLine(ex.ToString());

        return new FriendlyError(
            Loc.T(titleKey),
            $"{Loc.T(bodyKey)}\n\n{rawMessage}",
            Loc.T(tipKey),
            code,
            tech.ToString().TrimEnd(),
            logPath
        );
    }

    public static string? WriteCrashLog(Exception ex, string source)
    {
        try
        {
            Directory.CreateDirectory(LogsFolder);
            string file = Path.Combine(
                LogsFolder,
                $"crash-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.log"
            );
            var sb = new StringBuilder();
            sb.AppendLine("=== FluentInk Diagnostic Log ===");
            sb.AppendLine($"Timestamp (UTC): {DateTimeOffset.UtcNow:O}");
            sb.AppendLine($"Source: {source}");
            sb.AppendLine($"Version: {typeof(ErrorDiagnostics).Assembly.GetName().Version}");
            sb.AppendLine($"OS: {RuntimeInformation.OSDescription}");
            sb.AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
            sb.AppendLine();
            sb.AppendLine(ex.ToString());
            File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
            PruneOldLogs();
            return file;
        }
        catch
        {
            return null;
        }
    }

    public static string FormatReport(FriendlyError error)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"[{error.Code}] {error.Title}");
        sb.AppendLine(error.Summary);
        sb.AppendLine();
        sb.AppendLine($"Suggestion: {error.Suggestion}");
        if (!string.IsNullOrEmpty(error.LogPath))
            sb.AppendLine($"Log: {error.LogPath}");
        sb.AppendLine();
        sb.AppendLine("--- Technical Details ---");
        sb.AppendLine(error.TechnicalDetails);
        return sb.ToString();
    }

    public static void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(LogsFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogsFolder}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public static void RevealFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private static Exception Unwrap(Exception ex)
    {
        while (ex is AggregateException agg && agg.InnerException != null)
            ex = agg.InnerException;
        while (ex is TargetInvocationException tie && tie.InnerException != null)
            ex = tie.InnerException;
        return ex;
    }

    private static void PruneOldLogs()
    {
        try
        {
            var files = Directory.GetFiles(LogsFolder, "crash-*.log")
                .OrderByDescending(File.GetCreationTimeUtc)
                .Skip(15);
            foreach (var old in files)
                File.Delete(old);
        }
        catch { }
    }
}
