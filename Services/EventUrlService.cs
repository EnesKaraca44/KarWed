using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace dugunsalonu.Services
{
    /// <summary>
    /// Misafirlere verilen tüm linklerin (QR kart, paneldeki QR, kopyalanan link, slayt ekranındaki QR)
    /// TEK bir kaynaktan üretilmesini sağlar. Böylece basılı QR ile ekrandaki QR asla farklı adrese gitmez.
    /// Öncelik: App:BaseUrl ayarı → (localhost ise) yerel ağ IP'si → isteğin host'u.
    /// </summary>
    public interface IEventUrlService
    {
        string GetBaseUrl();
        /// <summary>Misafir albüm/yükleme giriş sayfası: /event/{slug}</summary>
        string GetGuestUrl(string slug);
        /// <summary>Misafir yükleme sayfası: /event/{slug}/upload</summary>
        string GetUploadUrl(string slug);
        /// <summary>Dev ekran slayt gösterisi: /slideshow/index/{slug}</summary>
        string GetSlideshowUrl(string slug);
    }

    public class EventUrlService : IEventUrlService
    {
        private readonly IConfiguration _config;
        private readonly IHttpContextAccessor _http;

        public EventUrlService(IConfiguration config, IHttpContextAccessor http)
        {
            _config = config;
            _http = http;
        }

        public string GetGuestUrl(string slug) => $"{GetBaseUrl()}/event/{Uri.EscapeDataString(slug)}";
        public string GetUploadUrl(string slug) => $"{GetBaseUrl()}/event/{Uri.EscapeDataString(slug)}/upload";
        public string GetSlideshowUrl(string slug) => $"{GetBaseUrl()}/slideshow/index/{Uri.EscapeDataString(slug)}";

        public string GetBaseUrl()
        {
            var configured = _config["App:BaseUrl"];
            if (!string.IsNullOrWhiteSpace(configured))
                return configured.TrimEnd('/');

            var request = _http.HttpContext?.Request;
            if (request == null) return string.Empty;

            var host = request.Host.Host ?? "";
            var isLocalhost = host == "localhost" || host == "127.0.0.1" || host == "::1" || host == "[::1]";

            if (isLocalhost)
            {
                // Geliştirme: aynı WiFi'deki telefonun QR'ı okutabilmesi için yerel ağ IP'si kullanılır.
                var localIp = GetLocalNetworkIp();
                if (!string.IsNullOrEmpty(localIp))
                {
                    var port = request.Host.Port ?? (request.IsHttps ? 443 : 80);
                    return $"{request.Scheme}://{localIp}:{port}";
                }
            }

            return $"{request.Scheme}://{request.Host}";
        }

        private static string? _cachedLocalIp;

        private static string? GetLocalNetworkIp()
        {
            if (_cachedLocalIp != null) return _cachedLocalIp;
            string? localIp = null;
            try
            {
                // Paket gönderilmez; yalnızca işletim sisteminin seçeceği yerel arayüz öğrenilir.
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
                socket.Connect("8.8.8.8", 65530);
                localIp = (socket.LocalEndPoint as IPEndPoint)?.Address?.ToString();
            }
            catch { }

            if (string.IsNullOrEmpty(localIp))
            {
                try
                {
                    localIp = Dns.GetHostEntry(Dns.GetHostName()).AddressList
                        .FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                        ?.ToString();
                }
                catch { }
            }
            _cachedLocalIp = localIp;
            return localIp;
        }
    }
}
