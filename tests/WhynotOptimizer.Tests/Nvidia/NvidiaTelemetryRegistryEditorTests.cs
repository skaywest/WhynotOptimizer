using Microsoft.Win32;
using System.Runtime.Versioning;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WhynotOptimizer.Core.Nvidia;
using WhynotOptimizer.Core.Backups;
using System.Security.Cryptography;
using System.Text;

namespace WhynotOptimizer.Tests.Nvidia;

[TestClass]
public sealed class NvidiaTelemetryRegistryEditorTests
{
    [TestMethod]
    [SupportedOSPlatform("windows")]
    public void ScanAndApply_RestoreExactExistingRegistryValues()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Windows Registry tests require Windows.");

        var id = Guid.NewGuid().ToString("N");
        var rootPath = $@"Software\WhynotOptimizer.Tests\{id}";
        var basePath = rootPath + @"\Parameters\LocalSystem";
        var backupPath = Path.Combine(Path.GetTempPath(), "WhynotOptimizer.RegistryTests", id);
        Directory.CreateDirectory(backupPath);

        try
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            {
                using var core = root.CreateSubKey(basePath + @"\NvcDispCorePlugin");
                core!.SetValue("LogLevel", 4, RegistryValueKind.DWord);
                using var watchdog = root.CreateSubKey(basePath + @"\Watchdog");
                watchdog!.SetValue("LogLevel", 2, RegistryValueKind.DWord);
                using var session = root.CreateSubKey(basePath + @"\Watchdog\Session");
                session!.SetValue("Parameters", "-f path -r -l 3 -p 30000", RegistryValueKind.String);
            }

            var editor = new NvidiaTelemetryRegistryEditor(null, RegistryHive.CurrentUser, basePath);
            Assert.AreEqual(3, editor.Scan().Count);
            var applied = editor.Apply(backupPath, "test");
            Assert.AreEqual(3, applied.ValuesChanged);

            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            {
                Assert.AreEqual(0, root.OpenSubKey(basePath + @"\NvcDispCorePlugin")!.GetValue("LogLevel"));
                Assert.AreEqual(0, root.OpenSubKey(basePath + @"\Watchdog")!.GetValue("LogLevel"));
                Assert.AreEqual("-f path -r -l 0 -p 30000",
                    root.OpenSubKey(basePath + @"\Watchdog\Session")!.GetValue("Parameters"));
            }

            var backup = Directory.GetFiles(backupPath, "*.wno-backup").Single();
            var restored = editor.Restore(backup);
            Assert.AreEqual(3, restored.ValuesRestored);

            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            {
                Assert.AreEqual(4, root.OpenSubKey(basePath + @"\NvcDispCorePlugin")!.GetValue("LogLevel"));
                Assert.AreEqual(2, root.OpenSubKey(basePath + @"\Watchdog")!.GetValue("LogLevel"));
                Assert.AreEqual("-f path -r -l 3 -p 30000",
                    root.OpenSubKey(basePath + @"\Watchdog\Session")!.GetValue("Parameters"));
            }
        }
        finally
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            root.DeleteSubKeyTree(rootPath, throwOnMissingSubKey: false);
            if (Directory.Exists(backupPath))
                Directory.Delete(backupPath, recursive: true);
        }
    }

    [TestMethod]
    [SupportedOSPlatform("windows")]
    public void Restore_SkipsRegistryValueChangedAfterApply()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Windows Registry tests require Windows.");

        var id = Guid.NewGuid().ToString("N");
        var rootPath = $@"Software\WhynotOptimizer.Tests\{id}";
        var basePath = rootPath + @"\Parameters\LocalSystem";
        var backupPath = Path.Combine(Path.GetTempPath(), "WhynotOptimizer.RegistryTests", id);
        Directory.CreateDirectory(backupPath);

        try
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (var key = root.CreateSubKey(basePath + @"\Watchdog"))
                key!.SetValue("LogLevel", 5, RegistryValueKind.DWord);

            var editor = new NvidiaTelemetryRegistryEditor(null, RegistryHive.CurrentUser, basePath);
            editor.Apply(backupPath, "test");

            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (var key = root.OpenSubKey(basePath + @"\Watchdog", writable: true))
                key!.SetValue("LogLevel", 2, RegistryValueKind.DWord);

            var backup = Directory.GetFiles(backupPath, "*.wno-backup").Single();
            var restored = editor.Restore(backup);
            Assert.AreEqual(0, restored.ValuesRestored);
            Assert.AreEqual(1, restored.ValuesSkipped);
        }
        finally
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            root.DeleteSubKeyTree(rootPath, throwOnMissingSubKey: false);
            if (Directory.Exists(backupPath))
                Directory.Delete(backupPath, recursive: true);
        }
    }
    [TestMethod]
    [SupportedOSPlatform("windows")]
    public void Scan_IgnoresMissingKeysAndUnexpectedValueTypes()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Windows Registry tests require Windows.");

        var id = Guid.NewGuid().ToString("N");
        var rootPath = $@"Software\WhynotOptimizer.Tests\{id}";
        var basePath = rootPath + @"\Parameters\LocalSystem";
        try
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (var key = root.CreateSubKey(basePath + @"\NvcDispCorePlugin"))
                key!.SetValue("LogLevel", "5", RegistryValueKind.String);

            var editor = new NvidiaTelemetryRegistryEditor(null, RegistryHive.CurrentUser, basePath);
            Assert.AreEqual(0, editor.Scan().Count);
        }
        finally
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            root.DeleteSubKeyTree(rootPath, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    [SupportedOSPlatform("windows")]
    public void Restore_RejectsRegistryValuesOutsideExactAllowList()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Inconclusive("Windows Registry tests require Windows.");

        var id = Guid.NewGuid().ToString("N");
        var keyPath = $@"Software\\WhynotOptimizer.Tests\\{id}";
        var backupDirectory = Path.Combine(Path.GetTempPath(), "WhynotOptimizer.RegistryTests", id);
        Directory.CreateDirectory(backupDirectory);

        try
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            using (var key = root.CreateSubKey(keyPath))
                key!.SetValue("UnrelatedValue", 7, RegistryValueKind.DWord);

            var appliedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("DWord\\0" + "7")));
            var now = DateTime.UtcNow;
            var manifest = new BackupManifest(
                BackupStore.CurrentSchemaVersion,
                Guid.NewGuid().ToString("N"),
                "test",
                now,
                new[]
                {
                    new BackupEntry("unrelated", "CurrentUser\\\\" + keyPath + "|UnrelatedValue",
                        "Registry:DWord", "1", now, appliedHash)
                });
            var store = new BackupStore();
            var backup = store.Write(manifest, backupDirectory);

            var editor = new NvidiaTelemetryRegistryEditor(store, RegistryHive.CurrentUser, keyPath);
            var result = editor.Restore(backup);

            Assert.AreEqual(0, result.ValuesRestored);
            Assert.AreEqual(1, result.ValuesSkipped);
            using var verifyRoot = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            Assert.AreEqual(7, verifyRoot.OpenSubKey(keyPath)!.GetValue("UnrelatedValue"));
        }
        finally
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            root.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            if (Directory.Exists(backupDirectory))
                Directory.Delete(backupDirectory, recursive: true);
        }
    }

}
