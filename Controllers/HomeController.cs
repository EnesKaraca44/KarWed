using System.Diagnostics;
using System.Text;
using dugunsalonu.Models;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace dugunsalonu.Controllers
{
    /// <summary>
    /// Pazarlama sayfaları (landing), yasal metinler, hata sayfaları, robots.txt ve sitemap.xml.
    /// Bu controller veritabanına erişmez.
    /// </summary>
    public class HomeController : Controller
    {
        private readonly IConfiguration _configuration;

        public HomeController(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public IActionResult Index() => View();

        /// <summary>Gizlilik Politikası ve KVKK Aydınlatma Metni.</summary>
        public IActionResult Privacy() => View();

        /// <summary>Kullanım Koşulları.</summary>
        public IActionResult Terms() => View();

        /// <summary>Mesafeli Satış Sözleşmesi ve Ön Bilgilendirme.</summary>
        public IActionResult DistanceSales() => View();

        /// <summary>İletişim bilgileri.</summary>
        public IActionResult Contact() => View();

        /// <summary>Program.cs: UseExceptionHandler("/Home/Error") — beklenmeyen hatalar.</summary>
        [IgnoreAntiforgeryToken]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            // Hatanın kendisi ExceptionHandlerMiddleware tarafından loglanır; kullanıcıya ayrıntı gösterilmez.
            var requestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
            return View(new ErrorViewModel { RequestId = requestId });
        }

        /// <summary>
        /// Program.cs: UseStatusCodePagesWithReExecute("/Error/{0}") — 404, 403 vb. için markalı sayfa.
        /// Orijinal istek POST olabileceği için HTTP metodu kısıtlanmaz ve antiforgery doğrulaması yapılmaz.
        /// </summary>
        [Route("Error/{code:int}")]
        [IgnoreAntiforgeryToken]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult StatusCodePage(int code)
        {
            if (code < 400 || code > 599) code = 404;
            Response.StatusCode = code;

            var originalPath = HttpContext.Features.Get<IStatusCodeReExecuteFeature>()?.OriginalPath ?? string.Empty;
            ViewData["StatusCode"] = code;
            ViewData["IsGuestPath"] = originalPath.StartsWith("/event/", StringComparison.OrdinalIgnoreCase)
                                      || originalPath.StartsWith("/slideshow", StringComparison.OrdinalIgnoreCase);
            return View("StatusCode");
        }

        /// <summary>Arama motorları: panel, ödeme ve misafir albümleri (özel içerik) taranmaz.</summary>
        [Route("robots.txt")]
        [ResponseCache(Duration = 86400)]
        public IActionResult Robots()
        {
            var sb = new StringBuilder();
            sb.AppendLine("User-agent: *");
            sb.AppendLine("Disallow: /Admin");
            sb.AppendLine("Disallow: /Account");
            sb.AppendLine("Disallow: /Payment");
            sb.AppendLine("Disallow: /Onboarding");
            sb.AppendLine("Disallow: /event/");
            sb.AppendLine("Disallow: /Guest");
            sb.AppendLine("Disallow: /slideshow");
            sb.AppendLine("Disallow: /uploads/");
            sb.AppendLine($"Sitemap: {GetBaseUrl()}/sitemap.xml");
            return Content(sb.ToString(), "text/plain", Encoding.UTF8);
        }

        [Route("sitemap.xml")]
        [ResponseCache(Duration = 86400)]
        public IActionResult Sitemap()
        {
            var baseUrl = GetBaseUrl();
            var paths = new[] { "/", "/Home/Privacy", "/Home/Terms", "/Home/DistanceSales", "/Home/Contact" };
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">");
            foreach (var path in paths)
            {
                sb.Append("  <url><loc>").Append(System.Security.SecurityElement.Escape(baseUrl + path)).AppendLine("</loc></url>");
            }
            sb.AppendLine("</urlset>");
            return Content(sb.ToString(), "application/xml", Encoding.UTF8);
        }

        private string GetBaseUrl()
        {
            var configured = _configuration["App:BaseUrl"];
            return string.IsNullOrWhiteSpace(configured)
                ? $"{Request.Scheme}://{Request.Host}"
                : configured.TrimEnd('/');
        }
    }
}
