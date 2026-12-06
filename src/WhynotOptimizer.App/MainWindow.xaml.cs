using System.Security.Principal;
using System.Runtime.InteropServices;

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

    private void ShowPage(System.Windows.Controls.StackPanel selectedPage)
    {
        DashboardPage.Visibility = System.Windows.Visibility.Collapsed;
        WindowsPage.Visibility = System.Windows.Visibility.Collapsed;
        GamingPage.Visibility = System.Windows.Visibility.Collapsed;
        BackgroundPage.Visibility = System.Windows.Visibility.Collapsed;
        ServicesPage.Visibility = System.Windows.Visibility.Collapsed;
        PrivacyPage.Visibility = System.Windows.Visibility.Collapsed;
        RestorePage.Visibility = System.Windows.Visibility.Collapsed;

        selectedPage.Visibility = System.Windows.Visibility.Visible;
        StatusText.Text = "Section opened. This preview is read-only; no system settings have been changed.";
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
