using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WhynotOptimizer.Core.Backups;

namespace WhynotOptimizer.Core.Nvidia;

/// <summary>
/// Applies only existing LogLevel reductions and the documented NvTelemetry
/// endpoint replacement to allow-listed NVIDIA configuration files.
/// Every original file is backed up before the first write.
/// </summary>
public sealed class NvidiaTelemetryFileEditor
{
    private const int MaxFileBytes = 2 * 1024 * 1024;
    private const string TelemetryHost = "prod.otel.kaizen.nvidia.com";

    private static readonly Regex JsonLogLevel = new(
        @"(?<prefix>""logLevel""\s*:\s*)(?<value>[1-6])\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ConfLogLevel = new(
        @"(?<prefix>""?LogLevel""?\s*[:=]\s*)(?<value>[1-6])\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly BackupStore _backupStore;
    private readonly string[] _allowedRoots;

    public NvidiaTelemetryFileEditor(BackupStore? backupStore = null, IEnumerable<string>? allowedRoots = null)
    {
        _backupStore = backupStore ?? new BackupStore();
        _allowedRoots = (allowedRoots ?? GetAllowedRoots())
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public NvidiaTelemetryApplyResult Apply(
        IEnumerable<NvidiaTelemetryFinding> findings,
        string backupDirectory,
        string applicationVersion)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);

        var changes = new List<PendingFileChange>();
        foreach (var finding in findings.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (!IsAllowedNvidiaFile(finding.Path))
                continue;

            var info = new FileInfo(finding.Path);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxFileBytes)
                continue;

            var originalBytes = File.ReadAllBytes(finding.Path);
            var (originalText, encoding) = DecodeText(originalBytes);
            var modifiedText = BuildModifiedText(finding.Path, originalText);
            if (string.Equals(originalText, modifiedText, StringComparison.Ordinal))
                continue;

            if (Path.GetExtension(finding.Path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                try { using var _ = JsonDocument.Parse(modifiedText); }
                catch (JsonException) { continue; }
            }

            var modifiedBytes = encoding.GetPreamble().Concat(encoding.GetBytes(modifiedText)).ToArray();
            var afterHash = Convert.ToHexString(SHA256.HashData(modifiedBytes));
            changes.Add(new PendingFileChange(finding.Path, originalBytes, modifiedBytes, afterHash,
                info.LastWriteTimeUtc));
        }

        if (changes.Count == 0)
            return new NvidiaTelemetryApplyResult(null, 0, 0, "No supported changes were necessary.");

        var totalBackupBytes = changes.Sum(x => (long)x.OriginalBytes.Length);
        if (totalBackupBytes > 6 * 1024 * 1024)
            throw new InvalidOperationException("The selected NVIDIA configuration files exceed the safe backup size limit.");

        var now = DateTime.UtcNow;
        var manifest = new BackupManifest(
            BackupStore.CurrentSchemaVersion,
            Guid.NewGuid().ToString("N"),
            applicationVersion,
            now,
            changes.Select((change, index) => new BackupEntry(
                $"nvidia-file-{index + 1}",
                change.Path,
                "FileBytes",
                Convert.ToBase64String(change.OriginalBytes),
                now,
                change.AppliedSha256)).ToArray());

        // The backup is committed to disk before any target file is touched.
        var backupPath = _backupStore.Write(manifest, backupDirectory);
        var applied = new List<PendingFileChange>();

        try
        {
            foreach (var change in changes)
            {
                AtomicReplace(change.Path, change.ModifiedBytes);
                applied.Add(change);
                File.SetLastWriteTimeUtc(change.Path, change.OriginalLastWriteUtc);
            }
        }
        catch (Exception applyError)
        {
            var rollbackErrors = new List<string>();
            foreach (var change in applied.AsEnumerable().Reverse())
            {
                try
                {
                    AtomicReplace(change.Path, change.OriginalBytes);
                    File.SetLastWriteTimeUtc(change.Path, change.OriginalLastWriteUtc);
                }
                catch (Exception rollbackError)
                {
                    rollbackErrors.Add($"{change.Path}: {rollbackError.Message}");
                }
            }

            var detail = rollbackErrors.Count == 0
                ? "All files modified in this attempt were rolled back."
                : "Rollback needs attention: " + string.Join(" | ", rollbackErrors);
            throw new IOException($"NVIDIA configuration update failed. Backup retained at '{backupPath}'. {detail}",
                applyError);
        }

        return new NvidiaTelemetryApplyResult(backupPath, changes.Count, 0,
            "Logging settings were reduced in the selected files. The original files are backed up.");
    }

