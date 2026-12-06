using System.Security.Principal;
using System.Runtime.InteropServices;

namespace WhynotOptimizer.App;

public partial class MainWindow : System.Windows.Window
{
    public MainWindow()
    {
        InitializeComponent();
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
