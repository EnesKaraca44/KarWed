using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace dugunsalonu.Services
{
    public class FileService : IFileService
    {
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<FileService> _logger;

        // İzin verilen dosya uzantıları
        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".webp"
        };

        // Dosya imza kontrolleri (Magic Bytes) - gerçek dosya tipini doğrular
        private static readonly Dictionary<string, byte[][]> FileSignatures = new(StringComparer.OrdinalIgnoreCase)
        {
            { ".jpg", new[] { new byte[] { 0xFF, 0xD8, 0xFF } } },
            { ".jpeg", new[] { new byte[] { 0xFF, 0xD8, 0xFF } } },
            { ".png", new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } } },
            { ".gif", new[] { new byte[] { 0x47, 0x49, 0x46, 0x38 } } },
            { ".webp", new[] { new byte[] { 0x52, 0x49, 0x46, 0x46 } } }
        };

        // Maksimum dosya boyutu: 10MB (istemci büyük fotoğrafları yüklemeden önce küçültür)
        private const long MaxFileSize = 10 * 1024 * 1024;

        // Sıkıştırma bombasına karşı: en fazla 60 megapiksel ve tek kare çözülür.
        // Yüklemeler yalnızca izin verilen formatların çözücüleriyle açılır. TIFF, BMP vb. çözücüler kapalıdır:
        // ImageSharp 3.1.x'teki bilinen açıkların çoğu TIFF çözücüsündedir ve sahte uzantılı dosyalar bu yolla da açılamaz.
        private static readonly Configuration UploadImageConfig = new(
            new SixLabors.ImageSharp.Formats.Jpeg.JpegConfigurationModule(),
            new SixLabors.ImageSharp.Formats.Png.PngConfigurationModule(),
            new SixLabors.ImageSharp.Formats.Gif.GifConfigurationModule(),
            new SixLabors.ImageSharp.Formats.Webp.WebpConfigurationModule());

        private const long MaxPixels = 60_000_000;
        private const int MaxDimension = 2048;   // Kaydedilen görselin uzun kenarı
        private const int ThumbDimension = 480;  // Albüm önizlemesi

        public FileService(IWebHostEnvironment environment, ILogger<FileService> logger)
        {
            _environment = environment;
            _logger = logger;
        }

        public long MaxFileSizeBytes => MaxFileSize;

        public async Task<string> SaveFileAsync(IFormFile file, string folderName)
        {
            var saved = await SaveImageAsync(file, folderName, createThumbnail: false);
            return saved.PhotoPath;
        }

        public async Task<SavedImage> SaveImageAsync(IFormFile file, string folderName, bool createThumbnail = true)
        {
            // 1. Null / boş kontrol
            if (file == null || file.Length == 0)
                throw new InvalidOperationException("Dosya boş olamaz.");

            // 2. Dosya boyutu kontrolü
            if (file.Length > MaxFileSize)
                throw new InvalidOperationException($"\"{SafeName(file.FileName)}\" çok büyük. En fazla {MaxFileSize / (1024 * 1024)} MB yüklenebilir.");

            // 3. Dosya uzantısı kontrolü (istemcinin yeniden boyutlandırdığı dosyalar "blob" adıyla gelebilir → içerik imzasına bakılır)
            string extension = Path.GetExtension(file.FileName);
            if (string.IsNullOrEmpty(extension) || !AllowedExtensions.Contains(extension))
            {
                extension = DetectExtension(file) ??
                    throw new InvalidOperationException($"\"{SafeName(file.FileName)}\" desteklenmiyor. JPG, PNG, GIF veya WEBP yükleyebilirsiniz.");
            }

            // 4. Dosya imzası (Magic Bytes) kontrolü — MIME türü istemciden geldiği için güvenilmez, imza esas alınır.
            if (!IsValidFileSignature(file, extension))
                throw new InvalidOperationException($"\"{SafeName(file.FileName)}\" geçerli bir resim dosyası değil.");

            // 5. Klasör adını temizle (path traversal önleme)
            folderName = SanitizeFolderName(folderName);

            string uploadsFolder = Path.Combine(_environment.WebRootPath, "uploads", folderName);
            Directory.CreateDirectory(uploadsFolder);

            string baseName = Guid.NewGuid().ToString("N");
            string fileName = baseName + ".jpg"; // Her zaman JPEG
            string thumbName = baseName + "_t.jpg";
            string filePath = Path.Combine(uploadsFolder, fileName);
            string thumbPath = Path.Combine(uploadsFolder, thumbName);

            // 6. Resmi işle ve kaydet (ImageSharp yeniden kodladığı için gömülü zararlı içerik de temizlenir)
            try
            {
                await using var stream = file.OpenReadStream();

                // Önce yalnızca başlık okunur: devasa piksel sayısı varsa belleğe hiç açılmaz.
                var info = await Image.IdentifyAsync(new DecoderOptions { Configuration = UploadImageConfig }, stream);
                if ((long)info.Width * info.Height > MaxPixels)
                    throw new InvalidOperationException($"\"{SafeName(file.FileName)}\" çözünürlüğü çok yüksek.");
                stream.Position = 0;

                // Büyük görseller çözülürken küçültülür (bellek tasarrufu). TargetSize küçük görselleri BÜYÜTTÜĞÜ için
                // yalnızca sınırı aşan görsellerde kullanılır. MaxFrames = 1: animasyonlu GIF/WEBP'de yalnızca ilk kare.
                var decoderOptions = info.Width > MaxDimension || info.Height > MaxDimension
                    ? new DecoderOptions { Configuration = UploadImageConfig, MaxFrames = 1, TargetSize = new Size(MaxDimension, MaxDimension) }
                    : new DecoderOptions { Configuration = UploadImageConfig, MaxFrames = 1 };

                using var image = await Image.LoadAsync(decoderOptions, stream);

                // Telefon fotoğrafları EXIF yön bilgisiyle gelir; önce görüntü gerçekten döndürülür.
                image.Mutate(x => x.AutoOrient());

                if (image.Width > MaxDimension || image.Height > MaxDimension)
                {
                    image.Mutate(x => x.Resize(new ResizeOptions
                    {
                        Size = new Size(MaxDimension, MaxDimension),
                        Mode = ResizeMode.Max
                    }));
                }

                // Gizlilik: GPS konumu, cihaz bilgisi vb. tüm meta veriler silinir.
                // JPEG saydamlık desteklemez: saydam PNG/WEBP logolar siyah kutuya dönüşmesin diye beyaz zemine oturtulur.
                image.Mutate(x => x.BackgroundColor(Color.White));

                image.Metadata.ExifProfile = null;
                image.Metadata.IptcProfile = null;
                image.Metadata.XmpProfile = null;
                image.Metadata.IccProfile = null;

                await image.SaveAsJpegAsync(filePath, new JpegEncoder { Quality = 85 });

                string? thumbWebPath = null;
                if (createThumbnail)
                {
                    if (image.Width > ThumbDimension || image.Height > ThumbDimension)
                    {
                        image.Mutate(x => x.Resize(new ResizeOptions
                        {
                            Size = new Size(ThumbDimension, ThumbDimension),
                            Mode = ResizeMode.Max
                        }));
                    }
                    await image.SaveAsJpegAsync(thumbPath, new JpegEncoder { Quality = 78 });
                    thumbWebPath = $"/uploads/{folderName}/{thumbName}";
                }

                _logger.LogInformation("Görsel kaydedildi: {FileName}, Orijinal: {Size}KB, Klasör: {Folder}",
                    fileName, file.Length / 1024, folderName);

                return new SavedImage($"/uploads/{folderName}/{fileName}", thumbWebPath);
            }
            catch (InvalidOperationException)
            {
                TryDelete(filePath);
                TryDelete(thumbPath);
                throw;
            }
            catch (Exception ex)
            {
                TryDelete(filePath);
                TryDelete(thumbPath);
                _logger.LogWarning("Geçersiz resim dosyası yükleme girişimi. Hata: {Error}", ex.Message);
                throw new InvalidOperationException($"\"{SafeName(file.FileName)}\" işlenemedi. Lütfen farklı bir fotoğraf deneyin.");
            }
        }

        public void DeleteFile(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return;

            string cleanPath = filePath.TrimStart('/', '\\');
            string uploadsRoot = Path.GetFullPath(Path.Combine(_environment.WebRootPath, "uploads"));
            string resolvedPath = Path.GetFullPath(Path.Combine(_environment.WebRootPath, cleanPath));

            // Dosyanın wwwroot/uploads altında olduğundan emin ol (path traversal koruması)
            if (!resolvedPath.StartsWith(uploadsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Path traversal girişimi engellendi: {Path}", filePath);
                return;
            }

            if (TryDelete(resolvedPath))
                _logger.LogInformation("Dosya silindi: {Path}", resolvedPath);
        }

        private bool TryDelete(string physicalPath)
        {
            try
            {
                if (File.Exists(physicalPath))
                {
                    File.Delete(physicalPath);
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dosya silinemedi: {Path}", physicalPath);
            }
            return false;
        }

        private static string SafeName(string? name)
        {
            var n = Path.GetFileName(name ?? "dosya");
            return n.Length > 40 ? n[..37] + "..." : n;
        }

        private static byte[] ReadHeader(IFormFile file, int count)
        {
            using var stream = file.OpenReadStream();
            var buffer = new byte[count];
            int read = 0, n;
            while (read < count && (n = stream.Read(buffer, read, count - read)) > 0) read += n;
            return buffer.Take(read).ToArray();
        }

        /// <summary>Uzantı yoksa/yanlışsa içerik imzasından uzantıyı tahmin eder.</summary>
        private static string? DetectExtension(IFormFile file)
        {
            var header = ReadHeader(file, 12);
            foreach (var (ext, sigs) in FileSignatures)
            {
                if (sigs.Any(sig => header.Length >= sig.Length && header.Take(sig.Length).SequenceEqual(sig)))
                    return ext;
            }
            return null;
        }

        /// <summary>
        /// Dosyanın gerçek içeriğinin uzantısıyla eşleşip eşleşmediğini kontrol eder (Magic Bytes).
        /// </summary>
        private static bool IsValidFileSignature(IFormFile file, string extension)
        {
            if (!FileSignatures.TryGetValue(extension, out var signatures))
                return false;

            var headerBytes = ReadHeader(file, 12);

            bool match = signatures.Any(signature =>
                headerBytes.Length >= signature.Length &&
                headerBytes.Take(signature.Length).SequenceEqual(signature));

            // WEBP: RIFF....WEBP
            if (match && extension.Equals(".webp", StringComparison.OrdinalIgnoreCase))
            {
                match = headerBytes.Length >= 12 &&
                        headerBytes[8] == (byte)'W' && headerBytes[9] == (byte)'E' &&
                        headerBytes[10] == (byte)'B' && headerBytes[11] == (byte)'P';
            }
            return match;
        }

        /// <summary>
        /// Klasör adından tehlikeli karakterleri temizler
        /// </summary>
        private static string SanitizeFolderName(string folderName)
        {
            var clean = System.Text.RegularExpressions.Regex.Replace(folderName ?? "", @"[^a-zA-Z0-9_-]", "");
            return string.IsNullOrEmpty(clean) ? "misc" : clean;
        }
    }
}
