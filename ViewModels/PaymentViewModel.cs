using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using dugunsalonu.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace dugunsalonu.ViewModels
{
    /// <summary>
    /// Ödeme (checkout) formu. Kart numarası ve CVC yalnızca doğrulama için okunur:
    /// hiçbir zaman loglanmaz, saklanmaz ve hata durumunda sayfaya geri yazılmaz.
    /// </summary>
    public class PaymentViewModel
    {
        [Required]
        public string Plan { get; set; } = string.Empty;

        /// <summary>Planın uygulanacağı etkinlik. Kullanıcının etkinliği yoksa boş kalır.</summary>
        public Guid? EventId { get; set; }

        [Required(ErrorMessage = "Kart üzerindeki isim gereklidir.")]
        [StringLength(60, MinimumLength = 3, ErrorMessage = "Lütfen kart üzerindeki adı girin.")]
        [Display(Name = "Kart Üzerindeki İsim")]
        public string CardHolderName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Kart numarası gereklidir.")]
        [StringLength(23, MinimumLength = 15, ErrorMessage = "Geçerli bir kart numarası girin.")]
        [Display(Name = "Kart Numarası")]
        public string CardNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "Son kullanma tarihi gereklidir.")]
        [RegularExpression(@"^(0[1-9]|1[0-2])\/([0-9]{2})$", ErrorMessage = "Tarihi AA/YY biçiminde girin.")]
        [Display(Name = "Son Kullanma Tarihi")]
        public string ExpiryDate { get; set; } = string.Empty;

        [Required(ErrorMessage = "CVC kodu gereklidir.")]
        [RegularExpression(@"^[0-9]{3,4}$", ErrorMessage = "CVC 3 veya 4 haneli olmalıdır.")]
        [Display(Name = "CVC")]
        public string Cvc { get; set; } = string.Empty;

        [Range(typeof(bool), "true", "true", ErrorMessage = "Devam etmek için sözleşmeleri onaylamalısınız.")]
        public bool AcceptTerms { get; set; }

        // ------------------------------------------------------------------
        // Yalnızca görüntüleme için (formdan bağlanmaz)
        // ------------------------------------------------------------------

        /// <summary>Kullanıcının etkinlikleri (plan seçimi için).</summary>
        [BindNever]
        public List<CheckoutEventOption> Events { get; set; } = new();

        /// <summary>Payments:SimulationEnabled — true ise demo ödeme formu gösterilir.</summary>
        [BindNever]
        public bool SimulationEnabled { get; set; }

        [BindNever]
        public string SupportEmail { get; set; } = string.Empty;

        /// <summary>Henüz bir etkinliğe bağlanmamış başarılı ödeme (varsa) planı.</summary>
        [BindNever]
        public PlanType? PendingPlan { get; set; }

        public bool HasEvents => Events.Count > 0;

        public PlanType PlanType => Enum.TryParse<PlanType>(Plan, true, out var p) ? p : PlanType.Free;

        public string PlanDisplayName => PlanConfig.DisplayName(Plan);
        public string GetPrice() => PlanConfig.GetPrice(Plan);
        public string GetUploadLimit() => PlanConfig.GetUploadLimit(Plan);
        public string GetStorageDays() => PlanConfig.GetStorageDays(Plan);
        public string GetUploadDays() => PlanConfig.GetUploadDays(Plan);
    }

    /// <summary>Checkout sayfasındaki etkinlik seçeneği.</summary>
    public class CheckoutEventOption
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTime EventDate { get; set; }
        public PlanType CurrentPlan { get; set; }

        /// <summary>Etkinlik zaten bu plana veya daha üst bir plana sahipse seçilemez (düşürme yok).</summary>
        public bool CanUpgrade { get; set; }
    }

    /// <summary>Ödeme sonucu sayfası.</summary>
    public class PaymentSuccessViewModel
    {
        public Guid PaymentId { get; set; }
        public PlanType Plan { get; set; }
        public decimal Amount { get; set; }
        public string? CardLast4 { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool IsSimulation { get; set; }

        /// <summary>Planın uygulandığı etkinlik (null: ilk oluşturulacak etkinliğe uygulanacak).</summary>
        public Guid? EventId { get; set; }
        public string? EventName { get; set; }

        public string PlanName => Plan.ToString();
        public string PlanDisplayName => PlanConfig.DisplayName(Plan);
    }

    /// <summary>Plan sıralaması: yükseltme/düşürme kontrolü için.</summary>
    public static class PlanRank
    {
        public static int Of(PlanType plan) => plan switch
        {
            PlanType.SalonBusiness => 2,
            PlanType.Pro => 1,
            _ => 0 // Free, Plus
        };
    }
}
