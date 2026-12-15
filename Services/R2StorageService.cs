using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;

namespace NiceTryBot.Services
{
    public class R2StorageService
    {
        private readonly IAmazonS3 _s3Client;
        private readonly string _bucketName;
        private readonly string _publicBaseUrl;

        public R2StorageService()
        {
            var accessKey = Environment.GetEnvironmentVariable("R2_ACCESS_KEY_ID");
            var secretKey = Environment.GetEnvironmentVariable("R2_SECRET_ACCESS_KEY");
            var endpoint  = Environment.GetEnvironmentVariable("R2_ENDPOINT");
            _bucketName   = Environment.GetEnvironmentVariable("R2_BUCKET_NAME") ?? "updtes";
            _publicBaseUrl = Environment.GetEnvironmentVariable("R2_PUBLIC_URL") ?? "";

            if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(endpoint))
            {
                Console.WriteLine("[R2] WARNING: R2 credentials not configured.");
                _s3Client = null!;
                return;
            }

            var config = new AmazonS3Config
            {
                ServiceURL = endpoint,
                ForcePathStyle = true
            };

            _s3Client = new AmazonS3Client(accessKey, secretKey, config);
            Console.WriteLine($"[R2] Initialized with bucket: {_bucketName}");
        }

        public bool IsConfigured() => _s3Client != null;

        // Scans R2 bucket for senza-X.Y.Z.exe files and returns the highest version
        public async Task<(string version, string publicUrl, long size)?> GetLatestVersionAsync()
        {
            if (_s3Client == null) return null;

            try
            {
                var request = new ListObjectsV2Request
                {
                    BucketName = _bucketName,
                    Prefix = "senza-"
                };

                var response = await _s3Client.ListObjectsV2Async(request);
                if (response.S3Objects == null || response.S3Objects.Count == 0) return null;

                (string version, string key, long size) best = ("", "", 0);
                int[] bestParts = { 0, 0, 0 };

                foreach (var obj in response.S3Objects)
                {
                    var match = System.Text.RegularExpressions.Regex.Match(obj.Key, @"senza-(\d+\.\d+\.\d+)\.exe");
                    if (!match.Success) continue;

                    var ver = match.Groups[1].Value;
                    var parts = ver.Split('.').Select(int.Parse).ToArray();
                    if (parts.Length != 3) continue;

                    if (parts[0] > bestParts[0] ||
                       (parts[0] == bestParts[0] && parts[1] > bestParts[1]) ||
                       (parts[0] == bestParts[0] && parts[1] == bestParts[1] && parts[2] > bestParts[2]))
                    {
                        bestParts = parts;
                        best = (ver, obj.Key, obj.Size);
                    }
                }

                if (string.IsNullOrEmpty(best.version)) return null;

                var publicUrl = $"{_publicBaseUrl.TrimEnd('/')}/{best.key}";
                Console.WriteLine($"[R2] Latest version: {best.version} -> {publicUrl}");
                return (best.version, publicUrl, best.size);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[R2] GetLatestVersion failed: {ex.Message}");
                return null;
            }
        }

        public async Task<bool> DeleteExeAsync(string version)
        {
            if (_s3Client == null) return false;

            var key = $"senza-{version}.exe";
            try
            {
                await _s3Client.DeleteObjectAsync(_bucketName, key);
                Console.WriteLine($"[R2] Deleted {key}");
                return true;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[R2] Delete failed: {ex.Message}");
                return false;
            }
        }
    }
}
