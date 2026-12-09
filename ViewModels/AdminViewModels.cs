using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using dugunsalonu.Models;
using Microsoft.AspNetCore.Http;

namespace dugunsalonu.ViewModels
{
    /// <summary>
    /// _DashboardLayout için ortak veri (ViewData["Dashboard"]).
    /// Layout bu nesne yokken de çalışır (ör. Hesap Ayarları sayfası).
    /// </summary>
    public class AdminLayoutData
    {
        public const string ViewDataKey = "Dashboard";

        public Guid? CurrentEventId { get; set; }
        public string? CurrentEventName { get; set; }
        public DateTime? CurrentEventDate { get; set; }
        public PlanType CurrentPlan { get; set; } = PlanType.Free;
        public int PendingCount { get; set; }

        /// <summary>Aktif menü: Index, Moderation, Album, Settings, Events, Create, Account.</summary>
        public string ActiveSection { get; set; } = "Index";

        public List<AdminEventSummary> Events { get; set; } = new();

        /// <summary>Seçili etkinliğin dev ekran slayt gösterisi adresi (IEventUrlService).</summary>
        public string? SlideshowUrl { get; set; }

        /// <summary>Seçili etkinliğin misafir sayfası adresi (IEventUrlService).</summary>
        public string? GuestUrl { get; set; }

        public bool HasCurrentEvent => CurrentEventId.HasValue;
        public bool IsPaid => HasCurrentEvent && PlanConfig.IsPaid(CurrentPlan);
    }

    /// <summary>Moderasyon sayfası.</summary>
    public class AdminModerationViewModel
    {
        public WeddingEvent Event { get; set; } = null!;
        public List<GuestEntry> Items { get; set; } = new();
        public int ApprovedCount { get; set; }
        public string SlideshowUrl { get; set; } = string.Empty;
    }

    /// <summary>Yönetici albümü (yalnızca onaylı içerikler).</summary>
    public class AdminAlbumViewModel
    {
        public WeddingEvent Event { get; set; } = null!;
        public List<GuestEntry> Items { get; set; } = new();
        public int PhotoCount { get; set; }
        public int MessageCount { get; set; }
        public int PendingCount { get; set; }
        public bool StorageExpired { get; set; }
        public DateTime StorageEndDate { get; set; }
        public string GuestUrl { get; set; } = string.Empty;
        public string SlideshowUrl { get; set; } = string.Empty;
    }

    /// <summary>Etkinlik seçici ve "Etkinliklerim" listesi için özet satır.</summary>
    public class AdminEventSummary
    {
        public Guid Id { get; set; }
        public string CoupleName { get; set; } = string.Empty;
        public DateTime EventDate { get; set; }
        public string EventType { get; set; } = EventTypes.Wedding;
        public PlanType PlanType { get; set; }
        public string ThemeColor { get; set; } = "#D4AF37";
        public int ApprovedCount { get; set; }
        public int PendingCount { get; set; }
        public DateTime UploadDeadline { get; set; }
        public DateTime StorageEndDate { get; set; }

        /// <summary>Durum rozeti metni (Yaklaşıyor / Bugün / Yükleme açık / Tamamlandı / Süresi doldu).</summary>
        public string StatusText { get; set; } = string.Empty;
        /// <summary>Bootstrap renk adı: primary, success, warning, secondary, danger.</summary>
        public string StatusColor { get; set; } = "secondary";
    }

    /// <summary>Panel ana sayfası (seçili etkinlik).</summary>
    public class AdminDashboardViewModel
    {
        public WeddingEvent? Event { get; set; }
        public bool HasEvent => Event != null;

        public int ApprovedCount { get; set; }
        public int PendingCount { get; set; }
        public int TodayCount { get; set; }
        public int GuestCount { get; set; }
        public int PhotoCount { get; set; }
        public int MessageCount { get; set; }

        /// <summary>Plan limitine sayılan toplam yükleme (onaylı + bekleyen).</summary>
        public int TotalUploads { get; set; }
        /// <summary>null = sınırsız.</summary>
        public int? UploadLimit { get; set; }

        public DateTime UploadDeadline { get; set; }
        public DateTime StorageEndDate { get; set; }
        public bool UploadExpired { get; set; }
        public bool StorageExpired { get; set; }
        public int DaysUntilEvent { get; set; }

        public string GuestUrl { get; set; } = string.Empty;
        public string SlideshowUrl { get; set; } = string.Empty;

        public bool IsPaid { get; set; }
        public string PlanName { get; set; } = "Ücretsiz";

        public List<GuestEntry> RecentItems { get; set; } = new();

        /// <summary>Kullanıcının hiç etkinliği yokken: satın alınmış ve ilk etkinliğe uygulanacak plan.</summary>
        public PlanType? PendingPlan { get; set; }

        /// <summary>Durum rozeti (Yaklaşıyor / Bugün / Yükleme açık / ...).</summary>
        public string StatusText { get; set; } = string.Empty;
        public string StatusColor { get; set; } = "secondary";

        /// <summary>Plan kullanım yüzdesi (sınırsız planda 0).</summary>
        public int UsagePercent => UploadLimit is > 0 ? (int)Math.Min(100, Math.Round(TotalUploads * 100.0 / UploadLimit.Value)) : 0;
    }

    /// <summary>Etkinliklerim sayfası.</summary>
    public class AdminEventsViewModel
    {
        public List<AdminEventSummary> Events { get; set; } = new();
        public Guid? CurrentEventId { get; set; }
        /// <summary>Henüz bir etkinliğe bağlanmamış satın alınmış plan (ilk oluşturulan etkinliğe uygulanır).</summary>
        public PlanType? PendingPlan { get; set; }
    }

