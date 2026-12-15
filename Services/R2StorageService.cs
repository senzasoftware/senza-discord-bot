using System;
using System.IO;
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
            var endpoint = Environment.GetEnvironmentVariable("R2_ENDPOINT");
            _bucketName = Environment.GetEnvironmentVariable("R2_BUCKET_NAME") ?? "senza-exes";
            _publicBaseUrl = Environment.GetEnvironmentVariable("R2_PUBLIC_URL") ?? "";

            if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(endpoint))
            {
                Console.WriteLine("[R2] WARNING: R2 credentials not configured. Exe upload will fail.");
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

        public bool IsConfigured()
        {
            return _s3Client != null;
        }

        public async Task<(string uploadUrl, string publicUrl)> GeneratePresignedUploadUrl(string version, string fileName)
        {
            if (_s3Client == null)
                throw new InvalidOperationException("R2 is not configured");

            var key = $"senza-{version}.exe";

            var request = new GetPreSignedUrlRequest
            {
                BucketName = _bucketName,
                Key = key,
                Verb = HttpVerb.PUT,
                Expires = DateTime.UtcNow.AddMinutes(30),
                ContentType = "application/octet-stream"
            };

            var uploadUrl = await Task.Run(() => _s3Client.GetPreSignedURL(request));
            var publicUrl = $"{_publicBaseUrl.TrimEnd('/')}/{key}";

            Console.WriteLine($"[R2] Generated presigned URL for {key}");
            Console.WriteLine($"[R2] Public URL will be: {publicUrl}");

            return (uploadUrl, publicUrl);
        }

        public async Task<string> UploadExeAsync(string version, byte[] exeBytes)
        {
            if (_s3Client == null)
                throw new InvalidOperationException("R2 is not configured");

            var key = $"senza-{version}.exe";

            Console.WriteLine($"[R2] Uploading {key} ({exeBytes.Length} bytes)...");

            using var stream = new MemoryStream(exeBytes);

            var request = new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = key,
                InputStream = stream,
                ContentType = "application/octet-stream"
            };

            var response = await _s3Client.PutObjectAsync(request);

            if (response.HttpStatusCode != System.Net.HttpStatusCode.OK)
            {
                throw new Exception($"R2 upload failed with status {response.HttpStatusCode}");
            }

            var publicUrl = $"{_publicBaseUrl.TrimEnd('/')}/{key}";
            Console.WriteLine($"[R2] Upload successful: {publicUrl}");

            return publicUrl;
        }

        public async Task<bool> DeleteExeAsync(string version)
        {
            if (_s3Client == null)
                return false;

            var key = $"senza-{version}.exe";

            try
            {
                Console.WriteLine($"[R2] Deleting {key}...");
                await _s3Client.DeleteObjectAsync(_bucketName, key);
                Console.WriteLine($"[R2] Deleted successfully");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[R2] Delete failed: {ex.Message}");
                return false;
            }
        }
    }
}
