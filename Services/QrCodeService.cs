using QRCoder;

namespace dugunsalonu.Services
{
    /// <summary>
    /// QR kodları sunucuda üretilir. Daha önce kullanılan api.qrserver.com gibi üçüncü taraf servisler
    /// hem gizli etkinlik linklerini dışarı sızdırıyordu hem de internet yokken çalışmıyordu.
    /// </summary>
    public interface IQrCodeService
    {
        /// <summary>PNG QR kodu. pixelsPerModule: her modülün piksel boyutu (10 ≈ 330px).</summary>
        byte[] GeneratePng(string text, int pixelsPerModule = 10, string darkHex = "#000000", string lightHex = "#FFFFFF");

        /// <summary>SVG QR kodu (her boyutta keskin; ekranda gösterim için ideal).</summary>
        string GenerateSvg(string text, string darkHex = "#000000", string lightHex = "#FFFFFF");
    }

    public class QrCodeService : IQrCodeService
    {
        public byte[] GeneratePng(string text, int pixelsPerModule = 10, string darkHex = "#000000", string lightHex = "#FFFFFF")
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);
            using var png = new PngByteQRCode(data);
            return png.GetGraphic(pixelsPerModule, HexToRgb(darkHex), HexToRgb(lightHex));
        }

        public string GenerateSvg(string text, string darkHex = "#000000", string lightHex = "#FFFFFF")
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);
            using var svg = new SvgQRCode(data);
            return svg.GetGraphic(10, NormalizeHex(darkHex, "#000000"), NormalizeHex(lightHex, "#FFFFFF"), drawQuietZones: true);
        }

        private static string NormalizeHex(string? hex, string fallback) =>
            hex != null && System.Text.RegularExpressions.Regex.IsMatch(hex, "^#[0-9A-Fa-f]{6}$") ? hex : fallback;

        private static byte[] HexToRgb(string hex)
        {
            hex = (hex ?? "#000000").TrimStart('#');
            if (!System.Text.RegularExpressions.Regex.IsMatch(hex, "^[0-9A-Fa-f]{6}$")) hex = "000000";
            return new[]
            {
                System.Convert.ToByte(hex.Substring(0, 2), 16),
                System.Convert.ToByte(hex.Substring(2, 2), 16),
                System.Convert.ToByte(hex.Substring(4, 2), 16)
            };
        }
    }
}
