using Microsoft.VisualStudio.TestTools.UnitTesting;
using WhynotOptimizer.Core.Nvidia;

namespace WhynotOptimizer.Tests.Nvidia;

[TestClass]
public sealed class NvidiaTelemetryScannerTests
{
    private string _root = null!;

    [TestInitialize]
    public void Initialize()
    {
        _root = Path.Combine(Path.GetTempPath(), "WhynotOptimizer.NvidiaTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [TestMethod]
    public void ScanRoots_FindsJsonLogLevelAndPreviewsZero()
    {
        var path = Path.Combine(_root, "app.json");
        File.WriteAllText(path, """{"logging":{"logLevel":4}}""");

        var results = new NvidiaTelemetryScanner().ScanRoots(new[] { _root });

        Assert.AreEqual(1, results.Count);
        Assert.AreEqual(1, results[0].ExistingLogLevelCount);
    }

    [TestMethod]
    public void ScanRoots_FindsConfLogLevelAndPreviewsZero()
    {
        var path = Path.Combine(_root, "driver.conf");
        File.WriteAllText(path, """{"LogLevel": 6}""");

        var results = new NvidiaTelemetryScanner().ScanRoots(new[] { _root });

        Assert.AreEqual(1, results.Count);
        Assert.AreEqual("CONF", results[0].FileType);
        Assert.AreEqual(1, results[0].ExistingLogLevelCount);
    }

    [TestMethod]
    public void ScanRoots_FindsTelemetryEndpointOnlyInNvTelemetryJson()
    {
        var path = Path.Combine(_root, "NvTelemetry.json");
        File.WriteAllText(path, """{"endpoint":"prod.otel.kaizen.nvidia.com"}""");

        var results = new NvidiaTelemetryScanner().ScanRoots(new[] { _root });

        Assert.AreEqual(1, results.Count);
        Assert.IsTrue(results[0].HasTelemetryEndpoint);
    }

    [TestMethod]
    public void ScanRoots_IgnoresDriverStoreAndUnrelatedFiles()
    {
        var driverStore = Path.Combine(_root, "DriverStore", "FileRepository");
        Directory.CreateDirectory(driverStore);
        File.WriteAllText(Path.Combine(driverStore, "driver.json"), """{"logLevel":5}""");
        File.WriteAllText(Path.Combine(_root, "unrelated.txt"), "logLevel=5");

        var results = new NvidiaTelemetryScanner().ScanRoots(new[] { _root });

        Assert.AreEqual(0, results.Count);
    }

    [TestMethod]
    public void ScanRoots_DoesNotModifySourceFiles()
    {
        var path = Path.Combine(_root, "app.json");
        const string original = """{"logLevel":3}""";
        File.WriteAllText(path, original);

        _ = new NvidiaTelemetryScanner().ScanRoots(new[] { _root });

        Assert.AreEqual(original, File.ReadAllText(path));
    }
    [TestMethod]
    public void ScanRoots_DoesNotMatchMultiDigitLogLevels()
    {
        var json = Path.Combine(_root, "multi.json");
        var conf = Path.Combine(_root, "multi.conf");
        File.WriteAllText(json, """{"logLevel":10}""");
        File.WriteAllText(conf, """LogLevel=60""");

        var results = new NvidiaTelemetryScanner().ScanRoots(new[] { _root });

        Assert.AreEqual(0, results.Count);
        Assert.AreEqual("""{"logLevel":10}""", File.ReadAllText(json));
        Assert.AreEqual("LogLevel=60", File.ReadAllText(conf));
    }

}
