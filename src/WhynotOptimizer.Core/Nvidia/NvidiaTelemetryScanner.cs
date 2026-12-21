using System.Text;
using System.Text.RegularExpressions;

namespace WhynotOptimizer.Core.Nvidia;

/// <summary>
/// Read-only discovery for a deliberately narrow set of installed NVIDIA
/// configuration files. This class never writes files, registry values,
/// services, driver-store contents, or network settings.
/// </summary>
public sealed class NvidiaTelemetryScanner
{
    private const int MaxFileBytes = 2 * 1024 * 1024;
    private const int MaxFilesPerRoot = 20_000;
    private const int MaxDepth = 10;
    private const string TelemetryHost = "prod.otel.kaizen.nvidia.com";

    private static readonly Regex JsonLogLevel = new(
        @"(?<prefix>""logLevel""\s*:\s*)(?<value>[1-6])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex ConfLogLevel = new(
        @"(?<prefix>""?LogLevel""?\s*[:=]\s*)(?<value>[1-6])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public IReadOnlyList<NvidiaTelemetryFinding> Scan() => ScanRoots(GetNvidiaRoots());

    public IReadOnlyList<NvidiaTelemetryFinding> ScanRoots(IEnumerable<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var findings = new List<NvidiaTelemetryFinding>();
        foreach (var candidateRoot in roots)
        {
            if (string.IsNullOrWhiteSpace(candidateRoot) || !Directory.Exists(candidateRoot))
                continue;

            string root;
            try { root = Path.GetFullPath(candidateRoot); }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { continue; }

            try
            {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                    continue;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { continue; }

            foreach (var path in EnumerateCandidateFiles(root))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists || info.Length <= 0 || info.Length > MaxFileBytes)
                        continue;

                    var extension = info.Extension;
                    if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase) &&
                        !extension.Equals(".conf", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var content = File.ReadAllText(path, Encoding.UTF8);
                    var logMatches = extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                        ? JsonLogLevel.Matches(content).Count
                        : ConfLogLevel.Matches(content).Count;
                    var endpointFound = info.Name.Equals("NvTelemetry.json", StringComparison.OrdinalIgnoreCase) &&
                                        content.Contains(TelemetryHost, StringComparison.OrdinalIgnoreCase);

                    if (logMatches == 0 && !endpointFound)
                        continue;

                    findings.Add(new NvidiaTelemetryFinding(
                        path,
                        extension.Equals(".json", StringComparison.OrdinalIgnoreCase) ? "JSON" : "CONF",
                        logMatches,
                        endpointFound,
                        BuildPreview(content, extension, endpointFound)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException or DecoderFallbackException)
                {
                    // Inaccessible or changing files are skipped; discovery must remain read-only.
                }
            }
        }

        return findings
            .DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string BuildPreview(string content, string extension, bool endpointFound)
    {
        var preview = extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
            ? JsonLogLevel.Replace(content, "${prefix}0")
            : ConfLogLevel.Replace(content, "${prefix}0");

        if (endpointFound)
            preview = Regex.Replace(preview, Regex.Escape(TelemetryHost), "0.0.0.0",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return preview;
    }

    private static IEnumerable<string> GetNvidiaRoots()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NVIDIA Corporation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NVIDIA Corporation")
        };

        return candidates
            .Where(Directory.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> EnumerateCandidateFiles(string root)
    {
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        var visitedFiles = 0;

        while (pending.Count > 0 && visitedFiles < MaxFilesPerRoot)
        {
            var (directory, depth) = pending.Pop();
            if (depth > MaxDepth)
                continue;

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException) { continue; }

            foreach (var file in files)
            {
                visitedFiles++;
                var name = Path.GetFileName(file);
                if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".conf", StringComparison.OrdinalIgnoreCase))
                    yield return file;
                if (visitedFiles >= MaxFilesPerRoot)
                    yield break;
            }

            if (depth == MaxDepth)
                continue;

            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException) { continue; }

            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (name.Equals("DriverStore", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("FileRepository", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Installer2", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Download", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Temp", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Logs", StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                        continue;
                    pending.Push((child, depth + 1));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                           System.Security.SecurityException) { }
            }
        }
    }
}

public sealed record NvidiaTelemetryFinding(
    string Path,
    string FileType,
    int ExistingLogLevelCount,
    bool HasTelemetryEndpoint,
    string Preview);
