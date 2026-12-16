using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace PokeIdleMulti;

enum LivePlatform { Twitch, Kick }

/// <summary>
/// Assiste as lives da lista para juntar os pontos do canal na Twitch e na Kick (o PokeIdle troca esses pontos
/// por bônus). As duas plataformas só dão pontos a quem está logado e com o vídeo rodando, então cada live
/// roda de verdade, mas do jeito mais leve possível:
/// - navegador SEPARADO do jogo (pasta data\Lives), com som desligado e liberado para frear páginas escondidas
///   (o do jogo não pode frear, senão o jogo atrasa);
/// - cada live escondida (não desenha nada na tela);
/// - a lista de qualidades do vídeo é reescrita para só sobrar a menor (160p): o player nem tem como subir;
/// - sem imagens, fontes, propagandas, extensões da Twitch e sem as mensagens do chat (o que mais pesa);
/// - no máximo 2 lives por plataforma em cada conta (a Twitch só conta 2 canais ao mesmo tempo).
/// Cada conta do jogo tem o seu perfil aqui (mesmo nome), então o login da Twitch/Kick é por conta.
/// </summary>
sealed class LiveWatcher : IDisposable
{
    public const int MaxPerPlatform = 2;
    const int CheckEveryMs = 3 * 60_000;
    /// <summary>Live que parou de tocar (acabou, raid para outro canal): fica fora por um tempo.</summary>
    static readonly TimeSpan OfflinePause = TimeSpan.FromMinutes(6);
    /// <summary>Tempo que uma live aberta tem para começar a tocar antes de ser dada como offline.</summary>
    static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(100);
    const string SondaProfile = "lives-sonda";
    // Client-ID público do site da Twitch (só leitura de quem está ao vivo).
    const string TwitchWebClientId = "kimne78kx3ncx6brgo4mv6wki5h1ko";

    // Navegador das lives: som desligado, vídeo pode começar sozinho, e SEM os "não frear" do navegador do jogo
    // (páginas escondidas ficam com prioridade baixa e timers no máximo ~1x por segundo, como abas em 2º plano).
    // Só o congelamento pesado (1x por minuto) fica desligado, para o player não ficar sem vídeo.
    // Menos processos (cada um custa memória fixa): a parte gráfica e o áudio rodam dentro do processo
    // principal, sem processo "de reserva", e as lives do mesmo site na mesma conta dividem um processo.
    const string LiveBrowserArgs =
        "--mute-audio --autoplay-policy=no-user-gesture-required " +
        "--in-process-gpu --renderer-process-limit=1 " +
        "--disable-features=IntensiveWakeUpThrottling,CalculateNativeWinOcclusion," +
        "SpareRendererForSitePerProcess,AudioServiceOutOfProcess";

    static string LiveDataDir => Path.Combine(AppState.DataDir, "Lives");

    // Bloqueados em toda live (nada disso é preciso para o vídeo tocar e contar os minutos assistidos).
    static readonly string[] BlockedUrls =
    {
        "*://*.ext-twitch.tv/*",          // extensões da Twitch (painéis/overlays: cada uma é um processo a mais)
        "*://*.amazon-adsystem.com/*",
        "*://*.doubleclick.net/*",
        "*://imasdk.googleapis.com/*",
        "*://*.googlesyndication.com/*",
        "*://*.googletagmanager.com/*",
        "*://*.scorecardresearch.com/*",
        "*://*.imrworldwide.com/*",
        "*://*.stripe.com/*",             // quadros de pagamento que a Kick carrega em cada página
        "*://*.stripe.network/*",
        "*://static.kick.com/rewards/*",  // vídeos decorativos de recompensas da Kick (1080p, repetindo sem parar)
    };

    public sealed class Live
    {
        public LivePlatform Platform;
        public string Channel;
        public string Profile;
        public CoreWebView2Controller Ctl;
        public DateTime Opened;
        public DateTime LastPlaying;
        public bool Playing;
        public int Height;
        public string Balance = "";
        public int Bonus;
        public DateTime ChestCheckedAt;
        public bool Closed;
    }

