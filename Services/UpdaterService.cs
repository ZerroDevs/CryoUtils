using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CryoUtils.Services
{
    public sealed class UpdateRateLimitException : InvalidOperationException
    {
        public int WaitMinutes { get; }

        public UpdateRateLimitException(int waitMinutes)
            : base(LocalizationService.Format("Update_RateLimited", Math.Max(1, waitMinutes)))
        {
            WaitMinutes = Math.Max(1, waitMinutes);
        }
    }

    public sealed record AutoUpdateIdleConditions(
        bool AutomaticUpdateChecks,
        bool AutoInstallUpdates,
        bool IsRecordingActive,
        bool IsOverlayOpen,
        bool IsReplayBusy,
        bool IsInteractiveUiOpen,
        bool IsCriticalLowBattery);

    public sealed class UpdateInfo
    {
        public Version Version { get; init; } = new(0, 0);
        public string VersionString { get; init; } = "";
        public string Tag { get; init; } = "";
        public string Name { get; init; } = "";
        public string Notes { get; init; } = "";
        public string ReleaseUrl { get; init; } = "";
        public string AssetName { get; init; } = "";
        public string AssetUrl { get; init; } = "";
        public string ChecksumName { get; init; } = "";
        public string ChecksumUrl { get; init; } = "";
        public bool IsPrerelease { get; init; }
        public DateTime PublishedAt { get; init; }
        public bool HasAsset => !string.IsNullOrEmpty(AssetUrl);
    }

    public static class UpdaterService
    {
        private const string ReleasesListUrl =
            "https://api.github.com/repos/ZerroDevs/CryoUtils/releases?per_page=10";

        private const long MaxDownloadBytes = 250L * 1024 * 1024;
        private const long MinFreeSpaceMarginBytes = 32L * 1024 * 1024;

        private static readonly HttpClient Http = CreateClient();

        public static string CurrentVersion
        {
            get
            {
                var assembly = Assembly.GetExecutingAssembly();
                string? informational = assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                    .InformationalVersion;
                if (!string.IsNullOrEmpty(informational))
                {
                    int plus = informational.IndexOf('+');
                    return plus >= 0 ? informational[..plus] : informational;
                }

                return assembly.GetName().Version?.ToString(3) ?? "0.0.102";
            }
        }

        public static string BackupFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CryoUtils",
            "Rollback");

        public static string BackupExePath => Path.Combine(BackupFolder, "CryoUtils.previous.exe");
        public static string BackupVersionPath => Path.Combine(BackupFolder, "version.txt");
        public static bool IsBackupReady => File.Exists(BackupExePath);

        public static string? BackupVersion
        {
            get
            {
                try
                {
                    return File.Exists(BackupVersionPath)
                        ? File.ReadAllText(BackupVersionPath).Trim()
                        : null;
                }
                catch
                {
                    return null;
                }
            }
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CryoUtils-Updater");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public static string DownloadCacheFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CryoUtils",
            "Update",
            "Downloads");

        public static string NormalizeChannel(string? channel) =>
            string.Equals(channel?.Trim(), "Preview", StringComparison.OrdinalIgnoreCase)
                ? "Preview"
                : "Stable";

        public static long GetDownloadCacheBytes()
        {
            try
            {
                if (!Directory.Exists(DownloadCacheFolder))
                {
                    return 0;
                }

                long total = 0;
                foreach (string file in Directory.EnumerateFiles(DownloadCacheFolder))
                {
                    total += new FileInfo(file).Length;
                }

                return total;
            }
            catch
            {
                return 0;
            }
        }

        public static void ClearDownloadCache()
        {
            try
            {
                if (Directory.Exists(DownloadCacheFolder))
                {
                    Directory.Delete(DownloadCacheFolder, recursive: true);
                }
            }
            catch
            {
            }
        }

        public static async Task<UpdateInfo?> CheckAsync(string? channel = null)
        {
            string normalizedChannel = NormalizeChannel(channel);
            using var response = await Http.GetAsync(ReleasesListUrl).ConfigureAwait(false);
            if (response.StatusCode == (HttpStatusCode)429 ||
                (response.StatusCode == HttpStatusCode.Forbidden &&
                 response.Headers.TryGetValues("X-RateLimit-Remaining", out var rem) &&
                 string.Equals(string.Join("", rem), "0", StringComparison.Ordinal)))
            {
                int waitMinutes = 15;
                if (response.Headers.TryGetValues("X-RateLimit-Reset", out var resetVals) &&
                    long.TryParse(string.Join("", resetVals), out long epoch))
                {
                    var resetUtc = DateTimeOffset.FromUnixTimeSeconds(epoch).UtcDateTime;
                    int diff = (int)Math.Ceiling((resetUtc - DateTime.UtcNow).TotalMinutes);
                    if (diff > 0)
                    {
                        waitMinutes = diff;
                    }
                }

                throw new UpdateRateLimitException(waitMinutes);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"GitHub returned {(int)response.StatusCode}.");
            }

            string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() == 0)
            {
                return null;
            }

            var selected = SelectReleaseForChannel(document.RootElement, normalizedChannel);
            if (selected == null)
            {
                return null;
            }

            if (!IsNewer(selected.VersionString, CurrentVersion))
            {
                return null;
            }

            return selected;
        }

        internal static UpdateInfo? SelectReleaseForChannel(JsonElement releasesArray, string channel)
        {
            if (releasesArray.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            bool allowPreview = NormalizeChannel(channel) == "Preview";
            UpdateInfo? best = null;

            foreach (var root in releasesArray.EnumerateArray())
            {
                if (root.TryGetProperty("draft", out var draftProp) &&
                    draftProp.ValueKind == JsonValueKind.True)
                {
                    continue;
                }

                bool isPrerelease = root.TryGetProperty("prerelease", out var preProp) &&
                                    preProp.ValueKind == JsonValueKind.True;
                if (isPrerelease && !allowPreview)
                {
                    continue;
                }

                string tag = root.TryGetProperty("tag_name", out var tagProperty)
                    ? tagProperty.GetString() ?? ""
                    : "";
                if (!TryParseSemVer(tag, out var baseVersion, out int preNum))
                {
                    continue;
                }

                string normalizedVersion = tag.Trim().TrimStart('v', 'V');
                string assetName = "";
                string assetUrl = "";
                string checksumName = "";
                string checksumUrl = "";
                if (root.TryGetProperty("assets", out var assets) &&
                    assets.ValueKind == JsonValueKind.Array)
                {
                    var candidates = new List<(string Name, string Url)>();
                    foreach (var asset in assets.EnumerateArray())
                    {
                        string name = asset.TryGetProperty("name", out var nameProperty)
                            ? nameProperty.GetString() ?? ""
                            : "";
                        string url = asset.TryGetProperty("browser_download_url", out var urlProperty)
                            ? urlProperty.GetString() ?? ""
                            : "";
                        if (!string.IsNullOrEmpty(url))
                        {
                            candidates.Add((name, url));
                        }
                    }

                    (assetName, assetUrl) = SelectPreferredAsset(
                        candidates,
                        IsSelfContainedInstallation(AppContext.BaseDirectory));
                    if (!string.IsNullOrEmpty(assetName))
                    {
                        (checksumName, checksumUrl) = SelectChecksumAsset(candidates, assetName);
                    }
                }

                DateTime published = DateTime.MinValue;
                if (root.TryGetProperty("published_at", out var publishedProperty) &&
                    DateTime.TryParse(publishedProperty.GetString(), out var parsedPublished))
                {
                    published = parsedPublished.ToLocalTime();
                }

                var info = new UpdateInfo
                {
                    Version = baseVersion,
                    VersionString = normalizedVersion,
                    Tag = tag,
                    Name = root.TryGetProperty("name", out var nameElem)
                        ? nameElem.GetString() ?? tag
                        : tag,
                    Notes = root.TryGetProperty("body", out var bodyElem)
                        ? bodyElem.GetString() ?? ""
                        : "",
                    ReleaseUrl = root.TryGetProperty("html_url", out var htmlElem)
                        ? htmlElem.GetString() ?? ""
                        : "",
                    AssetName = assetName,
                    AssetUrl = assetUrl,
                    ChecksumName = checksumName,
                    ChecksumUrl = checksumUrl,
                    IsPrerelease = isPrerelease || preNum >= 0,
                    PublishedAt = published
                };

                if (best == null || IsNewer(info.VersionString, best.VersionString))
                {
                    best = info;
                }
            }

            return best;
        }

        internal static bool IsNewer(string candidate, string current)
        {
            if (!TryParseSemVer(candidate, out var candVer, out int candPre) ||
                !TryParseSemVer(current, out var currVer, out int currPre))
            {
                return false;
            }

            int cmp = candVer.CompareTo(currVer);
            if (cmp != 0)
            {
                return cmp > 0;
            }

            // Stable (-1) is newer than prerelease (>=0) for the same base version.
            if (candPre < 0 && currPre >= 0) return true;
            if (candPre >= 0 && currPre < 0) return false;
            return candPre > currPre;
        }

        private static bool TryParseSemVer(string raw, out Version version, out int previewNumber)
        {
            version = new Version(0, 0, 0);
            previewNumber = -1;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string clean = raw.Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            string core = dash >= 0 ? clean[..dash] : clean;
            string[] parts = core.Split('.');
            if (parts.Length != 3 ||
                !int.TryParse(parts[0], out int major) ||
                !int.TryParse(parts[1], out int minor) ||
                !int.TryParse(parts[2], out int patch) ||
                major < 0 || minor < 0 || patch < 0)
            {
                return false;
            }

            version = new Version(major, minor, patch);
            if (dash >= 0)
            {
                string suffix = clean[(dash + 1)..];
                int dot = suffix.LastIndexOf('.');
                previewNumber = dot >= 0 && int.TryParse(suffix[(dot + 1)..], out int n) ? n : 0;
            }

            return true;
        }

        internal static bool CanRunIdleAutoUpdate(AutoUpdateIdleConditions c) =>
            c.AutomaticUpdateChecks &&
            c.AutoInstallUpdates &&
            !c.IsRecordingActive &&
            !c.IsOverlayOpen &&
            !c.IsReplayBusy &&
            !c.IsInteractiveUiOpen &&
            !c.IsCriticalLowBattery;

        internal static bool IsSafeRelativePath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath) ||
                Path.IsPathRooted(relativePath) ||
                relativePath.Contains(':'))
            {
                return false;
            }

            string[] segments = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                return false;
            }

            foreach (string seg in segments)
            {
                if (seg == "." || seg == "..")
                {
                    return false;
                }

                string stem = Path.GetFileNameWithoutExtension(seg).ToUpperInvariant();
                if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
                    (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
                {
                    return false;
                }
            }

            return true;
        }

        public static async Task<string> DownloadAsync(
            UpdateInfo info,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (!info.HasAsset)
            {
                throw new InvalidOperationException("This release has no installer asset.");
            }
            if (string.IsNullOrEmpty(info.ChecksumUrl))
            {
                throw new InvalidOperationException(
                    LocalizationService.Get("Update_ChecksumMissing"));
            }

            string folder = DownloadCacheFolder;
            Directory.CreateDirectory(folder);
            string extension = Path.GetExtension(info.AssetName);
            if (string.IsNullOrEmpty(extension))
            {
                extension = ".exe";
            }

            string safeFile = !string.IsNullOrWhiteSpace(info.AssetName)
                ? Path.GetFileName(info.AssetName)
                : $"CryoUtils-Setup-{info.Version}{extension}";
            if (!IsSafeRelativePath(safeFile))
            {
                throw new InvalidOperationException("Invalid update filename.");
            }

            string path = Path.Combine(folder, safeFile);

            using var response = await Http.GetAsync(
                info.AssetUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? -1;
            if (total > MaxDownloadBytes)
            {
                throw new InvalidOperationException(LocalizationService.Get("Update_TooLarge"));
            }

            string? root = Path.GetPathRoot(folder);
            if (!string.IsNullOrEmpty(root))
            {
                long required = (total > 0 ? total : 64L * 1024 * 1024) + MinFreeSpaceMarginBytes;
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.AvailableFreeSpace < required)
                {
                    throw new InvalidOperationException(LocalizationService.Get("Update_NotEnoughSpace"));
                }
            }

            try
            {
                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var output = new FileStream(
                    path,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    true))
                {
                    var buffer = new byte[81920];
                    long received = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        received += read;
                        if (received > MaxDownloadBytes)
                        {
                            throw new InvalidOperationException(LocalizationService.Get("Update_TooLarge"));
                        }

                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        if (total > 0)
                        {
                            progress?.Report(received / (double)total);
                        }
                    }
                }

                string checksumText = await Http.GetStringAsync(info.ChecksumUrl, cancellationToken).ConfigureAwait(false);
                if (checksumText.Length > 64 * 1024)
                {
                    throw new InvalidOperationException(
                        LocalizationService.Get("Update_ChecksumMalformed"));
                }

                string? expectedHex = ParseExpectedSha256(checksumText, info.AssetName);
                if (string.IsNullOrEmpty(expectedHex))
                {
                    throw new InvalidOperationException(
                        LocalizationService.Get("Update_ChecksumMalformed"));
                }

                if (!await VerifyFileSha256Async(path, expectedHex).ConfigureAwait(false))
                {
                    throw new InvalidOperationException(
                        LocalizationService.Get("Update_ChecksumMismatch"));
                }
            }
            catch
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                }
                throw;
            }

            return path;
        }

        internal static (string Name, string Url) SelectChecksumAsset(
            IEnumerable<(string Name, string Url)> assets,
            string assetName)
        {
            if (string.IsNullOrWhiteSpace(assetName))
            {
                return ("", "");
            }

            string expected = assetName + ".sha256";
            foreach (var (name, url) in assets)
            {
                if (string.Equals(name, expected, StringComparison.OrdinalIgnoreCase) &&
                    Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                    uri.Scheme == Uri.UriSchemeHttps)
                {
                    return (name, url);
                }
            }

            return ("", "");
        }

        internal static string? ParseExpectedSha256(string checksumContent, string? assetName)
        {
            if (string.IsNullOrWhiteSpace(checksumContent))
            {
                return null;
            }

            foreach (string rawLine in checksumContent.Split('\n'))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || !IsSha256Hex(parts[0]))
                {
                    continue;
                }

                if (parts.Length == 1 ||
                    string.IsNullOrWhiteSpace(assetName) ||
                    string.Equals(Path.GetFileName(parts[^1].TrimStart('*')), assetName, StringComparison.OrdinalIgnoreCase))
                {
                    return parts[0].ToLowerInvariant();
                }
            }

            return null;
        }

        internal static async Task<bool> VerifyFileSha256Async(string filePath, string expectedHex)
        {
            if (!IsSha256Hex(expectedHex) || !File.Exists(filePath))
            {
                return false;
            }

            byte[] expected = Convert.FromHexString(expectedHex);
            byte[] actual;
            await using var stream = File.OpenRead(filePath);
            actual = await System.Security.Cryptography.SHA256.HashDataAsync(stream).ConfigureAwait(false);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected, actual);
        }

        private static bool IsSha256Hex(string value)
        {
            if (value.Length != 64)
            {
                return false;
            }

            foreach (char c in value)
            {
                bool hex = (c >= '0' && c <= '9') ||
                           (c >= 'a' && c <= 'f') ||
                           (c >= 'A' && c <= 'F');
                if (!hex)
                {
                    return false;
                }
            }

            return true;
        }

        public static void CreateBackup() =>
            UpdateBackupService.CreateVerifiedBackup(CurrentExePath, CurrentVersion);

        public static void DeleteBackup()
        {
            if (Directory.Exists(BackupFolder))
            {
                Directory.Delete(BackupFolder, true);
            }
        }

        public static void ApplyUpdate(string installerPath, string? targetVersion = null)
        {
            string? updateId = !string.IsNullOrWhiteSpace(targetVersion)
                ? UpdateCompletionService.RecordPending(CurrentVersion, targetVersion)
                : null;

            string exe = CurrentExePath;
            string scriptPath = Path.Combine(
                Path.GetTempPath(),
                "CryoUtils",
                "apply_update.cmd");
            Directory.CreateDirectory(Path.GetDirectoryName(scriptPath)!);

            string fileName = Path.GetFileName(installerPath);
            bool setupPackage = installerPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ||
                fileName.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                fileName.Contains("install", StringComparison.OrdinalIgnoreCase) ||
                installerPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            string applyLine = setupPackage
                ? (installerPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
                    ? $"start \"\" /wait msiexec /i \"{installerPath}\" /qn /norestart"
                    : $"start \"\" /wait \"{installerPath}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS")
                : $"copy /Y \"{installerPath}\" \"{exe}\" >nul";

            string launchArgs = string.IsNullOrEmpty(updateId)
                ? ""
                : $" --mark-update-applied {updateId}";

            string script =
                "@echo off\r\n" +
                "timeout /t 2 /nobreak >nul\r\n" +
                ":wait\r\n" +
                $"tasklist /FI \"PID eq {Environment.ProcessId}\" 2>nul | find \"{Environment.ProcessId}\" >nul\r\n" +
                "if not errorlevel 1 (\r\n" +
                "  timeout /t 1 /nobreak >nul\r\n" +
                "  goto wait\r\n" +
                ")\r\n" +
                "taskkill /F /IM CryoUtils.exe >nul 2>&1\r\n" +
                "timeout /t 1 /nobreak >nul\r\n" +
                applyLine + "\r\n" +
                $"if errorlevel 1 (\r\n  start \"\" \"{exe}\"\r\n) else (\r\n  start \"\" \"{exe}\"{launchArgs}\r\n)\r\n" +
                "del \"%~f0\"\r\n";

            File.WriteAllText(scriptPath, script);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            Application.Current.Shutdown();
        }

        public static void RestoreBackup()
        {
            if (!File.Exists(BackupExePath))
            {
                throw new InvalidOperationException(LocalizationService.Get("Update_BackupMissing"));
            }

            if (!UpdateBackupService.VerifyBackup())
            {
                throw new InvalidOperationException(LocalizationService.Get("Update_BackupTampered"));
            }

            string exe = CurrentExePath;
            string scriptPath = Path.Combine(
                Path.GetTempPath(),
                "CryoUtils",
                "restore_backup.cmd");
            Directory.CreateDirectory(Path.GetDirectoryName(scriptPath)!);

            string script =
                "@echo off\r\n" +
                "timeout /t 2 /nobreak >nul\r\n" +
                ":wait\r\n" +
                $"tasklist /FI \"PID eq {Environment.ProcessId}\" 2>nul | find \"{Environment.ProcessId}\" >nul\r\n" +
                "if not errorlevel 1 (\r\n" +
                "  timeout /t 1 /nobreak >nul\r\n" +
                "  goto wait\r\n" +
                ")\r\n" +
                $"copy /Y \"{BackupExePath}\" \"{exe}\" >nul\r\n" +
                $"start \"\" \"{exe}\"\r\n" +
                "del \"%~f0\"\r\n";

            File.WriteAllText(scriptPath, script);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            Application.Current.Shutdown();
        }

        public static void OpenReleasePage(UpdateInfo? info)
        {
            string url = string.IsNullOrEmpty(info?.ReleaseUrl)
                ? "https://github.com/ZerroDevs/CryoUtils/releases"
                : info!.ReleaseUrl;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
            }
        }

        internal static bool IsSelfContainedInstallation(string baseDirectory) =>
            !string.IsNullOrWhiteSpace(baseDirectory) &&
            File.Exists(Path.Combine(baseDirectory, "coreclr.dll"));

        internal static (string Name, string Url) SelectPreferredAsset(
            IEnumerable<(string Name, string Url)> assets,
            bool isSelfContained)
        {
            string fallbackName = "";
            string fallbackUrl = "";
            string anyExeName = "";
            string anyExeUrl = "";

            foreach (var (name, url) in assets)
            {
                if (string.IsNullOrEmpty(url))
                {
                    continue;
                }

                bool isExe = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                bool isMsi = name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
                if (!isExe && !isMsi)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(fallbackUrl))
                {
                    fallbackName = name;
                    fallbackUrl = url;
                }

                if (isExe)
                {
                    if (string.IsNullOrEmpty(anyExeUrl))
                    {
                        anyExeName = name;
                        anyExeUrl = url;
                    }

                    bool isLite = name.Contains("-lite", StringComparison.OrdinalIgnoreCase);
                    if (isSelfContained != isLite)
                    {
                        return (name, url);
                    }
                }
            }

            return !string.IsNullOrEmpty(anyExeUrl)
                ? (anyExeName, anyExeUrl)
                : (fallbackName, fallbackUrl);
        }

        private static string CurrentExePath
        {
            get
            {
                string? path = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(path) &&
                    path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }

                return Process.GetCurrentProcess().MainModule?.FileName ?? "";
            }
        }
    }
}
