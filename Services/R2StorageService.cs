using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;

namespace NiceTryBot.Services
{
    public class R2StorageService
    {
        private readonly IAmazonS3? _s3Client;
        private readonly string _bucketName;
        private readonly string _publicBaseUrl;
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

        public R2StorageService()
        {
            var accessKey = Environment.GetEnvironmentVariable("R2_ACCESS_KEY_ID");
            var secretKey = Environment.GetEnvironmentVariable("R2_SECRET_ACCESS_KEY");
            var endpoint = Environment.GetEnvironmentVariable("R2_ENDPOINT");
            _bucketName = Environment.GetEnvironmentVariable("R2_BUCKET_NAME") ?? "updtes";
            _publicBaseUrl = Environment.GetEnvironmentVariable("R2_PUBLIC_URL") ?? "";

            if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(endpoint))
            {
                Console.WriteLine("[R2] WARNING: R2 S3 credentials not configured.");
                _s3Client = null;
                return;
            }

            var config = new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true };
            _s3Client = new AmazonS3Client(accessKey, secretKey, config);
            Console.WriteLine($"[R2] Initialized with bucket: {_bucketName}");
        }

        public bool IsConfigured() => _s3Client != null || !string.IsNullOrWhiteSpace(_publicBaseUrl);
        public bool HasS3WriteAccess() => _s3Client != null;
        public string PublicBaseUrl => _publicBaseUrl;

        public async Task<(string version, string publicUrl, string sha256, long size)?> GetLatestVersionAsync()
        {
            if (string.IsNullOrWhiteSpace(_publicBaseUrl)) return null;

            try
            {
                var jsonUrl = $"{_publicBaseUrl.TrimEnd('/')}/version.json?_t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
                using var req = new HttpRequestMessage(HttpMethod.Get, jsonUrl);
                req.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true, NoStore = true };
                using var res = await _http.SendAsync(req);
                if (!res.IsSuccessStatusCode) return null;

                var json = await res.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                var version = root.TryGetProperty("version", out var vEl) ? (vEl.GetString() ?? "").Trim() : "";
                var fileName = root.TryGetProperty("file", out var fEl) ? (fEl.GetString() ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(fileName)) return null;

                var sha256 = root.TryGetProperty("sha256", out var hEl) ? (hEl.GetString() ?? "").Trim() : "";
                long size = root.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : 0;
                var publicUrl = fileName.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? fileName
                    : $"{_publicBaseUrl.TrimEnd('/')}/{fileName.TrimStart('/')}";

                return (version, publicUrl, sha256, size);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[R2] GetLatestVersion failed: {ex.Message}");
                return null;
            }
        }

        public async Task<(bool ok, string publicUrl, string sha256, string error)> UploadExeAndPublishAsync(
            string version,
            string fileName,
            byte[] exeBytes)
        {
            var sha256 = Convert.ToHexString(SHA256.HashData(exeBytes)).ToLowerInvariant();
            if (_s3Client == null)
                return (false, "", sha256, "Credenciales S3 de R2 no configuradas");

            var cleanFile = string.IsNullOrWhiteSpace(fileName) ? $"senza-{version}.exe" : Path.GetFileName(fileName);
            var key = $"senza-{version}.exe";
            if (!cleanFile.StartsWith("senza-", StringComparison.OrdinalIgnoreCase))
                key = cleanFile;

            try
            {
                using (var exeStream = new MemoryStream(exeBytes))
                {
                    var putExe = new PutObjectRequest
                    {
                        BucketName = _bucketName,
                        Key = key,
                        InputStream = exeStream,
                        ContentType = "application/octet-stream",
                        DisablePayloadSigning = true
                    };
                    putExe.Headers.CacheControl = "public, max-age=31536000";
                    var exeRes = await _s3Client.PutObjectAsync(putExe);
                    if ((int)exeRes.HttpStatusCode >= 300)
                        return (false, "", sha256, $"R2 devolvió HTTP {(int)exeRes.HttpStatusCode} al subir el exe");
                }

                var pubRes = await PublishVersionJsonAsync(version, key, sha256, exeBytes.LongLength);
                if (!pubRes.ok)
                    return (false, "", sha256, pubRes.error);

                var publicUrl = string.IsNullOrWhiteSpace(_publicBaseUrl)
                    ? ""
                    : $"{_publicBaseUrl.TrimEnd('/')}/{key}";

                return (true, publicUrl, sha256, "");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[R2] UploadExeAndPublish failed: {ex.Message}");
                return (false, "", sha256, ex.Message);
            }
        }

        public async Task<(bool ok, string error)> PublishVersionJsonAsync(string version, string fileOrUrl, string sha256, long size)
        {
            if (_s3Client == null)
                return (false, "Credenciales S3 de R2 no configuradas");

            try
            {
                var payload = JsonSerializer.Serialize(new
                {
                    version,
                    file = fileOrUrl,
                    sha256,
                    size,
                    updated_at = DateTime.UtcNow.ToString("O")
                });

                using var jsonStream = new MemoryStream(Encoding.UTF8.GetBytes(payload));
                var putVer = new PutObjectRequest
                {
                    BucketName = _bucketName,
                    Key = "version.json",
                    InputStream = jsonStream,
                    ContentType = "application/json",
                    DisablePayloadSigning = true
                };
                putVer.Headers.CacheControl = "no-cache, no-store, must-revalidate";
                var res = await _s3Client.PutObjectAsync(putVer);
                if ((int)res.HttpStatusCode >= 300)
                    return (false, $"R2 devolvió HTTP {(int)res.HttpStatusCode} al actualizar version.json");

                return (true, "");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[R2] PublishVersionJson failed: {ex.Message}");
                return (false, ex.Message);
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
