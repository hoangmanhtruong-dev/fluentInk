using System.IO;
using System.Text;
using System.Text.Json;

namespace FluentInk.UI.Services;

public enum CloudProviderKind
{
    OneDrive,
    GoogleDrive,
}

public sealed record CloudProviderConfig(
    CloudProviderKind Provider,
    bool Enabled,
    string Scope,
    string? CustomFolderPath = null,
    DateTimeOffset? LastSyncedUtc = null,
    string? LastError = null
);

public sealed record CloudSyncSettings(
    CloudProviderConfig OneDrive,
    CloudProviderConfig GoogleDrive,
    Dictionary<string, DateTimeOffset>? FileSyncTimestamps = null
);

public sealed record CloudSyncResult(
    bool Success,
    CloudProviderKind Provider,
    string? DestinationPath,
    bool HadConflict,
    string Message
);

public sealed class CloudSyncService
{
    public const string OneDriveScope = "Files.ReadWrite.AppFolder";
    public const string GoogleDriveScope = "drive.file";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _settingsPath;

    public CloudSyncSettings Settings { get; private set; }
    public string SettingsPath => _settingsPath;

    public CloudSyncService(string? settingsPath = null)
    {
        _settingsPath = string.IsNullOrWhiteSpace(settingsPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FluentInk",
                "cloud-sync.json"
            )
            : settingsPath;
        Settings = Load(_settingsPath);
    }

    public CloudProviderConfig GetConfig(CloudProviderKind provider) =>
        provider == CloudProviderKind.OneDrive ? Settings.OneDrive : Settings.GoogleDrive;

    public static string? DetectLocalFolder(CloudProviderKind provider)
    {
        if (provider == CloudProviderKind.OneDrive)
        {
            foreach (var envVar in new[] { "OneDriveCommercial", "OneDriveConsumer", "OneDrive" })
            {
                var value = Environment.GetEnvironmentVariable(envVar);
                if (!string.IsNullOrWhiteSpace(value) && Directory.Exists(value))
                    return value;
            }
            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "OneDrive"
            );
            return Directory.Exists(fallback) ? fallback : null;
        }

