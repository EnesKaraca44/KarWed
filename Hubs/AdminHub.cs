using System;
using System.Security.Claims;
using dugunsalonu.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Hubs
{
    /// <summary>
    /// Admin paneli için gerçek zamanlı bildirimler (yeni fotoğraf onay bekliyor vb.).
    /// Yalnızca giriş yapmış ve etkinliğin sahibi olan kullanıcı ilgili gruba katılabilir.
    /// </summary>
    [Authorize]
    public class AdminHub : Hub
    {
        private readonly ApplicationDbContext _context;

        public AdminHub(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task JoinEventGroup(string eventId)
        {
            if (!Guid.TryParse(eventId, out var id))
                throw new HubException("Geçersiz etkinlik.");

            var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            var isOwner = userId != null && await _context.WeddingEvents.AnyAsync(e => e.Id == id && e.UserId == userId);
            if (!isOwner)
                throw new HubException("Bu etkinliğe erişim yetkiniz yok.");

            await Groups.AddToGroupAsync(Context.ConnectionId, $"event-{id}");
        }
    }
}
