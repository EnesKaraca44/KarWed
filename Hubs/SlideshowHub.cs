using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace dugunsalonu.Hubs
{
    public class SlideshowHub : Hub
    {
        // İstemciler (slayt ekranı ve misafir albümü) belirli bir etkinlik grubuna (slug) katılır.
        // Slug zaten herkese açık albüm linkidir; gruba katılmak yalnızca onaylı içerikleri alır.
        public async Task JoinGroup(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug) || slug.Length > 120)
                throw new HubException("Geçersiz etkinlik.");

            await Groups.AddToGroupAsync(Context.ConnectionId, slug);
        }
    }
}
