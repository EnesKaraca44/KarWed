using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace dugunsalonu.Models
{
    public class GuestEntry
    {
        public const int MaxGuestNameLength = 60;
        public const int MaxMessageLength = 1000;

        [Key]
        public Guid Id { get; set; } = Guid.NewGuid();

        [Required]
        public Guid EventId { get; set; }

        [ForeignKey("EventId")]
        public WeddingEvent? WeddingEvent { get; set; }

        [StringLength(MaxGuestNameLength)]
        [Display(Name = "Misafir Adı")]
        public string? GuestName { get; set; }

        [StringLength(MaxMessageLength)]
        [Display(Name = "Mesaj/Anı")]
        public string? Message { get; set; }

        [StringLength(300)]
        public string? PhotoPath { get; set; } // Yüklenen fotoğrafın yolu

        /// <summary>Galeri/albüm için küçük önizleme (yoksa PhotoPath kullanılır).</summary>
        [StringLength(300)]
        public string? ThumbnailPath { get; set; }

        public DateTime UploadedAt { get; set; } = dugunsalonu.Services.AppTime.Now;

        public bool IsApproved { get; set; } = false; // Moderasyon için varsayılan false

        [StringLength(64)]
        public string? GuestSessionId { get; set; } // Hangi tarayıcıdan yüklendiğini takip etmek için

        /// <summary>Görüntülemede kullanılacak küçük görsel yolu.</summary>
        [NotMapped]
        public string? DisplayThumb => ThumbnailPath ?? PhotoPath;
    }
}
