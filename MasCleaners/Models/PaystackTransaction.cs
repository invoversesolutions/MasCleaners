using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MasCleaners.Models
{
    public class PaystackTransaction
    {
        public int Id { get; set; }

        [Required]
        public int BookingId { get; set; }

        public Booking Booking { get; set; } = null!;

        [Required]
        [StringLength(100)]
        public string Reference { get; set; } = string.Empty;

        [StringLength(100)]
        public string? AccessCode { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Amount { get; set; }

        [Required]
        [StringLength(3)]
        public string Currency { get; set; } = "ZAR";

        public PaystackTransactionStatus Status { get; set; }
            = PaystackTransactionStatus.Pending;

        // Paystack's transaction ID is stored as text to avoid
        // signed/unsigned integer range differences.
        [StringLength(50)]
        public string? PaystackTransactionId { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        public DateTime? CompletedDate { get; set; }

        [StringLength(1000)]
        public string? FailureReason { get; set; }

        public int? PaymentId { get; set; }

        public Payment? Payment { get; set; }
    }
    public enum PaystackTransactionStatus
    {
        Pending = 1,
        Completed = 2,
        Failed = 3,
        Cancelled = 4
    }
}
