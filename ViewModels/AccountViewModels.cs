using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace dugunsalonu.ViewModels
{
    public class ForgotPasswordViewModel
    {
        [Required(ErrorMessage = "E-posta adresi gereklidir.")]
        [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi giriniz.")]
        [StringLength(256, ErrorMessage = "E-posta adresi çok uzun.")]
        [Display(Name = "E-posta")]
        public string Email { get; set; } = string.Empty;
    }

    public class ResetPasswordViewModel
    {
        [Required(ErrorMessage = "E-posta adresi gereklidir.")]
        [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi giriniz.")]
        [StringLength(256, ErrorMessage = "E-posta adresi çok uzun.")]
        [Display(Name = "E-posta")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Yeni şifre gereklidir.")]
        [DataType(DataType.Password)]
        [StringLength(128, ErrorMessage = "Şifre en fazla {1} karakter olabilir.")]
        [Display(Name = "Yeni şifre")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Yeni şifrenizi tekrar giriniz.")]
        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "Şifreler uyuşmuyor.")]
        [Display(Name = "Yeni şifre (tekrar)")]
        public string ConfirmPassword { get; set; } = string.Empty;

        /// <summary>E-postadaki bağlantıdan gelen Base64Url kodlu sıfırlama anahtarı.</summary>
        [Required]
        public string Code { get; set; } = string.Empty;
    }

    public class ChangePasswordViewModel
    {
        [Required(ErrorMessage = "Mevcut şifrenizi giriniz.")]
        [DataType(DataType.Password)]
        [StringLength(128)]
        [Display(Name = "Mevcut şifre")]
        public string OldPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Yeni şifre gereklidir.")]
        [DataType(DataType.Password)]
        [StringLength(128, ErrorMessage = "Şifre en fazla {1} karakter olabilir.")]
        [Display(Name = "Yeni şifre")]
        public string NewPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Yeni şifrenizi tekrar giriniz.")]
        [DataType(DataType.Password)]
        [Compare(nameof(NewPassword), ErrorMessage = "Şifreler uyuşmuyor.")]
        [Display(Name = "Yeni şifre (tekrar)")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    /// <summary>Google ile kayıt olmuş (şifresi olmayan) kullanıcılar için şifre belirleme.</summary>
    public class SetPasswordViewModel
    {
        [Required(ErrorMessage = "Şifre gereklidir.")]
        [DataType(DataType.Password)]
        [StringLength(128, ErrorMessage = "Şifre en fazla {1} karakter olabilir.")]
        [Display(Name = "Yeni şifre")]
        public string NewPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Şifrenizi tekrar giriniz.")]
        [DataType(DataType.Password)]
        [Compare(nameof(NewPassword), ErrorMessage = "Şifreler uyuşmuyor.")]
        [Display(Name = "Yeni şifre (tekrar)")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class DeleteAccountViewModel
    {
        /// <summary>Onay için kullanıcının e-posta adresini veya "SİL" yazması gerekir.</summary>
        [Required(ErrorMessage = "Onaylamak için e-posta adresinizi veya SİL yazın.")]
        [StringLength(256)]
        [Display(Name = "Onay")]
        public string Confirmation { get; set; } = string.Empty;
    }

    public class AccountSettingsViewModel
    {
        public string Email { get; set; } = string.Empty;
        public bool EmailConfirmed { get; set; }
        public bool HasPassword { get; set; }
        /// <summary>Hesaba bağlı harici girişler (örn. Google).</summary>
        public IReadOnlyList<ExternalLoginItem> ExternalLogins { get; set; } = new List<ExternalLoginItem>();

        /// <summary>Sunucuda etkin olup henüz bağlanmamış harici giriş sağlayıcıları.</summary>
        public IReadOnlyList<ExternalProviderItem> AvailableProviders { get; set; } = new List<ExternalProviderItem>();
        public int EventCount { get; set; }
        public int EntryCount { get; set; }

        public ChangePasswordViewModel ChangePassword { get; set; } = new();
        public SetPasswordViewModel SetPassword { get; set; } = new();
        public DeleteAccountViewModel DeleteAccount { get; set; } = new();

        /// <summary>Formlardan hangisinde hata olduğu (sayfa yeniden açıldığında ilgili bölüme kaydırmak için).</summary>
        public string? ActiveSection { get; set; }
    }

    public record ExternalLoginItem(string LoginProvider, string ProviderKey, string DisplayName);

    public record ExternalProviderItem(string Name, string DisplayName);

    public class ForgotPasswordConfirmationViewModel
    {
        /// <summary>Yalnızca geliştirme ortamında ve SMTP ayarlı değilken dolu: test için sıfırlama bağlantısı.</summary>
        public string? DevelopmentResetLink { get; set; }
    }

    public class ConfirmEmailViewModel
    {
        public bool Succeeded { get; set; }
    }
}
