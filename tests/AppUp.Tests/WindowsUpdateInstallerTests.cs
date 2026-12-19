using System.Diagnostics;
using AppUp;

namespace AppUp.Tests;

public sealed class WindowsUpdateInstallerTests
{
    [Fact]
    public void CreateRestartHelperStartInfo_UsesCommandProcessor()
    {
        string helperPath = @"C:\Users\Test User\AppData\Local\Temp\AppUp\AppUp.Restart.abc.cmd";

        ProcessStartInfo startInfo = WindowsUpdateInstaller.CreateRestartHelperStartInfo(helperPath);

        string configured = (Environment.GetEnvironmentVariable("ComSpec") ?? string.Empty).Trim().Trim('"');
        string expected = configured.Length > 0 ? configured : "cmd.exe";

        Assert.Equal(expected, startInfo.FileName);
        Assert.NotEqual(Environment.ProcessPath, startInfo.FileName);
        Assert.Equal($"/d /c start \"\" /min \"{helperPath}\"", startInfo.Arguments);
        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.CreateNoWindow);
        Assert.Equal(ProcessWindowStyle.Hidden, startInfo.WindowStyle);
    }

    [Fact]
    public void CreateRestartHelperStartInfo_RejectsEmptyPath()
    {
        Assert.ThrowsAny<ArgumentException>(() => WindowsUpdateInstaller.CreateRestartHelperStartInfo(" "));
    }

    [Fact]
    public void BuildRestartScript_WaitsForExitAndRestartsExecutable()
    {
        string script = WindowsUpdateInstaller.BuildRestartScript("MyApp.exe", @"C:\Program Files\My App");

        Assert.Contains("set \"EXE=MyApp.exe\"", script);
        Assert.Contains("set \"DIR=C:\\Program Files\\My App\"", script);
        Assert.Contains(":WAIT", script);
        Assert.Contains("tasklist /FI \"IMAGENAME eq %EXE%\" | find /I \"%EXE%\" >nul", script);
        Assert.Contains("if not errorlevel 1 goto WAIT", script);
        Assert.Contains("pushd \"%DIR%\"", script);
        Assert.Contains("start \"\" \"%EXE%\"", script);
        Assert.Contains("popd", script);
        Assert.Contains("del \"%~f0\" >nul 2>&1", script);
    }

    [Fact]
    public void BuildRestartScript_EscapesPercentSigns()
    {
        string script = WindowsUpdateInstaller.BuildRestartScript("My%App.exe", @"C:\Apps\100% done");

        Assert.Contains("set \"EXE=My%%App.exe\"", script);
        Assert.Contains("set \"DIR=C:\\Apps\\100%% done\"", script);
    }

    [Fact]
    public void BuildRestartScript_RejectsEmptyArguments()
    {
        Assert.ThrowsAny<ArgumentException>(() => WindowsUpdateInstaller.BuildRestartScript(" ", @"C:\App"));
        Assert.ThrowsAny<ArgumentException>(() => WindowsUpdateInstaller.BuildRestartScript("App.exe", " "));
    }
}
