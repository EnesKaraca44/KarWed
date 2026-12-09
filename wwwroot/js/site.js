// KarWed — tüm sayfalarda kullanılan ortak yardımcılar.
// Layout'lar bu dosyayı <script src="~/js/site.js" asp-append-version="true"></script> ile yükler.

// ---------------------------------------------------------------------------
// Misafir oturum kimliği: reddedilen/onaylanan yükleme bildirimleri bu kimlikle gelir.
// crypto.randomUUID tahmin edilemez; sunucu ^[A-Za-z0-9_-]{8,64}$ biçimini bekler.
// ---------------------------------------------------------------------------
function getGuestSessionId() {
    var key = 'guestSessionId';
    var sessionId = null;
    try { sessionId = localStorage.getItem(key); } catch (e) { }
    if (!sessionId || !/^[A-Za-z0-9_-]{8,64}$/.test(sessionId)) {
        var raw = (window.crypto && crypto.randomUUID)
            ? crypto.randomUUID()
            : Array.from((window.crypto || window.msCrypto).getRandomValues(new Uint8Array(16)), function (b) { return b.toString(16).padStart(2, '0'); }).join('');
        sessionId = 'g_' + raw.replace(/-/g, '');
        try { localStorage.setItem(key, sessionId); } catch (e) { }
    }
    return sessionId;
}

// ---------------------------------------------------------------------------
// HTML kaçışlama: kullanıcı verisini (misafir adı, mesaj) DOM'a eklerken innerHTML yerine
// textContent kullanın; mecbur kalınırsa bu fonksiyondan geçirin.
// ---------------------------------------------------------------------------
function kwEscape(value) {
    return String(value == null ? '' : value)
        .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

// ---------------------------------------------------------------------------
// Toast bildirimi (alert() yerine). type: 'success' | 'error' | 'warning' | 'info'
// ---------------------------------------------------------------------------
function kwToast(message, type, timeoutMs) {
    var container = document.querySelector('.kw-toast-container');
    if (!container) {
        container = document.createElement('div');
        container.className = 'kw-toast-container';
        container.setAttribute('role', 'status');
        container.setAttribute('aria-live', 'polite');
        document.body.appendChild(container);
    }
    var icons = { success: 'bi-check-circle-fill', error: 'bi-exclamation-octagon-fill', warning: 'bi-exclamation-triangle-fill', info: 'bi-info-circle-fill' };
    var toast = document.createElement('div');
    toast.className = 'kw-toast ' + (type || 'info');
    var icon = document.createElement('i');
    icon.className = 'bi ' + (icons[type] || icons.info);
    icon.setAttribute('aria-hidden', 'true');
    var text = document.createElement('span');
    text.textContent = message;
    toast.appendChild(icon);
    toast.appendChild(text);
    container.appendChild(toast);
    setTimeout(function () {
        toast.classList.add('hide');
        setTimeout(function () { toast.remove(); }, 250);
    }, timeoutMs || 3500);
}

// ---------------------------------------------------------------------------
// Antiforgery token'lı fetch. Sunucu tüm POST isteklerinde token ister (AutoValidateAntiforgeryToken).
// Sayfada @Html.AntiForgeryToken() (veya asp-antiforgery'li bir form) bulunmalıdır.
// ---------------------------------------------------------------------------
function kwAntiforgeryToken() {
    var input = document.querySelector('input[name="__RequestVerificationToken"]');
    return input ? input.value : '';
}

function kwFetch(url, options) {
    options = options || {};
    options.headers = options.headers || {};
    options.credentials = options.credentials || 'same-origin';
    var method = (options.method || 'GET').toUpperCase();
    if (method !== 'GET' && method !== 'HEAD') {
        options.headers['RequestVerificationToken'] = kwAntiforgeryToken();
    }
    options.headers['X-Requested-With'] = 'XMLHttpRequest';
    // Misafir hız sınırı tarayıcı başına uygulanır (aynı salon WiFi'sindeki misafirler birbirini engellemesin)
    try {
        var gsid = localStorage.getItem('guestSessionId');
        if (gsid && /^[A-Za-z0-9_-]{8,64}$/.test(gsid)) options.headers['X-Guest-Session'] = gsid;
    } catch (e) { }
    return fetch(url, options);
}

// ---------------------------------------------------------------------------
// Panoya kopyalama (HTTP / eski tarayıcılar için yedekli)
// ---------------------------------------------------------------------------
function kwCopy(text, successMessage) {
    function fallback() {
        var ta = document.createElement('textarea');
        ta.value = text;
        ta.setAttribute('readonly', '');
        ta.style.position = 'fixed';
        ta.style.opacity = '0';
        document.body.appendChild(ta);
        ta.select();
        var ok = false;
        try { ok = document.execCommand('copy'); } catch (e) { }
        ta.remove();
        return ok;
    }
    var done = function () { kwToast(successMessage || 'Link panoya kopyalandı.', 'success'); };
    var fail = function () { window.prompt('Kopyalamak için Ctrl+C / Cmd+C:', text); };
    if (navigator.clipboard && window.isSecureContext) {
        return navigator.clipboard.writeText(text).then(done).catch(function () { fallback() ? done() : fail(); });
    }
    fallback() ? done() : fail();
    return Promise.resolve();
}

// ---------------------------------------------------------------------------
// Paylaş (mobilde yerel paylaşım menüsü, masaüstünde kopyala)
// ---------------------------------------------------------------------------
function kwShare(url, title) {
    if (navigator.share) {
        navigator.share({ title: title || document.title, url: url }).catch(function () { });
    } else {
        kwCopy(url);
    }
}

// ---------------------------------------------------------------------------
// SignalR bağlantısı: otomatik yeniden bağlanma + yeniden bağlanınca grubu tekrar katılma.
//   kwHub('/slideshowHub', function (conn) { return conn.invoke('JoinGroup', slug); }, { onReconnected: fn, onStateChange: fn })
// Dönen değer: connection (handler'ları start'tan önce .on ile ekleyin; start otomatik çağrılır).
// ---------------------------------------------------------------------------
function kwHub(url, join, opts) {
    opts = opts || {};
    if (!window.signalR) { console.warn('SignalR yüklenmedi'); return null; }
    var connection = new signalR.HubConnectionBuilder()
        .withUrl(url)
        .withAutomaticReconnect([0, 2000, 5000, 10000, 20000, 30000])
        .build();
    var notify = function (state) { if (opts.onStateChange) opts.onStateChange(state); };

    connection.onreconnecting(function () { notify('reconnecting'); });
    connection.onreconnected(function () {
        notify('connected');
        Promise.resolve(join ? join(connection) : null).catch(function () { });
        if (opts.onReconnected) opts.onReconnected();
    });
    connection.onclose(function () {
        notify('disconnected');
        // Otomatik deneme bitti: 15 sn'de bir yeniden başlat (uzun düğün gecesi boyunca bağlı kalsın)
        setTimeout(function retry() {
            connection.start().then(function () {
                notify('connected');
                Promise.resolve(join ? join(connection) : null).catch(function () { });
                if (opts.onReconnected) opts.onReconnected();
            }).catch(function () { setTimeout(retry, 15000); });
        }, 15000);
    });

    // handler'lar eklendikten sonra başlasın
    setTimeout(function start() {
        connection.start().then(function () {
            notify('connected');
            return join ? join(connection) : null;
        }).catch(function () { notify('disconnected'); setTimeout(start, 5000); });
    }, 0);
    return connection;
}
