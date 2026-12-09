using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace BoneAnim2D.Setup;

public partial class App : Application
{
    public const string AppName = "BoneAnim2D";
    public const string AppVersion = "1.2.0";
    public const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BoneAnim2D";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase) ||
                             a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            RunUninstaller();
            Shutdown();
            return;
        }

        var win = new SetupWindow();
        win.Show();
    }

    private static void RunUninstaller()
    {
        var confirm = MessageBox.Show(
            $"Are you sure you want to uninstall {AppName} {AppVersion}?",
            $"Uninstall {AppName}",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            string? installDir = null;
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegKey))
            {
                installDir = key?.GetValue("InstallLocation") as string;
            }

            if (string.IsNullOrWhiteSpace(installDir))
                installDir = AppContext.BaseDirectory.TrimEnd('\\', '/');

            // Remove shortcuts
            string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk");
            if (File.Exists(desktopLnk)) File.Delete(desktopLnk);

            string startMenuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName);
            if (Directory.Exists(startMenuDir)) Directory.Delete(startMenuDir, recursive: true);

            // Remove Add/Remove Programs registry entry
            Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, throwOnMissingSubKey: false);

            // Schedule self-deletion of install directory after this process exits
            if (!string.IsNullOrWhiteSpace(installDir) && Directory.Exists(installDir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{installDir}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }

            MessageBox.Show($"{AppName} has been uninstalled.", $"Uninstall {AppName}", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Uninstall encountered an error:\n{ex.Message}", $"Uninstall {AppName}", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
