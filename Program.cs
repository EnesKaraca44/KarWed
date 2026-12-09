using System.Threading.RateLimiting;
using dugunsalonu.Data;
using dugunsalonu.Services;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// Servisler
// ---------------------------------------------------------------------------
builder.Services.AddControllersWithViews(options =>
{
    // Tüm POST/PUT/DELETE isteklerinde antiforgery token zorunlu (formlar ve fetch çağrıları).
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute());
});

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IFileService, FileService>();
builder.Services.AddScoped<IEventUrlService, EventUrlService>();
builder.Services.AddSingleton<IQrCodeService, QrCodeService>();
builder.Services.AddScoped<ILiveEventNotifier, LiveEventNotifier>();
builder.Services.AddSingleton<IAppEmailSender, SmtpEmailSender>();

builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
{
    // Hesap kilitleme ayarları (Brute Force koruması)
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;

    // Şifre gereksinimleri
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 6;

    options.User.RequireUniqueEmail = true;
})
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddErrorDescriber<TurkishIdentityErrorDescriber>()
    .AddDefaultTokenProviders();

// Şifre sıfırlama linkleri 3 saat geçerli
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(3));

// Dosya yükleme boyut limiti. İstemci fotoğrafları tek tek (ve küçülterek) gönderir; tek dosya en fazla 10MB.
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 15 * 1024 * 1024;
});
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 15 * 1024 * 1024);

// Google ile giriş yalnızca ClientId/Secret ayarlıysa etkinleştirilir (aksi halde buton hata veriyordu).
var authBuilder = builder.Services.AddAuthentication();
var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
var googleEnabled = !string.IsNullOrWhiteSpace(googleClientId) && !googleClientId.StartsWith("YOUR_", StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(googleClientSecret);
if (googleEnabled)
{
    authBuilder.AddGoogle(googleOptions =>
    {
        googleOptions.ClientId = googleClientId!;
        googleOptions.ClientSecret = googleClientSecret!;
    });
}

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
});

builder.Services.AddSignalR();
builder.Services.AddHealthChecks();

// Anonim misafir yüklemelerine karşı kötüye kullanım koruması (IP başına).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (ctx, token) =>
    {
        const string message = "Çok fazla istek gönderdiniz. Lütfen biraz bekleyip tekrar deneyin.";
        var request = ctx.HttpContext.Request;
        var wantsJson = request.Headers.XRequestedWith == "XMLHttpRequest"
                        || request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
        if (wantsJson)
        {
            ctx.HttpContext.Response.ContentType = "application/json; charset=utf-8";
            await ctx.HttpContext.Response.WriteAsync("{\"success\":false,\"error\":\"" + message + "\"}", token);
        }
        else
        {
            // Normal form gönderimleri (giriş, kayıt) ham JSON yerine okunabilir bir sayfa görür.
            ctx.HttpContext.Response.ContentType = "text/html; charset=utf-8";
            await ctx.HttpContext.Response.WriteAsync(
                "<!DOCTYPE html><html lang=\"tr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
                "<title>Çok fazla istek - KarWed</title></head><body style=\"font-family:system-ui,sans-serif;display:grid;place-items:center;min-height:90vh;margin:0;padding:1rem;color:#2d2b3a\">" +
                "<div style=\"max-width:420px;text-align:center\"><h1 style=\"color:#764ba2\">Biraz yavaşlayalım</h1><p>" + message + "</p>" +
                "<p><a href=\"javascript:history.back()\" style=\"color:#764ba2\">Geri dön</a></p></div></body></html>", token);
        }
    };

    // Misafir yükleme: salon WiFi'si ve mobil operatör CGNAT'ı yüzünden yüzlerce misafir aynı IP'yi paylaşabilir.
    // Bu yüzden sınır, tarayıcı başına (IP + misafir oturum kimliği) uygulanır: dakikada 60 istek.
    // Oturum başlığı olmayan istekler IP başına daha geniş bir sınıra (dakikada 600) tabidir.
    options.AddPolicy("guest-upload", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var session = httpContext.Request.Headers["X-Guest-Session"].ToString();
        var hasSession = System.Text.RegularExpressions.Regex.IsMatch(session, "^[A-Za-z0-9_-]{8,64}$");
        return RateLimitPartition.GetFixedWindowLimiter(
            hasSession ? $"{ip}|{session}" : ip,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = hasSession ? 60 : 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    });

    // Giriş / kayıt / şifre sıfırlama: dakikada 10 istek
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// Azure App Service, HTTPS'i önündeki proxy'de sonlandırır.
// Uygulamanın isteğin aslında HTTPS ile geldiğini anlaması için X-Forwarded-* başlıklarını okuyoruz.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Azure ön uç IP'leri sabit olmadığı için bilinen proxy listesi temizleniyor; uygulama doğrudan internete açık çalıştırılmamalı.
#pragma warning disable CS0618, ASPDEPR005 // KnownNetworks .NET 10'da KnownIPNetworks ile değişti; iki sürümle de derlenir
    options.KnownNetworks.Clear();
#pragma warning restore CS0618, ASPDEPR005
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();

// ---------------------------------------------------------------------------
// HTTP pipeline
// ---------------------------------------------------------------------------
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();

    // Azure'da (Production) tüm trafik HTTPS'e yönlendirilir.
    // Geliştirme ortamında kapalı kalır ki aynı WiFi'deki telefondan http ile test edilebilsin.
    app.UseHttpsRedirection();
}

// 404/403 vb. için markalı hata sayfası (HomeController.StatusCodePage)
app.UseStatusCodePagesWithReExecute("/Error/{0}");

// Temel güvenlik başlıkları
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "SAMEORIGIN";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=()";
    await next();
});

app.UseStaticFiles();

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapHub<dugunsalonu.Hubs.SlideshowHub>("/slideshowHub");
app.MapHub<dugunsalonu.Hubs.AdminHub>("/adminHub");
app.MapHub<dugunsalonu.Hubs.GuestHub>("/guestHub");

// Veritabanı migration + (yalnızca geliştirmede) demo verisi
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
    var context = services.GetRequiredService<ApplicationDbContext>();
    DbInitializer.Initialize(context, seedDemoData: app.Environment.IsDevelopment(), logger);
}

app.Run();
