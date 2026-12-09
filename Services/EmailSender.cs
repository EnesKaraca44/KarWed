using System;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace dugunsalonu.Services
{
    public interface IAppEmailSender
    {
        /// <summary>SMTP ayarlı mı? (Değilse e-postalar yalnızca loglanır.)</summary>
        bool IsConfigured { get; }
        Task SendAsync(string toEmail, string subject, string htmlBody);
    }

    /// <summary>
    /// SMTP ile e-posta gönderir. Ayarlar (appsettings / Azure App Settings / user-secrets):
    ///   Email:Smtp:Host, Email:Smtp:Port (587), Email:Smtp:User, Email:Smtp:Password,
    ///   Email:Smtp:EnableSsl (true), Email:From (örn. "KarWed &lt;no-reply@karwed.com&gt;")
    /// Host boşsa e-posta gönderilmez, içerik loglanır (geliştirme ortamında şifre sıfırlama linki loglardan alınabilir).
    /// </summary>
    public class SmtpEmailSender : IAppEmailSender
    {
        private readonly IConfiguration _config;
        private readonly ILogger<SmtpEmailSender> _logger;
        private readonly IHostEnvironment _env;

        public SmtpEmailSender(IConfiguration config, ILogger<SmtpEmailSender> logger, IHostEnvironment env)
        {
            _config = config;
            _logger = logger;
            _env = env;
        }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(_config["Email:Smtp:Host"]);

        public async Task SendAsync(string toEmail, string subject, string htmlBody)
        {
            if (!IsConfigured)
            {
                // Gövde şifre sıfırlama linki içerebilir: yalnızca geliştirmede loglanır (canlı loglara token sızmasın).
                if (_env.IsDevelopment())
                    _logger.LogWarning("SMTP ayarlı değil; e-posta gönderilmedi. Alıcı: {To}, Konu: {Subject}\n{Body}", toEmail, subject, htmlBody);
                else
                    _logger.LogError("SMTP ayarlı değil (Email:Smtp:Host); e-posta gönderilemedi. Konu: {Subject}", subject);
                return;
            }

            var from = _config["Email:From"] ?? _config["Email:Smtp:User"] ?? "no-reply@karwed.local";
            using var message = new MailMessage
            {
                From = ParseAddress(from),
                Subject = subject,
                Body = htmlBody,
                IsBodyHtml = true
            };
            message.To.Add(toEmail);

            using var client = new SmtpClient(_config["Email:Smtp:Host"], int.TryParse(_config["Email:Smtp:Port"], out var port) ? port : 587)
            {
                EnableSsl = !bool.TryParse(_config["Email:Smtp:EnableSsl"], out var ssl) || ssl,
                Credentials = string.IsNullOrEmpty(_config["Email:Smtp:User"])
                    ? null
                    : new NetworkCredential(_config["Email:Smtp:User"], _config["Email:Smtp:Password"])
            };

            try
            {
                await client.SendMailAsync(message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "E-posta gönderilemedi. Alıcı: {To}", toEmail);
                throw;
            }
        }

        private static MailAddress ParseAddress(string value)
        {
            try { return new MailAddress(value); }
            catch { return new MailAddress("no-reply@karwed.local", "KarWed"); }
        }
    }
}