        // Google Drive local sync folder detection (Google Drive for Desktop / legacy Backup & Sync)
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var candidate in new[]
        {
            Path.Combine(userProfile, "Google Drive"),
            Path.Combine(userProfile, "My Drive"),
        })
        {
            if (Directory.Exists(candidate))
                return candidate;
        }

        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady)
                    continue;
                foreach (var sub in new[] { "My Drive", "Drive của tôi" })
                {
                    var mounted = Path.Combine(drive.RootDirectory.FullName, sub);
                    if (Directory.Exists(mounted))
                        return mounted;
                }
            }
        }
        catch { }

        return null;
    }

    public string? ResolveTargetFolder(CloudProviderKind provider)
    {
        var cfg = GetConfig(provider);
        if (!string.IsNullOrWhiteSpace(cfg.CustomFolderPath))
            return cfg.CustomFolderPath;

        var root = DetectLocalFolder(provider);
        if (string.IsNullOrWhiteSpace(root))
            return null;

        // Enforce scoped app subfolder so FluentInk never touches unrelated user files.
        return provider == CloudProviderKind.OneDrive
            ? Path.Combine(root, "Apps", "FluentInk")
            : Path.Combine(root, "FluentInk");
    }

    public void SetEnabled(CloudProviderKind provider, bool enabled)
    {
        UpdateConfig(provider, cfg => cfg with { Enabled = enabled, LastError = null });
    }

    public void SetCustomFolder(CloudProviderKind provider, string? customFolderPath)
    {
        string? normalized = string.IsNullOrWhiteSpace(customFolderPath)
            ? null
            : customFolderPath.Trim();
        UpdateConfig(provider, cfg => cfg with { CustomFolderPath = normalized, LastError = null });
    }

    public async Task<CloudSyncResult> SyncFileAsync(
        string sourceFilePath,
        CloudProviderKind provider,
        CancellationToken ct = default
    )
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
            return new CloudSyncResult(false, provider, null, false, "Source file does not exist.");

        var targetFolder = ResolveTargetFolder(provider);
        if (string.IsNullOrWhiteSpace(targetFolder))
        {
            string msg = $"{provider} sync folder not detected. Choose a custom sync folder.";
            UpdateConfig(provider, cfg => cfg with { LastError = msg });
            return new CloudSyncResult(false, provider, null, false, msg);
        }

        try
        {
            Directory.CreateDirectory(targetFolder);
            string fileName = Path.GetFileName(sourceFilePath);
            string directTarget = Path.Combine(targetFolder, fileName);
            string syncKey = $"{provider}:{directTarget.ToLowerInvariant()}";

            bool hadConflict = false;
            string destinationPath = directTarget;

            if (File.Exists(directTarget))
            {
                var remoteWriteUtc = File.GetLastWriteTimeUtc(directTarget);
                DateTimeOffset lastSyncUtc = default;
                bool hasRecorded = Settings.FileSyncTimestamps != null
                    && Settings.FileSyncTimestamps.TryGetValue(syncKey, out lastSyncUtc);

                // If remote file was modified externally since our last sync (or pre-existed with different content),
                // write conflict-safe copy so no work is ever silently overwritten.
                bool remoteNewerThanLastSync = hasRecorded
                    && remoteWriteUtc > lastSyncUtc.UtcDateTime.AddSeconds(2);
                bool unknownPreExisting = !hasRecorded && !FilesHaveSameLengthAndTimestamp(sourceFilePath, directTarget);

                if (remoteNewerThanLastSync || unknownPreExisting)
                {
                    hadConflict = true;
                    destinationPath = BuildConflictSafePath(targetFolder, fileName, DateTime.UtcNow);
                }
            }

            // Atomic copy via temporary file in destination folder.
            string tempPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var src = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true))
                await using (var dst = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                {
                    await src.CopyToAsync(dst, ct);
                    await dst.FlushAsync(ct);
                }
                File.Move(tempPath, destinationPath, overwrite: !hadConflict);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }

            var syncedNow = DateTimeOffset.UtcNow;
            var timestamps = new Dictionary<string, DateTimeOffset>(
                Settings.FileSyncTimestamps ?? [],
                StringComparer.OrdinalIgnoreCase
            )
            {
                [syncKey] = syncedNow,
            };
            Settings = Settings with { FileSyncTimestamps = timestamps };
            UpdateConfig(provider, cfg => cfg with { LastSyncedUtc = syncedNow, LastError = null });

            string message = hadConflict
                ? $"Synced conflict copy: {Path.GetFileName(destinationPath)}"
                : $"Synced to {provider}: {Path.GetFileName(destinationPath)}";
            return new CloudSyncResult(true, provider, destinationPath, hadConflict, message);
        }
        catch (Exception ex)
        {
            UpdateConfig(provider, cfg => cfg with { LastError = ex.Message });
            return new CloudSyncResult(false, provider, null, false, ex.Message);
        }
    }

    public async Task<IReadOnlyList<CloudSyncResult>> SyncToAllEnabledAsync(
        string sourceFilePath,
        CancellationToken ct = default
    )
    {
        var results = new List<CloudSyncResult>();
        if (Settings.OneDrive.Enabled)
            results.Add(await SyncFileAsync(sourceFilePath, CloudProviderKind.OneDrive, ct));
        if (Settings.GoogleDrive.Enabled)
            results.Add(await SyncFileAsync(sourceFilePath, CloudProviderKind.GoogleDrive, ct));
        return results;
    }

    public static string BuildConflictSafePath(string folder, string fileName, DateTime utcNow)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        string dateStamp = utcNow.ToString("yyyyMMdd");
        string candidate = Path.Combine(folder, $"{stem}-conflict-{dateStamp}{ext}");
        int suffix = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(folder, $"{stem}-conflict-{dateStamp}-{suffix}{ext}");
            suffix++;
        }
        return candidate;
    }

    private static bool FilesHaveSameLengthAndTimestamp(string pathA, string pathB)
    {
        var a = new FileInfo(pathA);
        var b = new FileInfo(pathB);
        return a.Length == b.Length && Math.Abs((a.LastWriteTimeUtc - b.LastWriteTimeUtc).TotalSeconds) <= 2;
    }

    private void UpdateConfig(CloudProviderKind provider, Func<CloudProviderConfig, CloudProviderConfig> mutate)
    {
        Settings = provider == CloudProviderKind.OneDrive
            ? Settings with { OneDrive = mutate(Settings.OneDrive) }
            : Settings with { GoogleDrive = mutate(Settings.GoogleDrive) };
        Save();
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            string temp = _settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Settings, JsonOptions), Encoding.UTF8);
            File.Move(temp, _settingsPath, overwrite: true);
        }
        catch { }
    }

    private static CloudSyncSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<CloudSyncSettings>(
                    File.ReadAllText(path, Encoding.UTF8),
                    JsonOptions
                );
                if (loaded != null)
                {
                    return new CloudSyncSettings(
                        loaded.OneDrive ?? DefaultProvider(CloudProviderKind.OneDrive),
                        loaded.GoogleDrive ?? DefaultProvider(CloudProviderKind.GoogleDrive),
                        loaded.FileSyncTimestamps ?? []
                    );
                }
            }
        }
        catch { }

        return new CloudSyncSettings(
            DefaultProvider(CloudProviderKind.OneDrive),
            DefaultProvider(CloudProviderKind.GoogleDrive),
            []
        );
    }

    private static CloudProviderConfig DefaultProvider(CloudProviderKind provider) =>
        new(
            provider,
            Enabled: false,
            Scope: provider == CloudProviderKind.OneDrive ? OneDriveScope : GoogleDriveScope
        );
}
