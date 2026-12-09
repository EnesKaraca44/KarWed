using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using dugunsalonu.Data;
using dugunsalonu.Services;
using dugunsalonu.ViewModels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Controllers
{
    /// <summary>
    /// Giriş / kayıt / Google ile giriş / şifre sıfırlama / e-posta doğrulama / hesap ayarları ve hesap silme.
    /// Bilgilendirme mesajları TempData["AccountStatus"] (başarılı) ve TempData["AccountError"] (hata) ile
    /// hesap sayfalarında gösterilir.
    /// </summary>
    [Authorize]
    public class AccountController : Controller
    {
        private const string StatusKey = "AccountStatus";
        private const string ErrorKey = "AccountError";
        private const string DeleteKeyword = "SİL";

        private readonly SignInManager<IdentityUser> _signInManager;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ApplicationDbContext _context;
        private readonly IAppEmailSender _emailSender;
        private readonly IFileService _fileService;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AccountController> _logger;

        public AccountController(
            SignInManager<IdentityUser> signInManager,
            UserManager<IdentityUser> userManager,
            ApplicationDbContext context,
            IAppEmailSender emailSender,
            IFileService fileService,
            IWebHostEnvironment environment,
            IConfiguration configuration,
            ILogger<AccountController> logger)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _context = context;
            _emailSender = emailSender;
            _fileService = fileService;
            _environment = environment;
            _configuration = configuration;
            _logger = logger;
        }

        // =====================================================================
        // Giriş
        // =====================================================================

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Login(string? returnUrl = null)
        {
            if (_signInManager.IsSignedIn(User))
            {
                var current = await _userManager.GetUserAsync(User);
                if (current != null) return await RedirectAfterSignInAsync(current, returnUrl);
            }

            ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
            return View(new LoginViewModel());
        }

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
        {
            returnUrl = SafeReturnUrl(returnUrl);
            ViewData["ReturnUrl"] = returnUrl;

            if (!ModelState.IsValid) return View(model);

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user == null)
            {
                ModelState.AddModelError(string.Empty, "E-posta adresi veya şifre hatalı.");
                return View(model);
            }

            var result = await _signInManager.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded)
            {
                return await RedirectAfterSignInAsync(user, returnUrl);
            }
            if (result.IsLockedOut)
            {
                return RedirectToAction(nameof(Lockout));
            }
            if (result.IsNotAllowed)
            {
                ModelState.AddModelError(string.Empty, "Giriş yapabilmek için önce e-posta adresinizi doğrulamanız gerekiyor.");
                return View(model);
            }

            if (!await _userManager.HasPasswordAsync(user))
            {
                // Hesap Google ile oluşturulmuş, şifresi yok
                ModelState.AddModelError(string.Empty,
                    "Bu hesap Google ile oluşturulmuş. \"Google ile devam et\" butonunu kullanın veya \"Şifremi unuttum\" ile bir şifre belirleyin.");
                return View(model);
            }

            ModelState.AddModelError(string.Empty, "E-posta adresi veya şifre hatalı.");
            return View(model);
        }

        // =====================================================================
        // Kayıt
        // =====================================================================

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Register(string? returnUrl = null)
        {
            if (_signInManager.IsSignedIn(User))
            {
                var current = await _userManager.GetUserAsync(User);
                if (current != null) return await RedirectAfterSignInAsync(current, returnUrl);
            }

            ViewData["ReturnUrl"] = SafeReturnUrl(returnUrl);
            return View(new RegisterViewModel());
        }

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Register(RegisterViewModel model, string? returnUrl = null)
        {
            returnUrl = SafeReturnUrl(returnUrl);
            ViewData["ReturnUrl"] = returnUrl;

            if (!ModelState.IsValid) return View(model);

            var email = model.Email.Trim();
            var user = new IdentityUser { UserName = email, Email = email };
            var result = await _userManager.CreateAsync(user, model.Password);

            if (!result.Succeeded)
            {
                AddIdentityErrors(result, nameof(RegisterViewModel.Password), nameof(RegisterViewModel.Email));
                return View(model);
            }

            _logger.LogInformation("Yeni kullanıcı kaydı: {UserId}", user.Id);

            // Doğrulama e-postası (giriş için zorunlu değil; Google hesabı bağlama ve hesap güvenliği için)
            await TrySendConfirmationEmailAsync(user);

            await _signInManager.SignInAsync(user, isPersistent: false);
            return await RedirectAfterSignInAsync(user, returnUrl);
        }

        // =====================================================================
        // Çıkış
        // =====================================================================

        [HttpPost]
        [AllowAnonymous]
        [IgnoreAntiforgeryToken] // Süresi dolmuş oturumdan çıkış 400 vermesin; çıkışta CSRF riski yoktur.
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            return RedirectToAction("Index", "Home");
        }

        // =====================================================================
        // Google ile giriş
        // =====================================================================

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ExternalLogin(string provider, string? returnUrl = null)
        {
            returnUrl = SafeReturnUrl(returnUrl);
            if (!await IsExternalSchemeAvailableAsync(provider))
            {
                TempData[ErrorKey] = "Bu giriş yöntemi şu anda kullanılamıyor.";
                return RedirectToAction(nameof(Login), new { returnUrl });
            }

            var redirectUrl = Url.Action(nameof(ExternalLoginCallback), "Account", new { returnUrl });
            var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
            return Challenge(properties, provider);
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ExternalLoginCallback(string? returnUrl = null, string? remoteError = null)
        {
            returnUrl = SafeReturnUrl(returnUrl);

            if (!string.IsNullOrEmpty(remoteError))
            {
                _logger.LogWarning("Harici giriş hatası: {Error}", remoteError);
                TempData[ErrorKey] = "Google ile giriş tamamlanamadı (iptal edilmiş olabilir). Lütfen tekrar deneyin.";
                return RedirectToAction(nameof(Login), new { returnUrl });
            }

            var info = await _signInManager.GetExternalLoginInfoAsync();
            if (info == null)
            {
                TempData[ErrorKey] = "Google oturum bilgisi alınamadı. Lütfen tekrar deneyin.";
                return RedirectToAction(nameof(Login), new { returnUrl });
            }

            // 1) Bu Google hesabı zaten bir kullanıcıya bağlıysa doğrudan giriş
            var signIn = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: true);
            if (signIn.Succeeded)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                var linkedUser = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
                if (linkedUser != null) return await RedirectAfterSignInAsync(linkedUser, returnUrl);
                return RedirectToAction("Index", "Admin");
            }
            if (signIn.IsLockedOut)
            {
                return RedirectToAction(nameof(Lockout));
            }

            var email = info.Principal.FindFirstValue(ClaimTypes.Email)?.Trim();
            if (string.IsNullOrEmpty(email))
            {
                TempData[ErrorKey] = "Google hesabınızdan e-posta adresi alınamadı. Lütfen e-posta ile kayıt olun.";
                return RedirectToAction(nameof(Login), new { returnUrl });
            }

            // Google yalnızca doğrulanmış e-postaları döndürür; sağlayıcı açıkça "doğrulanmadı" diyorsa bağlamayız.
            var emailVerifiedClaim = info.Principal.FindFirstValue("email_verified");
            if (string.Equals(emailVerifiedClaim, "false", StringComparison.OrdinalIgnoreCase))
            {
                TempData[ErrorKey] = "Google hesabınızın e-posta adresi doğrulanmamış. Lütfen önce Google hesabınızı doğrulayın.";
                return RedirectToAction(nameof(Login), new { returnUrl });
            }

            // 2) Aynı e-postayla (şifreyle) açılmış bir hesap varsa Google girişini o hesaba bağla
            var existing = await _userManager.FindByEmailAsync(email);
            if (existing != null)
            {
                if (await _userManager.IsLockedOutAsync(existing))
                {
                    return RedirectToAction(nameof(Lockout));
                }

                var addLogin = await _userManager.AddLoginAsync(existing, info);
                if (!addLogin.Succeeded)
                {
                    TempData[ErrorKey] = "Google hesabınız mevcut hesabınıza bağlanamadı: " + JoinErrors(addLogin);
                    return RedirectToAction(nameof(Login), new { returnUrl });
                }

                if (!existing.EmailConfirmed)
                {
                    // E-posta sahipliği daha önce hiç kanıtlanmamıştı; Google bunu kanıtladı.
                    // Hesabı başkası bu adresle önceden açmış olabileceği için (hesap ele geçirme önlemi)
                    // eski şifre kaldırılır; kullanıcı dilerse Hesap Ayarları'ndan yeni şifre belirler.
                    existing.EmailConfirmed = true;
                    await _userManager.UpdateAsync(existing);
                    if (await _userManager.HasPasswordAsync(existing))
                    {
                        await _userManager.RemovePasswordAsync(existing); // güvenlik damgasını da yeniler
                        TempData[StatusKey] = "Google hesabınız bağlandı. Güvenliğiniz için doğrulanmamış eski şifre kaldırıldı; dilerseniz Hesap Ayarları'ndan yeni şifre belirleyebilirsiniz.";
                    }
                }

                _logger.LogInformation("Google girişi mevcut hesaba bağlandı: {UserId}", existing.Id);
                await _signInManager.SignInAsync(existing, isPersistent: false, info.LoginProvider);
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return await RedirectAfterSignInAsync(existing, returnUrl);
            }

            // 3) Yeni kullanıcı oluştur
            var user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true };
            var create = await _userManager.CreateAsync(user);
            if (create.Succeeded)
            {
                create = await _userManager.AddLoginAsync(user, info);
                if (create.Succeeded)
                {
                    _logger.LogInformation("Google ile yeni kullanıcı: {UserId}", user.Id);
                    await _signInManager.SignInAsync(user, isPersistent: false, info.LoginProvider);
                    await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                    return await RedirectAfterSignInAsync(user, returnUrl);
                }
                // Yarım kalan kullanıcıyı temizle
                await _userManager.DeleteAsync(user);
            }

            TempData[ErrorKey] = "Google ile hesap oluşturulamadı: " + JoinErrors(create);
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        // =====================================================================
        // Şifremi unuttum / sıfırlama
        // =====================================================================

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPassword(string? email = null)
        {
            return View(new ForgotPasswordViewModel { Email = email ?? string.Empty });
        }

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user?.Email != null)
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
                var link = AbsoluteActionUrl(nameof(ResetPassword), new { email = user.Email, code });

                try
                {
                    await _emailSender.SendAsync(user.Email, "KarWed şifre sıfırlama",
                        BuildEmail("Şifrenizi sıfırlayın",
                            "KarWed hesabınız için şifre sıfırlama talebi aldık. Yeni şifre belirlemek için aşağıdaki butona tıklayın. Bağlantı 3 saat geçerlidir.",
                            "Şifremi sıfırla", link,
                            "Bu talebi siz yapmadıysanız bu e-postayı yok sayabilirsiniz; şifreniz değişmez."));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Şifre sıfırlama e-postası gönderilemedi: {UserId}", user.Id);
                }

                // Yalnızca geliştirme ortamında ve SMTP ayarlı değilken: test için bağlantıyı ekranda göster.
                if (_environment.IsDevelopment() && !_emailSender.IsConfigured)
                {
                    TempData["DevResetLink"] = link;
                }
            }

            // Hesap var/yok bilgisini sızdırmamak için her durumda aynı sayfa
            return RedirectToAction(nameof(ForgotPasswordConfirmation));
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPasswordConfirmation()
        {
            var model = new ForgotPasswordConfirmationViewModel();
            if (_environment.IsDevelopment() && TempData["DevResetLink"] is string link)
            {
                model.DevelopmentResetLink = link;
            }
            return View(model);
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPassword(string? email = null, string? code = null)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                TempData[ErrorKey] = "Şifre sıfırlama bağlantısı eksik veya hatalı. Lütfen yeni bir bağlantı isteyin.";
                return RedirectToAction(nameof(ForgotPassword));
            }

            return View(new ResetPasswordViewModel { Email = email ?? string.Empty, Code = code });
        }

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user == null)
            {
                // Hesabın var olup olmadığını belli etme
                return RedirectToAction(nameof(ResetPasswordConfirmation));
            }

            string token;
            try
            {
                token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(model.Code));
            }
            catch (FormatException)
            {
                ModelState.AddModelError(string.Empty, "Şifre sıfırlama bağlantısı geçersiz. Lütfen yeni bir bağlantı isteyin.");
                return View(model);
            }

            var result = await _userManager.ResetPasswordAsync(user, token, model.Password);
            if (!result.Succeeded)
            {
                AddIdentityErrors(result, nameof(ResetPasswordViewModel.Password), nameof(ResetPasswordViewModel.Email));
                return View(model);
            }

            // Bağlantı e-postaya geldiği için adres sahipliği kanıtlandı; kilit varsa kaldır.
            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await _userManager.UpdateAsync(user);
            }
            await _userManager.ResetAccessFailedCountAsync(user);
            await _userManager.SetLockoutEndDateAsync(user, null);

            _logger.LogInformation("Şifre sıfırlandı: {UserId}", user.Id);
            return RedirectToAction(nameof(ResetPasswordConfirmation));
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPasswordConfirmation() => View();

        // =====================================================================
        // E-posta doğrulama
        // =====================================================================

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ConfirmEmail(string? userId = null, string? code = null)
        {
            var model = new ConfirmEmailViewModel();
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(code)) return View(model);

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) return View(model);

            try
            {
                var token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
                var result = await _userManager.ConfirmEmailAsync(user, token);
                model.Succeeded = result.Succeeded;
            }
            catch (FormatException)
            {
                model.Succeeded = false;
            }

            return View(model);
        }

        [HttpPost]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> SendVerificationEmail()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (user.EmailConfirmed)
            {
                TempData[StatusKey] = "E-posta adresiniz zaten doğrulanmış.";
            }
            else if (await TrySendConfirmationEmailAsync(user))
            {
                TempData[StatusKey] = _emailSender.IsConfigured
                    ? "Doğrulama bağlantısı e-posta adresinize gönderildi."
                    : "E-posta gönderimi yapılandırılmadığı için doğrulama bağlantısı gönderilemedi (yalnızca sunucu günlüğüne yazıldı).";
            }
            else
            {
                TempData[ErrorKey] = "Doğrulama e-postası gönderilemedi. Lütfen daha sonra tekrar deneyin.";
            }

            return RedirectToAction(nameof(Settings));
        }

        // =====================================================================
        // Erişim engeli / kilit
        // =====================================================================

        [HttpGet]
        [AllowAnonymous]
        public IActionResult AccessDenied(string? returnUrl = null) => View();

        [HttpGet]
        [AllowAnonymous]
        public IActionResult Lockout() => View();

        // =====================================================================
        // Hesap ayarları
        // =====================================================================

        [HttpGet]
        public async Task<IActionResult> Settings()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            return View(await BuildSettingsModelAsync(user));
        }

        [HttpPost]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ChangePassword([Bind(Prefix = nameof(AccountSettingsViewModel.ChangePassword))] ChangePasswordViewModel model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (!await _userManager.HasPasswordAsync(user))
            {
                return RedirectToAction(nameof(Settings));
            }

            const string prefix = nameof(AccountSettingsViewModel.ChangePassword) + ".";
            if (ModelState.IsValid)
            {
                var result = await _userManager.ChangePasswordAsync(user, model.OldPassword, model.NewPassword);
                if (result.Succeeded)
                {
                    await _signInManager.RefreshSignInAsync(user);
                    _logger.LogInformation("Şifre değiştirildi: {UserId}", user.Id);
                    TempData[StatusKey] = "Şifreniz başarıyla değiştirildi.";
                    return RedirectToAction(nameof(Settings));
                }

                foreach (var error in result.Errors)
                {
                    var key = error.Code == nameof(IdentityErrorDescriber.PasswordMismatch)
                        ? prefix + nameof(ChangePasswordViewModel.OldPassword)
                        : error.Code.StartsWith("Password", StringComparison.Ordinal)
                            ? prefix + nameof(ChangePasswordViewModel.NewPassword)
                            : string.Empty;
                    ModelState.AddModelError(key, error.Description);
                }
            }

            var vm = await BuildSettingsModelAsync(user);
            vm.ChangePassword = new ChangePasswordViewModel(); // şifreleri geri doldurma
            vm.ActiveSection = "password";
            return View(nameof(Settings), vm);
        }

        [HttpPost]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> SetPassword([Bind(Prefix = nameof(AccountSettingsViewModel.SetPassword))] SetPasswordViewModel model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (await _userManager.HasPasswordAsync(user))
            {
                return RedirectToAction(nameof(Settings));
            }

            const string prefix = nameof(AccountSettingsViewModel.SetPassword) + ".";
            if (ModelState.IsValid)
            {
                var result = await _userManager.AddPasswordAsync(user, model.NewPassword);
                if (result.Succeeded)
                {
                    await _signInManager.RefreshSignInAsync(user);
                    TempData[StatusKey] = "Şifreniz belirlendi. Artık e-posta ve şifrenizle de giriş yapabilirsiniz.";
                    return RedirectToAction(nameof(Settings));
                }

                foreach (var error in result.Errors)
                {
                    var key = error.Code.StartsWith("Password", StringComparison.Ordinal)
                        ? prefix + nameof(SetPasswordViewModel.NewPassword)
                        : string.Empty;
                    ModelState.AddModelError(key, error.Description);
                }
            }

            var vm = await BuildSettingsModelAsync(user);
            vm.ActiveSection = "password";
            return View(nameof(Settings), vm);
        }

        /// <summary>Oturum açmış kullanıcının hesabına Google girişini bağlar.</summary>
        [HttpPost]
        public async Task<IActionResult> LinkLogin(string provider)
        {
            if (!await IsExternalSchemeAvailableAsync(provider))
            {
                TempData[ErrorKey] = "Bu giriş yöntemi şu anda kullanılamıyor.";
                return RedirectToAction(nameof(Settings));
            }

            // Önceki yarım kalmış harici oturumu temizle
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            var redirectUrl = Url.Action(nameof(LinkLoginCallback), "Account");
            var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl, _userManager.GetUserId(User));
            return Challenge(properties, provider);
        }

        [HttpGet]
        public async Task<IActionResult> LinkLoginCallback(string? remoteError = null)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            if (!string.IsNullOrEmpty(remoteError))
            {
                TempData[ErrorKey] = "Google hesabı bağlanamadı (işlem iptal edilmiş olabilir).";
                return RedirectToAction(nameof(Settings));
            }

            var info = await _signInManager.GetExternalLoginInfoAsync(user.Id);
            if (info == null)
            {
                TempData[ErrorKey] = "Google oturum bilgisi alınamadı. Lütfen tekrar deneyin.";
                return RedirectToAction(nameof(Settings));
            }

            var result = await _userManager.AddLoginAsync(user, info);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            if (result.Succeeded)
            {
                TempData[StatusKey] = "Google hesabınız bağlandı. Artık Google ile de giriş yapabilirsiniz.";
            }
            else
            {
                TempData[ErrorKey] = "Google hesabı bağlanamadı: " + JoinErrors(result);
            }
            return RedirectToAction(nameof(Settings));
        }

        [HttpPost]
        public async Task<IActionResult> RemoveLogin(string loginProvider, string providerKey)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            var logins = await _userManager.GetLoginsAsync(user);
            var hasPassword = await _userManager.HasPasswordAsync(user);
            if (!hasPassword && logins.Count <= 1)
            {
                TempData[ErrorKey] = "Hesabınıza girebileceğiniz başka bir yöntem yok. Önce bir şifre belirleyin.";
                return RedirectToAction(nameof(Settings));
            }

            var result = await _userManager.RemoveLoginAsync(user, loginProvider, providerKey);
            if (result.Succeeded)
            {
                await _signInManager.RefreshSignInAsync(user);
                TempData[StatusKey] = "Google hesabının bağlantısı kaldırıldı.";
            }
            else
            {
                TempData[ErrorKey] = "Bağlantı kaldırılamadı: " + JoinErrors(result);
            }
            return RedirectToAction(nameof(Settings));
        }

        /// <summary>
        /// KVKK / GDPR: kullanıcının tüm etkinliklerini, misafir paylaşımlarını, dosyalarını ve hesabını siler.
        /// Ödeme kayıtları (yasal saklama yükümlülüğü) olduğu gibi bırakılır.
        /// </summary>
        [HttpPost]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> DeleteAccount([Bind(Prefix = nameof(AccountSettingsViewModel.DeleteAccount))] DeleteAccountViewModel model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return Challenge();

            const string confirmationKey = nameof(AccountSettingsViewModel.DeleteAccount) + "." + nameof(DeleteAccountViewModel.Confirmation);
            if (ModelState.IsValid && !IsDeleteConfirmationValid(model.Confirmation, user.Email))
            {
                ModelState.AddModelError(confirmationKey, $"Onay metni eşleşmedi. E-posta adresinizi veya {DeleteKeyword} yazın.");
            }

            if (!ModelState.IsValid)
            {
                var vm = await BuildSettingsModelAsync(user);
                vm.ActiveSection = "delete";
                return View(nameof(Settings), vm);
            }

            var userId = user.Id;
            var events = await _context.WeddingEvents.Where(e => e.UserId == userId).ToListAsync();
            var eventIds = events.Select(e => e.Id).ToList();
            var entries = await _context.GuestEntries
                .Where(g => eventIds.Contains(g.EventId))
                .Select(g => new { g.PhotoPath, g.ThumbnailPath })
                .ToListAsync();

            var filesToDelete = entries.SelectMany(e => new[] { e.PhotoPath, e.ThumbnailPath })
                .Concat(events.Select(e => e.LogoUrl))
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Veritabanı silme işlemleri tek transaction'da: etkinlikler (misafir paylaşımları cascade) + kullanıcı
            var strategy = _context.Database.CreateExecutionStrategy();
            IdentityResult? deleteResult = null;
            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    await using var transaction = await _context.Database.BeginTransactionAsync();
                    _context.WeddingEvents.RemoveRange(events);
                    await _context.SaveChangesAsync();

                    deleteResult = await _userManager.DeleteAsync(user);
                    if (!deleteResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        return;
                    }
                    await transaction.CommitAsync();
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Hesap silinemedi: {UserId}", userId);
                deleteResult = null;
            }

            if (deleteResult == null || !deleteResult.Succeeded)
            {
                _context.ChangeTracker.Clear();
                TempData[ErrorKey] = "Hesabınız silinirken bir hata oluştu. Hiçbir veri silinmedi; lütfen tekrar deneyin.";
                return RedirectToAction(nameof(Settings));
            }

            // Dosyalar yalnızca veritabanı silme işlemi başarılı olduktan sonra silinir
            foreach (var path in filesToDelete)
            {
                try { _fileService.DeleteFile(path); }
                catch (Exception ex) { _logger.LogWarning(ex, "Dosya silinemedi: {Path}", path); }
            }

            await _signInManager.SignOutAsync();
            _logger.LogInformation("Hesap silindi: {UserId}, {EventCount} etkinlik, {FileCount} dosya", userId, events.Count, filesToDelete.Count);

            TempData["SuccessMessage"] = "Hesabınız ve tüm verileriniz kalıcı olarak silindi. KarWed'i kullandığınız için teşekkür ederiz.";
            return RedirectToAction("Index", "Home");
        }

        // =====================================================================
        // Yardımcılar
        // =====================================================================

        /// <summary>
        /// Girişten sonra nereye gidileceğine karar veren tek yer:
        /// yerel returnUrl varsa oraya, etkinliği yoksa karşılama (onboarding), varsa panel.
        /// </summary>
        private async Task<IActionResult> RedirectAfterSignInAsync(IdentityUser user, string? returnUrl)
        {
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return LocalRedirect(returnUrl);
            }

            var hasEvents = await _context.WeddingEvents.AnyAsync(e => e.UserId == user.Id);
            return hasEvents
                ? RedirectToAction("Index", "Admin")
                : RedirectToAction("Welcome", "Onboarding");
        }

        /// <summary>Yalnızca site içi adresleri kabul eder (open redirect koruması).</summary>
        private string? SafeReturnUrl(string? returnUrl)
            => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;

        /// <summary>
        /// E-postalardaki bağlantılar için mutlak adres. App:BaseUrl ayarlıysa o kullanılır
        /// (Host başlığı ile sahte alan adına sıfırlama linki gönderilmesini önler), değilse isteğin adresi.
        /// </summary>
        private string AbsoluteActionUrl(string action, object values)
        {
            var configured = _configuration["App:BaseUrl"];
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured.TrimEnd('/') + Url.Action(action, "Account", values);
            }
            return Url.Action(action, "Account", values, Request.Scheme)!;
        }

        private async Task<bool> IsExternalSchemeAvailableAsync(string? provider)
        {
            if (string.IsNullOrWhiteSpace(provider)) return false;
            var schemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
            return schemes.Any(s => string.Equals(s.Name, provider, StringComparison.Ordinal));
        }

        private async Task<AccountSettingsViewModel> BuildSettingsModelAsync(IdentityUser user)
        {
            var logins = await _userManager.GetLoginsAsync(user);
            var schemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
            var eventIds = await _context.WeddingEvents.Where(e => e.UserId == user.Id).Select(e => e.Id).ToListAsync();
            var entryCount = eventIds.Count == 0
                ? 0
                : await _context.GuestEntries.CountAsync(g => eventIds.Contains(g.EventId));

            return new AccountSettingsViewModel
            {
                Email = user.Email ?? user.UserName ?? string.Empty,
                EmailConfirmed = user.EmailConfirmed,
                HasPassword = await _userManager.HasPasswordAsync(user),
                ExternalLogins = logins
                    .Select(l => new ExternalLoginItem(l.LoginProvider, l.ProviderKey, l.ProviderDisplayName ?? l.LoginProvider))
                    .ToList(),
                AvailableProviders = schemes
                    .Where(s => logins.All(l => l.LoginProvider != s.Name))
                    .Select(s => new ExternalProviderItem(s.Name, s.DisplayName ?? s.Name))
                    .ToList(),
                EventCount = eventIds.Count,
                EntryCount = entryCount
            };
        }

        private static bool IsDeleteConfirmationValid(string? input, string? email)
        {
            var value = input?.Trim();
            if (string.IsNullOrEmpty(value)) return false;
            if (!string.IsNullOrEmpty(email) && string.Equals(value, email, StringComparison.OrdinalIgnoreCase)) return true;

            var upper = value.ToUpper(CultureInfo.GetCultureInfo("tr-TR"));
            // "SİL" (Türkçe klavye) veya "SIL" (İngilizce klavye) kabul edilir
            return upper == DeleteKeyword || upper == "SIL";
        }

        /// <summary>Identity hatalarını ilgili alanlara ekler; aynı e-posta için çift mesajı tekilleştirir.</summary>
        private void AddIdentityErrors(IdentityResult result, string passwordKey, string emailKey)
        {
            var hasDuplicateEmail = result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.DuplicateEmail));
            foreach (var error in result.Errors)
            {
                if (hasDuplicateEmail && error.Code == nameof(IdentityErrorDescriber.DuplicateUserName)) continue;

                string key;
                if (error.Code.StartsWith("Password", StringComparison.Ordinal)) key = passwordKey;
                else if (error.Code is nameof(IdentityErrorDescriber.DuplicateEmail)
                         or nameof(IdentityErrorDescriber.DuplicateUserName)
                         or nameof(IdentityErrorDescriber.InvalidEmail)
                         or nameof(IdentityErrorDescriber.InvalidUserName)) key = emailKey;
                else key = string.Empty;

                ModelState.AddModelError(key, error.Description);
            }
        }

        private static string JoinErrors(IdentityResult result)
            => string.Join(" ", result.Errors.Select(e => e.Description).Distinct());

        private async Task<bool> TrySendConfirmationEmailAsync(IdentityUser user)
        {
            if (string.IsNullOrEmpty(user.Email)) return false;
            try
            {
                var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
                var link = AbsoluteActionUrl(nameof(ConfirmEmail), new { userId = user.Id, code });

                await _emailSender.SendAsync(user.Email, "KarWed e-posta adresinizi doğrulayın",
                    BuildEmail("KarWed'e hoş geldiniz!",
                        "Hesabınızı oluşturduğunuz için teşekkürler. E-posta adresinizi doğrulamak için aşağıdaki butona tıklayın.",
                        "E-postamı doğrula", link,
                        "Bu hesabı siz oluşturmadıysanız bu e-postayı yok sayabilirsiniz."));
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Doğrulama e-postası gönderilemedi: {UserId}", user.Id);
                return false;
            }
        }

        /// <summary>Basit, e-posta istemcileriyle uyumlu (tablo + satır içi stil) markalı e-posta şablonu.</summary>
        private static string BuildEmail(string title, string intro, string buttonText, string url, string footer)
        {
            var enc = HtmlEncoder.Default;
            var safeUrl = enc.Encode(url);
            return $@"<!DOCTYPE html>
<html lang=""tr""><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width,initial-scale=1""></head>
<body style=""margin:0;padding:0;background:#f6f5fb;font-family:Segoe UI,Roboto,Helvetica,Arial,sans-serif;color:#2d2b3a;"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:#f6f5fb;padding:32px 12px;"">
<tr><td align=""center"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""max-width:520px;background:#ffffff;border-radius:14px;overflow:hidden;border:1px solid #e7e5f0;"">
<tr><td style=""background:#764ba2;background-image:linear-gradient(135deg,#667eea,#764ba2);padding:22px 28px;color:#ffffff;font-size:22px;font-weight:800;"">KarWed</td></tr>
<tr><td style=""padding:28px;"">
<h1 style=""margin:0 0 12px;font-size:20px;color:#1f1d2b;"">{enc.Encode(title)}</h1>
<p style=""margin:0 0 24px;font-size:15px;line-height:1.6;"">{enc.Encode(intro)}</p>
<p style=""margin:0 0 24px;""><a href=""{safeUrl}"" style=""display:inline-block;background:#764ba2;color:#ffffff;text-decoration:none;font-weight:600;padding:12px 26px;border-radius:999px;"">{enc.Encode(buttonText)}</a></p>
<p style=""margin:0 0 8px;font-size:13px;color:#6b6880;"">Buton çalışmazsa bu bağlantıyı tarayıcınıza yapıştırın:</p>
<p style=""margin:0 0 20px;font-size:12px;word-break:break-all;""><a href=""{safeUrl}"" style=""color:#764ba2;"">{safeUrl}</a></p>
<p style=""margin:0;font-size:13px;color:#6b6880;"">{enc.Encode(footer)}</p>
</td></tr>
</table>
<p style=""font-size:12px;color:#6b6880;margin:16px 0 0;"">© KarWed</p>
</td></tr></table>
</body></html>";
        }
    }
}
