using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using dugunsalonu.Data;
using dugunsalonu.Services;
using dugunsalonu.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Controllers
{
    /// <summary>
    /// Dev ekran (projeksiyon/TV) slayt gösterisi. Herkese açık: tahmin edilemez slug ile erişilir,
    /// yalnızca onaylı içerik gösterilir. Süre: ?sure=8 (saniye, 3-60, varsayılan 7).
    /// </summary>
    [AllowAnonymous]
    public class SlideshowController : Controller
    {
        /// <summary>İlk yüklemede ekrana alınan en son onaylı içerik sayısı.</summary>
        public const int InitialItemCount = 200;

        private readonly ApplicationDbContext _context;
        private readonly IEventUrlService _urls;
        private readonly IQrCodeService _qr;

        public SlideshowController(ApplicationDbContext context, IEventUrlService urls, IQrCodeService qr)
        {
            _context = context;
            _urls = urls;
            _qr = qr;
        }

        // GET: /slideshow/index/{slug}
        [HttpGet("slideshow/index/{slug}")]
        public async Task<IActionResult> Index(string slug, int? sure)
        {
            if (string.IsNullOrWhiteSpace(slug) || slug.Length > 120) return NotFound();

            var weddingEvent = await _context.WeddingEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Slug == slug);
            if (weddingEvent == null) return NotFound();

            var isStorageExpired = PlanConfig.IsStorageExpired(weddingEvent);

            var items = Array.Empty<object>();
            if (!isStorageExpired)
            {
                var latest = await _context.GuestEntries.AsNoTracking()
                    .Where(e => e.EventId == weddingEvent.Id && e.IsApproved && (e.PhotoPath != null || e.Message != null))
                    .OrderByDescending(e => e.UploadedAt).ThenByDescending(e => e.Id)
                    .Take(InitialItemCount)
                    .ToListAsync();

                // Oynatma sırası: eskiden yeniye
                latest.Reverse();
                items = latest.Select(LiveEventNotifier.ToDto).ToArray();
            }

            var uploadUrl = _urls.GetUploadUrl(weddingEvent.Slug);

            Response.Headers.CacheControl = "no-store";
            return View(new SlideshowViewModel
            {
                Event = weddingEvent,
                IsStorageExpired = isStorageExpired,
                UploadOpen = !isStorageExpired && !PlanConfig.IsUploadPeriodExpired(weddingEvent),
                Items = items,
                UploadUrl = uploadUrl,
                QrSvg = MakeScalable(_qr.GenerateSvg(uploadUrl, "#1F1D2B", "#FFFFFF")),
                DurationSeconds = Math.Clamp(sure ?? 7, 3, 60)
            });
        }

        /// <summary>
        /// QR SVG'sini kapsayıcısına göre ölçeklenebilir yapar: sabit width/height yerine viewBox kullanılır.
        /// (Üretilen SVG yalnızca QR modüllerini içerir; kullanıcı verisi barındırmaz.)
        /// </summary>
        private static string MakeScalable(string svg)
        {
            var start = svg.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
            if (start < 0) return string.Empty;
            svg = svg[start..];

            var tagEnd = svg.IndexOf('>');
            if (tagEnd < 0) return string.Empty;
            var tag = svg[..tagEnd];
            var rest = svg[tagEnd..];

            var width = Regex.Match(tag, "\\swidth=\"([0-9.]+)(px)?\"");
            var height = Regex.Match(tag, "\\sheight=\"([0-9.]+)(px)?\"");
            if (!tag.Contains("viewBox", StringComparison.Ordinal) && width.Success && height.Success)
                tag += $" viewBox=\"0 0 {width.Groups[1].Value} {height.Groups[1].Value}\"";

            tag = Regex.Replace(tag, "\\s(width|height)=\"[^\"]*\"", string.Empty);
            tag += " preserveAspectRatio=\"xMidYMid meet\" role=\"img\" aria-label=\"Fotoğraf yükleme QR kodu\"";
            return tag + rest;
        }
    }
}
