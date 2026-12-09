using System;
using System.ComponentModel.DataAnnotations;
using dugunsalonu.Models;

namespace dugunsalonu.ViewModels
{
    /// <summary>Onboarding son adımı: etkinlik bilgileri.</summary>
    public class OnboardingViewModel
    {
        public const string DefaultThemeColor = "#D4AF37";

        [Required(ErrorMessage = "Etkinlik türü seçilmedi.")]
        public string EventType { get; set; } = EventTypes.Wedding;

        [Required(ErrorMessage = "Bu alan zorunludur.")]
        [StringLength(100, MinimumLength = 2, ErrorMessage = "En az 2, en fazla 100 karakter girin.")]
        public string CoupleName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Etkinlik tarihini seçin.")]
        [DataType(DataType.Date)]
        public DateTime? EventDate { get; set; }

        [Required(ErrorMessage = "Bir tema rengi seçin.")]
        [RegularExpression("^#[0-9A-Fa-f]{6}$", ErrorMessage = "Geçerli bir renk seçin (örn. #D4AF37).")]
        public string ThemeColor { get; set; } = DefaultThemeColor;

        // ------------------------------------------------------------------
        // Etkinlik türüne göre form metinleri
        // ------------------------------------------------------------------

        public bool IsCouple => EventType is EventTypes.Wedding or EventTypes.Engagement or EventTypes.Henna;

        public string NameLabel => EventType switch
        {
            EventTypes.Wedding or EventTypes.Engagement or EventTypes.Henna => "Çift isimleri",
            EventTypes.Birthday => "Etkinlik adı",
            EventTypes.Corporate => "Etkinlik adı",
            _ => "Etkinlik adı"
        };

        public string NamePlaceholder => EventType switch
        {
            EventTypes.Wedding => "Örn: Ayşe & Mehmet",
            EventTypes.Engagement => "Örn: Zeynep & Can",
            EventTypes.Henna => "Örn: Elif & Burak",
            EventTypes.Birthday => "Örn: Deniz'in 30. Yaş Günü",
            EventTypes.Corporate => "Örn: 2026 Yıl Sonu Buluşması",
            _ => "Örn: Mezuniyet Partisi"
        };

        public string NameHint => IsCouple
            ? "Misafirleriniz albümde ve QR kartta bu ismi görecek."
            : "Misafirler albümde ve QR kartta bu başlığı görecek.";

        public string Icon => EventIcon(EventType);

        public string TypeDisplayName => EventTypes.DisplayName(EventType);

        public static string EventIcon(string? type) => type switch
        {
            EventTypes.Wedding => "bi-heart-fill",
            EventTypes.Engagement => "bi-gem",
            EventTypes.Henna => "bi-flower1",
            EventTypes.Birthday => "bi-gift-fill",
            EventTypes.Corporate => "bi-building",
            _ => "bi-stars"
        };

        public static string EventDescription(string? type) => type switch
        {
            EventTypes.Wedding => "Düğün ve düğün sonrası",
            EventTypes.Engagement => "Nişan, söz, isteme",
            EventTypes.Henna => "Kına gecesi",
            EventTypes.Birthday => "Yaş günü, parti",
            EventTypes.Corporate => "Lansman, toplantı, fuar",
            _ => "Mezuniyet, baby shower, diğer",
        };

        /// <summary>Seçilebilir tema renkleri (QR kartta beyaz zemin üzerinde okunaklı).</summary>
        public static readonly (string Hex, string Name)[] ThemeSwatches =
        {
            ("#D4AF37", "Altın"),
            ("#764BA2", "Mor"),
            ("#B5475E", "Gül kurusu"),
            ("#1F6F5C", "Zümrüt"),
            ("#2F4B7C", "Lacivert"),
            ("#8C5A3C", "Bakır"),
        };
    }

    /// <summary>Onboarding karşılama ekranı.</summary>
    public class OnboardingWelcomeViewModel
    {
        /// <summary>Selamlama adı (yoksa nötr selamlama kullanılır).</summary>
        public string? DisplayName { get; set; }

        public bool HasEvents { get; set; }

        /// <summary>Etkinliğe bağlanmayı bekleyen satın alınmış plan (varsa).</summary>
        public PlanType? PendingPlan { get; set; }

        public bool IsDevelopment { get; set; }
    }
}
