using System.Globalization;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using dugunsalonu.Data;
using dugunsalonu.Models;
using dugunsalonu.Services;
using dugunsalonu.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Path = System.IO.Path;

namespace dugunsalonu.Controllers
{
    /// <summary>
    /// Çiftin / salonun yönetim paneli. Tüm sayfalar seçili bir etkinlik üzerinde çalışır:
    /// etkinlik rota/sorgu "id" değeriyle seçilir; verilmezse son seçilen (çerez) ya da en ilgili etkinlik
    /// (devam eden → en yakın gelecek → en son geçmiş) kullanılır. Her işlemde sahiplik kontrol edilir.
    /// </summary>
    [Authorize]
    public class AdminController : Controller
    {
        private const string CurrentEventCookie = "kw_event";

        private readonly ApplicationDbContext _context;
        private readonly IFileService _fileService;
        private readonly IEventUrlService _urls;
        private readonly IQrCodeService _qr;
        private readonly ILiveEventNotifier _notifier;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<AdminController> _logger;

        public AdminController(
            ApplicationDbContext context,
            IFileService fileService,
            IEventUrlService urls,
            IQrCodeService qr,
            ILiveEventNotifier notifier,
            IWebHostEnvironment env,
            ILogger<AdminController> logger)
        {
            _context = context;
            _fileService = fileService;
            _urls = urls;
            _qr = qr;
            _notifier = notifier;
            _env = env;
            _logger = logger;
        }

        private string? CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

        // =====================================================================
        // Panel ana sayfası
        // =====================================================================

        [HttpGet]
        public async Task<IActionResult> Index(Guid? id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var events = await GetEventSummariesAsync(userId);
            var (evt, notFound) = await ResolveEventAsync(id, userId, events);
            if (notFound) return NotFound();

            if (evt == null)
            {
                SetLayout(null, events, "Index");
                var pending = await PlanService.GetPendingPaymentAsync(_context, userId);
                return View(new AdminDashboardViewModel { PendingPlan = pending?.Plan });
            }

            RememberEvent(evt.Id);
            SetLayout(evt, events, "Index");

            var entries = _context.GuestEntries.AsNoTracking().Where(e => e.EventId == evt.Id);
            var today = AppTime.Today;
            var tomorrow = today.AddDays(1);

            var approvedPhotos = await entries.CountAsync(e => e.IsApproved && e.PhotoPath != null);
            var approvedMessages = await entries.CountAsync(e => e.IsApproved && e.PhotoPath == null);
            var pendingCount = await entries.CountAsync(e => !e.IsApproved);
            var todayCount = await entries.CountAsync(e => e.UploadedAt >= today && e.UploadedAt < tomorrow);

            // Misafir sayısı: tarayıcı oturumu başına bir misafir; oturum kimliği olmayan eski kayıtlarda isim kullanılır.
            var sessionGuests = await entries
                .Where(e => e.GuestSessionId != null && e.GuestSessionId != "")
                .Select(e => e.GuestSessionId!).Distinct().CountAsync();
            var namedGuests = await entries
                .Where(e => (e.GuestSessionId == null || e.GuestSessionId == "") && e.GuestName != null && e.GuestName != "")
                .Select(e => e.GuestName!).Distinct().CountAsync();

            var recent = await entries
                .Where(e => e.IsApproved)
                .OrderByDescending(e => e.UploadedAt)
                .Take(8)
                .ToListAsync();

            var limit = PlanConfig.GetUploadLimitInt(evt.PlanType);
            var summary = events.First(e => e.Id == evt.Id);

            var model = new AdminDashboardViewModel
            {
                Event = evt,
                ApprovedCount = approvedPhotos + approvedMessages,
                PhotoCount = approvedPhotos,
                MessageCount = approvedMessages,
                PendingCount = pendingCount,
                TodayCount = todayCount,
                GuestCount = sessionGuests + namedGuests,
                TotalUploads = approvedPhotos + approvedMessages + pendingCount,
                UploadLimit = limit == int.MaxValue ? null : limit,
                UploadDeadline = PlanConfig.GetUploadDeadline(evt),
                StorageEndDate = PlanConfig.GetStorageEndDate(evt),
                UploadExpired = PlanConfig.IsUploadPeriodExpired(evt),
                StorageExpired = PlanConfig.IsStorageExpired(evt),
                DaysUntilEvent = (evt.EventDate.Date - today).Days,
                GuestUrl = _urls.GetGuestUrl(evt.Slug),
                SlideshowUrl = _urls.GetSlideshowUrl(evt.Slug),
                IsPaid = PlanConfig.IsPaid(evt.PlanType),
                PlanName = PlanConfig.DisplayName(evt.PlanType),
                RecentItems = recent,
                StatusText = summary.StatusText,
                StatusColor = summary.StatusColor
            };
            return View(model);
        }

        // =====================================================================
        // Etkinliklerim
        // =====================================================================

        [HttpGet]
        public async Task<IActionResult> Events()
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var events = await GetEventSummariesAsync(userId);
            var (current, _) = await ResolveEventAsync(null, userId, events);
            SetLayout(current, events, "Events");

            var pending = await PlanService.GetPendingPaymentAsync(_context, userId);
            return View(new AdminEventsViewModel
            {
                Events = events.OrderByDescending(e => e.EventDate).ToList(),
                CurrentEventId = current?.Id,
                PendingPlan = pending?.Plan
            });
        }

        // =====================================================================
        // Etkinlik oluşturma
        // =====================================================================

        [HttpGet]
        public async Task<IActionResult> CreateEvent()
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            await PrepareCreateLayoutAsync(userId);
            var pending = await PlanService.GetPendingPaymentAsync(_context, userId);
            return View(new CreateEventViewModel { PendingPlan = pending?.Plan });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateEvent(CreateEventViewModel model)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            ValidateEventForm(model, dateChanged: true);

