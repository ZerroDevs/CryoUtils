using System;
using System.IO;
using System.Text.Json;

namespace CryoUtils.Services
{
    public sealed class UpdateCompletionInfo
    {
        public string FromVersion { get; set; } = string.Empty;
        public string ToVersion { get; set; } = string.Empty;
        public string UpdateId { get; set; } = string.Empty;
        public DateTime CreatedUtc { get; set; }
        public DateTime? AppliedUtc { get; set; }
    }

    /// <summary>
    /// Tracks pending and completed self-updates across restarts so CryoUtils can
    /// confirm "Successfully updated from vX to vY" on first launch after updating.
    /// </summary>
    public static class UpdateCompletionService
    {
        private static string StatePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CryoUtils",
            "Update",
            "completion.json");

        public static string? RecordPending(string fromVersion, string toVersion, string? statePath = null)
        {
            if (string.IsNullOrWhiteSpace(fromVersion) ||
                string.IsNullOrWhiteSpace(toVersion) ||
                string.Equals(fromVersion.TrimStart('v', 'V'), toVersion.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string path = statePath ?? StatePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var info = new UpdateCompletionInfo
            {
                FromVersion = fromVersion.TrimStart('v', 'V'),
                ToVersion = toVersion.TrimStart('v', 'V'),
                UpdateId = Guid.NewGuid().ToString("N"),
                CreatedUtc = DateTime.UtcNow
            };

            File.WriteAllText(path, JsonSerializer.Serialize(info));
            return info.UpdateId;
        }

        public static bool MarkApplied(string updateId, string? statePath = null)
        {
            if (string.IsNullOrWhiteSpace(updateId))
            {
                return false;
            }

            try
            {
                string path = statePath ?? StatePath;
                if (!File.Exists(path))
                {
                    return false;
                }

                var info = JsonSerializer.Deserialize<UpdateCompletionInfo>(File.ReadAllText(path));
                if (info == null || !string.Equals(info.UpdateId, updateId, StringComparison.Ordinal))
                {
                    return false;
                }

                info.AppliedUtc = DateTime.UtcNow;
                File.WriteAllText(path, JsonSerializer.Serialize(info));
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static UpdateCompletionInfo? ReadPending(string currentVersion, string? statePath = null)
        {
            string path = statePath ?? StatePath;
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var info = JsonSerializer.Deserialize<UpdateCompletionInfo>(File.ReadAllText(path));
                string normalizedCurrent = (currentVersion ?? string.Empty).Trim().TrimStart('v', 'V');
                if (info == null ||
                    string.IsNullOrWhiteSpace(info.FromVersion) ||
                    string.IsNullOrWhiteSpace(info.ToVersion) ||
                    string.IsNullOrWhiteSpace(info.UpdateId) ||
                    string.Equals(info.FromVersion, info.ToVersion, StringComparison.OrdinalIgnoreCase) ||
                    info.CreatedUtc == default)
                {
                    Clear(path);
                    return null;
                }

                if (!info.AppliedUtc.HasValue)
                {
                    if (info.CreatedUtc < DateTime.UtcNow.AddDays(-2))
                    {
                        Clear(path);
                    }

                    return null;
                }

                if (!string.Equals(info.ToVersion, normalizedCurrent, StringComparison.OrdinalIgnoreCase) ||
                    info.AppliedUtc.Value < info.CreatedUtc ||
                    info.CreatedUtc < DateTime.UtcNow.AddDays(-2))
                {
                    Clear(path);
                    return null;
                }

                return info;
            }
            catch
            {
                Clear(path);
                return null;
            }
        }

        public static void Clear(string? statePath = null)
        {
            try
            {
                string path = statePath ?? StatePath;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
