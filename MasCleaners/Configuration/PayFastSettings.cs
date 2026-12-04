namespace MasCleaners.Configuration
{
    public class PayFastSettings
    {
        public string MerchantId { get; set; } = string.Empty;

        public string MerchantKey { get; set; } = string.Empty;

        public string Passphrase { get; set; } = string.Empty;

        public bool SandboxMode { get; set; } = true;

        public string ProcessUrl { get; set; } =
            "https://sandbox.payfast.co.za/eng/process";

        public string ValidateUrl { get; set; } =
            "https://sandbox.payfast.co.za/eng/query/validate";
    }
}