            if (!ModelState.IsValid)
            {
                await PrepareCreateLayoutAsync(userId);
                model.PendingPlan = (await PlanService.GetPendingPaymentAsync(_context, userId))?.Plan;
                return View(model);
            }

            string? logoPath = null;
            if (model.LogoFile is { Length: > 0 })
            {
                try
                {
                    logoPath = await _fileService.SaveFileAsync(model.LogoFile, "logos");
                }
                catch (InvalidOperationException ex)
                {
                    ModelState.AddModelError(nameof(model.LogoFile), ex.Message);
                    await PrepareCreateLayoutAsync(userId);
                    model.PendingPlan = (await PlanService.GetPendingPaymentAsync(_context, userId))?.Plan;
                    return View(model);
                }
            }

            var weddingEvent = new WeddingEvent
            {
                Id = Guid.NewGuid(),
                CoupleName = model.CoupleName.Trim(),
                EventDate = model.EventDate!.Value.Date,
                EventType = model.EventType,
                ThemeColor = model.ThemeColor.ToUpperInvariant(),
                SalonName = TrimToNull(model.SalonName),
                WelcomeMessage = TrimToNull(model.WelcomeMessage),
                LogoUrl = logoPath,
                UserId = userId,
                CreatedAt = AppTime.Now,
                RequireModeration = true,
                AllowMessages = true
            };
            weddingEvent.Slug = await SlugHelper.GenerateUniqueAsync(_context, weddingEvent.CoupleName);
            weddingEvent.PlanType = await PlanService.ClaimPendingPlanAsync(_context, userId, weddingEvent.Id);

            try
            {
                _context.WeddingEvents.Add(weddingEvent);
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Etkinlik oluşturulamadı (kullanıcı {UserId})", userId);
                _fileService.DeleteFile(logoPath);
                ModelState.AddModelError(string.Empty, "Etkinlik kaydedilemedi. Lütfen tekrar deneyin.");
                await PrepareCreateLayoutAsync(userId);
                return View(model);
            }

