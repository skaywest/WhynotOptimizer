using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WhynotOptimizer.Core.Backups;

namespace WhynotOptimizer.Core.Nvidia;

/// <summary>
/// Handles only the three existing NVIDIA logging registry values documented
/// by NVTR. It never creates keys or values and never controls services.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NvidiaTelemetryRegistryEditor
{
    private const string DefaultBasePath =
        @"SYSTEM\CurrentControlSet\Services\NVDisplay.ContainerLocalSystem\Parameters\LocalSystem";
    private static readonly Regex WatchdogRegex = new(
        @"(?<prefix>-r\s+-l\s+)[1-6](?<suffix>\s+-p)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly BackupStore _backupStore;
    private readonly RegistryHive _hive;
    private readonly string _basePath;

    public NvidiaTelemetryRegistryEditor(BackupStore? backupStore = null)
        : this(backupStore, RegistryHive.LocalMachine, DefaultBasePath)
    {
    }

    // An internal alternate hive/path constructor supports isolated tests; production UI uses the
    // parameterless constructor and therefore the fixed HKLM allow-list.
    internal NvidiaTelemetryRegistryEditor(BackupStore? backupStore, RegistryHive hive, string basePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basePath);
        _backupStore = backupStore ?? new BackupStore();
        _hive = hive;
        _basePath = basePath.TrimEnd('\\');
    }

    public IReadOnlyList<NvidiaRegistryFinding> Scan()
    {
        var findings = new List<NvidiaRegistryFinding>();
        using var root = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);

        foreach (var name in new[] { "NvcDispCorePlugin", "Watchdog" })
        {
            var keyPath = $@"{_basePath}\{name}";
            using var key = root.OpenSubKey(keyPath, writable: false);
            if (key is null || !key.GetValueNames().Contains("LogLevel", StringComparer.OrdinalIgnoreCase))
                continue;

            try
            {
                if (key.GetValueKind("LogLevel") != RegistryValueKind.DWord)
                    continue;
                var raw = key.GetValue("LogLevel", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (raw is not int value || value is < 1 or > 6)
                    continue;

                findings.Add(new NvidiaRegistryFinding(keyPath, "LogLevel",
                    RegistryValueKind.DWord, value.ToString(CultureInfo.InvariantCulture), "0"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }

        var sessionPath = $@"{_basePath}\Watchdog\Session";
        using (var session = root.OpenSubKey(sessionPath, writable: false))
        {
            if (session is not null &&
                session.GetValueNames().Contains("Parameters", StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var kind = session.GetValueKind("Parameters");
                    if (kind is RegistryValueKind.String or RegistryValueKind.ExpandString)
                    {
                        var raw = session.GetValue("Parameters", null,
                            RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                        if (raw is not null)
                        {
                            var updated = WatchdogRegex.Replace(raw, "$" + "{prefix}0" + "$" + "{suffix}");
                            if (!string.Equals(raw, updated, StringComparison.Ordinal))
                                findings.Add(new NvidiaRegistryFinding(sessionPath, "Parameters", kind, raw, updated));
                        }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        return findings;
    }

    public NvidiaRegistryApplyResult Apply(string backupDirectory, string applicationVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);

        var findings = Scan();
        if (findings.Count == 0)
            return new NvidiaRegistryApplyResult(null, 0, "No existing supported NVIDIA registry logging values need changing.");

        var now = DateTime.UtcNow;
        var entries = findings.Select((item, index) => new BackupEntry(
            $"nvidia-registry-{index + 1}",
            FormatTarget(item.KeyPath, item.ValueName),
            "Registry:" + item.ValueKind,
            item.CurrentValue,
            now,
            ComputeHash(item.ValueKind, item.ProposedValue))).ToArray();

        // Persist all original values before writing any registry value.
        var backupPath = _backupStore.Write(new BackupManifest(
            BackupStore.CurrentSchemaVersion, Guid.NewGuid().ToString("N"),
            applicationVersion, now, entries), backupDirectory);

        var applied = new List<NvidiaRegistryFinding>();
        try
        {
            using var root = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);
            foreach (var item in findings)
            {
                using var key = root.OpenSubKey(item.KeyPath, writable: true)
                    ?? throw new IOException($"Registry key disappeared: {item.KeyPath}");
                if (key.GetValueKind(item.ValueName) != item.ValueKind)
                    throw new IOException($"Registry value type changed before apply: {item.KeyPath}\\{item.ValueName}");

                var current = ReadCanonicalValue(key, item.ValueName, item.ValueKind);
                if (!string.Equals(current, item.CurrentValue, StringComparison.Ordinal))
                    throw new IOException($"Registry value changed after scan: {item.KeyPath}\\{item.ValueName}");

                SetCanonicalValue(key, item.ValueName, item.ValueKind, item.ProposedValue);
                applied.Add(item);
            }
        }
        catch (Exception applyError)
        {
            var rollbackErrors = new List<string>();
            using var root = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);
            foreach (var item in applied.AsEnumerable().Reverse())
            {
                try
                {
                    using var key = root.OpenSubKey(item.KeyPath, writable: true)
                        ?? throw new IOException("Registry key disappeared during rollback.");
                    if (key.GetValueKind(item.ValueName) == item.ValueKind &&
                        string.Equals(ReadCanonicalValue(key, item.ValueName, item.ValueKind),
                            item.ProposedValue, StringComparison.Ordinal))
                        SetCanonicalValue(key, item.ValueName, item.ValueKind, item.CurrentValue);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or ArgumentException)
                {
                    rollbackErrors.Add($"{item.KeyPath}\\{item.ValueName}: {ex.Message}");
                }
            }

            var rollback = rollbackErrors.Count == 0
                ? "Changes from this attempt were rolled back where still unchanged."
                : "Rollback needs attention: " + string.Join(" | ", rollbackErrors);
            throw new IOException($"NVIDIA registry update failed. Backup retained at '{backupPath}'. {rollback}", applyError);
        }

        return new NvidiaRegistryApplyResult(backupPath, findings.Count,
            "Existing NVIDIA logging registry values were reduced. Original values are backed up.");
    }

    public NvidiaRegistryRestoreResult Restore(string backupPath)
    {
        var manifest = _backupStore.ReadAndValidate(backupPath);
        var restored = 0;
        var skipped = 0;
        var messages = new List<string>();
        using var root = RegistryKey.OpenBaseKey(_hive, RegistryView.Registry64);

        foreach (var entry in manifest.Entries)
        {
            if (!entry.ValueKind.StartsWith("Registry:", StringComparison.Ordinal))
                continue;
            if (!TryParseTarget(entry.Target, out var keyPath, out var valueName) ||
                !IsAllowedTarget(keyPath, valueName))
            {
                skipped++;
                messages.Add($"Skipped out-of-scope registry backup entry: {entry.Id}");
                continue;
            }

            var kindName = entry.ValueKind["Registry:".Length..];
            if (!Enum.TryParse<RegistryValueKind>(kindName, out var kind) ||
                kind is not (RegistryValueKind.DWord or RegistryValueKind.String or RegistryValueKind.ExpandString) ||
                entry.OriginalValue is null || entry.AppliedValueSha256 is null)
            {
                skipped++;
                messages.Add($"Skipped invalid registry backup entry: {entry.Id}");
                continue;
            }

            try
            {
                using var key = root.OpenSubKey(keyPath, writable: true);
                if (key is null || !key.GetValueNames().Contains(valueName, StringComparer.OrdinalIgnoreCase))
                {
                    skipped++;
                    messages.Add($"Skipped missing registry value: {keyPath}\\{valueName}");
                    continue;
                }

                if (key.GetValueKind(valueName) != kind)
                {
                    skipped++;
                    messages.Add($"Skipped registry value with changed type: {keyPath}\\{valueName}");
                    continue;
                }

                var current = ReadCanonicalValue(key, valueName, kind);
                if (!string.Equals(ComputeHash(kind, current), entry.AppliedValueSha256,
                        StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    messages.Add($"Skipped registry value changed since backup: {keyPath}\\{valueName}");
                    continue;
                }

                SetCanonicalValue(key, valueName, kind, entry.OriginalValue);
                restored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException or ArgumentException or FormatException)
            {
                skipped++;
                messages.Add($"Could not restore {keyPath}\\{valueName}: {ex.Message}");
            }
        }

        return new NvidiaRegistryRestoreResult(restored, skipped, messages);
    }

    private bool IsAllowedTarget(string keyPath, string valueName) =>
        (keyPath.Equals(_basePath + @"\NvcDispCorePlugin", StringComparison.OrdinalIgnoreCase) &&
         valueName.Equals("LogLevel", StringComparison.OrdinalIgnoreCase)) ||
        (keyPath.Equals(_basePath + @"\Watchdog", StringComparison.OrdinalIgnoreCase) &&
         valueName.Equals("LogLevel", StringComparison.OrdinalIgnoreCase)) ||
        (keyPath.Equals(_basePath + @"\Watchdog\Session", StringComparison.OrdinalIgnoreCase) &&
         valueName.Equals("Parameters", StringComparison.OrdinalIgnoreCase));

    private string FormatTarget(string keyPath, string valueName) =>
        _hive + @"\" + keyPath + "|" + valueName;

    private bool TryParseTarget(string target, out string keyPath, out string valueName)
    {
        keyPath = "";
        valueName = "";
        var separator = target.LastIndexOf('|');
        var prefix = _hive + @"\";
        if (separator <= 0 || separator == target.Length - 1 ||
            !target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;
        keyPath = target[prefix.Length..separator];
        valueName = target[(separator + 1)..];
        return IsAllowedTarget(keyPath, valueName);
    }

    private static string ReadCanonicalValue(RegistryKey key, string name, RegistryValueKind kind)
    {
        var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return kind switch
        {
            RegistryValueKind.DWord when value is int number => number.ToString(CultureInfo.InvariantCulture),
            RegistryValueKind.String or RegistryValueKind.ExpandString when value is string text => text,
            _ => throw new InvalidDataException($"Unsupported registry data for {name}.")
        };
    }

    private static void SetCanonicalValue(RegistryKey key, string name, RegistryValueKind kind, string value)
    {
        object data = kind switch
        {
            RegistryValueKind.DWord => int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture),
            RegistryValueKind.String or RegistryValueKind.ExpandString => value,
            _ => throw new InvalidDataException($"Unsupported registry type: {kind}.")
        };
        key.SetValue(name, data, kind);
    }

    private static string ComputeHash(RegistryValueKind kind, string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\0" + value)));
}

public sealed record NvidiaRegistryFinding(
    string KeyPath,
    string ValueName,
    RegistryValueKind ValueKind,
    string CurrentValue,
    string ProposedValue);

public sealed record NvidiaRegistryApplyResult(string? BackupPath, int ValuesChanged, string Message);
public sealed record NvidiaRegistryRestoreResult(int ValuesRestored, int ValuesSkipped, IReadOnlyList<string> Messages);
