using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using System.Threading.Tasks;

namespace dugunsalonu.Hubs
{
    public class GuestHub : Hub
    {
        // Misafir oturum kimliği istemcide crypto.randomUUID() ile üretilir (tahmin edilemez).
        private static readonly Regex SessionIdPattern = new("^[A-Za-z0-9_-]{8,64}$", RegexOptions.Compiled);

        public async Task JoinGuestGroup(string guestSessionId)
        {
            if (string.IsNullOrEmpty(guestSessionId) || !SessionIdPattern.IsMatch(guestSessionId))
                throw new HubException("Geçersiz oturum.");

            await Groups.AddToGroupAsync(Context.ConnectionId, $"guest-{guestSessionId}");
        }
    }
}
