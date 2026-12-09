using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace dugunsalonu.Models
{
    /// <summary>
    /// Her ödeme denemesinin kaydı. Plan yükseltmesi yalnızca "Succeeded" durumundaki
    /// kayıtlara dayanır ve yalnızca ödemesi yapılan etkinliğe uygulanır.
    /// </summary>
    public class PaymentRecord
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        [StringLength(450)]
        public string UserId { get; set; } = string.Empty;

        /// <summary>Plan yükseltmesinin uygulandığı etkinlik (etkinlik henüz yoksa null; ilk oluşturulan etkinliğe bağlanır).</summary>
        public Guid? EventId { get; set; }

        public PlanType Plan { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Amount { get; set; }

        [StringLength(3)]
        public string Currency { get; set; } = "TRY";

        /// <summary>Simulation, Iyzico, Stripe, PayTR ...</summary>
        [StringLength(30)]
        public string Provider { get; set; } = "Simulation";

        /// <summary>Sağlayıcının işlem numarası.</summary>
        [StringLength(100)]
        public string? ProviderReference { get; set; }

        public PaymentStatus Status { get; set; } = PaymentStatus.Pending;

        /// <summary>Kartın son 4 hanesi (gösterim için). Kart numarası ve CVC asla saklanmaz.</summary>
        [StringLength(4)]
        public string? CardLast4 { get; set; }

        public DateTime CreatedAt { get; set; } = dugunsalonu.Services.AppTime.Now;

        /// <summary>Etkinliği olmayan kullanıcının satın aldığı plan bir etkinliğe bağlandığında doldurulur.</summary>
        public DateTime? AppliedAt { get; set; }
    }

    public enum PaymentStatus
    {
        Pending,
        Succeeded,
        Failed,
        Refunded
    }
}