    /// <summary>Etkinlik oluşturma/düzenleme formlarının ortak alanları. EF varlığı doğrudan bağlanmaz (overposting koruması).</summary>
    public abstract class EventFormViewModelBase
    {
        [Required(ErrorMessage = "Çift / etkinlik adı zorunludur.")]
        [StringLength(100, MinimumLength = 2, ErrorMessage = "Ad 2 ile 100 karakter arasında olmalıdır.")]
        [Display(Name = "Çift isimleri / etkinlik adı")]
        public string CoupleName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Etkinlik tarihi zorunludur.")]
        [DataType(DataType.Date)]
        [Display(Name = "Etkinlik tarihi")]
        public DateTime? EventDate { get; set; }

        [Display(Name = "Etkinlik türü")]
        public string EventType { get; set; } = EventTypes.Wedding;

        [Required(ErrorMessage = "Tema rengi seçin.")]
        [RegularExpression("^#[0-9A-Fa-f]{6}$", ErrorMessage = "Tema rengi #RRGGBB biçiminde olmalıdır.")]
        [Display(Name = "Tema rengi")]
        public string ThemeColor { get; set; } = "#764BA2";

        [StringLength(150, ErrorMessage = "Salon adı en fazla 150 karakter olabilir.")]
        [Display(Name = "Salon / mekân adı")]
        public string? SalonName { get; set; }

        [StringLength(500, ErrorMessage = "Karşılama mesajı en fazla 500 karakter olabilir.")]
        [Display(Name = "Karşılama mesajı")]
        public string? WelcomeMessage { get; set; }

        [Display(Name = "Salon / firma logosu")]
        public IFormFile? LogoFile { get; set; }
    }

    public class CreateEventViewModel : EventFormViewModelBase
    {
        /// <summary>Gösterim: satın alınmış ve bu etkinliğe uygulanacak plan.</summary>
        public PlanType? PendingPlan { get; set; }
    }

    public class EditEventViewModel : EventFormViewModelBase
    {
        [Display(Name = "Yüklemeler onaydan sonra yayınlansın")]
        public bool RequireModeration { get; set; } = true;

        [Display(Name = "Misafirler yazılı mesaj bırakabilsin")]
        public bool AllowMessages { get; set; } = true;

        [Display(Name = "Mevcut logoyu kaldır")]
        public bool RemoveLogo { get; set; }

        // ---- Yalnızca gösterim (formdan okunmaz; POST'ta sunucu tekrar doldurur) ----
        public Guid Id { get; set; }
        public string Slug { get; set; } = string.Empty;
        public string? ExistingLogoUrl { get; set; }
        public PlanType PlanType { get; set; }
        public bool CanUseBranding { get; set; }
        public bool CanChangeDate { get; set; } = true;
        public string? DateLockReason { get; set; }
        public int TotalUploads { get; set; }
        public int PendingCount { get; set; }
        public string GuestUrl { get; set; } = string.Empty;
    }

    /// <summary>Tema rengi yardımcıları (okunabilirlik / kontrast).</summary>
    public static class ThemeColorHelper
    {
        public const string BrandPurple = "#764BA2";

        public static bool IsValidHex(string? hex) =>
            hex != null && System.Text.RegularExpressions.Regex.IsMatch(hex, "^#[0-9A-Fa-f]{6}$");

        /// <summary>WCAG göreli parlaklık (0 = siyah, 1 = beyaz).</summary>
        public static double RelativeLuminance(string hex)
        {
            if (!IsValidHex(hex)) return 0;
            double Channel(int start)
            {
                var c = Convert.ToInt32(hex.Substring(start, 2), 16) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
        }

        /// <summary>Beyaz zemin üzerindeki kontrast oranı.</summary>
        public static double ContrastOnWhite(string hex) => 1.05 / (RelativeLuminance(hex) + 0.05);

        /// <summary>Beyaz üzerinde okunabilir mi? (büyük yazı için WCAG 3:1)</summary>
        public static bool IsReadableOnWhite(string? hex) => IsValidHex(hex) && ContrastOnWhite(hex!) >= 3.0;

        /// <summary>
        /// Beyaz zeminde yazı/başlık için kullanılacak renk. Tema rengi yeterince koyuysa aynen kullanılır;
        /// açıksa aynı tonun koyulaştırılmış hali (ör. altın → bronz), griye yakın/beyaz ise marka moru.
        /// </summary>
        public static string ReadableOnWhite(string? hex)
        {
            if (!IsValidHex(hex)) return BrandPurple;
            if (IsReadableOnWhite(hex)) return hex!.ToUpperInvariant();

            int r = Convert.ToInt32(hex!.Substring(1, 2), 16);
            int g = Convert.ToInt32(hex.Substring(3, 2), 16);
            int b = Convert.ToInt32(hex.Substring(5, 2), 16);

            // Doygunluğu düşük (beyaz/gri) renkler koyulaştırılınca griye döner: marka rengi daha şık.
            if (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < 40) return BrandPurple;

            for (int i = 0; i < 20; i++)
            {
                r = (int)(r * 0.9); g = (int)(g * 0.9); b = (int)(b * 0.9);
                var candidate = $"#{r:X2}{g:X2}{b:X2}";
                if (IsReadableOnWhite(candidate)) return candidate;
            }
            return BrandPurple;
        }
    }
}
