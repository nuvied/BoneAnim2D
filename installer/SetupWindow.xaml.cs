using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

namespace BoneAnim2D.Setup;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        InstallPathBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            App.AppName);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Choose Install Directory",
            InitialDirectory = Directory.Exists(InstallPathBox.Text) ? InstallPathBox.Text : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };
        if (dlg.ShowDialog() == true)
        {
            string chosen = dlg.FolderName;
            if (!chosen.EndsWith(App.AppName, StringComparison.OrdinalIgnoreCase))
                chosen = Path.Combine(chosen, App.AppName);
            InstallPathBox.Text = chosen;
        }
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = InstallPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            MessageBox.Show("Please enter a valid install path.", "Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        InstallBtn.IsEnabled = false;
        StatusText.Text = "Installing BoneAnim2D...";

        try
        {
            Directory.CreateDirectory(targetDir);

            string exePath = Path.Combine(targetDir, "BoneAnim2D.exe");
            string readmePath = Path.Combine(targetDir, "README.md");
            string uninstallPath = Path.Combine(targetDir, "Uninstall.exe");

            ExtractResource("Payload.BoneAnim2D.exe", exePath);
            ExtractResource("Payload.README.md", readmePath);

            // Copy this setup executable as Uninstall.exe
            string? selfPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(selfPath) && File.Exists(selfPath) &&
                !string.Equals(selfPath, uninstallPath, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(selfPath, uninstallPath, overwrite: true);
            }

            if (DesktopShortcutCheck.IsChecked == true)
            {
                string desktopLnk = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    $"{App.AppName}.lnk");
                CreateShortcut(desktopLnk, exePath, targetDir, string.Empty, "BoneAnim2D — 2D Skeletal & Pixel Art Animation Studio");
            }

            if (StartMenuShortcutCheck.IsChecked == true)
            {
                string startMenuDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    App.AppName);
                Directory.CreateDirectory(startMenuDir);

                CreateShortcut(
                    Path.Combine(startMenuDir, $"{App.AppName}.lnk"),
                    exePath, targetDir, string.Empty, "BoneAnim2D — 2D Skeletal & Pixel Art Animation Studio");

                CreateShortcut(
                    Path.Combine(startMenuDir, $"Uninstall {App.AppName}.lnk"),
                    uninstallPath, targetDir, "/uninstall", $"Uninstall {App.AppName}");
            }

            // Register in Windows Installed Apps / Programs & Features (per-user HKCU)
            using (var key = Registry.CurrentUser.CreateSubKey(App.UninstallRegKey))
            {
                key.SetValue("DisplayName", $"{App.AppName} {App.AppVersion}");
                key.SetValue("DisplayVersion", App.AppVersion);
                key.SetValue("Publisher", "nuvied");
                key.SetValue("InstallLocation", targetDir);
                key.SetValue("DisplayIcon", exePath);
                key.SetValue("UninstallString", $"\"{uninstallPath}\" /uninstall");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }

            if (LaunchAfterCheck.IsChecked == true && File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = targetDir, UseShellExecute = true });
            }

            MessageBox.Show(
                $"{App.AppName} {App.AppVersion} was installed successfully to:\n{targetDir}",
                "Installation Complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Close();
        }
        catch (Exception ex)
        {
            InstallBtn.IsEnabled = true;
            StatusText.Text = $"Error: {ex.Message}";
            MessageBox.Show($"Installation failed:\n{ex.Message}", "Setup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void ExtractResource(string resourceName, string destPath)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded payload '{resourceName}' not found.");
        using var fs = File.Create(destPath);
        stream.CopyTo(fs);
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string arguments, string description)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return;
        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell == null) return;
        try
        {
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDir;
            shortcut.Arguments = arguments;
            shortcut.Description = description;
            shortcut.IconLocation = $"{targetPath},0";
            shortcut.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
