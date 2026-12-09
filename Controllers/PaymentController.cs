using System.Security.Claims;
using System.Security.Cryptography;
using dugunsalonu.Data;
using dugunsalonu.Models;
using dugunsalonu.Services;
using dugunsalonu.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Controllers
{
    /// <summary>
    /// Plan satın alma. Şu an gerçek bir ödeme sağlayıcısı entegre DEĞİLDİR:
    /// - Payments:SimulationEnabled = true  → açıkça "Demo modu" olarak işaretli test ödemesi (gerçek tahsilat yok).
    /// - Payments:SimulationEnabled = false → kart formu gösterilmez; kullanıcı satın almak için destek adresine yönlendirilir.
    /// Kurallar: bir ödeme TEK bir etkinliğe uygulanır, etkinlik planı asla düşürülmez, her deneme PaymentRecord olarak saklanır,
    /// kart numarası / CVC hiçbir zaman loglanmaz, saklanmaz veya sayfaya geri yazılmaz.
    /// </summary>
    [Authorize]
    public class PaymentController : Controller
    {
        private const string SimulationProvider = "Simulation";

        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly ILogger<PaymentController> _logger;

        public PaymentController(ApplicationDbContext context, IConfiguration configuration, ILogger<PaymentController> logger)
        {
            _context = context;
            _configuration = configuration;
            _logger = logger;
        }

        private bool SimulationEnabled => _configuration.GetValue<bool>("Payments:SimulationEnabled");
        private string SupportEmail => _configuration["App:SupportEmail"] ?? "destek@karwed.com";
        private string? CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

        private IActionResult RedirectToPricing() =>
            Redirect(Url.Action("Index", "Home", null, null, null, "fiyatlandirma") ?? "/#fiyatlandirma");

        // GET: /Payment/Checkout?plan=Pro&eventId=...
        [HttpGet]
        public async Task<IActionResult> Checkout(string? plan, Guid? eventId)
        {
            if (!PlanConfig.IsPaidPlanName(plan)) return RedirectToPricing();

            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            var model = new PaymentViewModel { Plan = plan!, EventId = eventId };
            await PopulateAsync(model, userId);

            // Ön seçim: istenen etkinlik yükseltilebiliyorsa onu, yoksa yükseltilebilir tek etkinlik varsa onu seç.
            if (model.EventId.HasValue && !model.Events.Any(e => e.Id == model.EventId && e.CanUpgrade))
            {
                model.EventId = null;
            }
            if (!model.EventId.HasValue)
            {
                var upgradable = model.Events.Where(e => e.CanUpgrade).ToList();
                if (upgradable.Count == 1) model.EventId = upgradable[0].Id;
            }

            return View(model);
        }

        // POST: /Payment/ProcessPayment
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ProcessPayment(PaymentViewModel model)
        {
            if (!PlanConfig.IsPaidPlanName(model.Plan)) return RedirectToPricing();

            var userId = CurrentUserId;
            if (userId == null) return Challenge();

            // Online ödeme kapalıyken kart bilgisi hiç işlenmez.
            if (!SimulationEnabled)
            {
                return RedirectToAction(nameof(Checkout), new { plan = model.Plan, eventId = model.EventId });
            }

            await PopulateAsync(model, userId);
            var plan = model.PlanType;

            // ----- Etkinlik seçimi (plan yalnızca TEK etkinliğe uygulanır) -----
            WeddingEvent? targetEvent = null;
            if (model.HasEvents)
            {
                if (!model.EventId.HasValue)
                {
                    ModelState.AddModelError(nameof(model.EventId), "Lütfen planın uygulanacağı etkinliği seçin.");
                }
                else
                {
                    // Sahiplik kontrolü: yalnızca kullanıcının kendi etkinliği
                    targetEvent = await _context.WeddingEvents
                        .FirstOrDefaultAsync(e => e.Id == model.EventId.Value && e.UserId == userId);

                    if (targetEvent == null)
                    {
                        ModelState.AddModelError(nameof(model.EventId), "Seçilen etkinlik bulunamadı.");
                    }
                    else if (PlanRank.Of(targetEvent.PlanType) >= PlanRank.Of(plan))
                    {
                        // Çift gönderim: az önce bu etkinlik için başarılı ödeme yapıldıysa sonucunu göster.
                        var recent = await FindRecentPaymentAsync(userId, plan, targetEvent.Id);
                        if (recent != null) return RedirectToAction(nameof(Success), new { id = recent.Id });

                        ModelState.AddModelError(nameof(model.EventId),
                            $"Bu etkinlik zaten {PlanConfig.DisplayName(targetEvent.PlanType)} planında. Planlar düşürülemez.");
                    }
                }
            }
            else
            {
                model.EventId = null;
                var recent = await FindRecentPaymentAsync(userId, plan, null);
                if (recent != null) return RedirectToAction(nameof(Success), new { id = recent.Id });
            }

            // ----- Kart doğrulama (yalnızca demo modunda; gerçek tahsilat yapılmaz) -----
            var digits = new string((model.CardNumber ?? string.Empty).Where(char.IsDigit).ToArray());
            if (!string.IsNullOrEmpty(model.CardNumber))
            {
                if (digits.Length < 15 || digits.Length > 16 || !IsValidLuhn(digits))
                    ModelState.AddModelError(nameof(model.CardNumber), "Geçersiz kart numarası.");
            }
            if (!string.IsNullOrEmpty(model.ExpiryDate) && ModelState.GetFieldValidationState(nameof(model.ExpiryDate)) != Microsoft.AspNetCore.Mvc.ModelBinding.ModelValidationState.Invalid
                && !IsValidExpiryDate(model.ExpiryDate))
            {
                ModelState.AddModelError(nameof(model.ExpiryDate), "Kartın son kullanma tarihi geçmiş.");
            }

            if (!ModelState.IsValid)
            {
                return CheckoutWithErrors(model);
            }

            var payment = new PaymentRecord
            {
                UserId = userId,
                EventId = targetEvent?.Id,
                Plan = plan,
                Amount = PlanConfig.GetPriceAmount(model.Plan),
                Currency = "TRY",
                Provider = SimulationProvider,
                ProviderReference = "SIM-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)),
                Status = PaymentStatus.Succeeded,
                CardLast4 = digits[^4..],
                CreatedAt = AppTime.Now,
                AppliedAt = targetEvent != null ? AppTime.Now : null
            };
            _context.PaymentRecords.Add(payment);

            if (targetEvent != null)
            {
                targetEvent.PlanType = plan;
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "Ödeme kaydı oluşturulamadı. User: {UserId}, Plan: {Plan}", userId, plan);
                ModelState.AddModelError(string.Empty, "Ödeme kaydedilirken bir sorun oluştu. Lütfen tekrar deneyin.");
                return CheckoutWithErrors(model);
            }

            // Kart verisi asla loglanmaz.
            _logger.LogInformation("Demo ödeme tamamlandı. Payment: {PaymentId}, User: {UserId}, Plan: {Plan}, Event: {EventId}",
                payment.Id, userId, plan, payment.EventId);

            return RedirectToAction(nameof(Success), new { id = payment.Id });
        }

        // GET: /Payment/Success/{id}
        [HttpGet]
        public async Task<IActionResult> Success(Guid? id)
        {
            var userId = CurrentUserId;
            if (userId == null) return Challenge();
            if (!id.HasValue) return RedirectToAction("Index", "Admin");

            var payment = await _context.PaymentRecords
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == id.Value && p.UserId == userId && p.Status == PaymentStatus.Succeeded);
            if (payment == null) return NotFound();

            string? eventName = null;
            if (payment.EventId.HasValue)
            {
                eventName = await _context.WeddingEvents
                    .Where(e => e.Id == payment.EventId.Value && e.UserId == userId)
                    .Select(e => e.CoupleName)
                    .FirstOrDefaultAsync();
            }

            var model = new PaymentSuccessViewModel
            {
                PaymentId = payment.Id,
                Plan = payment.Plan,
                Amount = payment.Amount,
                CardLast4 = payment.CardLast4,
                CreatedAt = payment.CreatedAt,
                IsSimulation = payment.Provider == SimulationProvider,
                EventId = payment.EventId,
                EventName = eventName
            };
            return View(model);
        }

        // ------------------------------------------------------------------

        /// <summary>Formdan bağlanmayan görüntüleme verilerini doldurur.</summary>
        private async Task PopulateAsync(PaymentViewModel model, string userId)
        {
            var plan = model.PlanType;
            var events = await _context.WeddingEvents
                .AsNoTracking()
                .Where(e => e.UserId == userId)
                .OrderByDescending(e => e.EventDate)
                .Select(e => new { e.Id, e.CoupleName, e.EventDate, e.PlanType })
                .ToListAsync();

            model.Events = events.Select(e => new CheckoutEventOption
            {
                Id = e.Id,
                Name = e.CoupleName,
                EventDate = e.EventDate,
                CurrentPlan = e.PlanType,
                CanUpgrade = PlanRank.Of(e.PlanType) < PlanRank.Of(plan)
            }).ToList();

            model.SimulationEnabled = SimulationEnabled;
            model.SupportEmail = SupportEmail;
            model.PendingPlan = (await PlanService.GetPendingPaymentAsync(_context, userId))?.Plan;
        }

        /// <summary>
        /// Hatalı formu yeniden gösterir. Kart numarası ve CVC hata mesajları korunarak ModelState'ten
        /// silinir; böylece girilen değerler HTML'e geri yazılmaz.
        /// </summary>
        private IActionResult CheckoutWithErrors(PaymentViewModel model)
        {
            foreach (var key in new[] { nameof(PaymentViewModel.CardNumber), nameof(PaymentViewModel.Cvc) })
            {
                var errors = ModelState.TryGetValue(key, out var entry)
                    ? entry.Errors.Select(e => e.ErrorMessage).ToList()
                    : new List<string>();
                ModelState.Remove(key);
                foreach (var error in errors) ModelState.AddModelError(key, error);
            }
            model.CardNumber = string.Empty;
            model.Cvc = string.Empty;
            return View(nameof(Checkout), model);
        }

        private Task<PaymentRecord?> FindRecentPaymentAsync(string userId, PlanType plan, Guid? eventId)
        {
            var since = AppTime.Now.AddMinutes(-2);
            return _context.PaymentRecords
                .AsNoTracking()
                .Where(p => p.UserId == userId && p.Plan == plan && p.EventId == eventId
                            && p.Status == PaymentStatus.Succeeded && p.CreatedAt >= since)
                .OrderByDescending(p => p.CreatedAt)
                .FirstOrDefaultAsync();
        }

        private static bool IsValidLuhn(string digits)
        {
            int sum = 0;
            bool alternate = false;
            for (int i = digits.Length - 1; i >= 0; i--)
            {
                int n = digits[i] - '0';
                if (alternate)
                {
                    n *= 2;
                    if (n > 9) n -= 9;
                }
                sum += n;
                alternate = !alternate;
            }
            return sum % 10 == 0;
        }

        /// <summary>AA/YY. Kart, belirtilen ayın SON gününün sonuna kadar geçerlidir.</summary>
        private static bool IsValidExpiryDate(string expiryDate)
        {
            var parts = expiryDate.Split('/');
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], out int month) || !int.TryParse(parts[1], out int year)) return false;
            if (month < 1 || month > 12) return false;

            year += 2000;
            var firstDayAfterExpiry = new DateTime(year, month, 1).AddMonths(1);
            var today = AppTime.Today;
            return today < firstDayAfterExpiry && firstDayAfterExpiry <= today.AddYears(21);
        }
    }
}
