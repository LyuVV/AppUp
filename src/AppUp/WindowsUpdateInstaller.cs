using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppUp;

/// <summary>
/// The default Windows installer. Extracts a zip (or copies a single file) into a staging
/// directory, waits for the running application to exit, replaces the application files,
/// and optionally restarts the application through a small detached helper process.
/// </summary>
public sealed class WindowsUpdateInstaller : IUpdateInstaller
{
    private const string WorkRoot = "AppUp";

    private readonly ILogger _logger;
    private readonly string _applicationDirectory;
    private readonly string _mainExecutablePath;
    private readonly string _tempDirectory;

    /// <summary>
    /// Creates a new Windows update installer.
    /// </summary>
    /// <param name="options">Updater options holding the application directory and main executable paths.</param>
    /// <param name="logger">Optional logger.</param>
    public WindowsUpdateInstaller(UpdaterOptions options, ILogger<WindowsUpdateInstaller>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        _logger = logger ?? NullLogger<WindowsUpdateInstaller>.Instance;
        _mainExecutablePath = Path.GetFullPath(
            options.MainExecutablePath ?? Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "app.exe"));
        _applicationDirectory = options.ApplicationDirectory is { } directory
            ? Path.GetFullPath(directory)
            : Path.GetDirectoryName(_mainExecutablePath) ?? AppContext.BaseDirectory;
        _tempDirectory = Path.Combine(Path.GetTempPath(), WorkRoot);
    }

    /// <inheritdoc />
    public async Task<InstallResult> InstallAsync(
        DownloadedUpdate update,
        bool restart = false,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_applicationDirectory))
        {
            return InstallResult.Failed($"Application directory '{_applicationDirectory}' does not exist.");
        }

        Directory.CreateDirectory(_tempDirectory);
        string stagingPath = Path.Combine(_tempDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingPath);

        try
        {
            progress?.Report(0.05);
            await Task.Run(() => PrepareStaging(update, stagingPath), cancellationToken).ConfigureAwait(false);

            await Task.Run(() => WaitForApplicationExit(cancellationToken), cancellationToken).ConfigureAwait(false);

            progress?.Report(0.55);
            await Task.Run(() => CopyDirectory(stagingPath, _applicationDirectory), cancellationToken).ConfigureAwait(false);

            progress?.Report(0.95);
            if (restart)
            {
                if (!File.Exists(_mainExecutablePath))
                {
                    return InstallResult.Failed($"Main executable '{_mainExecutablePath}' was not installed.");
                }

                LaunchRestartHelper();
            }

            progress?.Report(1d);
            _logger.LogInformation(
                "Update {Version} installed to {Directory}.", update.Release.TagName, _applicationDirectory);

            return InstallResult.Success(restart
                ? $"Installed and restarting {Path.GetFileName(_mainExecutablePath)}."
                : $"Installed {update.Release.TagName} to {_applicationDirectory}.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Install failed.");
            return InstallResult.Failed(exception.Message);
        }
        finally
        {
            TryDeleteDirectory(stagingPath);
        }
    }

    private void PrepareStaging(DownloadedUpdate update, string stagingPath)
    {
        if (string.Equals(Path.GetExtension(update.FilePath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(update.FilePath, stagingPath);
            return;
        }

        string fileName = Path.GetFileName(update.FilePath);
        if (!string.IsNullOrWhiteSpace(update.Asset.Name) && update.Asset.Name.Contains('.'))
        {
            fileName = update.Asset.Name;
        }

        File.Copy(update.FilePath, Path.Combine(stagingPath, fileName));
    }

    private void WaitForApplicationExit(CancellationToken cancellationToken)
    {
        if (!File.Exists(_mainExecutablePath))
        {
            return;
        }

        string processName = Path.GetFileNameWithoutExtension(_mainExecutablePath);
        while (Process.GetProcessesByName(processName).Length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Thread.Sleep(250);
        }
    }

    private static void CopyDirectory(string sourcePath, string destinationPath)
    {
        Directory.CreateDirectory(destinationPath);
        foreach (string directory in Directory.GetDirectories(sourcePath, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(directory.Replace(sourcePath, destinationPath));
        }

        foreach (string file in Directory.GetFiles(sourcePath, "*", SearchOption.AllDirectories))
        {
            string target = file.Replace(sourcePath, destinationPath);
            if (string.Equals(target, Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            File.Copy(file, target, true);
        }
    }

    private void LaunchRestartHelper()
    {
        string helperPath = CreateRestartHelper();
        Process.Start(CreateRestartHelperStartInfo(helperPath));
    }

    private string CreateRestartHelper()
    {
        string helperPath = Path.Combine(_tempDirectory, $"AppUp.Restart.{Guid.NewGuid():N}.cmd");
        string script = BuildRestartScript(Path.GetFileName(_mainExecutablePath), _applicationDirectory);
        File.WriteAllText(helperPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return helperPath;
    }

    internal static ProcessStartInfo CreateRestartHelperStartInfo(string helperPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(helperPath);

        string configured = (Environment.GetEnvironmentVariable("ComSpec") ?? string.Empty).Trim().Trim('"');
        string commandProcessor = configured.Length > 0 ? configured : "cmd.exe";

        return new ProcessStartInfo
        {
            FileName = commandProcessor,
            Arguments = $"/d /c start \"\" /min \"{helperPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
    }

    internal static string BuildRestartScript(string executableName, string applicationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDirectory);

        string executable = EscapeBatchValue(executableName);
        string directory = EscapeBatchValue(applicationDirectory);

        var script = new StringBuilder();
        script.AppendLine("@echo off");
        script.AppendLine($"set \"EXE={executable}\"");
        script.AppendLine($"set \"DIR={directory}\"");
        script.AppendLine(":WAIT");
        script.AppendLine("tasklist /FI \"IMAGENAME eq %EXE%\" | find /I \"%EXE%\" >nul");
        script.AppendLine("if not errorlevel 1 goto WAIT");
        script.AppendLine("pushd \"%DIR%\"");
        script.AppendLine("start \"\" \"%EXE%\"");
        script.AppendLine("popd");
        script.AppendLine("del \"%~f0\" >nul 2>&1");
        return script.ToString();
    }

    private static string EscapeBatchValue(string value) =>
        value.Replace("%", "%%", StringComparison.Ordinal);

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}