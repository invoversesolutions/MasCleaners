using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MasCleaners.Configuration;
using MasCleaners.ViewModels.Paystack;
using Microsoft.Extensions.Options;

namespace MasCleaners.Services
{
    public class PaystackService
    {
        private readonly HttpClient _httpClient;
        private readonly PaystackSettings _settings;
        private readonly ILogger<PaystackService> _logger;

        private static readonly JsonSerializerOptions JsonOptions =
            new(JsonSerializerDefaults.Web);

        public PaystackService(
            HttpClient httpClient,
            IOptions<PaystackSettings> settings,
            ILogger<PaystackService> logger)
        {
            _httpClient = httpClient;
            _settings = settings.Value;
            _logger = logger;
        }

        public async Task<PaystackInitializeData> InitializeTransactionAsync(
            string email,
            long amountInCents,
            string reference,
            string callbackUrl,
            int bookingId)
        {
            EnsureSecretKey();

            if (amountInCents <= 0)
                throw new ArgumentOutOfRangeException(nameof(amountInCents));

            var requestData = new
            {
                email,
                amount = amountInCents,
                currency = _settings.Currency,
                reference,
                callback_url = callbackUrl,
                metadata = new
                {
                    booking_id = bookingId,
                    application = "MAS Cleaners"
                }
            };

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{_settings.BaseUrl.TrimEnd('/')}/transaction/initialize");

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _settings.SecretKey);

            request.Content = JsonContent.Create(requestData);

            using var response = await _httpClient.SendAsync(request);

            var result = await response.Content
                .ReadFromJsonAsync<PaystackApiResponse<PaystackInitializeData>>(
                    JsonOptions);

            if (!response.IsSuccessStatusCode ||
                result?.Status != true ||
                result.Data == null ||
                string.IsNullOrWhiteSpace(result.Data.AuthorizationUrl))
            {
                var message = result?.Message
                    ?? "Paystack could not initialize the transaction.";

                _logger.LogError(
                    "Paystack initialization failed for {Reference}: {Message}",
                    reference,
                    message);

                throw new InvalidOperationException(message);
            }

            return result.Data;
        }

        public async Task<PaystackVerifyData?> VerifyTransactionAsync(
            string reference)
        {
            EnsureSecretKey();

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{_settings.BaseUrl.TrimEnd('/')}/transaction/verify/{Uri.EscapeDataString(reference)}");

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", _settings.SecretKey);

            using var response = await _httpClient.SendAsync(request);

            var result = await response.Content
                .ReadFromJsonAsync<PaystackApiResponse<PaystackVerifyData>>(
                    JsonOptions);

            if (!response.IsSuccessStatusCode || result?.Status != true)
            {
                _logger.LogWarning(
                    "Paystack verification failed for {Reference}: {Message}",
                    reference,
                    result?.Message);

                return null;
            }

            return result.Data;
        }

        public bool VerifyWebhookSignature(
            byte[] rawBody,
            string? paystackSignature,
            string? legacySignature)
        {
            // Prefer the newer webhook signing secret when its
            // corresponding header is present.
            if (!string.IsNullOrWhiteSpace(paystackSignature))
            {
                if (string.IsNullOrWhiteSpace(_settings.WebhookSecret))
                    return false;

                return VerifyNewWebhookSignature(
                    rawBody,
                    paystackSignature,
                    _settings.WebhookSecret);
            }

            // Backwards compatibility for the older header.
            if (!string.IsNullOrWhiteSpace(legacySignature))
            {
                if (string.IsNullOrWhiteSpace(_settings.SecretKey))
                    return false;

                using var hmac = new HMACSHA512(
                    Encoding.UTF8.GetBytes(_settings.SecretKey));

                var hash = hmac.ComputeHash(rawBody);
                var suppliedHash = Convert.FromHexString(legacySignature);

                return CryptographicOperations.FixedTimeEquals(
                    hash,
                    suppliedHash);
            }

            return false;
        }

        private static bool VerifyNewWebhookSignature(
            byte[] rawBody,
            string header,
            string webhookSecret)
        {
            var values = header.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries);

            string? timestamp = null;
            var signatures = new List<string>();

            foreach (var value in values)
            {
                if (value.StartsWith("t=", StringComparison.Ordinal))
                    timestamp = value[2..];

                if (value.StartsWith("v1=", StringComparison.Ordinal))
                    signatures.Add(value[3..]);
            }

            if (!long.TryParse(timestamp, out var unixTimestamp) ||
                signatures.Count == 0)
                return false;

            var signedAt = DateTimeOffset.FromUnixTimeSeconds(unixTimestamp);
            var difference = (DateTimeOffset.UtcNow - signedAt).Duration();

            // Reject stale or future webhook requests.
            if (difference > TimeSpan.FromMinutes(5))
                return false;

            var prefix = Encoding.UTF8.GetBytes($"{timestamp}.");
            var signedPayload = new byte[prefix.Length + rawBody.Length];

            Buffer.BlockCopy(prefix, 0, signedPayload, 0, prefix.Length);
            Buffer.BlockCopy(
                rawBody, 0, signedPayload, prefix.Length, rawBody.Length);

            using var hmac = new HMACSHA512(
                Encoding.UTF8.GetBytes(webhookSecret));

            var expectedHash = hmac.ComputeHash(signedPayload);

            foreach (var signature in signatures)
            {
                var parts = signature.Split(':', 2);

                if (parts.Length != 2)
                    continue;

                try
                {
                    var suppliedHash = Convert.FromHexString(parts[1]);

                    if (CryptographicOperations.FixedTimeEquals(
                        expectedHash, suppliedHash))
                        return true;
                }
                catch (FormatException)
                {
                    // Ignore malformed signature candidates.
                }
            }

            return false;
        }

        private void EnsureSecretKey()
        {
            if (string.IsNullOrWhiteSpace(_settings.SecretKey))
                throw new InvalidOperationException(
                    "Paystack SecretKey is not configured.");
        }
    }
}