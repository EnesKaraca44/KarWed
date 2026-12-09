using System.Globalization;
using System.Security.Claims;
using dugunsalonu.Data;
using dugunsalonu.Models;
using dugunsalonu.Services;
using dugunsalonu.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Controllers
{
    /// <summary>
    /// İlk etkinlik kurulumu: Welcome → SelectType → EventDetails → CompleteSetup.
    /// Seçilen etkinlik türü adımlar boyunca query string / gizli alanla taşınır.
    /// </summary>
    [Authorize]
    public class OnboardingController : Controller
    {
        private static readonly CultureInfo Tr = new("tr-TR");

        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<OnboardingController> _logger;

        public OnboardingController(ApplicationDbContext context, IWebHostEnvironment env, ILogger<OnboardingController> logger)
        {
            _context = context;
            _env = env;
            _logger = logger;
        }

        private string? CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

        [HttpGet]
        public async Task<IActionResult> Welcome()
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var pending = await PlanService.GetPendingPaymentAsync(_context, userId);
            var model = new OnboardingWelcomeViewModel
            {
                DisplayName = GetGreetingName(),
                HasEvents = await _context.WeddingEvents.AnyAsync(e => e.UserId == userId),
                PendingPlan = pending?.Plan,
                IsDevelopment = _env.IsDevelopment()
            };
            return View(model);
        }

        [HttpGet]
        public IActionResult SelectType(string? type)
        {
            ViewData["SelectedType"] = EventTypes.IsValid(type) ? type : null;
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> EventDetails(string? type)
        {
            if (!EventTypes.IsValid(type)) return RedirectToAction(nameof(SelectType));

            await SetPendingPlanAsync();
            return View(new OnboardingViewModel { EventType = type! });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CompleteSetup(OnboardingViewModel model)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            if (!EventTypes.IsValid(model.EventType))
            {
                // Tür bilgisi bozulmuşsa kullanıcıyı tür seçimine geri gönder
                return RedirectToAction(nameof(SelectType));
            }

            model.CoupleName = (model.CoupleName ?? string.Empty).Trim();
            if (model.CoupleName.Length is > 0 and < 2)
            {
                ModelState.AddModelError(nameof(model.CoupleName), "En az 2 karakter girin.");
            }

            var today = AppTime.Today;
            if (model.EventDate.HasValue)
            {
                var date = model.EventDate.Value.Date;
                if (date < today.AddDays(-1))
                    ModelState.AddModelError(nameof(model.EventDate), "Etkinlik tarihi geçmişte olamaz (en fazla 1 gün önce).");
                else if (date > today.AddYears(3))
                    ModelState.AddModelError(nameof(model.EventDate), "Etkinlik tarihi en fazla 3 yıl sonrası olabilir.");
            }

            if (!ModelState.IsValid)
            {
                await SetPendingPlanAsync();
                return View(nameof(EventDetails), model);
            }

            // Çift tıklama / yenileme koruması: aynı isimle az önce oluşturulmuş etkinlik varsa tekrar oluşturma
            var recentThreshold = AppTime.Now.AddSeconds(-30);
            var duplicate = await _context.WeddingEvents
                .AnyAsync(e => e.UserId == userId && e.CoupleName == model.CoupleName && e.CreatedAt >= recentThreshold);
            if (duplicate)
            {
                return RedirectToAction("Index", "Admin");
            }

            var newEvent = new WeddingEvent
            {
                Id = Guid.NewGuid(),
                CoupleName = model.CoupleName,
                EventDate = model.EventDate!.Value.Date,
                EventType = model.EventType,
                ThemeColor = model.ThemeColor.ToUpperInvariant(),
                Slug = await SlugHelper.GenerateUniqueAsync(_context, model.CoupleName),
                UserId = userId,
                CreatedAt = AppTime.Now
            };
            // Etkinlik oluşturulmadan önce satın alınmış (henüz bağlanmamış) plan varsa bu etkinliğe bağlanır.
            newEvent.PlanType = await PlanService.ClaimPendingPlanAsync(_context, userId, newEvent.Id);

            _context.WeddingEvents.Add(newEvent);
            await _context.SaveChangesAsync();

            _logger.LogInformation("Onboarding: etkinlik oluşturuldu. EventId: {EventId}, Plan: {Plan}", newEvent.Id, newEvent.PlanType);

            TempData["SuccessMessage"] = PlanConfig.IsPaid(newEvent.PlanType)
                ? $"Etkinliğiniz oluşturuldu ve {PlanConfig.DisplayName(newEvent.PlanType)} planınız bu etkinliğe tanımlandı. QR kodunuz hazır!"
                : "Etkinliğiniz oluşturuldu. QR kodunuz hazır!";

            return RedirectToAction("Index", "Admin", new { id = newEvent.Id });
        }

        /// <summary>
        /// YALNIZCA GELİŞTİRME: kullanıcının etkinliklerini (ve misafir içeriklerini) silip onboarding'i tekrar test etmeyi sağlar.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reset([FromServices] IFileService fileService)
        {
            if (!_env.IsDevelopment()) return NotFound();

            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var events = await _context.WeddingEvents.Where(e => e.UserId == userId).ToListAsync();
            var eventIds = events.Select(e => e.Id).ToList();
            var entries = await _context.GuestEntries.Where(g => eventIds.Contains(g.EventId)).ToListAsync();

            foreach (var entry in entries)
            {
                fileService.DeleteFile(entry.PhotoPath);
                fileService.DeleteFile(entry.ThumbnailPath);
            }
            foreach (var evt in events)
            {
                fileService.DeleteFile(evt.LogoUrl);
            }

            _context.WeddingEvents.RemoveRange(events); // misafir kayıtları cascade ile silinir
            await _context.SaveChangesAsync();

            TempData["OnboardingMessage"] = "Geliştirme: etkinlikleriniz silindi.";
            return RedirectToAction(nameof(Welcome));
        }

        // ------------------------------------------------------------------

        private async Task SetPendingPlanAsync()
        {
            var userId = CurrentUserId;
            if (userId == null) return;
            var pending = await PlanService.GetPendingPaymentAsync(_context, userId);
            ViewData["PendingPlan"] = pending?.Plan;
        }

        /// <summary>
        /// Selamlama adı: Google'dan gelen ad (varsa), yoksa e-postanın @ öncesindeki ilk kelime.
        /// Anlamlı bir ad çıkarılamazsa null (nötr selamlama).
        /// </summary>
        private string? GetGreetingName()
        {
            var givenName = User.FindFirstValue(ClaimTypes.GivenName);
            if (!string.IsNullOrWhiteSpace(givenName)) return Capitalize(givenName.Trim());

            var name = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(name)) return null;

            var local = name.Split('@')[0];
            var first = local.Split(new[] { '.', '_', '-', '+' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (first == null) return null;

            first = new string(first.Where(char.IsLetter).ToArray());
            if (first.Length < 2 || first.Length > 20) return null;
            return Capitalize(first);
        }

        private static string Capitalize(string value)
        {
            var lower = value.ToLower(Tr);
            return char.ToUpper(lower[0], Tr) + lower[1..];
        }
    }
}