    readonly Form owner;
    readonly AppState state;
    readonly Func<IEnumerable<SlotState>> openSlots;
    readonly Func<string, CoreWebView2CookieManager> gameCookies;
    readonly System.Windows.Forms.Timer timer;
    readonly HttpClient http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };
    readonly Dictionary<string, bool> liveNow = new();        // "t:canal" -> ao vivo na última checagem
    readonly Dictionary<string, DateTime> pausedUntil = new(); // live que parou de tocar
    readonly HashSet<string> loginCopied = new();
    readonly Dictionary<string, (bool Twitch, bool Kick)> logins = new(); // perfil -> tem login em cada plataforma
    CoreWebView2Environment env;
    Task<CoreWebView2Environment> envTask;
    CoreWebView2Controller kickSonda;
    bool busy, again, disposed;

    public readonly List<Live> Lives = new();
    public DateTime LastCheck { get; private set; }
    public event Action Changed;

    /// <param name="gameCookies">Cookies da conta no navegador do jogo (para trazer um login já feito lá).</param>
    public LiveWatcher(Form owner, AppState state, Func<IEnumerable<SlotState>> openSlots,
        Func<string, CoreWebView2CookieManager> gameCookies)
    {
        this.owner = owner;
        this.state = state;
        this.openSlots = openSlots;
        this.gameCookies = gameCookies;
        timer = new System.Windows.Forms.Timer { Interval = 20_000 }; // 1ª checagem logo depois do jogo carregar
        timer.Tick += (_, _) => { timer.Interval = CheckEveryMs; CheckNow(); };
        timer.Start();
        chestTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        chestTimer.Tick += (_, _) => _ = CheckNextChestAsync();
        chestTimer.Start();
        pointsTimer = new System.Windows.Forms.Timer { Interval = 3 * 60_000 }; // 1ª leitura com as lives já rodando
        pointsTimer.Tick += (_, _) => { pointsTimer.Interval = (int)PointsEvery.TotalMilliseconds; _ = RefreshWatchingPointsAsync(); };
        pointsTimer.Start();
    }

    readonly System.Windows.Forms.Timer chestTimer;
    bool chestBusy;
    static readonly TimeSpan ChestEvery = TimeSpan.FromMinutes(5);

    // ---------- Baú de bônus e saldo da Twitch ----------
    // O vídeo da Twitch roda no player avulso (só o player, bem mais leve que a página do canal), mas o baú
    // (+50) e o saldo só aparecem no chat. Então, a cada 5 min por live, o chat avulso do canal abre escondido
    // por alguns segundos: clica no baú se houver, lê o saldo e fecha. Uma live por vez, para não dar picos.

    async Task CheckNextChestAsync()
    {
        if (chestBusy || disposed || env == null) return;
        var live = Lives.Where(l => l.Platform == LivePlatform.Twitch && l.Ctl != null && !l.Closed &&
                                    DateTime.Now - l.ChestCheckedAt >= ChestEvery)
                        .OrderBy(l => l.ChestCheckedAt).FirstOrDefault();
        if (live == null) return;
        chestBusy = true;
        live.ChestCheckedAt = DateTime.Now;
        ProcessMonitor.Event($"baú: checando twitch:{live.Channel} {live.Profile}");
        CoreWebView2Controller ctl = null;
        try
        {
            var co = env.CreateCoreWebView2ControllerOptions();
            co.ProfileName = live.Profile;
            ctl = await env.CreateCoreWebView2ControllerAsync(owner.Handle, co);
            ctl.IsVisible = false;
            var core = ctl.CoreWebView2;
            core.IsMuted = true;
            core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            core.NewWindowRequested += (_, a) => a.Handled = true;
            SetupRequestFilters(core);
            var done = new TaskCompletionSource<string>();
            core.WebMessageReceived += (_, a) => done.TrySetResult(a.TryGetWebMessageAsString());
            await core.AddScriptToExecuteOnDocumentCreatedAsync(ChestScript);
            core.Navigate($"https://www.twitch.tv/popout/{live.Channel}/chat");
            if (await Task.WhenAny(done.Task, Task.Delay(80_000)) == done.Task && !live.Closed)
            {
                using var doc = JsonDocument.Parse(done.Task.Result);
                var saldo = doc.RootElement.GetProperty("saldo").GetString() ?? "";
                if (saldo.Length > 0 && !hasExactBalance.Contains(live)) live.Balance = saldo;
                live.Bonus += doc.RootElement.GetProperty("bonus").GetInt32();
                ProcessMonitor.Event($"baú: fim twitch:{live.Channel} saldo={saldo} baús={live.Bonus}");
                Changed?.Invoke();
                _ = RefreshPointsAsync(live.Profile, allowTempPage: false); // saldo exato (já com o baú)
            }
        }
        catch { }
        finally
        {
            try { ctl?.Close(); } catch { }
            chestBusy = false;
        }
    }

    /// <summary>Chat avulso: espera os pontos do canal aparecerem, clica no baú se houver e devolve o saldo.</summary>
    const string ChestScript = """
        (() => {
          if (window.top !== window || window.__pmBau) return;
          window.__pmBau = 1;
          let n = 0, bonus = 0, comSaldo = 0;
          const t = setInterval(() => {
            n++;
            const bau = document.querySelector('.claimable-bonus__icon');
            if (bau) { (bau.closest('button') || bau).click(); bonus++; }
            const saldo = (document.querySelector('[data-test-selector="copo-balance-string"]')?.textContent || '').trim();
            if (saldo) comSaldo++;
            // Com o saldo na tela, espera mais ~10 s (o baú aparece logo depois); sem ele, desiste em ~50 s.
            if (comSaldo >= 5 || n >= 25) {
              clearInterval(t);
              chrome.webview.postMessage(JSON.stringify({ saldo, bonus }));
            }
          }, 2000);
        })();
        """;

    int PerPlatform => Math.Clamp(state.LivesPerPlatform, 1, MaxPerPlatform);

    /// <summary>O navegador das lives, se já foi criado (para o diagnóstico).</summary>
    public CoreWebView2Environment Env => env;

    /// <summary>O navegador das lives (criado só quando é preciso).</summary>
    public Task<CoreWebView2Environment> GetEnvAsync()
    {
        envTask ??= CreateEnvAsync();
        return envTask;
    }

    async Task<CoreWebView2Environment> CreateEnvAsync()
    {
        try
        {
            Directory.CreateDirectory(LiveDataDir);
            var args = LiveBrowserArgs +
                (Program.Diagnostic ? " --remote-debugging-address=127.0.0.1 --remote-debugging-port=9223" : "");
            var opts = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = args };
            env = await CoreWebView2Environment.CreateAsync(null, LiveDataDir, opts);
            env.BrowserProcessExited += (_, _) => OnBrowserExited();
            return env;
        }
        catch
        {
            envTask = null; // tenta de novo na próxima
            throw;
        }
    }

    /// <summary>O navegador das lives fechou/caiu: tudo dele morreu junto. Recria na próxima checagem.</summary>
    void OnBrowserExited()
    {
        ProcessMonitor.Event("navegador das lives FECHOU/CAIU");
        envTask = null;
        foreach (var l in Lives.ToList()) { l.Ctl = null; Close(l); }
        kickSonda = null;
        if (disposed) return;
        Changed?.Invoke();
        Later(CheckNow);
    }

    static readonly Rectangle OffScreen = new(-4000, -4000, 320, 180);

    static string Key(LivePlatform p, string ch) => (p == LivePlatform.Twitch ? "t:" : "k:") + ch;

    /// <summary>Página do canal (para você abrir e resgatar).</summary>
    public static string Url(LivePlatform p, string ch) =>
        p == LivePlatform.Twitch ? $"https://www.twitch.tv/{ch}" : $"https://kick.com/{ch}";

    /// <summary>
    /// O que roda escondido: só o player avulso oficial de cada plataforma (sem chat, menu e o resto do site).
    /// Medido: os dois rendem os mesmos pontos que a página do canal (Twitch +10 a cada 5 min mais o baú,
    /// Kick +10 a cada 5 min — o player da Kick abre a mesma conexão de "assistindo" do site).
    /// </summary>
    static string PlayerUrl(LivePlatform p, string ch) =>
        p == LivePlatform.Twitch
            ? $"https://player.twitch.tv/?channel={ch}&parent=twitch.tv&player=popout&muted=false&quality=160p30"
            : $"https://player.kick.com/{ch}";

    /// <summary>null = não deu para saber (tenta abrir e a própria página diz se está tocando).</summary>
    public bool? IsLive(LivePlatform p, string ch)
    {
        var k = Key(p, ch);
        if (pausedUntil.TryGetValue(k, out var until) && until > DateTime.Now) return false;
        return liveNow.TryGetValue(k, out var v) ? v : null;
    }

    public List<Live> LivesOf(string profile) => Lives.Where(l => l.Profile == profile).ToList();

    // ---------- Saldo de pontos de cada conta ----------
    // Twitch: a API do site responde direto ao app com o login da conta (cookie "auth-token").
    // Kick: o Cloudflare barra o app, então a leitura roda dentro de uma página da Kick com o token da conta
    // (a live da Kick que a conta já tem aberta ou, se não tiver, uma resposta JSON leve aberta só para isso).
    // "Farmado" soma só o que entra (saldo subiu); quando o saldo cai (resgate) não desconta.

    static readonly TimeSpan PointsEvery = TimeSpan.FromMinutes(10);
    readonly System.Windows.Forms.Timer pointsTimer;
    readonly HashSet<string> pointsBusy = new();
    readonly HashSet<string> pointsAgain = new();

    /// <summary>Canais que a conta assistiu hoje (ou está assistindo agora) numa plataforma.</summary>
    List<string> WatchedToday(string profile, LivePlatform p)
    {
        var prefix = PointsKey(profile, p, "");
        var list = state.Points.Where(e => e.Key.StartsWith(prefix) && e.Value.Watched.Date == DateTime.Today)
                               .Select(e => e.Key[prefix.Length..]).ToList();
        foreach (var l in Lives.Where(l => l.Profile == profile && l.Platform == p && !l.Closed))
            if (!list.Contains(l.Channel.ToLowerInvariant())) list.Add(l.Channel.ToLowerInvariant());
        return list;
    }
    readonly HashSet<Live> hasExactBalance = new();

    public static string PointsKey(string profile, LivePlatform p, string ch) =>
        $"{profile}|{(p == LivePlatform.Twitch ? "twitch" : "kick")}|{ch.ToLowerInvariant()}";

    /// <summary>Lê de novo os saldos das contas que estão assistindo (sem abrir página extra).</summary>
    async Task RefreshWatchingPointsAsync()
    {
        foreach (var profile in Lives.Select(l => l.Profile).Distinct().ToList())
            await RefreshPointsAsync(profile, allowTempPage: false);
    }

    /// <summary>
    /// Lê o saldo da conta em cada canal da lista e guarda em state.Points.
    /// <paramref name="allowTempPage"/>: se a conta não tem live da Kick aberta, abre uma página escondida para ler.
    /// </summary>
    public async Task RefreshPointsAsync(string profile, bool allowTempPage = true)
    {
        if (disposed) return;
        if (!pointsBusy.Add(profile)) { pointsAgain.Add(profile); return; }
        CoreWebView2Controller temp = null;
        try
        {
            var e = await GetEnvAsync();
            string twTok = null, kTok = null;
            async Task Scan(CoreWebView2CookieManager cm)
            {
                if (cm == null) return;
                twTok ??= (await cm.GetCookiesAsync("https://www.twitch.tv"))
                    .FirstOrDefault(c => c.Name == "auth-token" && c.Value.Length > 0)?.Value;
                kTok ??= (await cm.GetCookiesAsync("https://kick.com"))
                    .FirstOrDefault(c => c.Name == "session_token" && c.Value.Length > 20)?.Value;
            }
            async Task<CoreWebView2Controller> Hidden()
            {
                var co = e.CreateCoreWebView2ControllerOptions();
                co.ProfileName = profile;
                var c = await e.CreateCoreWebView2ControllerAsync(owner.Handle, co);
                c.IsVisible = false;
                c.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
                c.CoreWebView2.NewWindowRequested += (_, a) => a.Handled = true;
                return c;
            }
            try { await Scan(gameCookies(profile)); } catch { }
            var kickLive = Lives.FirstOrDefault(l => l.Profile == profile && l.Platform == LivePlatform.Kick && l.Ctl != null && !l.Closed);
            var anyLive = kickLive ?? Lives.FirstOrDefault(l => l.Profile == profile && l.Ctl != null && !l.Closed);
            if (anyLive != null) await Scan(anyLive.Ctl.CoreWebView2.CookieManager);
            else if ((twTok == null || kTok == null) && allowTempPage)
            {
                temp = await Hidden(); // conta sem live aberta: lê os cookies do perfil dela aqui
                await Scan(temp.CoreWebView2.CookieManager);
            }

            var twList = WatchedToday(profile, LivePlatform.Twitch);
            var kList = WatchedToday(profile, LivePlatform.Kick);
            if (twTok != null && twList.Count > 0) await ReadTwitchPointsAsync(profile, twTok, twList);
            if (kTok != null && kList.Count > 0 && (kickLive != null || allowTempPage))
            {
                var page = kickLive?.Ctl.CoreWebView2;
                if (page == null)
                {
                    temp ??= await Hidden();
                    page = temp.CoreWebView2;
                    await NavigateAndWaitAsync(page, $"https://kick.com/api/v2/channels/{kList[0]}");
                    await Task.Delay(1500); // se o Cloudflare pedir verificação, ele resolve e recarrega sozinho
                }
                await ReadKickPointsAsync(profile, page, Uri.UnescapeDataString(kTok), kList);
            }
            try { state.Save(); } catch { }
            Changed?.Invoke();
        }
        catch { }
        finally
        {
            try { temp?.Close(); } catch { }
            pointsBusy.Remove(profile);
            if (pointsAgain.Remove(profile)) _ = RefreshPointsAsync(profile, allowTempPage);
        }
    }

    async Task ReadTwitchPointsAsync(string profile, string token, List<string> channels)
    {
        // A API aceita no máximo 15 consultas por pedido: vai em grupos de 10 canais.
        foreach (var chunk in channels.Chunk(10))
        {
            var q = new StringBuilder("{");
            for (int i = 0; i < chunk.Length; i++)
                q.Append($" c{i}: user(login: {JsonSerializer.Serialize(chunk[i])}) {{ channel {{ self {{ communityPoints {{ balance }} }} }} }}");
            q.Append(" }");
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { query = q.ToString() }), Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("Client-ID", TwitchWebClientId);
            req.Headers.TryAddWithoutValidation("Authorization", "OAuth " + token);
            using var res = await http.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                ProcessMonitor.Event($"pontos: twitch falhou {profile} {(int)res.StatusCode} {body[..Math.Min(body.Length, 160)]}");
                continue;
            }
            for (int i = 0; i < chunk.Length; i++)
            {
                if (data.TryGetProperty($"c{i}", out var u) && u.ValueKind == JsonValueKind.Object &&
                    u.TryGetProperty("channel", out var c) && c.ValueKind == JsonValueKind.Object &&
                    c.TryGetProperty("self", out var s) && s.ValueKind == JsonValueKind.Object &&
                    s.TryGetProperty("communityPoints", out var cp) && cp.ValueKind == JsonValueKind.Object &&
                    cp.TryGetProperty("balance", out var b) && b.ValueKind == JsonValueKind.Number)
                    RecordPoints(profile, LivePlatform.Twitch, chunk[i], b.GetInt64());
            }
        }
    }

    async Task ReadKickPointsAsync(string profile, CoreWebView2 page, string token, List<string> list)
    {
        var expr = "Promise.all(" + JsonSerializer.Serialize(list) +
            ".map(s => fetch('https://kick.com/api/v2/channels/' + encodeURIComponent(s) + '/points', " +
            "{ headers: { Authorization: 'Bearer ' + " + JsonSerializer.Serialize(token) + ", Accept: 'application/json' } })" +
            ".then(r => r.ok ? r.json().then(j => (j && j.data && typeof j.data.points === 'number') ? j.data.points : -1) : -1)" +
            ".catch(() => -1)))";
        var json = await page.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            JsonSerializer.Serialize(new { expression = expr, awaitPromise = true, returnByValue = true }));
        using var doc = JsonDocument.Parse(json);
        var arr = doc.RootElement.GetProperty("result").GetProperty("value");
        int i = 0;
        foreach (var v in arr.EnumerateArray())
        {
            var ch = list[i++];
            if (v.ValueKind == JsonValueKind.Number && v.GetDouble() >= 0)
                RecordPoints(profile, LivePlatform.Kick, ch, (long)v.GetDouble());
        }
    }

    void RecordPoints(string profile, LivePlatform p, string ch, long balance)
    {
        var k = PointsKey(profile, p, ch);
        var now = DateTime.Now;
        if (!state.Points.TryGetValue(k, out var entry))
            state.Points[k] = entry = new PointsEntry { Watched = now };
        if (entry.TodayDate != DateTime.Today) { entry.TodayDate = DateTime.Today; entry.FarmedToday = 0; } // virou o dia
        if (entry.Balance < 0) entry.Since = now;              // 1ª leitura: o "farmado" conta daqui
        else if (balance > entry.Balance)
        {
            entry.Farmed += balance - entry.Balance;
            entry.FarmedToday += balance - entry.Balance;
        }
        entry.Balance = balance;
        entry.Updated = now;
        foreach (var l in Lives.Where(l => l.Profile == profile && l.Platform == p &&
                                           string.Equals(l.Channel, ch, StringComparison.OrdinalIgnoreCase)))
        {
            l.Balance = balance.ToString("N0");
            hasExactBalance.Add(l);
        }
        ProcessMonitor.Event($"pontos: {profile} {p}:{ch} saldo={balance} farmado={entry.Farmed}");
    }

    /// <summary>
    /// Conta apagada: fecha as lives dela, esquece pontos e login e apaga o perfil dela no navegador das lives
    /// (onde ficam os logins da Twitch e da Kick).
    /// </summary>
    public async Task ForgetAccountAsync(string profile)
    {
        foreach (var l in Lives.Where(l => l.Profile == profile).ToList()) Close(l);
        ForgetLogin(profile);
        foreach (var k in state.Points.Keys.Where(k => k.StartsWith(profile + "|")).ToList()) state.Points.Remove(k);
        Changed?.Invoke();
        if (env == null && !Directory.Exists(Path.Combine(LiveDataDir, "EBWebView", "WV2Profile_" + profile))) return;
        try
        {
            var e = await GetEnvAsync();
            var co = e.CreateCoreWebView2ControllerOptions();
            co.ProfileName = profile;
            var ctl = await e.CreateCoreWebView2ControllerAsync(owner.Handle, co);
            ctl.IsVisible = false;
            try { ctl.CoreWebView2.Profile.Delete(); } // o motor apaga a pasta do perfil
            finally { try { ctl.Close(); } catch { } }
            ProcessMonitor.Event($"lives: perfil apagado {profile}");
        }
        catch { }
    }

    // ---------- Login de cada conta ----------
    // Twitch: o cookie "auth-token". Kick: o token de sessão (formato "123456|abc…", que ela guarda num cookie).
    // Vale o login feito no navegador das lives OU no do jogo (ele é copiado quando a primeira live abre).

    static readonly Regex KickTokenRx = new(@"^\d+(\||%7C)[A-Za-z0-9]{20,}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static bool HasTwitchLogin(IEnumerable<CoreWebView2Cookie> cs) =>
        cs.Any(c => c.Name == "auth-token" && c.Value.Length > 0);

    static bool HasKickLogin(IEnumerable<CoreWebView2Cookie> cs) =>
        cs.Any(c => KickTokenRx.IsMatch(c.Value) || (c.Name == "session_token" && c.Value.Length > 20));

    /// <summary>Login conhecido da conta (null = ainda não conferido).</summary>
    public (bool Twitch, bool Kick)? LoginOf(string profile) =>
        logins.TryGetValue(profile, out var l) ? l : null;

    /// <summary>Esquece o login guardado (ex.: depois de fechar a janela de entrar): confere de novo na próxima.</summary>
    public void ForgetLogin(string profile)
    {
        logins.Remove(profile);
        loginCopied.Remove(profile);
    }

    /// <summary>Confere nos cookies se a conta está logada na Twitch e na Kick.</summary>
    public async Task<(bool Twitch, bool Kick)> RefreshLoginAsync(string profile)
    {
        bool t = false, k = false;
        async Task Scan(CoreWebView2CookieManager cm)
        {
            if (cm == null) return;
            t |= HasTwitchLogin(await cm.GetCookiesAsync("https://www.twitch.tv"));
            k |= HasKickLogin(await cm.GetCookiesAsync("https://kick.com"));
        }
        try { await Scan(gameCookies(profile)); } catch { }
        try
        {
            var open = Lives.FirstOrDefault(l => l.Profile == profile && l.Ctl != null);
            if (open != null) await Scan(open.Ctl.CoreWebView2.CookieManager);
            else
            {
                // Navegador invisível só para ler os cookies deste perfil (fecha em seguida).
                ProcessMonitor.Event($"login: lendo cookies {profile}");
                var e = await GetEnvAsync();
                var co = e.CreateCoreWebView2ControllerOptions();
                co.ProfileName = profile;
                var ctl = await e.CreateCoreWebView2ControllerAsync(owner.Handle, co);
                try
                {
                    ctl.IsVisible = false;
                    await Scan(ctl.CoreWebView2.CookieManager);
                }
                finally { ctl.Close(); }
            }
        }
        catch { }
        logins[profile] = (t, k);
        ProcessMonitor.Event($"login: {profile} twitch={t} kick={k}");
        return (t, k);
    }

    /// <summary>Confere quem está ao vivo e abre/fecha as lives de cada conta. Seguro chamar a qualquer hora.</summary>
    public async void CheckNow()
    {
        if (disposed) return;
        if (busy) { again = true; return; }
        busy = true;
        try
        {
            do
            {
                again = false;
                await CheckAsync();
            } while (again && !disposed);
        }
        catch { }
        finally { busy = false; }
    }

    async Task CheckAsync()
    {
        ProcessMonitor.Event("checagem: início");
        var watching = openSlots().Where(s => s.WatchLives).ToList();
        bool anyChannel = state.TwitchChannels.Count + state.KickChannels.Count > 0;
        if (watching.Count == 0 || !anyChannel)
        {
            foreach (var l in Lives.ToList()) Close(l);
            CloseSonda();
            LastCheck = DateTime.Now;
            Changed?.Invoke();
            return;
        }

        var e = await GetEnvAsync();
        await RefreshTwitchAsync();
        await RefreshKickAsync(e);
        if (disposed) return;

        // As primeiras da lista (na sua ordem) que estão ao vivo, em cada plataforma, para cada conta marcada —
        // e só nas plataformas em que a conta está logada (sem login não ganha ponto: nem abre).
        var want = new HashSet<(string Profile, LivePlatform P, string Ch)>();
        foreach (var s in watching)
        {
            var login = LoginOf(s.Profile) ?? await RefreshLoginAsync(s.Profile);
            if (disposed) return;
            if (login.Twitch)
                foreach (var ch in state.TwitchChannels.Where(c => IsLive(LivePlatform.Twitch, c) != false).Take(PerPlatform))
                    want.Add((s.Profile, LivePlatform.Twitch, ch));
            if (login.Kick)
                foreach (var ch in state.KickChannels.Where(c => IsLive(LivePlatform.Kick, c) != false).Take(PerPlatform))
                    want.Add((s.Profile, LivePlatform.Kick, ch));
        }
        foreach (var l in Lives.ToList())
            if (!want.Contains((l.Profile, l.Platform, l.Channel))) Close(l);
        foreach (var w in want)
        {
            if (disposed) return;
            if (!Lives.Any(l => l.Profile == w.Profile && l.Platform == w.P && l.Channel == w.Ch))
                await OpenAsync(e, w.Profile, w.P, w.Ch);
        }
        LastCheck = DateTime.Now;
        Changed?.Invoke();
    }

    // ---------- Quem está ao vivo ----------

    async Task RefreshTwitchAsync()
    {
        var list = state.TwitchChannels.ToList();
        if (list.Count == 0) return;
        try
        {
            var q = new StringBuilder("query{");
            for (int i = 0; i < list.Count; i++)
                q.Append($"c{i}:user(login:{JsonSerializer.Serialize(list[i])}){{stream{{id}}}} ");
            q.Append('}');
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { query = q.ToString() }), Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("Client-ID", TwitchWebClientId);
            using var resp = await http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var data = doc.RootElement.GetProperty("data");
            for (int i = 0; i < list.Count; i++)
            {
                bool on = data.TryGetProperty($"c{i}", out var u) && u.ValueKind == JsonValueKind.Object &&
                          u.TryGetProperty("stream", out var st) && st.ValueKind == JsonValueKind.Object;
                liveNow[Key(LivePlatform.Twitch, list[i])] = on;
            }
        }
        catch
        {
            foreach (var ch in list) liveNow.Remove(Key(LivePlatform.Twitch, ch)); // não sabe: a página decide
        }
    }

    /// <summary>
    /// A Kick fica atrás do Cloudflare, que barra programas comuns. Então a checagem roda dentro de um
    /// navegador escondido (perfil próprio, sem login) aberto numa resposta JSON leve da própria Kick.
    /// </summary>
    async Task RefreshKickAsync(CoreWebView2Environment e)
    {
        var list = state.KickChannels.ToList();
        if (list.Count == 0) { CloseSonda(); return; }
        try
        {
            // Abre só para checar e fecha em seguida (o cookie do Cloudflare fica guardado no perfil dela).
            if (kickSonda == null)
            {
                var co = e.CreateCoreWebView2ControllerOptions();
                co.ProfileName = SondaProfile;
                ProcessMonitor.Event("sonda kick: abrindo");
                kickSonda = await e.CreateCoreWebView2ControllerAsync(owner.Handle, co);
                kickSonda.IsVisible = false;
                kickSonda.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
                kickSonda.CoreWebView2.NewWindowRequested += (_, a) => a.Handled = true;
                await NavigateAndWaitAsync(kickSonda.CoreWebView2, $"https://kick.com/api/v2/channels/{list[0]}");
                await Task.Delay(1500); // se o Cloudflare pedir verificação, ele resolve e recarrega sozinho
            }
            var expr = JsonSerializer.Serialize(list) +
                ".map(s => fetch('/api/v2/channels/' + encodeURIComponent(s), { credentials: 'include' })" +
                ".then(r => r.ok ? r.json().then(j => (j && j.livestream) ? 1 : 0) : (r.status === 404 ? 0 : -1))" +
                ".catch(() => -1))";
            var json = await kickSonda.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                JsonSerializer.Serialize(new { expression = "Promise.all(" + expr + ")", awaitPromise = true, returnByValue = true }));
            using var doc = JsonDocument.Parse(json);
            var arr = doc.RootElement.GetProperty("result").GetProperty("value");
            int i = 0;
            foreach (var v in arr.EnumerateArray())
            {
                var k = Key(LivePlatform.Kick, list[i++]);
                int r = v.GetInt32();
                if (r < 0) liveNow.Remove(k); else liveNow[k] = r == 1;
            }
        }
        catch
        {
            foreach (var ch in list) liveNow.Remove(Key(LivePlatform.Kick, ch));
        }
        finally
        {
            CloseSonda();
        }
    }

    static async Task NavigateAndWaitAsync(CoreWebView2 core, string url)
    {
        var done = new TaskCompletionSource<bool>();
        void Handler(object s, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e.IsSuccess);
        core.NavigationCompleted += Handler;
        try
        {
            core.Navigate(url);
            await Task.WhenAny(done.Task, Task.Delay(20_000));
        }
        finally { core.NavigationCompleted -= Handler; }
    }

    void CloseSonda()
    {
        try { kickSonda?.Close(); } catch { }
        kickSonda = null;
    }

    // ---------- Abrir / fechar lives ----------

    async Task OpenAsync(CoreWebView2Environment e, string profile, LivePlatform p, string ch)
    {
        var live = new Live { Platform = p, Channel = ch, Profile = profile, Opened = DateTime.Now };
        Lives.Add(live);
        ProcessMonitor.Event($"live: abrindo {p}:{ch} {profile}");
        try
        {
            var co = e.CreateCoreWebView2ControllerOptions();
            co.ProfileName = profile;
            var ctl = await e.CreateCoreWebView2ControllerAsync(owner.Handle, co);
            if (live.Closed || disposed) { ctl.Close(); return; }
            live.Ctl = ctl;
            // O navegador não inicia vídeo numa página que nunca foi "vista". Então ela nasce visível, mas FORA
            // da área da janela (você não vê nada), e é escondida assim que o vídeo começa (OnPageReport).
            ctl.Bounds = OffScreen;
            ctl.IsVisible = true;
            var core = ctl.CoreWebView2;
            core.IsMuted = true;
            core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.WebMessageReceived += (_, a) => OnPageReport(live, a);
            core.ProcessFailed += (_, a) =>
            {
                if (a.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited &&
                    a.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) return;
                Close(live);
                Later(CheckNow);
            };
            SetupRequestFilters(core, kick: p == LivePlatform.Kick);
            await CopyLoginAsync(profile, core);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(WatchScript);
            if (live.Closed || disposed) return;
            live.ChestCheckedAt = DateTime.Now - ChestEvery + TimeSpan.FromMinutes(2); // 1º saldo em ~2 min
            core.Navigate(PlayerUrl(p, ch));
        }
        catch
        {
            Close(live);
        }
    }

    /// <summary>
    /// Na primeira live de uma conta, se o navegador das lives não tem login na Twitch/Kick mas o do jogo tem,
    /// traz os cookies (login) de lá — assim não precisa logar de novo.
    /// </summary>
    async Task CopyLoginAsync(string profile, CoreWebView2 target)
    {
        if (!loginCopied.Add(profile)) return;
        try
        {
            var src = gameCookies(profile);
            if (src == null) { loginCopied.Remove(profile); return; }
            foreach (var site in new[] { "https://www.twitch.tv", "https://kick.com" })
            {
                Func<IEnumerable<CoreWebView2Cookie>, bool> logged = site.Contains("twitch") ? HasTwitchLogin : HasKickLogin;
                if (logged(await target.CookieManager.GetCookiesAsync(site))) continue;
                var from = await src.GetCookiesAsync(site);
                if (!logged(from)) continue;
                foreach (var c in from)
                {
                    var n = target.CookieManager.CreateCookie(c.Name, c.Value, c.Domain, c.Path);
                    n.IsHttpOnly = c.IsHttpOnly;
                    n.IsSecure = c.IsSecure;
                    n.SameSite = c.SameSite;
                    if (!c.IsSession) n.Expires = c.Expires;
                    target.CookieManager.AddOrUpdateCookie(n);
                }
            }
        }
        catch { }
    }

    // ---------- Filtro de rede: bloqueios e qualidade mínima ----------

    void SetupRequestFilters(CoreWebView2 core, bool kick = false)
    {
        const CoreWebView2WebResourceRequestSourceKinds all = CoreWebView2WebResourceRequestSourceKinds.All;
        if (kick)
        {
            // Kick: só passa o que é da própria Kick, o vídeo (Amazon IVS) e a verificação do Cloudflare.
            // O resto são rastreadores e propaganda (Google, TikTok, Reddit, Criteo, Insider, Datadog, Mux…).
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, all);
            core.WebResourceRequested += OnKickRequest;
            return;
        }
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image, all);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Font, all);
        foreach (var u in BlockedUrls)
            core.AddWebResourceRequestedFilter(u, CoreWebView2WebResourceContext.All, all);
        // Listas de qualidades (master playlist) da Twitch e da Kick (Amazon IVS).
        core.AddWebResourceRequestedFilter("https://usher.ttvnw.net/*", CoreWebView2WebResourceContext.All, all);
        core.AddWebResourceRequestedFilter("https://*.live-video.net/api/video/v1/*", CoreWebView2WebResourceContext.All, all);
        core.WebResourceRequested += OnRequest;
    }

    static bool IsMasterPlaylist(string uri) =>
        uri.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) &&
        (uri.StartsWith("https://usher.ttvnw.net/", StringComparison.OrdinalIgnoreCase) ||
         uri.Contains(".live-video.net/api/video/v1/", StringComparison.OrdinalIgnoreCase));

    async void OnRequest(object sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var uri = e.Request.Uri;
        if (uri.StartsWith("https://usher.ttvnw.net/", StringComparison.OrdinalIgnoreCase) ||
            uri.Contains(".live-video.net/", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsMasterPlaylist(uri) || e.Request.Method != "GET") return; // segue normal
            await RewritePlaylistAsync(e, uri);
            return;
        }
        Block(e);
    }

    /// <summary>
    /// "Sem conteúdo" (204): o pedido termina vazio na hora. Num quadro (iframe) de propaganda a navegação nem
    /// acontece, então o navegador não abre um processo só para mostrar uma página de erro.
    /// </summary>
    void Block(CoreWebView2WebResourceRequestedEventArgs e) =>
        e.Response = env.CreateWebResourceResponse(null, 204, "No Content", "");

    static bool KickAllowedHost(string host) =>
        host == "kick.com" || host.EndsWith(".kick.com") ||
        host.EndsWith(".live-video.net") ||                 // vídeo (Amazon IVS)
        host == "challenges.cloudflare.com";                // verificação "você é humano" do Cloudflare

    async void OnKickRequest(object sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var uri = e.Request.Uri;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return;
        if (u.Host.EndsWith(".live-video.net"))
        {
            if (IsMasterPlaylist(uri) && e.Request.Method == "GET") await RewritePlaylistAsync(e, uri);
            return;
        }
        if (!KickAllowedHost(u.Host) ||
            e.ResourceContext is CoreWebView2WebResourceContext.Image or CoreWebView2WebResourceContext.Font ||
            uri.Contains("static.kick.com/rewards/", StringComparison.OrdinalIgnoreCase))
            Block(e);
    }

    /// <summary>Busca a lista de qualidades e devolve só a menor (o player passa a ter uma opção: 160p).</summary>
    async Task RewritePlaylistAsync(CoreWebView2WebResourceRequestedEventArgs e, string uri)
    {
        var deferral = e.GetDeferral();
        try
        {
            string origin = null;
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            foreach (var h in e.Request.Headers)
            {
                if (h.Key.Equals("Origin", StringComparison.OrdinalIgnoreCase)) origin = h.Value;
                if (h.Key is "Host" or "Content-Length" || h.Key.Equals("Accept-Encoding", StringComparison.OrdinalIgnoreCase)) continue;
                req.Headers.TryAddWithoutValidation(h.Key, h.Value);
            }
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return; // deixa o player buscar sozinho
            var text = KeepLowestVariant(await resp.Content.ReadAsStringAsync());
            var headers = "Content-Type: application/vnd.apple.mpegurl\r\nCache-Control: no-cache\r\n" +
                          (origin != null
                              ? $"Access-Control-Allow-Origin: {origin}\r\nAccess-Control-Allow-Credentials: true"
                              : "Access-Control-Allow-Origin: *");
            e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(text)), 200, "OK", headers);
        }
        catch { /* sem resposta própria: a requisição segue normal */ }
        finally { deferral.Complete(); }
    }

    static readonly Regex BandwidthRx = new(@"(?<![A-Z-])BANDWIDTH=(\d+)", RegexOptions.Compiled);

    static string Attr(string line, string name)
    {
        var m = Regex.Match(line, "(?<![A-Z-])" + Regex.Escape(name) + "=(\"([^\"]*)\"|[^,]*)");
        return !m.Success ? null : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value;
    }

    /// <summary>Lista HLS "mestre": mantém o cabeçalho e só a variante de vídeo de menor taxa (e o grupo dela).</summary>
    static string KeepLowestVariant(string text)
    {
        try
        {
            var lines = text.Replace("\r", "").Split('\n');
            var head = new List<string>();
            var media = new List<string>();
            var variants = new List<(long Bw, string Inf, string Url)>();
            for (int i = 0; i < lines.Length; i++)
            {
                var l = lines[i];
                if (l.StartsWith("#EXT-X-MEDIA:")) media.Add(l);
                else if (l.StartsWith("#EXT-X-STREAM-INF:"))
                {
                    int j = i + 1;
                    while (j < lines.Length && (lines[j].Length == 0 || lines[j].StartsWith('#'))) j++;
                    if (j < lines.Length)
                    {
                        var m = BandwidthRx.Match(l);
                        variants.Add((m.Success ? long.Parse(m.Groups[1].Value) : long.MaxValue, l, lines[j]));
                    }
                    i = j;
                }
                else if (variants.Count == 0 && media.Count == 0 && l.Length > 0) head.Add(l);
            }
            var video = variants.Where(v => v.Inf.Contains("RESOLUTION=")).ToList();
            if (video.Count < 2) return text;
            var low = video.OrderBy(v => v.Bw).First();
            var groups = new[] { Attr(low.Inf, "VIDEO"), Attr(low.Inf, "AUDIO") }.Where(g => g != null).ToHashSet();
            var sb = new StringBuilder();
            foreach (var h in head) sb.Append(h).Append('\n');
            foreach (var m in media)
                if (Attr(m, "GROUP-ID") is { } g && groups.Contains(g)) sb.Append(m).Append('\n');
            sb.Append(low.Inf).Append('\n').Append(low.Url).Append('\n');
            return sb.ToString();
        }
        catch { return text; }
    }

    // ---------- Relatório de cada live ----------

    void OnPageReport(Live live, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (live.Closed) return;
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
            var r = doc.RootElement;
            live.Playing = r.GetProperty("tocando").GetBoolean();
            live.Height = r.GetProperty("altura").GetInt32();
            ProcessMonitor.Event($"live: relatório {live.Platform}:{live.Channel} {live.Profile} tocando={live.Playing} {live.Height}p");
            var saldo = r.GetProperty("saldo").GetString() ?? "";
            if (saldo.Length > 0 && !hasExactBalance.Contains(live)) live.Balance = saldo;
            var path = r.GetProperty("caminho").GetString() ?? "";
            if (live.Playing)
            {
                live.LastPlaying = DateTime.Now;
                // Canal assistido hoje: entra na leitura de pontos. Na 1ª vez, lê logo o saldo inicial.
                var k = PointsKey(live.Profile, live.Platform, live.Channel);
                if (!state.Points.TryGetValue(k, out var entry))
                    state.Points[k] = entry = new PointsEntry();
                bool firstToday = entry.Watched.Date != DateTime.Today;
                entry.Watched = DateTime.Now;
                if (entry.Balance < 0 || firstToday) _ = RefreshPointsAsync(live.Profile, allowTempPage: false);
            }
            // Tocando: esconde (não desenha mais nada). Parou: "aparece" de novo fora da tela para poder voltar.
            if (live.Ctl != null && live.Ctl.IsVisible == live.Playing)
            {
                live.Ctl.IsVisible = !live.Playing;
                ProcessMonitor.Event($"live: {(live.Playing ? "escondida" : "visível p/ voltar")} {live.Platform}:{live.Channel} {live.Profile}");
            }

            // Raid / host para outro canal, ou a live acabou: sai, e entra o próximo da lista.
            bool otherChannel = path.Length > 0 && !path.Equals(live.Channel, StringComparison.OrdinalIgnoreCase);
            var since = live.LastPlaying > live.Opened ? live.LastPlaying : live.Opened;
            if (otherChannel || (!live.Playing && DateTime.Now - since > StartGrace))
            {
                ProcessMonitor.Event($"live: saiu {live.Platform}:{live.Channel} {live.Profile} " +
                                     (otherChannel ? $"(foi para {path})" : "(parou de tocar)"));
                pausedUntil[Key(live.Platform, live.Channel)] = DateTime.Now + OfflinePause;
                Close(live);
                Later(CheckNow);
            }
        }
        catch { }
        Changed?.Invoke();
    }

    void Close(Live l)
    {
        if (!l.Closed) ProcessMonitor.Event($"live: fechada {l.Platform}:{l.Channel} {l.Profile}");
        l.Closed = true;
        Lives.Remove(l);
        hasExactBalance.Remove(l);
        try { l.Ctl?.Close(); } catch { }
        l.Ctl = null;
    }

    void Later(Action a)
    {
        if (disposed || !owner.IsHandleCreated) return;
        owner.BeginInvoke(a);
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        timer.Dispose();
        chestTimer.Stop();
        chestTimer.Dispose();
        pointsTimer.Stop();
        pointsTimer.Dispose();
        foreach (var l in Lives.ToList()) Close(l);
        CloseSonda();
        http.Dispose();
    }

    // ---------- Normalização dos nomes ----------

    /// <summary>Aceita o nome ou o link do canal (twitch.tv/nome, kick.com/nome). null se não parecer um canal.</summary>
    public static string ParseChannel(string text)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0) return null;
        foreach (var prefix in new[] { "https://", "http://" })
            if (t.StartsWith(prefix)) t = t[prefix.Length..];
        foreach (var prefix in new[] { "www.", "m.", "twitch.tv/", "kick.com/" })
            if (t.StartsWith(prefix)) t = t[prefix.Length..];
        t = t.Split('/', '?', '#')[0].TrimStart('@');
        return Regex.IsMatch(t, "^[a-z0-9_-]{2,40}$") ? t : null;
    }

    // ---------- Script dentro de cada live ----------
    // - descarta as mensagens do chat assim que chegam (Twitch: IRC; Kick: Pusher): sem elas a página não
    //   monta milhares de elementos, que é o que mais gasta CPU e memória numa live movimentada. A conexão
    //   continua (o baú de pontos e a contagem de minutos não dependem das mensagens);
    // - o vídeo NÃO é mutado na página (o navegador das lives já não tem som): vídeo com áudio numa página
    //   escondida o navegador pode tocar só o áudio, sem decodificar a imagem — bem mais leve;
    // - sem DRM (Widevine), que as lives não usam;
    // - dá play se o vídeo parar e aceita o aviso de conteúdo adulto (o baú da Twitch fica com o ChestScript);
    // - avisa o app a cada 20 s: se está tocando, a altura do vídeo e em que canal está.
    const string WatchScript = """
        (() => {
          if (window.top !== window || window.__pmLive) return;
          window.__pmLive = 1;
          const host = location.hostname;
          const tw = /(^|\.)twitch\.tv$/.test(host), kk = /(^|\.)kick\.com$/.test(host);
          if (!tw && !kk) return;

          // ---- a página não fica sabendo que está escondida ----
          // A Kick pausa o vídeo quando a página some; para o navegador ela continua escondida (não desenha nada).
          try {
            const def = (k, v) => Object.defineProperty(Document.prototype, k, { configurable: true, get: () => v });
            def('hidden', false); def('webkitHidden', false);
            def('visibilityState', 'visible'); def('webkitVisibilityState', 'visible');
            const stop = (e) => e.stopImmediatePropagation();
            document.addEventListener('visibilitychange', stop, true);
            document.addEventListener('webkitvisibilitychange', stop, true);
            window.addEventListener('pagehide', stop, true);
          } catch (e) {}

          // ---- chat sem mensagens ----
          // Twitch: o chat é IRC. Kick: as mensagens vêm misturadas com outros avisos (o filtro só tira as de chat;
          // a conexão que conta os minutos assistidos nunca tem mensagem de chat).
          const ehChat = (url) => tw ? /irc-ws\.chat\.twitch\.tv/.test(url) : true;
          const filtrar = (data) => {
            if (typeof data !== 'string') return data;
            if (tw) {
              const linhas = data.split('\r\n').filter((l) => l && !/ (PRIVMSG|USERNOTICE|CLEARMSG) #/.test(l));
              return linhas.length ? linhas.join('\r\n') + '\r\n' : null;
            }
            return /Chat\w*Event|MessageDeletedEvent/.test(data) ? null : data;
          };
          const embrulhar = (fn) => function (ev) {
            const d = filtrar(ev.data);
            if (d === null) return;
            if (d === ev.data) return fn.call(this, ev);
            return fn.call(this, new MessageEvent('message', { data: d, origin: ev.origin }));
          };
          const NativeWS = window.WebSocket;
          class PmWS extends NativeWS {
            constructor(url, prot) {
              super(url, prot);
              this.__pmChat = ehChat(String(url));
            }
            addEventListener(tipo, fn, op) {
              if (this.__pmChat && tipo === 'message' && typeof fn === 'function') {
                fn.__pm ??= embrulhar(fn);
                return super.addEventListener(tipo, fn.__pm, op);
              }
              return super.addEventListener(tipo, fn, op);
            }
            removeEventListener(tipo, fn, op) {
              return super.removeEventListener(tipo, (fn && fn.__pm) || fn, op);
            }
            set onmessage(fn) { super.onmessage = this.__pmChat && typeof fn === 'function' ? embrulhar(fn) : fn; }
            get onmessage() { return super.onmessage; }
          }
          window.WebSocket = PmWS;

          // Sem DRM (Widevine): as lives não usam, e pedir abre um processo a mais (~60 MB).
          try {
            navigator.requestMediaKeySystemAccess = () =>
              Promise.reject(new DOMException('desligado', 'NotSupportedError'));
          } catch (e) {}

          // ---- player ----
          try {
            if (tw) {
              localStorage.setItem('video-quality', '{"default":"160p30"}');
              localStorage.setItem('video-muted', '{"default":false}');
              localStorage.setItem('lowLatencyModeEnabled', 'false'); // baixa latência busca vídeo bem mais vezes
            }
          } catch (e) {}
          const clicar = (sel) => {
            const el = document.querySelector(sel);
            if (!el) return false;
            (el.closest('button') || el).click();
            return true;
          };
          let bonus = 0;
          const tique = () => {
            try {
              // Só o vídeo da live conta (vem por MediaSource: "blob:"). Vídeos decorativos são desligados.
              const todos = [...document.querySelectorAll('video')];
              const daLive = todos.filter((v) => (v.currentSrc || '').startsWith('blob:'));
              for (const v of todos) {
                if (daLive.includes(v) || !v.currentSrc) continue;
                v.pause();
                v.querySelectorAll('source').forEach((s) => s.remove());
                v.removeAttribute('src');
                v.load();
              }
              for (const v of daLive) {
                if (v.muted) v.muted = false;
                if (v.paused && v.readyState >= 2) v.play().catch(() => {});
              }
              if (tw) {
                clicar('[data-a-target="content-classification-gate-overlay-start-watching-button"]');
                clicar('[data-a-target="player-overlay-mature-accept"]');
                if (clicar('.claimable-bonus__icon')) bonus++;
              }
              const tocando = daLive.filter((v) => !v.paused && v.readyState >= 2);
              const altura = tocando.reduce((m, v) => Math.max(m, v.videoHeight || 0), 0);
              const saldo = tw
                ? (document.querySelector('[data-test-selector="copo-balance-string"]')?.textContent || '').trim()
                : '';
              const partes = location.pathname.split('/').filter(Boolean);
              const caminho = ((partes[0] === 'popout' ? partes[1] : partes[0]) || '').toLowerCase();
              chrome.webview.postMessage(JSON.stringify({ tocando: tocando.length > 0, altura, caminho, saldo, bonus }));
            } catch (e) {}
          };
          setTimeout(tique, 8000);
          setInterval(tique, 20000);
        })();
        """;
}
