using System.Security.Principal;
using System.Runtime.InteropServices;
using WhynotOptimizer.Core.Nvidia;
using WhynotOptimizer.Core.Backups;

namespace WhynotOptimizer.App;

public partial class MainWindow : System.Windows.Window
{
    public MainWindow()
    {
        InitializeComponent();
    }


    private void NavigateOverview_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(DashboardPage);
    private void NavigateWindows_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(WindowsPage);
    private void NavigateGaming_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(GamingPage);
    private void NavigateBackground_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(BackgroundPage);
    private void NavigateServices_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(ServicesPage);
    private void NavigatePrivacy_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(PrivacyPage);
    private void NavigateRestore_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(RestorePage);
    private void NavigateNvidia_Click(object sender, System.Windows.RoutedEventArgs e) => ShowPage(NvidiaPage);

    private void ShowPage(System.Windows.Controls.StackPanel selectedPage)
    {
        DashboardPage.Visibility = System.Windows.Visibility.Collapsed;
        WindowsPage.Visibility = System.Windows.Visibility.Collapsed;
        GamingPage.Visibility = System.Windows.Visibility.Collapsed;
        BackgroundPage.Visibility = System.Windows.Visibility.Collapsed;
        ServicesPage.Visibility = System.Windows.Visibility.Collapsed;
        PrivacyPage.Visibility = System.Windows.Visibility.Collapsed;
        RestorePage.Visibility = System.Windows.Visibility.Collapsed;
        NvidiaPage.Visibility = System.Windows.Visibility.Collapsed;

        selectedPage.Visibility = System.Windows.Visibility.Visible;
        StatusText.Text = "Section opened. This preview is read-only; no system settings have been changed.";
    }



