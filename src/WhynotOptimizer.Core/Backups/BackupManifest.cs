namespace WhynotOptimizer.Core.Backups;

/// <summary>
/// Describes a captured pre-change value. This model does not read or modify
/// Windows settings; callers must capture the original value before any future action.
/// </summary>
public sealed record BackupEntry(
    string Id,
    string Target,
    string ValueKind,
    string? OriginalValue,
    DateTime CapturedAtUtc,
    string? AppliedValueSha256 = null);

/// <summary>
/// Versioned record of original values captured before a future system change.
/// </summary>
public sealed record BackupManifest(
    int SchemaVersion,
    string BackupId,
    string ApplicationVersion,
    DateTime CreatedAtUtc,
    IReadOnlyList<BackupEntry> Entries);
