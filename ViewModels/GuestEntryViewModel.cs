using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using dugunsalonu.Models;
using Microsoft.AspNetCore.Http;

namespace dugunsalonu.ViewModels
{
    /// <summary>
    /// Misafir yükleme formu (klasik form POST'u ve JSON uç noktaları ortak kullanır).
    /// EF varlığı yerine bu model bağlanır; böylece IsApproved, EventId gibi alanlar dışarıdan set edilemez.
    /// </summary>
    public class GuestEntryViewModel
    {
        [Required(ErrorMessage = "Lütfen adınızı yazın.")]
        [StringLength(GuestEntry.MaxGuestNameLength, ErrorMessage = "Adınız en fazla {1} karakter olabilir.")]
        [Display(Name = "Adınız")]
        public string? GuestName { get; set; }

        [StringLength(GuestEntry.MaxMessageLength, ErrorMessage = "Mesajınız en fazla {1} karakter olabilir.")]
        [Display(Name = "Mesajınız")]
        public string? Message { get; set; }

        /// <summary>Klasik (JavaScript'siz) form için çoklu fotoğraf.</summary>
        [Display(Name = "Fotoğraflar")]
        public List<IFormFile>? Photos { get; set; }

        /// <summary>JSON uç noktası (fotoğraf başına bir istek) için tek dosya.</summary>
        public IFormFile? Photo { get; set; }

        /// <summary>Tarayıcıya özel misafir kimliği (site.js → getGuestSessionId). Biçimi sunucuda doğrulanır.</summary>
        [StringLength(64)]
        public string? GuestSessionId { get; set; }
    }
}
