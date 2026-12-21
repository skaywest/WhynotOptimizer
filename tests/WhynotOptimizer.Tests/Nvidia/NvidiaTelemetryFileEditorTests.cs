using Microsoft.VisualStudio.TestTools.UnitTesting;
using WhynotOptimizer.Core.Nvidia;

namespace WhynotOptimizer.Tests.Nvidia;

[TestClass]
public sealed class NvidiaTelemetryFileEditorTests
{
    private string _root = null!;
    private string _backupRoot = null!;

    [TestInitialize]
    public void Initialize()
    {
        var id = Guid.NewGuid().ToString("N");
        _root = Path.Combine(Path.GetTempPath(), "WhynotOptimizer.NvidiaEditorTests", id, "NVIDIA Corporation");
        _backupRoot = Path.Combine(Path.GetTempPath(), "WhynotOptimizer.NvidiaEditorBackups", id);
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_backupRoot);
    }

    [TestCleanup]
    public void Cleanup()
    {
        var parent = Directory.GetParent(_root)?.FullName;
        if (parent is not null && Directory.Exists(parent))
            Directory.Delete(parent, recursive: true);

        if (Directory.Exists(_backupRoot))
            Directory.Delete(_backupRoot, recursive: true);
    }

    [TestMethod]
    public void Apply_CreatesBackupAndRestoreReturnsExactOriginalBytes()
    {
        var path = Path.Combine(_root, "NvTelemetry.json");
        const string original = """{"logLevel":5,"endpoint":"prod.otel.kaizen.nvidia.com"}""";
        File.WriteAllText(path, original);

        var scanner = new NvidiaTelemetryScanner();
        var findings = scanner.ScanRoots(new[] { _root });
        var editor = new NvidiaTelemetryFileEditor(allowedRoots: new[] { _root });

        var applied = editor.Apply(findings, _backupRoot, "0.1.0-test");

        Assert.AreEqual(1, applied.FilesChanged);
        Assert.IsNotNull(applied.BackupPath);
        var changed = File.ReadAllText(path);
        StringAssert.Contains(changed, "\"logLevel\":0");
        StringAssert.Contains(changed, "0.0.0.0");
        Assert.IsFalse(changed.Contains("prod.otel.kaizen.nvidia.com", StringComparison.OrdinalIgnoreCase));

        var restored = editor.Restore(applied.BackupPath!);

        Assert.AreEqual(1, restored.FilesRestored);
        Assert.AreEqual(0, restored.FilesSkipped);
        Assert.AreEqual(original, File.ReadAllText(path));
    }

    [TestMethod]
    public void Restore_SkipsFileChangedAfterApply()
    {
        var path = Path.Combine(_root, "app.json");
        const string original = """{"logLevel":3}""";
        File.WriteAllText(path, original);

        var scanner = new NvidiaTelemetryScanner();
        var editor = new NvidiaTelemetryFileEditor(allowedRoots: new[] { _root });
        var applied = editor.Apply(scanner.ScanRoots(new[] { _root }), _backupRoot, "0.1.0-test");
        Assert.IsNotNull(applied.BackupPath);

        File.WriteAllText(path, """{"logLevel":2}""");
        var restored = editor.Restore(applied.BackupPath!);

        Assert.AreEqual(0, restored.FilesRestored);
        Assert.AreEqual(1, restored.FilesSkipped);
        Assert.AreEqual("""{"logLevel":2}""", File.ReadAllText(path));
    }

    [TestMethod]
    public void Apply_DoesNotChangeInvalidJson()
    {
        var path = Path.Combine(_root, "invalid.json");
        const string original = """{"logLevel":5,}""";
        File.WriteAllText(path, original);

        var scanner = new NvidiaTelemetryScanner();
        var editor = new NvidiaTelemetryFileEditor(allowedRoots: new[] { _root });
        var applied = editor.Apply(scanner.ScanRoots(new[] { _root }), _backupRoot, "0.1.0-test");

        Assert.AreEqual(0, applied.FilesChanged);
        Assert.AreEqual(original, File.ReadAllText(path));
    }

    [TestMethod]
    public void Apply_DoesNotModifyFilesOutsideAllowedRoots()
    {
        var outside = Path.Combine(Path.GetTempPath(), $"outside-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(outside, """{"logLevel":5}""");
            var finding = new NvidiaTelemetryFinding(outside, "JSON", 1, false);
            var editor = new NvidiaTelemetryFileEditor(allowedRoots: new[] { _root });

            var applied = editor.Apply(new[] { finding }, _backupRoot, "0.1.0-test");

            Assert.AreEqual(0, applied.FilesChanged);
            Assert.AreEqual("""{"logLevel":5}""", File.ReadAllText(outside));
        }
        finally
        {
            if (File.Exists(outside))
                File.Delete(outside);
        }
    }
    [TestMethod]
    public void Apply_RejectsExcludedDownloadAndLogsDirectories()
    {
        var excludedNames = new[] { "Download", "Downloads", "Logs" };
        var findings = new List<NvidiaTelemetryFinding>();
        var paths = new List<string>();

        foreach (var name in excludedNames)
        {
            var directory = Path.Combine(_root, name);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "config.json");
            File.WriteAllText(path, """{"logLevel":5}""");
            paths.Add(path);
            findings.Add(new NvidiaTelemetryFinding(path, "JSON", 1, false));
        }

        var editor = new NvidiaTelemetryFileEditor(allowedRoots: new[] { _root });
        var applied = editor.Apply(findings, _backupRoot, "0.1.0-test");

        Assert.AreEqual(0, applied.FilesChanged);
        foreach (var path in paths)
            Assert.AreEqual("""{"logLevel":5}""", File.ReadAllText(path));
    }

}