    private static string[] GetOpenNvidiaUiApps()
    {
        var open = new List<string>();
        foreach (var name in new[] { "NVIDIA App", "nvcplui" })
        {
            var processes = System.Diagnostics.Process.GetProcessesByName(name);
            try
            {
                if (processes.Length > 0)
                    open.Add(name);
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }
        return open.ToArray();
    }

    private async void ApplyNvidiaButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (!IsAdministrator())
        {
            System.Windows.MessageBox.Show(
                "Run WhynotOptimizer as Administrator before applying NVIDIA configuration changes.",
                "Administrator required", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        var openApps = GetOpenNvidiaUiApps();
        if (openApps.Length > 0)
        {
            System.Windows.MessageBox.Show(
                "Close NVIDIA App and NVIDIA Control Panel before applying changes. Then scan again.\n\nOpen: " +
                string.Join(", ", openApps),
                "NVIDIA applications are running", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            "WhynotOptimizer will set existing NVIDIA CONF/JSON LogLevel values to 0 and replace the documented telemetry host in NvTelemetry.json.\n\n" +
            "Original files will be backed up first. DriverStore, INF files, services, registry, plugins and AI/MCP components will not be changed.\n\nContinue?",
            "Apply safe NVIDIA logging changes",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes)
            return;

        NvidiaStatusText.Text = "Re-scanning and preparing verified backups…";
        try
        {
            var scanner = new NvidiaTelemetryScanner();
            var findings = await Task.Run(scanner.Scan);
            var backupDirectory = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WhynotOptimizer", "Backups");
            var editor = new NvidiaTelemetryFileEditor(new BackupStore());
            var result = await Task.Run(() => editor.Apply(findings, backupDirectory, "0.1.0-dev"));

            NvidiaStatusText.Text = result.Message;
            NvidiaResultsText.Text = result.FilesChanged == 0
                ? result.Message
                : $"{result.Message}{Environment.NewLine}{Environment.NewLine}" +
                  $"Files changed: {result.FilesChanged}{Environment.NewLine}" +
                  $"Backup: {result.BackupPath}";

            var remaining = await Task.Run(scanner.Scan);
            if (remaining.Count > 0)
                NvidiaResultsText.Text += Environment.NewLine + Environment.NewLine +
                    $"Remaining matching files: {remaining.Count}. Review scan results; some files may be unsupported, locked or require separate handling.";
        }
        catch (Exception ex)
        {
            NvidiaStatusText.Text = "Apply failed. Check the backup and error details.";
            NvidiaResultsText.Text = ex.Message;
        }
    }

    private async void RestoreNvidiaButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (!IsAdministrator())
        {
            System.Windows.MessageBox.Show(
                "Run WhynotOptimizer as Administrator before restoring protected NVIDIA files.",
                "Administrator required", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select a WhynotOptimizer NVIDIA backup",
            Filter = "WhynotOptimizer backups (*.wno-backup)|*.wno-backup",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;

        NvidiaStatusText.Text = "Validating backup and checking current file hashes…";
        try
        {
            var store = new BackupStore();
            var fileResult = await Task.Run(() => new NvidiaTelemetryFileEditor(store).Restore(dialog.FileName));
            var registryResult = await Task.Run(() => new NvidiaTelemetryRegistryEditor(store).Restore(dialog.FileName));
            var restored = fileResult.FilesRestored + registryResult.ValuesRestored;
            var skipped = fileResult.FilesSkipped + registryResult.ValuesSkipped;
            var messages = fileResult.Messages.Concat(registryResult.Messages).ToArray();
            NvidiaStatusText.Text = $"Restore finished. Restored: {restored}; skipped: {skipped}.";
            NvidiaResultsText.Text = messages.Length == 0
                ? "All matching backup entries were restored. Entries changed since apply were not overwritten."
                : string.Join(Environment.NewLine, messages);
        }
        catch (Exception ex)
        {
            NvidiaStatusText.Text = "Restore failed. No unverified backup data was applied.";
            NvidiaResultsText.Text = ex.Message;
        }
    }

    private async void ScanNvidiaButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        NvidiaResultsText.Clear();
        NvidiaStatusText.Text = "Scanning NVIDIA configuration folders…";
        try
        {
            var scanner = new NvidiaTelemetryScanner();
            var findings = await Task.Run(scanner.Scan);

            if (findings.Count == 0)
            {
                NvidiaStatusText.Text = "Scan completed. No supported LogLevel entries or telemetry endpoint were found.";
                NvidiaResultsText.Text = "No matching CONF/JSON configuration files were found in the supported NVIDIA folders.\n\nThis does not mean NVIDIA creates no logs; DriverStore, INF files, registry settings and other locations are intentionally outside this first scan.";
                return;
            }

            NvidiaStatusText.Text = $"Scan completed. Found {findings.Count} matching file(s). No changes were made.";
            NvidiaResultsText.Text = string.Join(
                Environment.NewLine + Environment.NewLine,
                findings.Select((item, index) =>
                    $"{index + 1}. [{item.FileType}] {item.Path}{Environment.NewLine}" +
                    $"   LogLevel entries to reduce: {item.ExistingLogLevelCount}{Environment.NewLine}" +
                    $"   Telemetry endpoint present: {(item.HasTelemetryEndpoint ? "Yes" : "No")}"));
        }
        catch (Exception ex)
        {
            NvidiaStatusText.Text = "Scan failed.";
            NvidiaResultsText.Text = ex.Message;
        }
    }


    private async void ScanNvidiaRegistryButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        NvidiaStatusText.Text = "Scanning the three allow-listed NVIDIA registry targets…";
        try
        {
            var findings = await Task.Run(() => new NvidiaTelemetryRegistryEditor().Scan());
            NvidiaStatusText.Text = $"Registry scan completed. Found {findings.Count} value(s) that can be reduced. No changes were made.";
            NvidiaResultsText.Text = findings.Count == 0
                ? "No existing supported NVIDIA registry logging values need changing. Missing keys, missing values, unexpected types and values already set to 0 are ignored."
                : string.Join(Environment.NewLine + Environment.NewLine, findings.Select((item, index) =>
                    $"{index + 1}. HKLM\\{item.KeyPath}\\{item.ValueName}{Environment.NewLine}" +
                    $"   Type: {item.ValueKind}; current: {item.CurrentValue}; proposed: {item.ProposedValue}"));
        }
        catch (Exception ex)
        {
            NvidiaStatusText.Text = "Registry scan failed.";
            NvidiaResultsText.Text = ex.Message;
        }
    }

    private async void ApplyNvidiaRegistryButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (!IsAdministrator())
        {
            System.Windows.MessageBox.Show(
                "Run WhynotOptimizer as Administrator before changing NVIDIA registry values.",
                "Administrator required", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        var openApps = GetOpenNvidiaUiApps();
        if (openApps.Length > 0)
        {
            System.Windows.MessageBox.Show(
                "Close NVIDIA App and NVIDIA Control Panel before applying changes.\n\nOpen: " +
                string.Join(", ", openApps),
                "NVIDIA applications are running", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            "Only existing values will be changed:\n" +
            "• NvcDispCorePlugin\\LogLevel (DWORD 1–6 → 0)\n" +
            "• Watchdog\\LogLevel (DWORD 1–6 → 0)\n" +
            "• Watchdog\\Session\\Parameters (-r -l 1–6 -p → -r -l 0 -p)\n\n" +
            "Original data and registry types are backed up first. Missing keys/values are not created. " +
            "No services, plugins, driver files, VBS/HVCI or anti-cheat settings are touched. Continue?",
            "Apply NVIDIA registry logging changes",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);
        if (confirm != System.Windows.MessageBoxResult.Yes)
            return;

        NvidiaStatusText.Text = "Re-scanning registry and preparing backup…";
        try
        {
            var backupDirectory = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WhynotOptimizer", "Backups");
            var editor = new NvidiaTelemetryRegistryEditor(new BackupStore());
            var result = await Task.Run(() => editor.Apply(backupDirectory, "0.1.0-dev"));
            NvidiaStatusText.Text = result.Message;
            NvidiaResultsText.Text = result.ValuesChanged == 0
                ? result.Message
                : $"{result.Message}{Environment.NewLine}{Environment.NewLine}" +
                  $"Registry values changed: {result.ValuesChanged}{Environment.NewLine}" +
                  $"Backup: {result.BackupPath}";
        }
        catch (Exception ex)
        {
            NvidiaStatusText.Text = "Registry update failed. Check backup and rollback details.";
            NvidiaResultsText.Text = ex.Message;
        }
    }

    private void ScanButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        try
        {
            WindowsValue.Text = GetWindowsName();
            ArchitectureValue.Text = RuntimeInformation.OSArchitecture.ToString();
            RuntimeValue.Text = RuntimeInformation.FrameworkDescription;
            AdminValue.Text = IsAdministrator() ? "Yes" : "No";
            StatusText.Text = $"Read-only scan completed at {DateTime.Now:T}. No settings were changed.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Scan failed: {ex.Message}";
        }
    }

    private static string GetWindowsName()
    {
        // Registry is read only here; no system values are written.
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", writable: false);

        var productName = key?.GetValue("ProductName")?.ToString();
        var displayVersion = key?.GetValue("DisplayVersion")?.ToString();
        var build = key?.GetValue("CurrentBuildNumber")?.ToString();

        var parts = new[] { productName, displayVersion, build }
            .Where(value => !string.IsNullOrWhiteSpace(value));

        return string.Join(" · ", parts.DefaultIfEmpty("Windows version unavailable"));
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
