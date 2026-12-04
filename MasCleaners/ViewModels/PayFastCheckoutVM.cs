
namespace MasCleaners.ViewModels
{
    public class PayFastCheckoutVM
    {
        public string ProcessUrl { get; set; } = string.Empty;

        public Dictionary<string, string> Fields { get; set; }
            = new();
    }
}
