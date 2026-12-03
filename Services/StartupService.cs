using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace CryoUtils.Services
{
    public static class StartupService
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupApprovedRunKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string AppCompatLayersKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        private const string ValueName = "CryoUtils";
        private const string TaskName = "CryoUtils";

        internal static string GetExecutablePath() =>
            Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";

        public static bool IsRunningAsAdministrator()
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static bool HasRunAsAdminCompatFlag(string? exePath = null)
        {
            string target = exePath ?? GetExecutablePath();
            if (string.IsNullOrWhiteSpace(target))
            {
                return false;
            }

            return HasCompatFlagInHive(Registry.CurrentUser, target) ||
                   HasCompatFlagInHive(Registry.LocalMachine, target);
        }

        private static bool HasCompatFlagInHive(RegistryKey root, string exePath)
        {
            try
            {
                using var key = root.OpenSubKey(AppCompatLayersKey);
                if (key?.GetValue(exePath) is not string value || string.IsNullOrWhiteSpace(value))
                {
                    return false;
                }

                string[] tokens = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                return Array.Exists(tokens, t => string.Equals(t, "RUNASADMIN", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        public static bool IsEnabled() =>
            IsRegistryRunEnabled() || IsScheduledTaskEnabled();

        public static bool IsRegistryRunEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value))
                {
                    return false;
                }

                using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKey);
                if (approvedKey?.GetValue(ValueName) is byte[] state && state.Length > 0)
                {
                    // Byte 0 == 0x02 indicates Enabled in Windows Task Manager StartupApproved.
                    return state[0] == 0x02;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsScheduledTaskEnabled()
        {
            try
            {
                return RunSchtasks($"/Query /TN \"{TaskName}\"") == 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool HasScheduledTaskFileHint()
        {
            try
            {
                string taskFile = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    "System32",
                    "Tasks",
                    TaskName);
                return File.Exists(taskFile);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Non-interactive startup synchronization used at launch or settings reload.
        /// Never raises an unexpected UAC prompt.
        /// </summary>
        public static void Sync(bool enabled, bool asAdmin)
        {
            string exe = GetExecutablePath();
            if (!enabled)
            {
                RemoveRegistryRun();
                if (HasScheduledTaskFileHint() && IsScheduledTaskEnabled())
                {
                    DeleteScheduledTaskDirect();
                }
                return;
            }

            if (asAdmin)
            {
                RemoveRegistryRun();
                if (!string.IsNullOrEmpty(exe) && IsRunningAsAdministrator())
                {
                    RegisterScheduledTaskDirect(exe);
                }
                return;
            }

            if (HasScheduledTaskFileHint() && IsScheduledTaskEnabled())
            {
                DeleteScheduledTaskDirect();
            }

            if (!string.IsNullOrEmpty(exe))
            {
                EnableRegistryRun(exe);
            }
        }

        /// <summary>
        /// Applies an explicit user startup change from Settings, elevating via UAC only if needed
        /// to create or remove an administrator-level Task Scheduler logon entry.
        /// </summary>
        public static bool ApplyUserSelection(bool enabled, bool asAdmin)
        {
            string exe = GetExecutablePath();
            if (!enabled)
            {
                RemoveRegistryRun();
                if (IsScheduledTaskEnabled() && !DeleteScheduledTaskDirect())
                {
                    if (!IsRunningAsAdministrator() && !string.IsNullOrEmpty(exe))
                    {
                        RunElevatedSelf(exe, "--unregister-startup-admin");
                    }
                }
                return !IsEnabled();
            }

            if (asAdmin)
            {
                if (string.IsNullOrEmpty(exe))
                {
                    return false;
                }

                RemoveRegistryRun();
                if (IsRunningAsAdministrator())
                {
                    return RegisterScheduledTaskDirect(exe);
                }

                return RunElevatedSelf(exe, $"--register-startup-admin \"{exe}\"");
            }

            if (IsScheduledTaskEnabled() && !DeleteScheduledTaskDirect())
            {
                if (!IsRunningAsAdministrator() && !string.IsNullOrEmpty(exe))
                {
                    if (!RunElevatedSelf(exe, "--unregister-startup-admin"))
                    {
                        return false;
                    }
                }
                else
                {
                    return false;
                }
            }

            if (string.IsNullOrEmpty(exe))
            {
                return false;
            }

            EnableRegistryRun(exe);
            return IsRegistryRunEnabled();
        }

        public static void SetEnabled(bool enabled, bool asAdmin = false) =>
            Sync(enabled, asAdmin);

        private static void EnableRegistryRun(string exePath)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                key?.SetValue(ValueName, $"\"{exePath}\" --background");

                // Ensure Windows Task Manager hasn't left a disabled override in StartupApproved\Run.
                using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKey, writable: true);
                if (approvedKey?.GetValue(ValueName) is byte[] state && (state.Length == 0 || state[0] != 0x02))
                {
                    approvedKey.DeleteValue(ValueName, throwOnMissingValue: false);
                }
            }
            catch
            {
                // A locked-down registry simply leaves the toggle off.
            }
        }

        internal static void RemoveRegistryRun()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            catch
            {
            }

            try
            {
                using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKey, writable: true);
                approvedKey?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            catch
            {
            }
        }

        internal static bool RegisterScheduledTaskDirect(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return false;
            }

            string userSid = "";
            string author = Environment.UserName;
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                userSid = identity.User?.Value ?? identity.Name;
                author = identity.Name;
            }
            catch
            {
                userSid = $"{Environment.UserDomainName}\\{Environment.UserName}";
            }

            string xml = BuildScheduledTaskXml(exePath, userSid, author);
            string tempXml = Path.Combine(Path.GetTempPath(), $"CryoUtils_Task_{Guid.NewGuid():N}.xml");
            try
            {
                File.WriteAllText(tempXml, xml, Encoding.Unicode);
                return RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXml}\" /F") == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempXml))
                    {
                        File.Delete(tempXml);
                    }
                }
                catch
                {
                }
            }
        }

        internal static bool DeleteScheduledTaskDirect()
        {
            try
            {
                int exitCode = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
                return exitCode == 0 || !IsScheduledTaskEnabled();
            }
            catch
            {
                return false;
            }
        }

        internal static string BuildScheduledTaskXml(string exePath, string userSid, string author)
        {
            string escapedExe = SecurityElement.Escape(exePath) ?? exePath;
            string workingDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
            string escapedWorkingDir = SecurityElement.Escape(workingDir.TrimEnd('\\')) ?? "";
            string escapedSid = SecurityElement.Escape(userSid) ?? userSid;
            string escapedAuthor = SecurityElement.Escape(author) ?? author;

            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>{escapedAuthor}</Author>
    <Description>Launches CryoUtils in the background at user logon with administrator privileges.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{escapedSid}</UserId>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{escapedSid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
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
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{escapedExe}</Command>
      <Arguments>--background</Arguments>
      <WorkingDirectory>{escapedWorkingDir}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";
        }

        private static int RunSchtasks(string arguments)
        {
            string schtasks = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "schtasks.exe");
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = schtasks,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc == null)
            {
                return -1;
            }

            if (!proc.WaitForExit(10000))
            {
                try { proc.Kill(); } catch { }
                return -1;
            }

            return proc.ExitCode;
        }

        private static bool RunElevatedSelf(string exePath, string arguments)
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                if (proc == null)
                {
                    return false;
                }

                if (!proc.WaitForExit(15000))
                {
                    return false;
                }

                return proc.ExitCode == 0;
            }
            catch (Win32Exception)
            {
                // UAC cancelled by user or elevation blocked.
                return false;
            }
            catch
            {
                return false;
            }
        }
    }
}
