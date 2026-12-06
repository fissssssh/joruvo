using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.Win32;

namespace Joruvo.App;

/// <summary>
/// Builds a support bundle with settings, logs, keymaps and device information. It never includes
/// video/audio recordings and does not require a connected device.
/// </summary>
public static class DiagnosticsExporter
{
    public static async Task<string> ExportAsync(
        string adbPath,
        string? deviceSerial,
        CancellationToken cancellationToken = default)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出 Joruvo 诊断包",
            Filter = "Zip (*.zip)|*.zip",
            DefaultExt = ".zip",
            AddExtension = true,
            FileName = $"Joruvo-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dialog.ShowDialog() != true)
        {
            return string.Empty;
        }

        var path = dialog.FileName;
        await Task.Run(() => WriteBundle(path, adbPath, deviceSerial, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return path;
    }

    private static void WriteBundle(
        string path,
        string adbPath,
        string? deviceSerial,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        AddText(archive, "environment.txt", BuildEnvironment(adbPath, deviceSerial));

        AddFileIfExists(archive, AppSettings.FilePath, "settings.json");
        AddFileIfExists(archive, AppPaths.DefaultLogFile, "app.log");

        if (Directory.Exists(AppPaths.KeymapsDirectory))
        {
            foreach (var keymap in Directory.EnumerateFiles(AppPaths.KeymapsDirectory, "*.json"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddFileIfExists(archive, keymap, "keymaps/" + Path.GetFileName(keymap));
            }
        }

        AddText(archive, "devices.txt", RunAdb(adbPath, ["devices", "-l"]));
        if (!string.IsNullOrWhiteSpace(deviceSerial))
        {
            AddText(
                archive,
                "device.txt",
                RunAdb(adbPath, ["-s", deviceSerial, "shell", "getprop"]) +
                "\n\n--- wm size ---\n" +
                RunAdb(adbPath, ["-s", deviceSerial, "shell", "wm", "size"]));
        }
    }

    private static string BuildEnvironment(string adbPath, string? deviceSerial)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Joruvo diagnostics");
        builder.AppendLine("time: " + DateTimeOffset.Now.ToString("O"));
        builder.AppendLine("app: " + typeof(App).Assembly.GetName().Version);
        builder.AppendLine("data dir: " + AppPaths.DataDirectory);
        builder.AppendLine("adb: " + adbPath);
        builder.AppendLine("serial: " + (deviceSerial ?? "-"));
        builder.AppendLine("os: " + Environment.OSVersion);
        builder.AppendLine("64-bit os: " + Environment.Is64BitOperatingSystem);
        builder.AppendLine("64-bit process: " + Environment.Is64BitProcess);
        builder.AppendLine("cpus: " + Environment.ProcessorCount);
        builder.AppendLine("runtime: " + Environment.Version);
        builder.AppendLine("cwd: " + Environment.CurrentDirectory);
        builder.AppendLine("base dir: " + AppContext.BaseDirectory);
        return builder.ToString();
    }

    private static string RunAdb(string adbPath, string[] arguments)
    {
        try
        {
            var info = new ProcessStartInfo(adbPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            using var process = Process.Start(info);
            if (process is null)
            {
                return "(adb did not start)";
            }

            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Best effort.
                }

                return "(adb timed out)";
            }

            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            return string.IsNullOrWhiteSpace(error) ? output : output + Environment.NewLine + "[stderr] " + error;
        }
        catch (Exception ex)
        {
            return "(adb failed: " + ex.Message + ")";
        }
    }

    private static void AddText(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static void AddFileIfExists(ZipArchive archive, string file, string entryName)
    {
        if (!File.Exists(file))
        {
            return;
        }

        try
        {
            archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The log/settings may be open for writing; skip that file instead of failing the bundle.
        }
    }
}
