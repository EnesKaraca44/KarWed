using System.ComponentModel.DataAnnotations;

namespace dugunsalonu.ViewModels
{
    public class RegisterViewModel
    {
        [Required(ErrorMessage = "E-posta adresi gereklidir.")]
        [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi giriniz.")]
        [StringLength(256, ErrorMessage = "E-posta adresi çok uzun.")]
        [Display(Name = "E-posta")]
        public string Email { get; set; } = string.Empty;

        /// <summary>Uzunluk/karakter kuralları Identity ayarlarından (Program.cs) uygulanır; burada yalnızca üst sınır var.</summary>
        [Required(ErrorMessage = "Şifre gereklidir.")]
        [DataType(DataType.Password)]
        [StringLength(128, ErrorMessage = "Şifre en fazla {1} karakter olabilir.")]
        [Display(Name = "Şifre")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Şifrenizi tekrar giriniz.")]
        [DataType(DataType.Password)]
        [Display(Name = "Şifre (tekrar)")]
        [Compare(nameof(Password), ErrorMessage = "Şifreler uyuşmuyor.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        /// <summary>KVKK aydınlatma metni / kullanım koşulları onayı (zorunlu).</summary>
        [Range(typeof(bool), "true", "true", ErrorMessage = "Devam etmek için kullanım koşullarını ve aydınlatma metnini onaylamalısınız.")]
        [Display(Name = "Koşulları kabul ediyorum")]
        public bool AcceptTerms { get; set; }
    }
}
