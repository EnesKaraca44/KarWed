using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using dugunsalonu.Models;

namespace dugunsalonu.ViewModels
{
    /// <summary>Misafir albüm sayfası (/event/{slug}).</summary>
    public class GuestAlbumViewModel
    {
        public required WeddingEvent Event { get; init; }
        public bool IsStorageExpired { get; init; }
        public DateTime StorageEndDate { get; init; }
        public bool UploadOpen { get; init; }
        public DateTime UploadDeadline { get; init; }
        public int PhotoCount { get; init; }
        public int MessageCount { get; init; }
        public int PageSize { get; init; }
        public bool HasMore { get; init; }

        /// <summary>İlk sayfa (LiveEventNotifier.ToDto biçiminde; canlı gelenlerle aynı sözleşme).</summary>
        public IReadOnlyList<object> Items { get; init; } = Array.Empty<object>();
    }

    /// <summary>Misafir yükleme sayfası (/event/{slug}/upload).</summary>
    public class GuestUploadPageViewModel
    {
        public required WeddingEvent Event { get; init; }
        public bool UploadPeriodExpired { get; init; }
        public DateTime UploadDeadline { get; init; }
        public bool LimitReached { get; init; }

        /// <summary>Kalan yükleme hakkı; null = sınırsız.</summary>
        public int? Remaining { get; init; }

        public int MaxFileSizeMb { get; init; }
        public int MaxFilesPerBatch { get; init; }

        /// <summary>JavaScript'siz form gönderiminden dönen değerler (hata durumunda form yeniden doldurulur).</summary>
        public string? GuestName { get; init; }
        public string? Message { get; init; }

        public bool CanUpload => !UploadPeriodExpired && !LimitReached;
    }

    /// <summary>Yükleme sonrası teşekkür sayfası (/event/{slug}/success).</summary>
    public class GuestSuccessViewModel
    {
        public required WeddingEvent Event { get; init; }
        public int PhotoCount { get; init; }
        public bool MessageSent { get; init; }
        public int FailedCount { get; init; }
        public bool NeedsApproval { get; init; }
        public bool UploadOpen { get; init; }
    }

    /// <summary>Dev ekran slayt gösterisi (/slideshow/index/{slug}).</summary>
    public class SlideshowViewModel
    {
        public required WeddingEvent Event { get; init; }
        public bool IsStorageExpired { get; init; }
        public bool UploadOpen { get; init; }

        /// <summary>Oynatma sırasına göre (eskiden yeniye) son onaylı içerikler.</summary>
        public IReadOnlyList<object> Items { get; init; } = Array.Empty<object>();

        public string UploadUrl { get; init; } = string.Empty;

        /// <summary>Sunucuda üretilmiş QR SVG'si (kullanıcı verisi içermez).</summary>
        public string QrSvg { get; init; } = string.Empty;

        public int DurationSeconds { get; init; } = 7;
    }

    /// <summary>
    /// Etkinlik tema rengini misafir sayfalarında güvenle kullanmak için yardımcılar.
    /// Geçersiz veya çok açık renkler (beyaz, pastel) okunamaz olduğundan marka moruna döner;
    /// buton yazısı ve beyaz zemin üzerindeki metin için kontrastı yeterli türevler üretilir.
    /// </summary>
    public static class GuestTheme
    {
        public const string BrandColor = "#764BA2";
        private const string DarkText = "#1F1D2B";
        private static readonly Regex HexPattern = new("^#?([0-9A-Fa-f]{6}|[0-9A-Fa-f]{3})$", RegexOptions.Compiled);

        /// <summary>Kullanılabilir tema rengi (#RRGGBB).</summary>
        public static string Primary(string? themeColor)
        {
            var hex = Normalize(themeColor);
            if (hex == null) return BrandColor;
            // Çok açık renkler beyaz zeminde kaybolur → marka rengi
            return Luminance(hex) > 0.7 ? BrandColor : hex;
        }

        /// <summary>Tema rengi zemin üzerindeki yazı rengi (beyaz ya da koyu).</summary>
        public static string OnPrimary(string primary)
        {
            var white = Contrast(primary, "#FFFFFF");
            var dark = Contrast(primary, DarkText);
            return white >= 3.5 || white >= dark ? "#FFFFFF" : DarkText;
        }

        /// <summary>Beyaz zemin üzerinde metin olarak okunabilir (≥ 4.5:1) koyulaştırılmış ton.</summary>
        public static string Ink(string primary)
        {
            var (r, g, b) = ToRgb(primary);
            for (var i = 0; i < 20; i++)
            {
                var hex = ToHex(r, g, b);
                if (Contrast(hex, "#FFFFFF") >= 4.5) return hex;
                r = (int)(r * 0.88); g = (int)(g * 0.88); b = (int)(b * 0.88);
            }
            return DarkText;
        }

        /// <summary>CSS rgba() için "r, g, b".</summary>
        public static string RgbTriplet(string primary)
        {
            var (r, g, b) = ToRgb(primary);
            return string.Create(CultureInfo.InvariantCulture, $"{r}, {g}, {b}");
        }

        private static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var m = HexPattern.Match(value.Trim());
            if (!m.Success) return null;
            var hex = m.Groups[1].Value;
            if (hex.Length == 3) hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            return "#" + hex.ToUpperInvariant();
        }

        private static (int R, int G, int B) ToRgb(string hex)
        {
            var h = hex.TrimStart('#');
            return (Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16));
        }

        private static string ToHex(int r, int g, int b) => $"#{r:X2}{g:X2}{b:X2}";

        private static double Luminance(string hex)
        {
            var (r, g, b) = ToRgb(hex);
            static double Channel(int c)
            {
                var s = c / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
        }

        private static double Contrast(string a, string b)
        {
            var la = Luminance(a);
            var lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }
    }

    /// <summary>Misafir sayfalarında ortak Türkçe tarih biçimleri.</summary>
    public static class GuestFormat
    {
        public static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

        public static string LongDate(DateTime date) => date.ToString("d MMMM yyyy", Tr);
    }
}
