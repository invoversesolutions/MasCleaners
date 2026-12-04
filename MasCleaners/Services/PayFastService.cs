
using MasCleaners.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace MasCleaners.Services
{
    public class PayFastService
    {
        private readonly PayFastSettings _settings;
        private readonly HttpClient _httpClient;

        private static readonly string[] PayFastHosts =
        {
            "www.payfast.co.za",
            "sandbox.payfast.co.za",
            "w1w.payfast.co.za",
            "w2w.payfast.co.za"
        };

        public PayFastService(
            IOptions<PayFastSettings> settings,
            HttpClient httpClient)
        {
            _settings = settings.Value;
            _httpClient = httpClient;
        }

        public string ProcessUrl => _settings.ProcessUrl;

        public string MerchantId => _settings.MerchantId;

        // Build the checkout fields in PayFast's documented order.
        public Dictionary<string, string> CreateCheckoutFields(
            string firstName,
            string lastName,
            string email,
            string paymentReference,
            decimal amount,
            string itemName,
            string returnUrl,
            string cancelUrl,
            string notifyUrl)
        {
            var fields = new Dictionary<string, string>
            {
                ["merchant_id"] = _settings.MerchantId,
                ["merchant_key"] = _settings.MerchantKey,
                ["return_url"] = returnUrl,
                ["cancel_url"] = cancelUrl,
                ["notify_url"] = notifyUrl,
                ["name_first"] = firstName,
                ["name_last"] = lastName,
                ["email_address"] = email,
                ["m_payment_id"] = paymentReference,
                ["amount"] = amount.ToString("0.00", CultureInfo.InvariantCulture),
                ["item_name"] = itemName
            };

            fields["signature"] = GenerateSignature(fields);

            return fields;
        }

        private string GenerateSignature(
            IEnumerable<KeyValuePair<string, string>> fields)
        {
            var parameters = fields
                .Where(x => !string.IsNullOrWhiteSpace(x.Value))
                .Select(x =>
                    $"{x.Key}={WebUtility.UrlEncode(x.Value.Trim())}");

            var parameterString = string.Join("&", parameters);

            if (!string.IsNullOrWhiteSpace(_settings.Passphrase))
            {
                parameterString +=
                    "&passphrase=" +
                    WebUtility.UrlEncode(_settings.Passphrase.Trim());
            }

            var hash = MD5.HashData(
                Encoding.UTF8.GetBytes(parameterString));

            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        // Verify the signature sent by PayFast.
        public bool VerifyNotificationSignature(IFormCollection form)
        {
            if (!form.TryGetValue("signature", out var suppliedSignature))
                return false;

            var fields = new List<KeyValuePair<string, string>>();

            foreach (var key in form.Keys)
            {
                if (key.Equals("signature",
                    StringComparison.OrdinalIgnoreCase))
                    break;

                fields.Add(new KeyValuePair<string, string>(
                    key,
                    form[key].ToString()));
            }

            var expectedSignature = GenerateSignature(fields);

            return SecureCompare(
                expectedSignature,
                suppliedSignature.ToString());
        }

        private static bool SecureCompare(string expected, string actual)
        {
            try
            {
                var expectedBytes = Convert.FromHexString(expected);
                var actualBytes = Convert.FromHexString(actual);

                return expectedBytes.Length == actualBytes.Length &&
                       CryptographicOperations.FixedTimeEquals(
                           expectedBytes, actualBytes);
            }
            catch
            {
                return false;
            }
        }

        // Check that the request originated from a PayFast IP.
        public async Task<bool> IsValidPayFastIpAsync(IPAddress? remoteIp)
        {
            if (remoteIp == null)
                return false;

            if (remoteIp.IsIPv4MappedToIPv6)
                remoteIp = remoteIp.MapToIPv4();

            var validAddresses = new HashSet<IPAddress>();

            foreach (var host in PayFastHosts)
            {
                try
                {
                    var addresses = await Dns.GetHostAddressesAsync(host);

                    foreach (var address in addresses)
                    {
                        validAddresses.Add(
                            address.IsIPv4MappedToIPv6
                                ? address.MapToIPv4()
                                : address);
                    }
                }
                catch (SocketException)
                {
                    // A temporary DNS failure should not validate the request.
                }
            }

            return validAddresses.Contains(remoteIp);
        }

        // Send the original notification data to PayFast for validation.
        public async Task<bool> ValidateNotificationAsync(IFormCollection form)
        {
            var fields = new Dictionary<string, string>();

            foreach (var key in form.Keys)
            {
                fields[key] = form[key].ToString();
            }

            using var content = new FormUrlEncodedContent(fields);

            using var response = await _httpClient.PostAsync(
                _settings.ValidateUrl,
                content);

            if (!response.IsSuccessStatusCode)
                return false;

            var result = (await response.Content.ReadAsStringAsync()).Trim();

            return result.Equals(
                "VALID",
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
