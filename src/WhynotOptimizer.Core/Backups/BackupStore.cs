using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WhynotOptimizer.Core.Backups;

/// <summary>
/// Stores and validates backup manifests as local files. It deliberately has
/// no Windows Registry, service-control, process, or system-write functionality.
/// </summary>
public sealed class BackupStore
{
    public const int CurrentSchemaVersion = 1;
    private const long MaximumBackupBytes = 10 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private sealed record BackupEnvelope(int EnvelopeVersion, string Payload, string Sha256);

    public string Write(BackupManifest manifest, string directory)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ValidateManifest(manifest);

        var payload = JsonSerializer.Serialize(manifest, JsonOptions);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        var hash = Convert.ToHexString(SHA256.HashData(payloadBytes));
        var envelope = new BackupEnvelope(1, payload, hash);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);

        Directory.CreateDirectory(directory);
        var fileName = $"backup-{manifest.CreatedAtUtc:yyyyMMdd-HHmmss}-{manifest.BackupId}.wno-backup";
        var destination = Path.Combine(directory, fileName);
        var temporary = Path.Combine(directory, $".{fileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, destination, overwrite: false);
            return destination;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public BackupManifest ReadAndValidate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("Backup file was not found.", path);
        if (info.Length <= 0 || info.Length > MaximumBackupBytes)
            throw new InvalidDataException("Backup file size is outside the allowed range.");

        var envelope = JsonSerializer.Deserialize<BackupEnvelope>(
            File.ReadAllBytes(path), JsonOptions)
            ?? throw new InvalidDataException("Backup envelope is empty or invalid.");

        if (envelope.EnvelopeVersion != 1)
            throw new InvalidDataException("Unsupported backup envelope version.");

        var payloadBytes = Encoding.UTF8.GetBytes(envelope.Payload);
        var expectedHash = SHA256.HashData(payloadBytes);
        byte[] actualHash;
        try
        {
            actualHash = Convert.FromHexString(envelope.Sha256);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Backup integrity hash is malformed.", ex);
        }

        if (actualHash.Length != expectedHash.Length ||
            !CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            throw new InvalidDataException("Backup integrity check failed. The file may be damaged or modified.");

        var manifest = JsonSerializer.Deserialize<BackupManifest>(envelope.Payload, JsonOptions)
            ?? throw new InvalidDataException("Backup payload is empty or invalid.");

        ValidateManifest(manifest);
        return manifest;
    }

    private static void ValidateManifest(BackupManifest manifest)
    {
        if (manifest.SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported backup schema version: {manifest.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(manifest.BackupId) ||
            manifest.BackupId.Length > 80 ||
            manifest.BackupId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("Backup ID is invalid.");
        if (string.IsNullOrWhiteSpace(manifest.ApplicationVersion) ||
            manifest.ApplicationVersion.Length > 64)
            throw new InvalidDataException("Application version is invalid.");
        if (manifest.CreatedAtUtc.Kind != DateTimeKind.Utc)
            throw new InvalidDataException("Backup creation time must be UTC.");
        if (manifest.Entries is null || manifest.Entries.Count > 1000)
            throw new InvalidDataException("Backup entry count is invalid.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in manifest.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || entry.Id.Length > 100 || !ids.Add(entry.Id))
                throw new InvalidDataException("Backup entry ID is empty, too long, or duplicated.");
            if (string.IsNullOrWhiteSpace(entry.Target) || entry.Target.Length > 2048)
                throw new InvalidDataException($"Backup target is invalid for entry '{entry.Id}'.");
            if (string.IsNullOrWhiteSpace(entry.ValueKind) || entry.ValueKind.Length > 100)
                throw new InvalidDataException($"Value kind is invalid for entry '{entry.Id}'.");
            if (entry.CapturedAtUtc.Kind != DateTimeKind.Utc)
                throw new InvalidDataException($"Capture time must be UTC for entry '{entry.Id}'.");
            if (entry.OriginalValue?.Length > 3 * 1024 * 1024)
                throw new InvalidDataException($"Original value is too large for entry '{entry.Id}'.");
            if (entry.AppliedValueSha256 is not null &&
                (entry.AppliedValueSha256.Length != 64 ||
                 !entry.AppliedValueSha256.All(Uri.IsHexDigit)))
                throw new InvalidDataException($"Applied value hash is invalid for entry '{entry.Id}'.");
        }
    }
}
