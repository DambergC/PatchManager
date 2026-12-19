using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace PatchManager.WPF
{
    public partial class MainWindow : Window
    {
        private readonly string installRoot;
        private readonly string patchScriptPath;
        private readonly string fleetScriptPath;
        private bool isRunning;
        private string latestReportPath;
        private string latestFleetReportPath;

        public MainWindow()
        {
            InitializeComponent();

            installRoot = AppDomain.CurrentDomain.BaseDirectory;
            var packageRoot = FindPackageRoot(installRoot);
            installRoot = packageRoot;
            patchScriptPath = Path.Combine(packageRoot, "Invoke-PatchManager.ps1");
            fleetScriptPath = Path.Combine(packageRoot, "Get-FleetReport.ps1");

            ConfigPathText.Text = Path.Combine(installRoot, "PatchManager.config.json");
            RunIdentityText.Text = string.Format("PatchManager {0} | Elevated Windows session", GetVersion());
        }

        private static string FindPackageRoot(string startPath)
        {
            var directory = new DirectoryInfo(startPath);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Invoke-PatchManager.ps1")) &&
                    File.Exists(Path.Combine(directory.FullName, "Get-FleetReport.ps1")))
                    return directory.FullName;
                directory = directory.Parent;
            }
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        }

        private string GetVersion()
        {
            return File.Exists(patchScriptPath)
                ? System.Text.RegularExpressions.Regex.Match(File.ReadAllText(patchScriptPath), "\\$script:VERSION\\s*=\\s*'([^']+)").Groups.Count > 1
                    ? System.Text.RegularExpressions.Regex.Match(File.ReadAllText(patchScriptPath), "\\$script:VERSION\\s*=\\s*'([^']+)").Groups[1].Value
                    : "unknown"
                : "not installed";
        }

        private void BrowseConfigButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select PatchManager configuration",
                Filter = "PatchManager JSON (*.json)|*.json|All files (*.*)|*.*",
                InitialDirectory = installRoot,
                FileName = ConfigPathText.Text
            };
            if (dialog.ShowDialog() == true)
                ConfigPathText.Text = dialog.FileName;
        }

        private void EditConfigButton_Click(object sender, RoutedEventArgs e)
        {
            var path = ConfigPathText.Text.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show("Select a configuration file first.", "PatchManager", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!File.Exists(path))
            {
                var examplePath = Path.Combine(installRoot, "PatchManager.config.example.json");
                if (!File.Exists(examplePath))
                {
                    MessageBox.Show("The example configuration was not found beside the PatchManager scripts.", "PatchManager", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                File.Copy(examplePath, path);
            }
            var notepadPath = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            Process.Start(File.Exists(notepadPath) ? notepadPath : "notepad.exe", PatchProcessRunner.QuoteArgument(path));
        }

        private async void ValidateButton_Click(object sender, RoutedEventArgs e)
        {
            await RunPatchScriptAsync("-ValidateConfig");
        }

        private async void ReportOnlyButton_Click(object sender, RoutedEventArgs e)
        {
            await RunPatchScriptAsync("-ReportOnly " + GetRunModifiers());
        }

        private async void DryRunButton_Click(object sender, RoutedEventArgs e)
        {
            await RunPatchScriptAsync("-DryRun " + GetRunModifiers());
        }

        private async void RunButton_Click(object sender, RoutedEventArgs e)
        {
            var answer = MessageBox.Show(
                "This will install available updates on this computer. Run a dry run or report-only check first if you have not reviewed the scope.\n\nContinue with a live patch run?",
                "Confirm live patch run",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
                return;
            await RunPatchScriptAsync(GetRunModifiers());
        }

        private string GetRunModifiers()
        {
            return ForceWindowCheck.IsChecked == true ? "-Force" : "";
        }

        private async Task RunPatchScriptAsync(string modeArguments)
        {
            if (isRunning)
                return;
            if (!File.Exists(patchScriptPath))
            {
                MessageBox.Show("Invoke-PatchManager.ps1 was not found beside PatchManager.exe.", "PatchManager", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            isRunning = true;
            SetBusy(true);
            OutputText.Clear();
            ExitCodeText.Text = "";
            StatusText.Text = "Running";

            var arguments = PatchProcessRunner.CreatePatchArguments(patchScriptPath, ConfigPathText.Text, modeArguments);
            var result = await PatchProcessRunner.RunAsync(arguments, AppendOutput, installRoot);

            StatusText.Text = result.ExitCode == 0 ? "Completed" : result.ExitCode == 3010 ? "Reboot required" : "Run ended with evidence";
            ExitCodeText.Text = "Exit " + result.ExitCode;
            isRunning = false;
            SetBusy(false);
            DiscoverLatestReport();
        }

        private void AppendOutput(string text)
        {
            Dispatcher.Invoke(() =>
            {
                OutputText.AppendText(text);
                OutputText.ScrollToEnd();
            });
        }

        private void SetBusy(bool busy)
        {
            ValidateButton.IsEnabled = !busy;
            ReportOnlyButton.IsEnabled = !busy;
            DryRunButton.IsEnabled = !busy;
            RunButton.IsEnabled = !busy;
            EditConfigButton.IsEnabled = !busy;
        }

        private void DiscoverLatestReport()
        {
            latestReportPath = null;
            OpenReportButton.IsEnabled = false;
            try
            {
                var reportDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PatchManager", "Reports");
                var configPath = ConfigPathText.Text.Trim();
                if (File.Exists(configPath))
                {
                    var config = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(configPath));
                    object reportingValue;
                    if (config.TryGetValue("Reporting", out reportingValue))
                    {
                        var reporting = reportingValue as Dictionary<string, object>;
                        object localPathValue;
                        if (reporting != null && reporting.TryGetValue("LocalReportPath", out localPathValue))
                        {
                            var localPath = localPathValue as string;
                            if (!string.IsNullOrWhiteSpace(localPath))
                            {
                                localPath = Environment.ExpandEnvironmentVariables(localPath);
                                reportDir = Path.IsPathRooted(localPath)
                                    ? localPath
                                    : Path.GetFullPath(Path.Combine(installRoot, localPath));
                            }
                        }
                    }
                }
                if (!Directory.Exists(reportDir))
                {
                    OpenReportButton.IsEnabled = false;
                    return;
                }
                var report = new DirectoryInfo(reportDir).GetFiles("PatchReport_*.html")
                    .SortByLatest();
                if (report != null)
                {
                    latestReportPath = report.FullName;
                    OpenReportButton.IsEnabled = true;
                }
            }
            catch (Exception ex)
            {
                OpenReportButton.IsEnabled = false;
                StatusText.Text = "Could not locate latest report: " + ex.Message;
            }
        }

        private void OpenReportButton_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(latestReportPath))
                Process.Start(latestReportPath);
        }

        private async void OpenFleetButton_Click(object sender, RoutedEventArgs e)
        {
            if (isRunning)
                return;
            if (!Directory.Exists(FleetPathText.Text))
            {
                MessageBox.Show("Enter an existing central report folder.", "PatchManager", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!File.Exists(fleetScriptPath))
            {
                MessageBox.Show("Get-FleetReport.ps1 was not found beside PatchManager.exe.", "PatchManager", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            isRunning = true;
            SetBusy(true);
            latestFleetReportPath = null;
            OpenFleetButton.IsEnabled = false;
            var outputPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PatchManager Reports");
            Directory.CreateDirectory(outputPath);
            var arguments = PatchProcessRunner.CreateFleetArguments(fleetScriptPath, FleetPathText.Text, outputPath);
            OutputText.Clear();
            StatusText.Text = "Generating fleet report";
            var result = await PatchProcessRunner.RunAsync(arguments, AppendOutput, installRoot);
            ExitCodeText.Text = "Exit " + result.ExitCode;
            StatusText.Text = result.ExitCode == 0 ? "Fleet report complete" : "Fleet report failed";
            isRunning = false;
            SetBusy(false);

            var files = new DirectoryInfo(outputPath).GetFiles("FleetReport_*.html").SortByLatest();
            if (result.ExitCode == 0 && files != null)
            {
                latestFleetReportPath = files.FullName;
                OpenFleetButton.IsEnabled = true;
                Process.Start(latestFleetReportPath);
            }
        }
    }

    internal static class FileInfoExtensions
    {
        internal static FileInfo SortByLatest(this FileInfo[] files)
        {
            if (files == null || files.Length == 0)
                return null;
            Array.Sort(files, (left, right) => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc));
            return files[0];
        }
    }
}
