using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using dugunsalonu.Data;
using dugunsalonu.Models;
using dugunsalonu.Services;
using dugunsalonu.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace dugunsalonu.Controllers
{
    /// <summary>
    /// Misafir tarafı: albüm, yükleme ve "yüklemelerim".
    /// Rotalar:
    ///   GET  /event/{slug}                         albüm (ilk sayfa sunucuda, devamı JSON)
    ///   GET  /event/{slug}/entries?skip=&amp;type=     albüm sayfalama (JSON)  type: all|photo|message
    ///   GET  /event/{slug}/upload                  yükleme sayfası
    ///   POST /event/{slug}/upload                  JavaScript'siz klasik form (yedek)
    ///   POST /event/{slug}/upload-photo            tek fotoğraf (JSON)
    ///   POST /event/{slug}/upload-message          yalnızca mesaj (JSON)
    ///   GET  /event/{slug}/success?n=&amp;m=&amp;f=        teşekkür sayfası
    ///   GET  /event/{slug}/my-uploads?sessionId=   bu tarayıcının yüklemeleri (JSON)
    ///   POST /event/{slug}/my-uploads/{id}/delete  misafirin onay bekleyen yüklemesini silmesi (JSON)
    /// </summary>
    [AllowAnonymous]
    public class GuestController : Controller
    {
        public const int AlbumPageSize = 30;
        public const int MaxFilesPerBatch = 20;
        private const int MaxFilesPerFallbackForm = 10;
        private const int MaxMyUploads = 100;
        private const long SinglePhotoRequestLimit = 15L * 1024 * 1024;
        private const long FallbackFormRequestLimit = 60L * 1024 * 1024;
        private const string UploadFolder = "guests";

        private static readonly Regex SessionIdPattern = new("^[A-Za-z0-9_-]{8,64}$", RegexOptions.Compiled);

        private readonly ApplicationDbContext _context;
        private readonly IFileService _fileService;
        private readonly ILiveEventNotifier _notifier;
        private readonly ILogger<GuestController> _logger;

        public GuestController(ApplicationDbContext context, IFileService fileService, ILiveEventNotifier notifier, ILogger<GuestController> logger)
        {
            _context = context;
            _fileService = fileService;
            _notifier = notifier;
            _logger = logger;
        }

        // =====================================================================
        // Albüm
        // =====================================================================

        [HttpGet("event/{slug}")]
        public async Task<IActionResult> Index(string slug)
        {
            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return NotFound();

            var isStorageExpired = PlanConfig.IsStorageExpired(weddingEvent);
            int photoCount = 0, messageCount = 0;
            var items = new List<object>();

            if (!isStorageExpired)
            {
                var approved = ApprovedEntries(weddingEvent.Id);
                photoCount = await approved.CountAsync(e => e.PhotoPath != null);
                messageCount = await approved.CountAsync(e => e.PhotoPath == null);
                var firstPage = await approved
                    .OrderByDescending(e => e.UploadedAt).ThenByDescending(e => e.Id)
                    .Take(AlbumPageSize)
                    .ToListAsync();
                items = firstPage.Select(LiveEventNotifier.ToDto).ToList();
            }

            Response.Headers.CacheControl = "no-store";
            return View(new GuestAlbumViewModel
            {
                Event = weddingEvent,
                IsStorageExpired = isStorageExpired,
                StorageEndDate = PlanConfig.GetStorageEndDate(weddingEvent),
                UploadOpen = !PlanConfig.IsUploadPeriodExpired(weddingEvent) && !isStorageExpired,
                UploadDeadline = PlanConfig.GetUploadDeadline(weddingEvent),
                PhotoCount = photoCount,
                MessageCount = messageCount,
                PageSize = AlbumPageSize,
                HasMore = photoCount + messageCount > items.Count,
                Items = items
            });
        }

        /// <summary>Albüm sayfalama. skip: istemcide yüklü öğe sayısı (canlı eklemelerle kaymaz); page: 1'den başlar.</summary>
        [HttpGet("event/{slug}/entries")]
        public async Task<IActionResult> Entries(string slug, int? skip, int page = 1, string? type = null)
        {
            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return JsonError(StatusCodes.Status404NotFound, "Etkinlik bulunamadı.");

            Response.Headers.CacheControl = "no-store";
            if (PlanConfig.IsStorageExpired(weddingEvent))
                return Json(new { success = true, items = Array.Empty<object>(), hasMore = false, expired = true });

            var offset = Math.Max(0, skip ?? (Math.Max(1, page) - 1) * AlbumPageSize);
            var query = ApprovedEntries(weddingEvent.Id);
            query = type switch
            {
                "photo" => query.Where(e => e.PhotoPath != null),
                "message" => query.Where(e => e.PhotoPath == null),
                _ => query
            };

            var list = await query
                .OrderByDescending(e => e.UploadedAt).ThenByDescending(e => e.Id)
                .Skip(offset)
                .Take(AlbumPageSize + 1)
                .ToListAsync();

            return Json(new
            {
                success = true,
                items = list.Take(AlbumPageSize).Select(LiveEventNotifier.ToDto),
                hasMore = list.Count > AlbumPageSize
            });
        }

        // =====================================================================
        // Yükleme
        // =====================================================================

        [HttpGet("event/{slug}/upload")]
        public async Task<IActionResult> Upload(string slug)
        {
            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return NotFound();

            var (_, remaining) = await CheckUploadAllowedAsync(weddingEvent);
            return View(await BuildUploadPageAsync(weddingEvent, remaining));
        }

        /// <summary>JavaScript kapalıyken kullanılan klasik form. Normalde sayfa fotoğrafları tek tek upload-photo'ya gönderir.</summary>
        [HttpPost("event/{slug}/upload")]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("guest-upload")]
        [RequestSizeLimit(FallbackFormRequestLimit)]
        [RequestFormLimits(MultipartBodyLengthLimit = FallbackFormRequestLimit)]
        public async Task<IActionResult> Upload(string slug, GuestEntryViewModel model)
        {
            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return NotFound();

            var (blockedReason, remaining) = await CheckUploadAllowedAsync(weddingEvent);
            if (blockedReason != null)
            {
                ModelState.AddModelError(string.Empty, blockedReason);
                return View(await BuildUploadPageAsync(weddingEvent, remaining, model));
            }
            if (!ModelState.IsValid)
                return View(await BuildUploadPageAsync(weddingEvent, remaining, model));

            var files = new List<IFormFile>();
            if (model.Photos != null) files.AddRange(model.Photos.Where(f => f != null && f.Length > 0));
            if (model.Photo != null && model.Photo.Length > 0) files.Add(model.Photo);

            var message = weddingEvent.AllowMessages ? Clean(model.Message) : null;

            // Yalnızca mesaj
            if (files.Count == 0)
            {
                if (message == null)
                {
                    ModelState.AddModelError(string.Empty, weddingEvent.AllowMessages
                        ? "Lütfen en az bir fotoğraf seçin veya bir mesaj yazın."
                        : "Lütfen en az bir fotoğraf seçin.");
                    return View(await BuildUploadPageAsync(weddingEvent, remaining, model));
                }

                var messageEntry = NewEntry(weddingEvent, model, message, null);
                _context.GuestEntries.Add(messageEntry);
                await _context.SaveChangesAsync();
                await NotifyNewEntriesAsync(weddingEvent, new[] { messageEntry });
                return RedirectToAction(nameof(Success), new { slug = weddingEvent.Slug, n = 0, m = 1 });
            }

            var maxFiles = Math.Min(MaxFilesPerFallbackForm, remaining ?? int.MaxValue);
            var skipped = Math.Max(0, files.Count - maxFiles);
            var errors = new List<string>();
            var created = new List<GuestEntry>();

            foreach (var file in files.Take(maxFiles))
            {
                try
                {
                    var saved = await _fileService.SaveImageAsync(file, UploadFolder);
                    // Mesaj yalnızca ilk fotoğrafa eklenir (slayt ekranında tekrar etmesin).
                    var entry = NewEntry(weddingEvent, model, created.Count == 0 ? message : null, saved);
                    created.Add(entry);
                    _context.GuestEntries.Add(entry);
                }
                catch (InvalidOperationException ex)
                {
                    errors.Add(ex.Message);
                }
            }

            if (created.Count > 0)
            {
                await SaveOrCleanupAsync(created);
                await NotifyNewEntriesAsync(weddingEvent, created);
                return RedirectToAction(nameof(Success), new
                {
                    slug = weddingEvent.Slug,
                    n = created.Count,
                    m = message != null ? 1 : 0,
                    f = errors.Count + skipped
                });
            }

            foreach (var error in errors.Distinct()) ModelState.AddModelError(string.Empty, error);
            if (skipped > 0)
                ModelState.AddModelError(string.Empty, $"{skipped} fotoğraf gönderilmedi (tek seferde en fazla {MaxFilesPerFallbackForm} fotoğraf / yükleme limiti).");
            return View(await BuildUploadPageAsync(weddingEvent, remaining, model));
        }

        /// <summary>Tek fotoğraf yükleme (sayfa her fotoğrafı ayrı istekle, ilerleme çubuğuyla gönderir).</summary>
        [HttpPost("event/{slug}/upload-photo")]
        [EnableRateLimiting("guest-upload")]
        [RequestSizeLimit(SinglePhotoRequestLimit)]
        [RequestFormLimits(MultipartBodyLengthLimit = SinglePhotoRequestLimit)]
        public async Task<IActionResult> UploadPhoto(string slug, GuestEntryViewModel model)
        {
            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return JsonError(StatusCodes.Status404NotFound, "Etkinlik bulunamadı.");

            var (blockedReason, remaining) = await CheckUploadAllowedAsync(weddingEvent);
            if (blockedReason != null) return JsonError(StatusCodes.Status403Forbidden, blockedReason, remaining);
            if (!ModelState.IsValid) return JsonError(StatusCodes.Status400BadRequest, FirstModelError(), remaining);

            var file = model.Photo ?? model.Photos?.FirstOrDefault(f => f != null && f.Length > 0);
            if (file == null || file.Length == 0)
                return JsonError(StatusCodes.Status400BadRequest, "Lütfen bir fotoğraf seçin.", remaining);

            SavedImage saved;
            try
            {
                saved = await _fileService.SaveImageAsync(file, UploadFolder);
            }
            catch (InvalidOperationException ex)
            {
                return JsonError(StatusCodes.Status400BadRequest, ex.Message, remaining);
            }

            var message = weddingEvent.AllowMessages ? Clean(model.Message) : null;
            var entry = NewEntry(weddingEvent, model, message, saved);
            _context.GuestEntries.Add(entry);
            await SaveOrCleanupAsync(new[] { entry });
            await NotifyNewEntriesAsync(weddingEvent, new[] { entry });

            return Json(new
            {
                success = true,
                approved = entry.IsApproved,
                entry = LiveEventNotifier.ToDto(entry),
                remaining = remaining.HasValue ? Math.Max(0, remaining.Value - 1) : (int?)null
            });
        }

        /// <summary>Fotoğrafsız yazılı mesaj (etkinlikte AllowMessages açıksa).</summary>
        [HttpPost("event/{slug}/upload-message")]
        [EnableRateLimiting("guest-upload")]
        public async Task<IActionResult> UploadMessage(string slug, GuestEntryViewModel model)
        {
            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return JsonError(StatusCodes.Status404NotFound, "Etkinlik bulunamadı.");
            if (!weddingEvent.AllowMessages)
                return JsonError(StatusCodes.Status403Forbidden, "Bu etkinlikte yazılı mesaj bırakma kapalı.");

            var (blockedReason, remaining) = await CheckUploadAllowedAsync(weddingEvent);
            if (blockedReason != null) return JsonError(StatusCodes.Status403Forbidden, blockedReason, remaining);
            if (!ModelState.IsValid) return JsonError(StatusCodes.Status400BadRequest, FirstModelError(), remaining);

            var message = Clean(model.Message);
            if (message == null) return JsonError(StatusCodes.Status400BadRequest, "Lütfen bir mesaj yazın.", remaining);

            var entry = NewEntry(weddingEvent, model, message, null);
            _context.GuestEntries.Add(entry);
            await _context.SaveChangesAsync();
            await NotifyNewEntriesAsync(weddingEvent, new[] { entry });

            return Json(new
            {
                success = true,
                approved = entry.IsApproved,
                entry = LiveEventNotifier.ToDto(entry),
                remaining = remaining.HasValue ? Math.Max(0, remaining.Value - 1) : (int?)null
            });
        }

        [HttpGet("event/{slug}/success")]
        public async Task<IActionResult> Success(string slug, int n = 0, int m = 0, int f = 0)
        {
            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return NotFound();

            return View(new GuestSuccessViewModel
            {
                Event = weddingEvent,
                PhotoCount = Math.Clamp(n, 0, 1000),
                MessageSent = m > 0,
                FailedCount = Math.Clamp(f, 0, 1000),
                NeedsApproval = weddingEvent.RequireModeration,
                UploadOpen = !PlanConfig.IsUploadPeriodExpired(weddingEvent)
            });
        }

        // =====================================================================
        // Yüklemelerim
        // =====================================================================

        [HttpGet("event/{slug}/my-uploads")]
        public async Task<IActionResult> MyUploads(string slug, string? sessionId)
        {
            var sid = NormalizeSessionId(sessionId);
            if (sid == null) return JsonError(StatusCodes.Status400BadRequest, "Geçersiz oturum.");

            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return JsonError(StatusCodes.Status404NotFound, "Etkinlik bulunamadı.");

            Response.Headers.CacheControl = "no-store";
            if (PlanConfig.IsStorageExpired(weddingEvent))
                return Json(new { success = true, items = Array.Empty<object>(), pendingCount = 0, approvedCount = 0 });

            var list = await _context.GuestEntries.AsNoTracking()
                .Where(e => e.EventId == weddingEvent.Id && e.GuestSessionId == sid)
                .OrderByDescending(e => e.UploadedAt)
                .Take(MaxMyUploads)
                .ToListAsync();

            return Json(new
            {
                success = true,
                items = list.Select(e => new
                {
                    id = e.Id,
                    photoPath = e.PhotoPath,
                    thumbnailPath = e.DisplayThumb,
                    message = e.Message,
                    guestName = e.GuestName,
                    uploadedAt = e.UploadedAt.ToString("d MMM HH:mm", GuestFormat.Tr),
                    status = e.IsApproved ? "approved" : "pending"
                }),
                pendingCount = list.Count(e => !e.IsApproved),
                approvedCount = list.Count(e => e.IsApproved)
            });
        }

        /// <summary>Misafir yalnızca kendi tarayıcısından yüklediği ve henüz onaylanmamış içeriği silebilir.</summary>
        [HttpPost("event/{slug}/my-uploads/{id:guid}/delete")]
        [EnableRateLimiting("guest-upload")]
        public async Task<IActionResult> DeleteMyUpload(string slug, Guid id, [FromForm] string? sessionId)
        {
            var sid = NormalizeSessionId(sessionId);
            if (sid == null) return JsonError(StatusCodes.Status400BadRequest, "Geçersiz oturum.");

            var weddingEvent = await FindEventAsync(slug);
            if (weddingEvent == null) return JsonError(StatusCodes.Status404NotFound, "Etkinlik bulunamadı.");

            var entry = await _context.GuestEntries
                .FirstOrDefaultAsync(e => e.Id == id && e.EventId == weddingEvent.Id && e.GuestSessionId == sid);
            if (entry == null) return JsonError(StatusCodes.Status404NotFound, "İçerik bulunamadı veya zaten kaldırılmış.");
            if (entry.IsApproved)
                return JsonError(StatusCodes.Status409Conflict, "Yayındaki içerikler yalnızca etkinlik sahibi tarafından kaldırılabilir.");

            _context.GuestEntries.Remove(entry);
            await _context.SaveChangesAsync();
            _fileService.DeleteFile(entry.PhotoPath);
            _fileService.DeleteFile(entry.ThumbnailPath);

            try
            {
                await _notifier.EntryHandledAsync(weddingEvent.Id, entry.Id);
                await _notifier.PendingCountChangedAsync(weddingEvent.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Silme bildirimi gönderilemedi. Etkinlik: {EventId}", weddingEvent.Id);
            }

            return Json(new { success = true });
        }

        // =====================================================================
        // Yardımcılar
        // =====================================================================

        private Task<WeddingEvent?> FindEventAsync(string? slug)
        {
            if (string.IsNullOrWhiteSpace(slug) || slug.Length > 120) return Task.FromResult<WeddingEvent?>(null);
            return _context.WeddingEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Slug == slug);
        }

        private IQueryable<GuestEntry> ApprovedEntries(Guid eventId) =>
            _context.GuestEntries.AsNoTracking()
                .Where(e => e.EventId == eventId && e.IsApproved && (e.PhotoPath != null || e.Message != null));

        /// <summary>Yükleme süresi ve plan limiti (onaylı + bekleyen). Dönen remaining null ise sınırsızdır.</summary>
        private async Task<(string? Error, int? Remaining)> CheckUploadAllowedAsync(WeddingEvent weddingEvent)
        {
            if (PlanConfig.IsUploadPeriodExpired(weddingEvent))
            {
                var deadline = GuestFormat.LongDate(PlanConfig.GetUploadDeadline(weddingEvent));
                return ($"Bu etkinlik için yükleme süresi {deadline} tarihinde sona erdi.", 0);
            }

            var limit = PlanConfig.GetUploadLimitInt(weddingEvent.PlanType);
            if (limit == int.MaxValue) return (null, null);

            var count = await _context.GuestEntries.CountAsync(e => e.EventId == weddingEvent.Id);
            var remaining = Math.Max(0, limit - count);
            return remaining == 0
                ? ("Bu etkinliğin yükleme limiti doldu. Daha fazla yükleme için etkinlik sahibiyle iletişime geçebilirsiniz.", 0)
                : (null, remaining);
        }

        private async Task<GuestUploadPageViewModel> BuildUploadPageAsync(WeddingEvent weddingEvent, int? remaining, GuestEntryViewModel? posted = null)
        {
            var uploadExpired = PlanConfig.IsUploadPeriodExpired(weddingEvent);
            if (!uploadExpired && remaining == null && PlanConfig.GetUploadLimitInt(weddingEvent.PlanType) != int.MaxValue)
                (_, remaining) = await CheckUploadAllowedAsync(weddingEvent);

            Response.Headers.CacheControl = "no-store";
            return new GuestUploadPageViewModel
            {
                Event = weddingEvent,
                UploadPeriodExpired = uploadExpired,
                UploadDeadline = PlanConfig.GetUploadDeadline(weddingEvent),
                LimitReached = !uploadExpired && remaining == 0,
                Remaining = remaining,
                MaxFileSizeMb = (int)(_fileService.MaxFileSizeBytes / (1024 * 1024)),
                MaxFilesPerBatch = MaxFilesPerBatch,
                GuestName = posted?.GuestName,
                Message = posted?.Message
            };
        }

        private static GuestEntry NewEntry(WeddingEvent weddingEvent, GuestEntryViewModel model, string? message, SavedImage? image) => new()
        {
            EventId = weddingEvent.Id,
            GuestName = Clean(model.GuestName) ?? "Misafir",
            Message = message,
            PhotoPath = image?.PhotoPath,
            ThumbnailPath = image?.ThumbnailPath,
            UploadedAt = AppTime.Now,
            IsApproved = !weddingEvent.RequireModeration,
            GuestSessionId = NormalizeSessionId(model.GuestSessionId)
        };

        /// <summary>Kayıt başarısız olursa diske yazılmış dosyalar sahipsiz kalmasın.</summary>
        private async Task SaveOrCleanupAsync(IEnumerable<GuestEntry> entries)
        {
            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                foreach (var e in entries)
                {
                    _fileService.DeleteFile(e.PhotoPath);
                    _fileService.DeleteFile(e.ThumbnailPath);
                }
                throw;
            }
        }

        /// <summary>Onaysız moddaysa slayt/albüme anında düşer; değilse panele "onay bekliyor" sayısı gider.
        /// Bildirim hatası yüklemeyi başarısız saymaz.</summary>
        private async Task NotifyNewEntriesAsync(WeddingEvent weddingEvent, IReadOnlyCollection<GuestEntry> entries)
        {
            try
            {
                var approved = entries.Where(e => e.IsApproved).ToList();
                if (approved.Count > 0) await _notifier.EntriesApprovedAsync(weddingEvent, approved);
                if (approved.Count < entries.Count) await _notifier.PendingCountChangedAsync(weddingEvent.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Canlı bildirim gönderilemedi. Etkinlik: {EventId}", weddingEvent.Id);
            }
        }

        private static string? NormalizeSessionId(string? sessionId) =>
            !string.IsNullOrEmpty(sessionId) && SessionIdPattern.IsMatch(sessionId) ? sessionId : null;

        private static string? Clean(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            // Ekranı bozacak art arda boş satırları sadeleştir
            trimmed = Regex.Replace(trimmed, @"(\r?\n){3,}", "\n\n");
            return trimmed;
        }

        private string FirstModelError() =>
            ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m))
            ?? "Gönderilen bilgiler geçersiz.";

        private JsonResult JsonError(int statusCode, string error, int? remaining = null) =>
            new(new { success = false, error, remaining }) { StatusCode = statusCode };
    }
}
