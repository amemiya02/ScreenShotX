using System.Security;

namespace ScreenShotX.Core;

/// <summary>
/// What is registered with the system to start the app at sign-in (spec 05 §5.6): the command line,
/// and the scheduled task that starts it with administrator rights. Only the texts are made here;
/// registering them is the app's business.
/// </summary>
public static class AutostartTask
{
    /// <summary>The task's name. One per user, so two accounts on a machine do not share it.</summary>
    public static string Name(string userSid) => $"ScreenShotX Autostart {userSid}";

    /// <summary>The program with its settings file, as the command line of the Run key.</summary>
    /// <param name="configPath">The settings file it is to use (<c>--config</c>), or null for the usual one.</param>
    public static string CommandLine(string exePath, string? configPath) =>
        configPath is null ? $"\"{exePath}\"" : $"\"{exePath}\" {Arguments(configPath)}";

    // A path has no quotes in it, and does not end with a backslash when it is a file's.
    private static string Arguments(string configPath) => $"--config \"{configPath}\"";

    /// <summary>
    /// Whether the user has turned off an entry of the Run key in Task Manager or the system's
    /// settings. The system keeps twelve bytes for it, the first of which is odd then.
    /// </summary>
    public static bool IsTurnedOff(byte[]? approval) => approval is [var first, ..] && (first & 1) != 0;

    /// <summary>
    /// A short token that stands for one copy of the program with its settings file. It is plain ASCII, so it can be
    /// found again in the task's definition whatever code page a tool prints it in.
    /// </summary>
    public static string PathId(string exePath, string? configPath)
    {
        // FNV-1a over the upper-cased path: paths on Windows do not differ by case.
        ulong hash = 14695981039346656037;
        foreach (char c in (configPath is null ? exePath : $"{exePath}\n{configPath}").ToUpperInvariant())
        {
            hash = (hash ^ (byte)c) * 1099511628211;
            hash = (hash ^ (byte)(c >> 8)) * 1099511628211;
        }
        return $"path-id={hash:X16}";
    }

    /// <summary>The task definition in the Task Scheduler's XML form.</summary>
    /// <param name="exePath">Full path of the program to start.</param>
    /// <param name="configPath">The settings file it is to use, or null for the usual one.</param>
    /// <param name="userSid">The user who signs in, and whom the program runs as.</param>
    public static string Xml(string exePath, string? configPath, string userSid)
    {
        string sid = SecurityElement.Escape(userSid);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Starts ScreenShotX when its user signs in. {PathId(exePath, configPath)}</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{sid}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{sid}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape('"' + exePath + '"')}</Command>{(configPath is null ? "" : $"<Arguments>{SecurityElement.Escape(Arguments(configPath))}</Arguments>")}
                </Exec>
              </Actions>
            </Task>
            """;
    }
}
