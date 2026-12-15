using System;
using System.IO;
using System.Linq;
using System.Net.Http;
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
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        public R2StorageService()
        {
            var accessKey   = Environment.GetEnvironmentVariable("R2_ACCESS_KEY_ID");
            var secretKey   = Environment.GetEnvironmentVariable("R2_SECRET_ACCESS_KEY");
            var endpoint    = Environment.GetEnvironmentVariable("R2_ENDPOINT");
            _bucketName     = Environment.GetEnvironmentVariable("R2_BUCKET_NAME") ?? "updtes";
            _publicBaseUrl  = Environment.GetEnvironmentVariable("R2_PUBLIC_URL") ?? "";

            if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(endpoint))
            {
                Console.WriteLine("[R2] WARNING: R2 credentials not configured.");
                _s3Client = null!;
                return;
            }

            var config = new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true };
            _s3Client = new AmazonS3Client(accessKey, secretKey, config);
            Console.WriteLine($"[R2] Initialized with bucket: {_bucketName}");
        }

        public bool IsConfigured() => _s3Client != null;

        // Reads version.json from public R2 URL
        // version.json contains: {"version":"1.0.6","file":"senza-1.0.6.exe"}
        public async Task<(string version, string publicUrl, long size)?> GetLatestVersionAsync()
        {
            if (string.IsNullOrWhiteSpace(_publicBaseUrl)) return null;

            try
            {
                var jsonUrl = $"{_publicBaseUrl.TrimEnd('/')}/version.json";
                Console.WriteLine($"[R2] Fetching version from: {jsonUrl}");

                var json = await _http.GetStringAsync(jsonUrl);
                Console.WriteLine($"[R2] version.json: {json}");

                // Parse version and file from JSON
                var verMatch  = System.Text.RegularExpressions.Regex.Match(json, "\"version\"\\s*:\\s*\"([^\"]+)\"");
                var fileMatch = System.Text.RegularExpressions.Regex.Match(json, "\"file\"\\s*:\\s*\"([^\"]+)\"");

                if (!verMatch.Success || !fileMatch.Success) return null;

                var version   = verMatch.Groups[1].Value.Trim();
                var fileName  = fileMatch.Groups[1].Value.Trim();
                var publicUrl = $"{_publicBaseUrl.TrimEnd('/')}/{fileName}";

                Console.WriteLine($"[R2] Latest version: {version} -> {publicUrl}");
                return (version, publicUrl, 0);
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