    public NvidiaTelemetryRestoreResult Restore(string backupPath)
    {
        var manifest = _backupStore.ReadAndValidate(backupPath);
        var restored = 0;
        var skipped = 0;
        var messages = new List<string>();

        foreach (var entry in manifest.Entries)
        {
            if (!string.Equals(entry.ValueKind, "FileBytes", StringComparison.Ordinal))
                continue;

            if (entry.OriginalValue is null || entry.AppliedValueSha256 is null ||
                !IsAllowedNvidiaFile(entry.Target))
            {
                skipped++;
                messages.Add($"Skipped invalid or out-of-scope file entry: {entry.Id}");
                continue;
            }

            try
            {
                if (!File.Exists(entry.Target))
                {
                    skipped++;
                    messages.Add($"Skipped missing file: {entry.Target}");
                    continue;
                }

                var currentBytes = File.ReadAllBytes(entry.Target);
                var currentHash = Convert.ToHexString(SHA256.HashData(currentBytes));
                if (!string.Equals(currentHash, entry.AppliedValueSha256, StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    messages.Add($"Skipped file changed since backup: {entry.Target}");
                    continue;
                }

                var originalBytes = Convert.FromBase64String(entry.OriginalValue);
                AtomicReplace(entry.Target, originalBytes);
                restored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       FormatException or System.Security.SecurityException)
            {
                skipped++;
                messages.Add($"Could not restore {entry.Target}: {ex.Message}");
            }
        }

        return new NvidiaTelemetryRestoreResult(restored, skipped, messages);
    }

    private static string BuildModifiedText(string path, string content)
    {
        var extension = Path.GetExtension(path);
        var modified = extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
            ? JsonLogLevel.Replace(content, "${prefix}0")
            : extension.Equals(".conf", StringComparison.OrdinalIgnoreCase)
                ? ConfLogLevel.Replace(content, "${prefix}0")
                : content;

        if (Path.GetFileName(path).Equals("NvTelemetry.json", StringComparison.OrdinalIgnoreCase))
            modified = Regex.Replace(modified, Regex.Escape(TelemetryHost), "0.0.0.0",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return modified;
    }

    private static (string Text, Encoding Encoding) DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return (new UTF8Encoding(true, true).GetString(bytes, 3, bytes.Length - 3), new UTF8Encoding(true, true));
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), Encoding.Unicode);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), Encoding.BigEndianUnicode);

        var utf8 = new UTF8Encoding(false, true);
        return (utf8.GetString(bytes), utf8);
    }

    private bool IsAllowedNvidiaFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return false; }

        var extension = Path.GetExtension(fullPath);
        if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".conf", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var root in _allowedRoots)
        {
            try
            {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                    continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { continue; }

            var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = Path.GetRelativePath(root, fullPath);
            var current = root;
            try
            {
                foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                {
                    current = Path.Combine(current, segment);
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        return false;
                }

                var normalized = relative.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                if (normalized.Split(Path.DirectorySeparatorChar).Any(part =>
                    part.Equals("DriverStore", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("FileRepository", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("Installer2", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("Download", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("Downloads", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("Temp", StringComparison.OrdinalIgnoreCase) ||
                    part.Equals("Logs", StringComparison.OrdinalIgnoreCase)))
                    return false;

                return File.Exists(fullPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException or ArgumentException)
            {
                return false;
            }
        }

        return false;
    }

    private static string[] GetAllowedRoots()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NVIDIA Corporation")
        };

        return roots.Where(Directory.Exists).Select(Path.GetFullPath).ToArray();
    }

    private static void AtomicReplace(string targetPath, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new InvalidOperationException("Target file has no parent directory.");
        var temporary = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.wno-tmp");

        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Replace(temporary, targetPath, null, ignoreMetadataErrors: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private sealed record PendingFileChange(
        string Path,
        byte[] OriginalBytes,
        byte[] ModifiedBytes,
        string AppliedSha256,
        DateTime OriginalLastWriteUtc);
}

public sealed record NvidiaTelemetryApplyResult(
    string? BackupPath,
    int FilesChanged,
    int FilesSkipped,
    string Message);

public sealed record NvidiaTelemetryRestoreResult(
    int FilesRestored,
    int FilesSkipped,
    IReadOnlyList<string> Messages);
