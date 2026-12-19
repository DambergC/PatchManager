using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace PatchManager.WPF
{
    public sealed class ProcessResult
    {
        public int ExitCode { get; set; }
    }

    public static class PatchProcessRunner
    {
        public static string QuoteArgument(string value)
        {
            if (value == null)
                return "\"\"";
            var builder = new StringBuilder();
            builder.Append('"');
            var backslashCount = 0;
            foreach (var character in value)
            {
                if (character == '\\')
                {
                    backslashCount++;
                    continue;
                }
                if (character == '"')
                {
                    builder.Append('\\', backslashCount * 2 + 1);
                    builder.Append('"');
                    backslashCount = 0;
                    continue;
                }
                builder.Append('\\', backslashCount);
                builder.Append(character);
                backslashCount = 0;
            }
            builder.Append('\\', backslashCount * 2);
            builder.Append('"');
            return builder.ToString();
        }

        public static string CreatePatchArguments(string scriptPath, string configPath, string modeArguments)
        {
            var builder = new StringBuilder("-NoProfile -ExecutionPolicy Bypass -File ");
            builder.Append(QuoteArgument(scriptPath));
            builder.Append(" -ConfigPath ");
            builder.Append(QuoteArgument(configPath));
            if (!string.IsNullOrWhiteSpace(modeArguments))
            {
                builder.Append(" ");
                builder.Append(modeArguments.Trim());
            }
            return builder.ToString();
        }

        public static string CreateFleetArguments(string fleetScriptPath, string centralReportPath, string outputPath)
        {
            var builder = new StringBuilder("-NoProfile -ExecutionPolicy Bypass -File ");
            builder.Append(QuoteArgument(fleetScriptPath));
            builder.Append(" -CentralReportPath ");
            builder.Append(QuoteArgument(centralReportPath));
            builder.Append(" -OutputPath ");
            builder.Append(QuoteArgument(outputPath));
            return builder.ToString();
        }

        public static Task<ProcessResult> RunAsync(string arguments, Action<string> onOutput, string workingDirectory = null)
        {
            var completion = new TaskCompletionSource<ProcessResult>();
            var start = new ProcessStartInfo
            {
                FileName = GetPowerShellPath(),
                Arguments = arguments,
                WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                    ? Environment.CurrentDirectory
                    : workingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.OutputDataReceived += (sender, e) =>
            {
                if (e.Data != null)
                    onOutput(e.Data + Environment.NewLine);
            };
            process.ErrorDataReceived += (sender, e) =>
            {
                if (e.Data != null)
                    onOutput(e.Data + Environment.NewLine);
            };
            try
            {
                if (!process.Start())
                {
                    completion.TrySetResult(new ProcessResult { ExitCode = 99 });
                    process.Dispose();
                    return completion.Task;
                }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                Task.Run(() =>
                {
                    process.WaitForExit();
                    var exitCode = process.ExitCode;
                    process.Dispose();
                    completion.TrySetResult(new ProcessResult { ExitCode = exitCode });
                });
            }
            catch (Exception ex)
            {
                onOutput(ex.Message + Environment.NewLine);
                completion.TrySetResult(new ProcessResult { ExitCode = 99 });
                process.Dispose();
            }
            return completion.Task;
        }

        private static string GetPowerShellPath()
        {
            var systemPowerShell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32",
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");
            if (File.Exists(systemPowerShell))
                return systemPowerShell;
            throw new InvalidOperationException("Windows PowerShell 5.1 was not found at " + systemPowerShell);
        }
    }
}
