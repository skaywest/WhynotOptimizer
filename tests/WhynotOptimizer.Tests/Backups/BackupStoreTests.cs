using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WhynotOptimizer.Core.Backups;

namespace WhynotOptimizer.Tests.Backups;

[TestClass]
public sealed class BackupStoreTests
{
    private string _directory = null!;
    private readonly BackupStore _store = new();

    [TestInitialize]
    public void Initialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), "WhynotOptimizer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [TestMethod]
    public void WriteAndRead_RoundTripsManifest()
    {
        var source = CreateManifest();
        var path = _store.Write(source, _directory);

        var restored = _store.ReadAndValidate(path);

        Assert.AreEqual(source.SchemaVersion, restored.SchemaVersion);
        Assert.AreEqual(source.BackupId, restored.BackupId);
        Assert.AreEqual(source.ApplicationVersion, restored.ApplicationVersion);
        Assert.AreEqual(source.Entries.Count, restored.Entries.Count);
        Assert.AreEqual(source.Entries[0].OriginalValue, restored.Entries[0].OriginalValue);
    }

    [TestMethod]
    public void ReadAndValidate_RejectsModifiedPayload()
    {
        var path = _store.Write(CreateManifest(), _directory);
        var json = File.ReadAllText(path);
        Assert.IsTrue(json.Contains("original-value", StringComparison.Ordinal));
        File.WriteAllText(path, json.Replace("original-value", "modified-value", StringComparison.Ordinal));

        Assert.ThrowsException<InvalidDataException>(() => _store.ReadAndValidate(path));
    }

    [TestMethod]
    public void ReadAndValidate_RejectsUnsupportedEnvelopeVersion()
    {
        var path = _store.Write(CreateManifest(), _directory);
        var json = File.ReadAllText(path).Replace("\"envelopeVersion\": 1", "\"envelopeVersion\": 2", StringComparison.Ordinal);
        File.WriteAllText(path, json);

        Assert.ThrowsException<InvalidDataException>(() => _store.ReadAndValidate(path));
    }

    [TestMethod]
    public void Write_RejectsUnsupportedManifestSchema()
    {
        var invalid = CreateManifest() with { SchemaVersion = BackupStore.CurrentSchemaVersion + 1 };

        Assert.ThrowsException<InvalidDataException>(() => _store.Write(invalid, _directory));
    }

    [TestMethod]
    public void Write_RejectsDuplicateEntryIds()
    {
        var entry = CreateManifest().Entries[0];
        var invalid = CreateManifest() with { Entries = new[] { entry, entry } };

        Assert.ThrowsException<InvalidDataException>(() => _store.Write(invalid, _directory));
    }

    [TestMethod]
    public void Write_RejectsLocalTimeTimestamps()
    {
        var invalid = CreateManifest() with { CreatedAtUtc = DateTime.Now };

        Assert.ThrowsException<InvalidDataException>(() => _store.Write(invalid, _directory));
    }

    [TestMethod]
    public void ReadAndValidate_RejectsMissingFile()
    {
        var missing = Path.Combine(_directory, "missing.wno-backup");

        Assert.ThrowsException<FileNotFoundException>(() => _store.ReadAndValidate(missing));
    }

    private static BackupManifest CreateManifest()
    {
        var now = DateTime.UtcNow;
        return new BackupManifest(
            BackupStore.CurrentSchemaVersion,
            Guid.NewGuid().ToString("N"),
            "0.1.0",
            now,
            new[]
            {
                new BackupEntry("test-setting", "user-setting/example", "String", "original-value", now)
            });
    }
}
