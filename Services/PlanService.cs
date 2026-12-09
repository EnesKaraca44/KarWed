using System;
using System.Linq;
using System.Threading.Tasks;
using dugunsalonu.Data;
using dugunsalonu.Models;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Services
{
    /// <summary>
    /// Satın alınan planların etkinliklere bağlanması.
    /// Kural: bir ödeme TEK bir etkinliğe uygulanır. Etkinliği olmayan kullanıcı ödeme yaparsa
    /// kayıt EventId = null olarak tutulur ve kullanıcının oluşturduğu ilk etkinliğe bağlanır
    /// (eskiden TempData'da tutuluyordu ve kolayca kayboluyordu).
    /// </summary>
    public static class PlanService
    {
        /// <summary>
        /// Kullanıcının henüz bir etkinliğe bağlanmamış başarılı ödemesi varsa onu bu etkinliğe bağlar
        /// ve etkinliğin planını döner; yoksa Free döner. SaveChanges çağıran tarafa bırakılır.
        /// </summary>
        public static async Task<PlanType> ClaimPendingPlanAsync(ApplicationDbContext context, string userId, Guid eventId)
        {
            var pending = await context.PaymentRecords
                .Where(p => p.UserId == userId && p.EventId == null && p.Status == PaymentStatus.Succeeded)
                .OrderByDescending(p => p.Plan)
                .ThenBy(p => p.CreatedAt)
                .FirstOrDefaultAsync();

            if (pending == null) return PlanType.Free;

            pending.EventId = eventId;
            pending.AppliedAt = AppTime.Now;
            return pending.Plan;
        }

        /// <summary>Kullanıcının bir etkinliğe bağlanmayı bekleyen ödemesi var mı?</summary>
        public static Task<PaymentRecord?> GetPendingPaymentAsync(ApplicationDbContext context, string userId) =>
            context.PaymentRecords
                .Where(p => p.UserId == userId && p.EventId == null && p.Status == PaymentStatus.Succeeded)
                .OrderByDescending(p => p.Plan)
                .FirstOrDefaultAsync();
    }
}
