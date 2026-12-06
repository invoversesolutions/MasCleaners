namespace MasCleaners.Configuration
{
    public class PaystackSettings
    {
        public string SecretKey { get; set; } = string.Empty;

        public string PublicKey { get; set; } = string.Empty;

        public string WebhookSecret { get; set; } = string.Empty;

        public string BaseUrl { get; set; } =
            "https://api.paystack.co";

        public string Currency { get; set; } = "ZAR";
    }
}
