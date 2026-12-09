using System;
using System.ComponentModel.DataAnnotations;

namespace dugunsalonu.Models
{
    public class WeddingEvent
    {
        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        [StringLength(100)]
        [Display(Name = "Çift İsimleri")]
        public string CoupleName { get; set; } = string.Empty; // Örn: Ahmet & Ayşe

        [Required]
        [Display(Name = "Etkinlik Tarihi")]
        public DateTime EventDate { get; set; }

        public int? SalonId { get; set; }

        [Required]
        [StringLength(120)]
        public string Slug { get; set; } = string.Empty;

        [StringLength(9)]
        public string ThemeColor { get; set; } = "#D4AF37";

        /// <summary>Etkinlik türü: Wedding, Engagement, Henna, Birthday, Corporate, Other</summary>
        [StringLength(30)]
        public string EventType { get; set; } = EventTypes.Wedding;

        // B2B White Label Özellikleri
        [StringLength(300)]
        [Display(Name = "Salon/Firma Logosu")]
        public string? LogoUrl { get; set; } // Salon logosu URL'i

        [StringLength(150)]
        [Display(Name = "Salon Adı")]
        public string? SalonName { get; set; } // Örn: Grand Hotel Balo Salonu

        /// <summary>Misafir sayfalarında gösterilen karşılama mesajı.</summary>
        [StringLength(500)]
        [Display(Name = "Karşılama Mesajı")]
        public string? WelcomeMessage { get; set; }

        /// <summary>true: misafir yüklemeleri onaydan sonra yayınlanır. false: otomatik onay.</summary>
        [Display(Name = "Yüklemeler onaydan sonra yayınlansın")]
        public bool RequireModeration { get; set; } = true;

        /// <summary>Misafirlerin fotoğrafsız yazılı mesaj bırakmasına izin verilir mi?</summary>
        [Display(Name = "Misafirler yazılı mesaj bırakabilsin")]
        public bool AllowMessages { get; set; } = true;

        [StringLength(450)]
        public string? UserId { get; set; }

        public PlanType PlanType { get; set; } = PlanType.Free;

        public DateTime CreatedAt { get; set; } = dugunsalonu.Services.AppTime.Now;
    }

    public enum PlanType
    {
        Free,
        Plus,
        Pro,
        SalonBusiness // Yeni B2B Planı
    }

    /// <summary>Etkinlik türleri ve Türkçe görünen adları.</summary>
    public static class EventTypes
    {
        public const string Wedding = "Wedding";
        public const string Engagement = "Engagement";
        public const string Henna = "Henna";
        public const string Birthday = "Birthday";
        public const string Corporate = "Corporate";
        public const string Other = "Other";

        public static readonly string[] All = { Wedding, Engagement, Henna, Birthday, Corporate, Other };

        public static bool IsValid(string? type) => type != null && Array.IndexOf(All, type) >= 0;

        public static string DisplayName(string? type) => type switch
        {
            Wedding => "Düğün",
            Engagement => "Nişan / Söz",
            Henna => "Kına Gecesi",
            Birthday => "Doğum Günü",
            Corporate => "Kurumsal Etkinlik",
            _ => "Etkinlik"
        };
    }
}
