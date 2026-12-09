using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using dugunsalonu.Data;
using dugunsalonu.Hubs;
using dugunsalonu.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace dugunsalonu.Services
{
    /// <summary>
    /// Tüm gerçek zamanlı (SignalR) bildirimler buradan gönderilir; controller'lar hub'lara doğrudan erişmez.
    ///
    /// İSTEMCİ SÖZLEŞMESİ (JS tarafında birebir bu isimler kullanılmalı):
    ///   SlideshowHub  (/slideshowHub, grup: slug)       — istemci "JoinGroup(slug)" çağırır
    ///     "ReceiveNewPhoto" (entry)   entry = { id, photoPath, thumbnailPath, message, guestName, uploadedAt }
    ///     "RemoveEntry"     (id)      onaylı bir içerik kaldırıldı/gizlendi → ekrandan ve albümden çıkar
    ///   AdminHub      (/adminHub, grup: "event-{eventId}", yalnızca etkinlik sahibi katılabilir)
    ///     "NewPendingItems" (count)   onay bekleyen sayısı değişti (yeni yükleme, onay, red)
    ///     "EntryHandled"    (id)      bir bekleyen öğe onaylandı/reddedildi → diğer sekmelerden kaldır
    ///   GuestHub      (/guestHub, grup: "guest-{sessionId}")
    ///     "PhotoRejected"   ()        misafirin yüklemesi reddedildi
    ///     "PhotoApproved"   ()        misafirin yüklemesi onaylandı
    /// </summary>
    public interface ILiveEventNotifier
    {
        Task EntriesApprovedAsync(WeddingEvent weddingEvent, IEnumerable<GuestEntry> entries);
        Task EntryRemovedAsync(WeddingEvent weddingEvent, Guid entryId);
        Task PendingCountChangedAsync(Guid eventId);
        Task EntryHandledAsync(Guid eventId, Guid entryId);
        Task GuestRejectedAsync(string? guestSessionId);
    }

    public class LiveEventNotifier : ILiveEventNotifier
    {
        private readonly IHubContext<SlideshowHub> _slideshow;
        private readonly IHubContext<AdminHub> _admin;
        private readonly IHubContext<GuestHub> _guest;
        private readonly ApplicationDbContext _context;

        public LiveEventNotifier(IHubContext<SlideshowHub> slideshow, IHubContext<AdminHub> admin, IHubContext<GuestHub> guest, ApplicationDbContext context)
        {
            _slideshow = slideshow;
            _admin = admin;
            _guest = guest;
            _context = context;
        }

        public static object ToDto(GuestEntry e) => new
        {
            id = e.Id,
            photoPath = e.PhotoPath,
            thumbnailPath = e.ThumbnailPath ?? e.PhotoPath,
            message = e.Message,
            guestName = e.GuestName,
            uploadedAt = e.UploadedAt.ToString("HH:mm")
        };

        public async Task EntriesApprovedAsync(WeddingEvent weddingEvent, IEnumerable<GuestEntry> entries)
        {
            var list = entries.ToList();
            // Slayt ekranı sırayla gösterir (yeni gelenler kuyruğa eklenir).
            foreach (var entry in list.OrderBy(e => e.UploadedAt))
            {
                await _slideshow.Clients.Group(weddingEvent.Slug).SendAsync("ReceiveNewPhoto", ToDto(entry));
            }
            foreach (var sessionId in list.Select(e => e.GuestSessionId).Where(s => !string.IsNullOrEmpty(s)).Distinct())
            {
                await _guest.Clients.Group($"guest-{sessionId}").SendAsync("PhotoApproved");
            }
        }

        public Task EntryRemovedAsync(WeddingEvent weddingEvent, Guid entryId) =>
            _slideshow.Clients.Group(weddingEvent.Slug).SendAsync("RemoveEntry", entryId);

        public async Task PendingCountChangedAsync(Guid eventId)
        {
            var count = await _context.GuestEntries.CountAsync(e => e.EventId == eventId && !e.IsApproved);
            await _admin.Clients.Group($"event-{eventId}").SendAsync("NewPendingItems", count);
        }

        public Task EntryHandledAsync(Guid eventId, Guid entryId) =>
            _admin.Clients.Group($"event-{eventId}").SendAsync("EntryHandled", entryId);

        public Task GuestRejectedAsync(string? guestSessionId) =>
            string.IsNullOrEmpty(guestSessionId)
                ? Task.CompletedTask
                : _guest.Clients.Group($"guest-{guestSessionId}").SendAsync("PhotoRejected");
    }
}
