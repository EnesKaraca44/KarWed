using Microsoft.AspNetCore.Http;
using System.Threading.Tasks;

namespace dugunsalonu.Services
{
    /// <summary>Kaydedilen görselin yolları (web yolu, /uploads/... biçiminde).</summary>
    public record SavedImage(string PhotoPath, string? ThumbnailPath);

    public interface IFileService
    {
        /// <summary>Maksimum yüklenebilir dosya boyutu (bayt).</summary>
        long MaxFileSizeBytes { get; }

        /// <summary>
        /// Görseli doğrular, EXIF yönüne göre döndürür, tüm meta verileri (GPS dahil) siler,
        /// en fazla 2048px'e küçültüp JPEG olarak kaydeder ve isteğe bağlı küçük önizleme üretir.
        /// Hatalı dosyada kullanıcıya gösterilebilir Türkçe mesajla InvalidOperationException fırlatır.
        /// </summary>
        Task<SavedImage> SaveImageAsync(IFormFile file, string folderName, bool createThumbnail = true);

        /// <summary>Geriye dönük uyumluluk: yalnızca ana görsel yolunu döner (logo vb. için).</summary>
        Task<string> SaveFileAsync(IFormFile file, string folderName);

        /// <summary>/uploads altındaki bir dosyayı siler (yol dışarı çıkamaz).</summary>
        void DeleteFile(string? filePath);
    }
}
