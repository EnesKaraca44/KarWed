using System;

namespace dugunsalonu.Services
{
    /// <summary>
    /// Uygulama saati: Türkiye saati (Europe/Istanbul).
    /// Azure App Service sunucuları UTC çalışır; DateTime.Now kullanmak yükleme saatlerini,
    /// "bugün" sayaçlarını ve yükleme/depolama süre sınırlarını 3 saat kaydırır.
    /// Tüm zaman damgaları ve tarih karşılaştırmaları bu sınıf üzerinden yapılmalıdır.
    /// </summary>
    public static class AppTime
    {
        private static readonly TimeZoneInfo Zone = ResolveZone();

        private static TimeZoneInfo ResolveZone()
        {
            foreach (var id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }
            // Türkiye 2016'dan beri sabit UTC+3 kullanır.
            return TimeZoneInfo.CreateCustomTimeZone("TRT", TimeSpan.FromHours(3), "Türkiye Saati", "Türkiye Saati");
        }

        /// <summary>Türkiye yerel saati.</summary>
        public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);

        /// <summary>Türkiye yerel tarihi (saat 00:00).</summary>
        public static DateTime Today => Now.Date;
    }
}
