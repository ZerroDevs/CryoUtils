using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace CryoUtils.Services
{
    public sealed class UpdateBackupInfo
    {
        public string Version { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    /// <summary>
    /// Creates and integrity-verifies rollback backups of CryoUtils before updates are applied.
    /// </summary>
    public static class UpdateBackupService
    {
        public static string ManifestPath(string? folder = null) =>
            Path.Combine(folder ?? UpdaterService.BackupFolder, "backup.json");

        public static UpdateBackupInfo CreateVerifiedBackup(
            string sourceExePath,
            string version,
            string? backupFolder = null)
        {
            if (string.IsNullOrWhiteSpace(sourceExePath) || !File.Exists(sourceExePath))
            {
                throw new InvalidOperationException("Current executable was not found.");
            }

            string folder = backupFolder ?? UpdaterService.BackupFolder;
            Directory.CreateDirectory(folder);

            string destExe = Path.Combine(folder, "CryoUtils.previous.exe");
            File.Copy(sourceExePath, destExe, overwrite: true);

            string sha256 = ComputeSha256Hex(destExe);
            long size = new FileInfo(destExe).Length;
            var info = new UpdateBackupInfo
            {
                Version = version,
                Sha256 = sha256,
                SizeBytes = size,
                CreatedUtc = DateTime.UtcNow
            };

            File.WriteAllText(Path.Combine(folder, "version.txt"), version);
            File.WriteAllText(ManifestPath(folder), JsonSerializer.Serialize(info));
            return info;
        }

        public static UpdateBackupInfo? GetCurrent(string? backupFolder = null)
        {
            string folder = backupFolder ?? UpdaterService.BackupFolder;
            string manifest = ManifestPath(folder);
            if (!File.Exists(manifest))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<UpdateBackupInfo>(File.ReadAllText(manifest));
            }
            catch
            {
                return null;
            }
        }

        public static bool VerifyBackup(string? backupFolder = null)
        {
            string folder = backupFolder ?? UpdaterService.BackupFolder;
            string exePath = Path.Combine(folder, "CryoUtils.previous.exe");
            if (!File.Exists(exePath))
            {
                return false;
            }

            var info = GetCurrent(folder);
            if (info == null || string.IsNullOrWhiteSpace(info.Sha256))
            {
                return true; // Legacy backup without manifest
            }

            try
            {
                var fi = new FileInfo(exePath);
                if (info.SizeBytes > 0 && fi.Length != info.SizeBytes)
                {
                    return false;
                }

                string actual = ComputeSha256Hex(exePath);
                byte[] expectedBytes = Convert.FromHexString(info.Sha256);
                byte[] actualBytes = Convert.FromHexString(actual);
                return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
            }
            catch
            {
                return false;
            }
        }

        private static string ComputeSha256Hex(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            byte[] hash = SHA256.HashData(stream);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
    }
}