            RememberEvent(weddingEvent.Id);
            TempData["SuccessMessage"] = PlanConfig.IsPaid(weddingEvent.PlanType)
                ? $"Etkinliğiniz oluşturuldu ve {PlanConfig.DisplayName(weddingEvent.PlanType)} planınız bu etkinliğe uygulandı."
                : "Etkinliğiniz oluşturuldu! QR kodunuz paylaşıma hazır.";
            return RedirectToAction(nameof(Index), new { id = weddingEvent.Id });
        }

        // =====================================================================
        // Etkinlik ayarları
        // =====================================================================

        [HttpGet]
        public async Task<IActionResult> EditEvent(Guid? id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var events = await GetEventSummariesAsync(userId);
            var (evt, notFound) = await ResolveEventAsync(id, userId, events);
            if (notFound) return NotFound();
            if (evt == null) return RedirectToAction(nameof(CreateEvent));

            RememberEvent(evt.Id);
            SetLayout(evt, events, "Settings");

            var model = new EditEventViewModel
            {
                CoupleName = evt.CoupleName,
                EventDate = evt.EventDate.Date,
                EventType = EventTypes.IsValid(evt.EventType) ? evt.EventType : EventTypes.Other,
                ThemeColor = ThemeColorHelper.IsValidHex(evt.ThemeColor) ? evt.ThemeColor.ToUpperInvariant() : ThemeColorHelper.BrandPurple,
                SalonName = evt.SalonName,
                WelcomeMessage = evt.WelcomeMessage,
                RequireModeration = evt.RequireModeration,
                AllowMessages = evt.AllowMessages
            };
            await FillEditDisplayAsync(model, evt);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditEvent(Guid id, EditEventViewModel model)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var evt = await _context.WeddingEvents.FirstOrDefaultAsync(e => e.Id == id && e.UserId == userId);
            if (evt == null) return NotFound();

            var totalUploads = await _context.GuestEntries.CountAsync(e => e.EventId == id);
            var canChangeDate = CanChangeEventDate(evt, totalUploads);

            if (!canChangeDate)
            {
                // Tarih kilitli: alan salt okunur gönderilir; boş gelirse mevcut tarih kullanılır.
                if (model.EventDate == null)
                {
                    model.EventDate = evt.EventDate.Date;
                    ModelState.Remove(nameof(model.EventDate));
                }
                else if (model.EventDate.Value.Date != evt.EventDate.Date)
                {
                    ModelState.AddModelError(nameof(model.EventDate), DateLockMessage);
                }
            }

            var dateChanged = model.EventDate.HasValue && model.EventDate.Value.Date != evt.EventDate.Date;
            ValidateEventForm(model, dateChanged);

            if (!ModelState.IsValid)
            {
                return await EditEventInvalidAsync(model, evt, userId);
            }

            string? newLogo = null;
            if (model.LogoFile is { Length: > 0 })
            {
                try
                {
                    newLogo = await _fileService.SaveFileAsync(model.LogoFile, "logos");
                }
                catch (InvalidOperationException ex)
                {
                    ModelState.AddModelError(nameof(model.LogoFile), ex.Message);
                    return await EditEventInvalidAsync(model, evt, userId);
                }
            }

            var oldLogo = evt.LogoUrl;
            var moderationTurnedOff = evt.RequireModeration && !model.RequireModeration;

            evt.CoupleName = model.CoupleName.Trim();
            if (canChangeDate) evt.EventDate = model.EventDate!.Value.Date;
            evt.EventType = model.EventType;
            evt.ThemeColor = model.ThemeColor.ToUpperInvariant();
            evt.SalonName = TrimToNull(model.SalonName);
            evt.WelcomeMessage = TrimToNull(model.WelcomeMessage);
            evt.RequireModeration = model.RequireModeration;
            evt.AllowMessages = model.AllowMessages;
            if (newLogo != null) evt.LogoUrl = newLogo;
            else if (model.RemoveLogo) evt.LogoUrl = null;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Etkinlik ayarları kaydedilemedi ({EventId})", id);
                _fileService.DeleteFile(newLogo);
                ModelState.AddModelError(string.Empty, "Ayarlar kaydedilemedi. Lütfen tekrar deneyin.");
                return await EditEventInvalidAsync(model, evt, userId);
            }

            // Eski logo artık kullanılmıyorsa diskten kaldır.
            if (!string.IsNullOrEmpty(oldLogo) && oldLogo != evt.LogoUrl)
                _fileService.DeleteFile(oldLogo);

            var message = "Etkinlik ayarları kaydedildi.";
            if (moderationTurnedOff)
            {
                var pending = await _context.GuestEntries.CountAsync(e => e.EventId == id && !e.IsApproved);
                message = pending > 0
                    ? $"Ayarlar kaydedildi. Yeni yüklemeler artık otomatik yayınlanacak; bekleyen {pending} içerik hâlâ onayınızı bekliyor."
                    : "Ayarlar kaydedildi. Yeni yüklemeler artık otomatik olarak yayınlanacak.";
            }
            TempData["SuccessMessage"] = message;
            return RedirectToAction(nameof(EditEvent), new { id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteEvent(Guid id, string? confirmName)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var evt = await _context.WeddingEvents.FirstOrDefaultAsync(e => e.Id == id && e.UserId == userId);
            if (evt == null) return NotFound();

            var tr = CultureInfo.GetCultureInfo("tr-TR");
            if (string.Compare(confirmName?.Trim() ?? string.Empty, evt.CoupleName.Trim(), tr, CompareOptions.IgnoreCase) != 0)
            {
                TempData["ErrorMessage"] = "Silmeyi onaylamak için etkinlik adını aynen yazmalısınız.";
                return RedirectToAction(nameof(EditEvent), new { id });
            }

            var files = await _context.GuestEntries
                .Where(e => e.EventId == id)
                .Select(e => new { e.PhotoPath, e.ThumbnailPath })
                .ToListAsync();

            // Hiç yükleme almamış ücretli bir etkinlik silinirse plan boşa gitmesin: bir sonraki etkinliğe aktarılır.
            var releasedPlan = false;
            if (files.Count == 0 && PlanConfig.IsPaid(evt.PlanType) && evt.EventDate.Date >= AppTime.Today) // tarihi geçmiş etkinliğin planı aktarılmaz
            {
                var payments = await _context.PaymentRecords
                    .Where(p => p.EventId == id && p.UserId == userId && p.Status == PaymentStatus.Succeeded)
                    .ToListAsync();
                foreach (var p in payments)
                {
                    p.EventId = null;
                    p.AppliedAt = null;
                }
                releasedPlan = payments.Count > 0;
            }

            var coupleName = evt.CoupleName;
            var logo = evt.LogoUrl;
            _context.WeddingEvents.Remove(evt); // misafir kayıtları veritabanında cascade ile silinir
            await _context.SaveChangesAsync();

            foreach (var f in files)
            {
                _fileService.DeleteFile(f.PhotoPath);
                _fileService.DeleteFile(f.ThumbnailPath);
            }
            _fileService.DeleteFile(logo);

            if (Request.Cookies.TryGetValue(CurrentEventCookie, out var remembered) && remembered == id.ToString())
                Response.Cookies.Delete(CurrentEventCookie);

            TempData["SuccessMessage"] = releasedPlan
                ? $"\"{coupleName}\" silindi. Satın aldığınız plan bir sonraki etkinliğinize uygulanacak."
                : $"\"{coupleName}\" etkinliği ve tüm içerikleri kalıcı olarak silindi.";
            return RedirectToAction(nameof(Events));
        }

        // =====================================================================
        // QR kod
        // =====================================================================

        /// <summary>Paneldeki QR önizlemesi (sunucuda üretilir; üçüncü taraf servise link gönderilmez).</summary>
        [HttpGet]
        [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Client)]
        public async Task<IActionResult> QrImage(Guid id, bool download = false)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var evt = await FindOwnedEventAsync(id, userId);
            if (evt == null) return NotFound();

            var png = _qr.GeneratePng(_urls.GetGuestUrl(evt.Slug), 12, "#1F1D2B", "#FFFFFF");
            return download
                ? File(png, "image/png", $"{evt.Slug}-qr.png")
                : File(png, "image/png");
        }

        /// <summary>Yazdırılabilir QR kartı (1200x1600 PNG). Ekrandaki QR ile aynı adrese gider.</summary>
        [HttpGet]
        public async Task<IActionResult> DownloadQRCode(Guid id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var evt = await FindOwnedEventAsync(id, userId);
            if (evt == null) return NotFound();

            var guestUrl = _urls.GetGuestUrl(evt.Slug);
            var qrBytes = _qr.GeneratePng(guestUrl, 20, "#000000", "#FFFFFF");

            try
            {
                var card = await RenderQrCardAsync(evt, guestUrl, qrBytes);
                if (card != null)
                    return File(card, "image/png", $"{evt.Slug}-qr-kart.png");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "QR kartı çizilemedi ({EventId}); yalnızca QR kodu indiriliyor.", id);
            }

            // Sunucuda yazı tipi yoksa ya da çizim başarısızsa en azından QR kodu verilir.
            return File(qrBytes, "image/png", $"{evt.Slug}-qr.png");
        }

        // =====================================================================
        // ZIP indirme
        // =====================================================================

        /// <summary>
        /// Onaylı fotoğrafları ve mesajları (messages.txt) ZIP olarak indirir.
        /// ZIP bellekte değil geçici bir dosyada oluşturulur ve akış olarak gönderilir (dosya gönderimden sonra silinir).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> DownloadAllPhotos(Guid id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var evt = await FindOwnedEventAsync(id, userId);
            if (evt == null) return NotFound();

            var entries = await _context.GuestEntries.AsNoTracking()
                .Where(e => e.EventId == id && e.IsApproved)
                .OrderBy(e => e.UploadedAt)
                .Select(e => new { e.PhotoPath, e.Message, e.GuestName, e.UploadedAt })
                .ToListAsync();

            if (entries.Count == 0)
            {
                TempData["ErrorMessage"] = "İndirilecek onaylı fotoğraf veya mesaj henüz yok.";
                return RedirectToAction(nameof(Album), new { id });
            }

            var webRoot = Path.GetFullPath(_env.WebRootPath);
            var tempPath = Path.Combine(Path.GetTempPath(), $"karwed-{Guid.NewGuid():N}.zip");
            var stream = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.DeleteOnClose | FileOptions.Asynchronous);

            try
            {
                var photoCount = 0;
                var messages = new StringBuilder();
                var culture = new CultureInfo("tr-TR");

                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var index = 0;
                    foreach (var entry in entries)
                    {
                        index++;
                        string? photoName = null;

                        if (!string.IsNullOrEmpty(entry.PhotoPath))
                        {
                            var physical = Path.GetFullPath(Path.Combine(webRoot, entry.PhotoPath.TrimStart('/', '\\')));
                            if (physical.StartsWith(webRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                                && System.IO.File.Exists(physical))
                            {
                                var guest = SafeFileName(entry.GuestName ?? "Misafir");
                                var ext = Path.GetExtension(physical);
                                photoName = $"fotograflar/{index:D4}_{entry.UploadedAt:yyyyMMdd_HHmm}_{guest}{ext}";
                                // JPEG zaten sıkıştırılmış: tekrar sıkıştırmak yalnızca CPU harcar.
                                archive.CreateEntryFromFile(physical, photoName, CompressionLevel.NoCompression);
                                photoCount++;
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(entry.Message))
                        {
                            messages.Append('[').Append(entry.UploadedAt.ToString("dd.MM.yyyy HH:mm", culture)).Append("] ")
                                .Append(string.IsNullOrWhiteSpace(entry.GuestName) ? "Misafir" : entry.GuestName.Trim())
                                .AppendLine(":");
                            messages.AppendLine(entry.Message.Trim());
                            if (photoName != null) messages.Append("(Fotoğraf: ").Append(photoName).AppendLine(")");
                            messages.AppendLine();
                        }
                    }

                    if (messages.Length > 0)
                    {
                        var header = $"{evt.CoupleName} — misafir mesajları ({AppTime.Now.ToString("dd.MM.yyyy", culture)})\r\nKarWed ile toplandı.\r\n\r\n";
                        var txt = archive.CreateEntry("messages.txt", CompressionLevel.Optimal);
                        await using var writer = new StreamWriter(txt.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                        await writer.WriteAsync(header);
                        await writer.WriteAsync(messages.ToString());
                    }
                }

                if (photoCount == 0 && messages.Length == 0)
                {
                    await stream.DisposeAsync();
                    TempData["ErrorMessage"] = "Fotoğraf dosyaları sunucuda bulunamadı.";
                    return RedirectToAction(nameof(Album), new { id });
                }

                stream.Position = 0;
                var zipName = $"{evt.Slug}-album-{AppTime.Now:yyyyMMdd}.zip";
                return File(stream, "application/zip", zipName); // FileStreamResult akışı gönderip kapatır → geçici dosya silinir
            }
            catch (Exception ex)
            {
                await stream.DisposeAsync();
                _logger.LogError(ex, "ZIP oluşturulamadı ({EventId})", id);
                TempData["ErrorMessage"] = "ZIP dosyası hazırlanamadı. Lütfen biraz sonra tekrar deneyin.";
                return RedirectToAction(nameof(Album), new { id });
            }
        }

        // =====================================================================
        // Moderasyon
        // =====================================================================

        [HttpGet("Admin/Moderation/{id?}")]
        public async Task<IActionResult> Moderation(Guid? id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var events = await GetEventSummariesAsync(userId);
            var (evt, notFound) = await ResolveEventAsync(id, userId, events);
            if (notFound) return NotFound();
            if (evt == null) return RedirectToAction(nameof(Index));

            RememberEvent(evt.Id);
            SetLayout(evt, events, "Moderation");

            var items = await _context.GuestEntries.AsNoTracking()
                .Where(e => e.EventId == evt.Id && !e.IsApproved)
                .OrderByDescending(e => e.UploadedAt)
                .ToListAsync();

            return View(new AdminModerationViewModel
            {
                Event = evt,
                Items = items,
                ApprovedCount = events.First(e => e.Id == evt.Id).ApprovedCount,
                SlideshowUrl = _urls.GetSlideshowUrl(evt.Slug)
            });
        }

        /// <summary>Onay bekleyen öğeler (JSON; canlı senkronizasyon için). Sözleşme: LiveEventNotifier.ToDto.</summary>
        [HttpGet("Admin/ModerationItems/{id}")]
        public async Task<IActionResult> ModerationItems(Guid id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Unauthorized();

            if (!await _context.WeddingEvents.AnyAsync(e => e.Id == id && e.UserId == userId))
                return NotFound();

            var items = await _context.GuestEntries.AsNoTracking()
                .Where(e => e.EventId == id && !e.IsApproved)
                .OrderByDescending(e => e.UploadedAt)
                .ToListAsync();

            return Json(items.Select(LiveEventNotifier.ToDto));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Approve(Guid id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Unauthorized();

            var entry = await FindOwnedEntryAsync(id, userId);
            if (entry == null) return JsonError(404, "İçerik bulunamadı. Başka bir sekmede reddedilmiş olabilir.");

            // Atomik ve tekrar edilebilir: yalnızca hâlâ bekleyen kayıt onaylanır, çift tıklama ikinci kez yayınlamaz.
            var updated = await _context.GuestEntries
                .Where(e => e.Id == id && !e.IsApproved)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.IsApproved, true));
            if (updated == 0) return Json(new { success = true, alreadyHandled = true });

            entry.IsApproved = true;
            var evt = entry.WeddingEvent!;
            await NotifySafeAsync(async () =>
            {
                await _notifier.EntriesApprovedAsync(evt, new[] { entry });
                await _notifier.EntryHandledAsync(evt.Id, entry.Id);
                await _notifier.PendingCountChangedAsync(evt.Id);
            });
            return Json(new { success = true });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reject(Guid id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Unauthorized();

            var entry = await FindOwnedEntryAsync(id, userId);
            if (entry == null) return Json(new { success = true, alreadyHandled = true });
            if (entry.IsApproved) return JsonError(409, "Bu içerik zaten onaylanmış. Albümden kaldırabilirsiniz.");

            var evt = entry.WeddingEvent!;
            _context.GuestEntries.Remove(entry);
            await _context.SaveChangesAsync();
            DeleteEntryFiles(entry);

            await NotifySafeAsync(async () =>
            {
                await _notifier.GuestRejectedAsync(entry.GuestSessionId);
                await _notifier.EntryHandledAsync(evt.Id, entry.Id);
                await _notifier.PendingCountChangedAsync(evt.Id);
            });
            return Json(new { success = true });
        }

        /// <summary>
        /// Bekleyenlerin hepsini onaylar. "ids" gönderilirse yalnızca ekranda görülen öğeler onaylanır
        /// (sayfa açıkken gelen ve henüz görülmemiş içerik habersizce yayınlanmaz).
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApproveAll(Guid id, [FromForm] List<Guid>? ids)
        {
            var userId = CurrentUserId;
            if (userId == null) return Unauthorized();

            var evt = await FindOwnedEventAsync(id, userId);
            if (evt == null) return JsonError(404, "Etkinlik bulunamadı.");

            var pending = await PendingQuery(id, ids).ToListAsync();
            if (pending.Count == 0) return Json(new { success = true, count = 0 });

            foreach (var entry in pending) entry.IsApproved = true;
            await _context.SaveChangesAsync(); // önce kaydet, sonra yayınla

            await NotifySafeAsync(async () =>
            {
                await _notifier.EntriesApprovedAsync(evt, pending);
                foreach (var entry in pending) await _notifier.EntryHandledAsync(id, entry.Id);
                await _notifier.PendingCountChangedAsync(id);
            });
            return Json(new { success = true, count = pending.Count });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RejectAll(Guid id, [FromForm] List<Guid>? ids)
        {
            var userId = CurrentUserId;
            if (userId == null) return Unauthorized();

            var evt = await FindOwnedEventAsync(id, userId);
            if (evt == null) return JsonError(404, "Etkinlik bulunamadı.");

            var pending = await PendingQuery(id, ids).ToListAsync();
            if (pending.Count == 0) return Json(new { success = true, count = 0 });

            _context.GuestEntries.RemoveRange(pending);
            await _context.SaveChangesAsync();
            foreach (var entry in pending) DeleteEntryFiles(entry);

            await NotifySafeAsync(async () =>
            {
                foreach (var sessionId in pending.Select(e => e.GuestSessionId).Where(s => !string.IsNullOrEmpty(s)).Distinct())
                    await _notifier.GuestRejectedAsync(sessionId);
                foreach (var entry in pending) await _notifier.EntryHandledAsync(id, entry.Id);
                await _notifier.PendingCountChangedAsync(id);
            });
            return Json(new { success = true, count = pending.Count });
        }

        /// <summary>Onaylı (veya bekleyen) bir içeriği kalıcı olarak siler; slayt ekranı ve albümlerden canlı kaldırılır.</summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteEntry(Guid id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Unauthorized();

            var entry = await FindOwnedEntryAsync(id, userId);
            if (entry == null) return Json(new { success = true, alreadyHandled = true });

            var evt = entry.WeddingEvent!;
            var wasApproved = entry.IsApproved;
            _context.GuestEntries.Remove(entry);
            await _context.SaveChangesAsync();
            DeleteEntryFiles(entry);

            await NotifySafeAsync(async () =>
            {
                if (wasApproved)
                {
                    await _notifier.EntryRemovedAsync(evt, entry.Id);
                }
                else
                {
                    await _notifier.EntryHandledAsync(evt.Id, entry.Id);
                    await _notifier.PendingCountChangedAsync(evt.Id);
                }
            });
            return Json(new { success = true });
        }

        // =====================================================================
        // Dijital albüm
        // =====================================================================

        [HttpGet]
        public async Task<IActionResult> Album(Guid? id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var events = await GetEventSummariesAsync(userId);
            var (evt, notFound) = await ResolveEventAsync(id, userId, events);
            if (notFound) return NotFound();
            if (evt == null) return RedirectToAction(nameof(Index));

            RememberEvent(evt.Id);
            SetLayout(evt, events, "Album");

            var items = await _context.GuestEntries.AsNoTracking()
                .Where(e => e.EventId == evt.Id && e.IsApproved)
                .OrderByDescending(e => e.UploadedAt)
                .ToListAsync();

            return View(new AdminAlbumViewModel
            {
                Event = evt,
                Items = items,
                PhotoCount = items.Count(i => i.PhotoPath != null),
                MessageCount = items.Count(i => i.PhotoPath == null),
                PendingCount = events.First(e => e.Id == evt.Id).PendingCount,
                StorageExpired = PlanConfig.IsStorageExpired(evt),
                StorageEndDate = PlanConfig.GetStorageEndDate(evt),
                GuestUrl = _urls.GetGuestUrl(evt.Slug),
                SlideshowUrl = _urls.GetSlideshowUrl(evt.Slug)
            });
        }

        // =====================================================================
        // Yardımcılar
        // =====================================================================

        private const string DateLockMessage =
            "Ücretsiz planda misafirler yükleme yaptıktan sonra etkinlik tarihi değiştirilemez; yükleme ve saklama süreleri bu tarihe göre hesaplanır.";

        private static bool CanChangeEventDate(WeddingEvent evt, int totalUploads) =>
            PlanConfig.IsPaid(evt.PlanType) || totalUploads == 0;

        private static string? TrimToNull(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private IActionResult JsonError(int status, string message) =>
            StatusCode(status, new { success = false, error = message });

        private Task<WeddingEvent?> FindOwnedEventAsync(Guid id, string userId) =>
            _context.WeddingEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.UserId == userId);

        private Task<GuestEntry?> FindOwnedEntryAsync(Guid entryId, string userId) =>
            _context.GuestEntries
                .Include(e => e.WeddingEvent)
                .FirstOrDefaultAsync(e => e.Id == entryId && e.WeddingEvent != null && e.WeddingEvent.UserId == userId);

        private IQueryable<GuestEntry> PendingQuery(Guid eventId, List<Guid>? ids)
        {
            var query = _context.GuestEntries.Where(e => e.EventId == eventId && !e.IsApproved);
            if (ids is { Count: > 0 })
            {
                var idList = ids.Distinct().Take(1000).ToList();
                query = query.Where(e => idList.Contains(e.Id));
            }
            return query;
        }

        private void DeleteEntryFiles(GuestEntry entry)
        {
            _fileService.DeleteFile(entry.PhotoPath);
            if (entry.ThumbnailPath != entry.PhotoPath) _fileService.DeleteFile(entry.ThumbnailPath);
        }

        /// <summary>Veritabanı işlemi tamamlandıktan sonraki canlı bildirimler isteği düşürmemeli.</summary>
        private async Task NotifySafeAsync(Func<Task> send)
        {
            try { await send(); }
            catch (Exception ex) { _logger.LogWarning(ex, "Canlı bildirim gönderilemedi."); }
        }

        private void RememberEvent(Guid eventId)
        {
            Response.Cookies.Append(CurrentEventCookie, eventId.ToString(), new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                Expires = DateTimeOffset.UtcNow.AddDays(60)
            });
        }

        /// <summary>
        /// İstenen etkinliği (sahiplik kontrolüyle) ya da varsayılanı döner.
        /// notFound: id verildi ama kullanıcıya ait böyle bir etkinlik yok.
        /// </summary>
        private async Task<(WeddingEvent? Event, bool NotFound)> ResolveEventAsync(Guid? id, string userId, List<AdminEventSummary> events)
        {
            Guid? selected = null;
            if (id.HasValue && id.Value != Guid.Empty)
            {
                if (!events.Any(e => e.Id == id.Value)) return (null, true);
                selected = id.Value;
            }
            else if (Request.Cookies.TryGetValue(CurrentEventCookie, out var raw)
                     && Guid.TryParse(raw, out var remembered)
                     && events.Any(e => e.Id == remembered))
            {
                selected = remembered;
            }
            else
            {
                selected = PickDefaultEvent(events)?.Id;
            }

            if (selected == null) return (null, false);
            var evt = await FindOwnedEventAsync(selected.Value, userId);
            return (evt, false);
        }

        /// <summary>En ilgili etkinlik: yükleme süresi devam eden → en yakın gelecek → en son geçmiş.</summary>
        private static AdminEventSummary? PickDefaultEvent(List<AdminEventSummary> events)
        {
            if (events.Count == 0) return null;
            var today = AppTime.Today;
            return events.Where(e => e.EventDate.Date <= today && today <= e.UploadDeadline).OrderByDescending(e => e.EventDate).FirstOrDefault()
                ?? events.Where(e => e.EventDate.Date > today).OrderBy(e => e.EventDate).FirstOrDefault()
                ?? events.OrderByDescending(e => e.EventDate).First();
        }

        private async Task<List<AdminEventSummary>> GetEventSummariesAsync(string userId)
        {
            var rows = await _context.WeddingEvents.AsNoTracking()
                .Where(e => e.UserId == userId)
                .OrderByDescending(e => e.EventDate)
                .Select(e => new
                {
                    e.Id,
                    e.CoupleName,
                    e.EventDate,
                    e.EventType,
                    e.PlanType,
                    e.ThemeColor,
                    Approved = _context.GuestEntries.Count(g => g.EventId == e.Id && g.IsApproved),
                    Pending = _context.GuestEntries.Count(g => g.EventId == e.Id && !g.IsApproved)
                })
                .ToListAsync();

            var today = AppTime.Today;
            return rows.Select(r =>
            {
                var probe = new WeddingEvent { EventDate = r.EventDate, PlanType = r.PlanType };
                var uploadDeadline = PlanConfig.GetUploadDeadline(probe);
                var storageEnd = PlanConfig.GetStorageEndDate(probe);
                var (text, color) = r.EventDate.Date > today
                    ? ($"{(r.EventDate.Date - today).Days} gün kaldı", "primary")
                    : r.EventDate.Date == today
                        ? ("Bugün", "success")
                        : today <= uploadDeadline
                            ? ("Yükleme açık", "success")
                            : today <= storageEnd
                                ? ("Tamamlandı", "secondary")
                                : ("Süresi doldu", "danger");

                return new AdminEventSummary
                {
                    Id = r.Id,
                    CoupleName = r.CoupleName,
                    EventDate = r.EventDate,
                    EventType = r.EventType,
                    PlanType = r.PlanType,
                    ThemeColor = r.ThemeColor,
                    ApprovedCount = r.Approved,
                    PendingCount = r.Pending,
                    UploadDeadline = uploadDeadline,
                    StorageEndDate = storageEnd,
                    StatusText = text,
                    StatusColor = color
                };
            }).ToList();
        }

        private void SetLayout(WeddingEvent? evt, List<AdminEventSummary> events, string section)
        {
            ViewData[AdminLayoutData.ViewDataKey] = new AdminLayoutData
            {
                CurrentEventId = evt?.Id,
                CurrentEventName = evt?.CoupleName,
                CurrentEventDate = evt?.EventDate,
                CurrentPlan = evt?.PlanType ?? PlanType.Free,
                PendingCount = evt == null ? 0 : events.FirstOrDefault(e => e.Id == evt.Id)?.PendingCount ?? 0,
                ActiveSection = section,
                Events = events,
                SlideshowUrl = evt == null ? null : _urls.GetSlideshowUrl(evt.Slug),
                GuestUrl = evt == null ? null : _urls.GetGuestUrl(evt.Slug)
            };
            ViewData["Title"] ??= evt?.CoupleName;
        }

        private async Task PrepareCreateLayoutAsync(string userId)
        {
            var events = await GetEventSummariesAsync(userId);
            var (current, _) = await ResolveEventAsync(null, userId, events);
            SetLayout(current, events, "Create");
            ViewBag.EventTypes = EventTypeOptions();
        }

        private static List<SelectListItem> EventTypeOptions() =>
            EventTypes.All.Select(t => new SelectListItem(EventTypes.DisplayName(t), t)).ToList();

        private void ValidateEventForm(EventFormViewModelBase model, bool dateChanged)
        {
            if (!EventTypes.IsValid(model.EventType))
                ModelState.AddModelError(nameof(model.EventType), "Geçerli bir etkinlik türü seçin.");

            if (model.EventDate.HasValue && dateChanged)
            {
                var date = model.EventDate.Value.Date;
                var today = AppTime.Today;
                if (date < today.AddYears(-1) || date > today.AddYears(3))
                    ModelState.AddModelError(nameof(model.EventDate), "Lütfen geçerli bir etkinlik tarihi girin (en fazla 3 yıl sonrası).");
            }

            if (model.LogoFile is { Length: > 0 } logo && logo.Length > _fileService.MaxFileSizeBytes)
                ModelState.AddModelError(nameof(model.LogoFile), $"Logo en fazla {_fileService.MaxFileSizeBytes / (1024 * 1024)} MB olabilir.");
        }

        private async Task FillEditDisplayAsync(EditEventViewModel model, WeddingEvent evt)
        {
            var total = await _context.GuestEntries.CountAsync(e => e.EventId == evt.Id);
            var pending = await _context.GuestEntries.CountAsync(e => e.EventId == evt.Id && !e.IsApproved);
            model.Id = evt.Id;
            model.Slug = evt.Slug;
            model.ExistingLogoUrl = evt.LogoUrl;
            model.PlanType = evt.PlanType;
            model.CanUseBranding = PlanConfig.CanUseCustomBranding(evt.PlanType);
            model.TotalUploads = total;
            model.PendingCount = pending;
            model.CanChangeDate = CanChangeEventDate(evt, total);
            model.DateLockReason = model.CanChangeDate ? null : DateLockMessage;
            model.GuestUrl = _urls.GetGuestUrl(evt.Slug);
            ViewBag.EventTypes = EventTypeOptions();
        }

        private async Task<IActionResult> EditEventInvalidAsync(EditEventViewModel model, WeddingEvent evt, string userId)
        {
            var events = await GetEventSummariesAsync(userId);
            // Kaydedilmemiş değişiklikler layout'a yansımasın: veritabanındaki hâli gösterilir.
            var stored = await FindOwnedEventAsync(evt.Id, userId) ?? evt;
            SetLayout(stored, events, "Settings");
            await FillEditDisplayAsync(model, stored);
            if (!model.CanChangeDate) model.EventDate = stored.EventDate.Date;
            return View("EditEvent", model);
        }

        private static string SafeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
            if (cleaned.Length > 40) cleaned = cleaned[..40];
            return string.IsNullOrEmpty(cleaned) ? "Misafir" : cleaned;
        }

        // ---------------------------------------------------------------------
        // QR kartı çizimi
        // ---------------------------------------------------------------------

        private static FontFamily? ResolveFontFamily()
        {
            // Türkçe karakterleri (ş ğ ı İ ö ü ç) destekleyen yaygın yazı tipleri.
            foreach (var name in new[] { "Segoe UI", "Arial", "Helvetica", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Open Sans", "Verdana", "Tahoma" })
            {
                if (SystemFonts.TryGet(name, out var family)) return family;
            }
            var any = SystemFonts.Families.ToList();
            return any.Count > 0 ? any[0] : null;
        }

        private static Font FitFont(FontFamily family, string text, float startSize, float minSize, float maxWidth, FontStyle style)
        {
            for (var size = startSize; size > minSize; size -= 4)
            {
                var font = family.CreateFont(size, style);
                if (TextMeasurer.MeasureSize(text, new TextOptions(font)).Width <= maxWidth) return font;
            }
            return family.CreateFont(minSize, style);
        }

        private static Font CreateFontSafe(FontFamily family, float size, FontStyle style)
        {
            try { return family.CreateFont(size, style); }
            catch { return family.CreateFont(size, FontStyle.Regular); }
        }

        private async Task<byte[]?> RenderQrCardAsync(WeddingEvent evt, string guestUrl, byte[] qrBytes)
        {
            var maybeFamily = ResolveFontFamily();
            if (maybeFamily == null) return null;
            var family = maybeFamily.Value;

            const int width = 1200;
            const int height = 1600;
            const float contentWidth = 1040;
            var tr = new CultureInfo("tr-TR");

            // Tema rengi beyaz zeminde okunmuyorsa (ör. beyaz/açık altın) koyulaştırılmış ton ya da marka moru kullanılır.
            var accent = Color.ParseHex(ThemeColorHelper.ReadableOnWhite(evt.ThemeColor));
            var textDark = Color.ParseHex("#1F1D2B");
            var textMuted = Color.ParseHex("#6B6880");
            var brand = Color.ParseHex(ThemeColorHelper.BrandPurple);

            var showBranding = PlanConfig.CanUseCustomBranding(evt.PlanType);
            Image? logo = null;
            if (showBranding && !string.IsNullOrEmpty(evt.LogoUrl))
            {
                var logoPath = Path.GetFullPath(Path.Combine(_env.WebRootPath, evt.LogoUrl.TrimStart('/', '\\')));
                if (logoPath.StartsWith(Path.GetFullPath(_env.WebRootPath), StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(logoPath))
                {
                    try { logo = await Image.LoadAsync(logoPath); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Logo QR kartına eklenemedi."); }
                }
            }

            using var qrImage = Image.Load(qrBytes);
            using var card = new Image<Rgba32>(width, height);
            try
            {
                var coupleName = evt.CoupleName.Trim();
                if (coupleName.Length > 60) coupleName = coupleName[..57] + "...";

                var headerFont = FitFont(family, "ANILARIMIZI BİZİMLE PAYLAŞIN", 54, 32, contentWidth, FontStyle.Bold);
                var typeFont = CreateFontSafe(family, 34, FontStyle.Bold);
                var namesFont = FitFont(family, coupleName, 96, 56, contentWidth, FontStyle.Bold);
                var dateFont = CreateFontSafe(family, 38, FontStyle.Regular);
                var instructionFont = CreateFontSafe(family, 44, FontStyle.Bold);
                var instruction2Font = CreateFontSafe(family, 38, FontStyle.Regular);
                var displayUrl = guestUrl.Replace("https://", "").Replace("http://", "");
                var urlFont = FitFont(family, displayUrl, 28, 16, contentWidth, FontStyle.Regular);
                var footerFont = CreateFontSafe(family, 30, FontStyle.Bold);

                var namesOptions = new RichTextOptions(namesFont)
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    WrappingLength = contentWidth,
                    Origin = new PointF(width / 2f, 300)
                };
                var namesHeight = TextMeasurer.MeasureSize(coupleName, namesOptions).Height;

                card.Mutate(ctx =>
                {
                    ctx.Fill(Color.White);

                    // Üst şerit
                    ctx.Fill(accent, new RectangularPolygon(0, 0, width, 190));
                    ctx.DrawText(new RichTextOptions(headerFont)
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Origin = new PointF(width / 2f, 95)
                    }, "ANILARIMIZI BİZİMLE PAYLAŞIN", Color.White);

                    // Etkinlik türü
                    ctx.DrawText(new RichTextOptions(typeFont)
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Origin = new PointF(width / 2f, 240)
                    }, EventTypes.DisplayName(evt.EventType).ToUpper(tr), textMuted);

                    // Çift isimleri
                    ctx.DrawText(namesOptions, coupleName, accent);
                    var y = 300 + namesHeight + 24;

                    // Tarih (+ salon adı, Salon Business)
                    var dateLine = evt.EventDate.ToString("d MMMM yyyy, dddd", tr);
                    if (showBranding && !string.IsNullOrWhiteSpace(evt.SalonName)) dateLine += " · " + evt.SalonName.Trim();
                    ctx.DrawText(new RichTextOptions(FitFont(family, dateLine, 38, 24, contentWidth, FontStyle.Regular))
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Origin = new PointF(width / 2f, y)
                    }, dateLine, textMuted);
                    y += 70;

                    // QR kodu (çerçeveli)
                    var qrSize = (int)Math.Clamp(1290 - y - 40, 520, 760);
                    var qrX = (width - qrSize) / 2;
                    var qrY = (int)y + 20;
                    qrImage.Mutate(q => q.Resize(qrSize, qrSize));
                    ctx.Draw(accent, 6, new RectangularPolygon(qrX - 22, qrY - 22, qrSize + 44, qrSize + 44));
                    ctx.DrawImage(qrImage, new Point(qrX, qrY), 1f);
                    var below = qrY + qrSize + 60;

                    // Talimat
                    ctx.DrawText(new RichTextOptions(instructionFont)
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Origin = new PointF(width / 2f, below)
                    }, "Telefonunuzun kamerasıyla okutun", textDark);
                    ctx.DrawText(new RichTextOptions(instruction2Font)
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Origin = new PointF(width / 2f, below + 60)
                    }, "fotoğraf ve anılarınızı bizimle paylaşın", textMuted);

                    // Elle girilebilecek adres
                    ctx.DrawText(new RichTextOptions(urlFont)
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Origin = new PointF(width / 2f, below + 130)
                    }, displayUrl, textMuted);

                    // Alt bilgi: Salon Business'ta salon logosu/adı, diğer planlarda KarWed
                    if (logo != null)
                    {
                        logo.Mutate(l => l.Resize(new ResizeOptions { Size = new Size(300, 60), Mode = ResizeMode.Max }));
                        ctx.DrawImage(logo, new Point((width - logo.Width) / 2, height - 22 - logo.Height), 1f);
                    }
                    else if (showBranding && !string.IsNullOrWhiteSpace(evt.SalonName))
                    {
                        ctx.DrawText(new RichTextOptions(FitFont(family, evt.SalonName.Trim(), 30, 18, contentWidth, FontStyle.Bold))
                        {
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Origin = new PointF(width / 2f, height - 70)
                        }, evt.SalonName.Trim(), accent);
                    }
                    else
                    {
                        ctx.DrawText(new RichTextOptions(footerFont)
                        {
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Origin = new PointF(width / 2f, height - 70)
                        }, "KarWed", brand);
                    }
                });
            }
            finally
            {
                logo?.Dispose();
            }

            using var ms = new MemoryStream();
            await card.SaveAsPngAsync(ms);
            return ms.ToArray();
        }
    }
}
