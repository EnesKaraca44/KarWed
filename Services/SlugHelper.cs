using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using dugunsalonu.Data;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Services
{
    /// <summary>
    /// Etkinlik linki (slug) üretimi. Linkler herkese açık albümlere gittiği için
    /// yalnızca çift isimlerinden tahmin edilememeli: her slug'ın sonuna rastgele bir ek konur.
    /// </summary>
    public static class SlugHelper
    {
        private const string SuffixAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

        public static string Slugify(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "etkinlik";

            var sb = new StringBuilder();
            foreach (var ch in text.Trim().ToLower(new System.Globalization.CultureInfo("tr-TR")))
            {
                sb.Append(ch switch
                {
                    'ş' => "s", 'ç' => "c", 'ö' => "o", 'ü' => "u", 'ı' => "i", 'ğ' => "g",
                    'â' => "a", 'î' => "i", 'û' => "u",
                    '&' => "-ve-",
                    _ when char.IsWhiteSpace(ch) => "-",
                    _ => ch.ToString()
                });
            }

            var slug = Regex.Replace(sb.ToString(), @"[^a-z0-9\-]", "");
            slug = Regex.Replace(slug, "-{2,}", "-").Trim('-');
            if (slug.Length > 60) slug = slug[..60].Trim('-');
            return string.IsNullOrEmpty(slug) ? "etkinlik" : slug;
        }

        public static string RandomSuffix(int length = 5)
        {
            var chars = new char[length];
            for (int i = 0; i < length; i++)
                chars[i] = SuffixAlphabet[RandomNumberGenerator.GetInt32(SuffixAlphabet.Length)];
            return new string(chars);
        }

        /// <summary>Benzersiz ve tahmin edilmesi zor bir slug üretir (örn. "ahmet-ve-ayse-k7m2p").</summary>
        public static async Task<string> GenerateUniqueAsync(ApplicationDbContext context, string? name)
        {
            var baseSlug = Slugify(name);
            for (int attempt = 0; attempt < 10; attempt++)
            {
                var candidate = $"{baseSlug}-{RandomSuffix()}";
                if (!await context.WeddingEvents.AnyAsync(e => e.Slug == candidate))
                    return candidate;
            }
            return $"{baseSlug}-{Guid.NewGuid():N}"[..Math.Min(baseSlug.Length + 33, 120)];
        }
    }
}
