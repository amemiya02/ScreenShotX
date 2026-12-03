using System.Security;

namespace ScreenShotX.Core;

/// <summary>
/// The scheduled task that starts the app with administrator rights at sign-in (spec 05 §5.6).
/// Only the definition is made here; registering it is the app's business.
/// </summary>
public static class AutostartTask
{
    /// <summary>The task's name. One per user, so two accounts on a machine do not share it.</summary>
    public static string Name(string userSid) => $"ScreenShotX Autostart {userSid}";

    /// <summary>
    /// A short token that stands for one copy of the program. It is plain ASCII, so it can be
    /// found again in the task's definition whatever code page a tool prints it in.
    /// </summary>
    public static string PathId(string exePath)
    {
        // FNV-1a over the upper-cased path: paths on Windows do not differ by case.
        ulong hash = 14695981039346656037;
        foreach (char c in exePath.ToUpperInvariant())
        {
            hash = (hash ^ (byte)c) * 1099511628211;
            hash = (hash ^ (byte)(c >> 8)) * 1099511628211;
        }
        return $"path-id={hash:X16}";
    }

    /// <summary>The task definition in the Task Scheduler's XML form.</summary>
    /// <param name="exePath">Full path of the program to start.</param>
    /// <param name="userSid">The user who signs in, and whom the program runs as.</param>
    /// <param name="elevated">With the user's highest rights; false gives an ordinary start.</param>
    public static string Xml(string exePath, string userSid, bool elevated = true)
    {
        string sid = SecurityElement.Escape(userSid);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Starts ScreenShotX when its user signs in. {PathId(exePath)}</Description>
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
                  <RunLevel>{(elevated ? "HighestAvailable" : "LeastPrivilege")}</RunLevel>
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
                  <Command>{SecurityElement.Escape('"' + exePath + '"')}</Command>
                </Exec>
              </Actions>
            </Task>
            """;
    }
}
