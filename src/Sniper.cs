using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace PokeIdleMulti;

/// <summary>Um acontecimento do sniper (agendou, disparou, comprou, perdeu…), para a janela e o histórico.</summary>
/// <summary>Anúncio dentro do teto que a conta observadora encontrou (para o aviso do Windows).</summary>
public sealed record SniperFound(long OfferId, int ItemId, string Nome, long Preco, bool Gemas, long Qtd, string Vendedor, DateTime LiberaEm);

public sealed class SniperEvent
{
    public DateTime Ts { get; set; }
    public string Perfil { get; set; } = "";
    public string Conta { get; set; } = "";
    public string Status { get; set; } = "";
    public string RegraId { get; set; } = "";
    public long OfferId { get; set; }
    public int ItemId { get; set; }
    public string Nome { get; set; } = "";
    public long Preco { get; set; }
    public string Moeda { get; set; } = "gold";
    public long Qtd { get; set; }
    public string Vendedor { get; set; } = "";
    public string Detalhe { get; set; } = "";
    /// <summary>Jogadores que pediram no sorteio da liberação (0 se não houve sorteio).</summary>
    public int Disputa { get; set; }
    /// <summary>Quem levou o anúncio no sorteio, quando foi outro jogador.</summary>
    public string Levou { get; set; } = "";

    public bool Gemas => Moeda == "orb";
    /// <summary>Resultado final de uma tentativa (os outros são etapas: agendado, disparado, no sorteio).</summary>
    public bool Final => Status is not ("AGENDADO" or "DISPARADO" or "NO_SORTEIO");
}

/// <summary>
/// Lado do app do sniper: põe o motor (<see cref="SniperScript"/>) em cada conta e decide os papéis: UMA conta
/// observa o mercado (se ela cair, outra assume) e cada anúncio que ela acha no teto é repassado às contas que
/// compram aquele item. Também conta o tempo dos disparos das contas escondidas, soma o que foi comprado e
/// guarda o histórico em data\sniper-historico.json (só no seu PC; a pasta data não vai para o git).
/// </summary>
sealed class Sniper : IDisposable
{
    const int MaxLog = 3000;
    static string LogPath => Path.Combine(AppState.DataDir, "sniper-historico.json");
    static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    readonly AppState state;
    readonly Func<IEnumerable<(SlotState S, CoreWebView2 Core)>> accounts;
    readonly Action save;
    readonly System.Windows.Forms.Timer logTimer, watchdog;
    bool logDirty;
    DateTime observerSince;
    readonly Dictionary<string, int> turn = new(); // regra -> próxima conta (dividir anúncios)

    /// <summary>Perfil da conta que observa o mercado agora (null = ninguém).</summary>
    public string Observer { get; private set; }

    /// <summary>Histórico, do mais antigo para o mais novo.</summary>
    public readonly List<SniperEvent> Log = new();
    /// <summary>Menor preço de cada item agora: coins, gemas e unidades à venda.</summary>
    public readonly Dictionary<int, (long Gold, long Orb, long Unidades)> Precos = new();
    /// <summary>Por conta: conectada ao jogo, saldo de coins e de gemas, quando chegou.</summary>
    public readonly Dictionary<string, (bool Ws, long Gold, long Orbs, DateTime Em)> Info = new();

    /// <summary>Regras, catálogo, preços ou contas mudaram.</summary>
    public event Action Changed;
    public event Action<SniperEvent> EventAdded;
    /// <summary>Anúncio novo dentro do teto (só quando o aviso do Windows está ligado; uma vez por anúncio).</summary>
    public event Action<SniperFound> Found;
    readonly HashSet<long> notified = new();

    public SniperConfig Config => state.Sniper;

    public Sniper(AppState state, Func<IEnumerable<(SlotState S, CoreWebView2 Core)>> accounts, Action save)
    {
        this.state = state;
        this.accounts = accounts;
        this.save = save;
        try
        {
            if (File.Exists(LogPath))
                Log.AddRange((JsonSerializer.Deserialize<List<SniperEvent>>(File.ReadAllText(LogPath), JsonOpts) ?? new())
                    .Where(e => e != null).TakeLast(MaxLog));
        }
        catch { }
        logTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        logTimer.Tick += (_, _) => SaveLog();
        logTimer.Start();
        // A observadora caiu (sem conexão ou sem notícia)? Outra conta assume.
        watchdog = new System.Windows.Forms.Timer { Interval = 5000 };
        watchdog.Tick += (_, _) => { if (ChooseObserver()) PushAll(); };
        watchdog.Start();
    }

    /// <summary>Contas abertas que compram, na ordem das abas.</summary>
    List<(SlotState S, CoreWebView2 Core)> Buyers() =>
        accounts().Where(a => Config.Contas.Contains(a.S.Profile)).ToList();

    bool Healthy(string profile) =>
        Info.TryGetValue(profile, out var i) && i.Ws && (DateTime.Now - i.Em).TotalSeconds < 25;

    /// <summary>Escolhe a conta observadora. Devolve true se mudou.</summary>
    bool ChooseObserver()
    {
        string next = null;
        if (Config.Ativo)
        {
            var buyers = Buyers().Select(b => b.S.Profile).ToList();
            bool keep = Observer != null && buyers.Contains(Observer) &&
                        (Healthy(Observer) || (DateTime.Now - observerSince).TotalSeconds < 30);
            next = keep ? Observer : buyers.FirstOrDefault(Healthy) ?? buyers.FirstOrDefault(p => p != Observer) ?? buyers.FirstOrDefault();
        }
        if (next == Observer) return false;
        Observer = next;
        observerSince = DateTime.Now;
        if (next != null) ProcessMonitor.Event($"sniper: {next} observa o mercado");
        return true;
    }

    /// <summary>Põe o motor na página desta conta (antes de abrir o jogo).</summary>
    public async Task AttachAsync(SlotState s, CoreWebView2 core)
    {
        core.WebMessageReceived += (_, e) => OnMessage(s, core, e);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(SniperScript.Code);
    }

    async void OnMessage(SlotState s, CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith("https://pokeidle.io/", StringComparison.OrdinalIgnoreCase)) return;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(e.WebMessageAsJson); }
        catch { return; }
        using (doc)
        {
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("pmSn", out _)) return;

            if (m.TryGetProperty("tid", out var tid) && tid.TryGetInt32(out int id))
            {
                int ms = m.TryGetProperty("ms", out var msEl) && msEl.TryGetInt32(out int v) ? v : 0;
                await Task.Delay(Math.Clamp(ms, 1, 600000));
                try { core.PostWebMessageAsJson($"{{\"pmSnT\":{id}}}"); } catch { }
                return;
            }
            if (m.TryGetProperty("pronto", out _))
            {
                if (m.TryGetProperty("catalogo", out var cat) && cat.ValueKind == JsonValueKind.Array) LearnCatalog(cat);
                Push(s, core);
                return;
            }
            if (m.TryGetProperty("precos", out var precos) && precos.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in precos.EnumerateObject())
                    if (int.TryParse(p.Name, out int item) && p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() >= 3)
                        Precos[item] = (Num(p.Value[0]), Num(p.Value[1]), Num(p.Value[2]));
                Changed?.Invoke();
                return;
            }
            if (m.TryGetProperty("info", out var info))
            {
                bool wasOn = Info.TryGetValue(s.Profile, out var before) && before.Ws;
                Info[s.Profile] = (info.TryGetProperty("ws", out var w) && w.ValueKind == JsonValueKind.True,
                    info.TryGetProperty("gold", out var g) ? Num(g) : -1,
                    info.TryGetProperty("orbs", out var o) ? Num(o) : -1, DateTime.Now);
                // A tela só precisa saber quando a conexão muda; o saldo aparece na próxima atualização dos preços.
                if (Info[s.Profile].Ws != wasOn) Changed?.Invoke();
                return;
            }
            if (m.TryGetProperty("achou", out var achou)) { Dispatch(achou); return; }
            if (m.TryGetProperty("sumiu", out var sumiu))
            {
                foreach (var (_, c) in Buyers()) Run(c, $"window.__pmSniper && window.__pmSniper.sumiu({Num(sumiu)})");
                return;
            }
            if (m.TryGetProperty("ev", out var ev)) AddEvent(s, ev);
        }
    }

    /// <summary>A observadora achou um anúncio no teto: manda as contas daquele item comprarem.</summary>
    void Dispatch(JsonElement a)
    {
        var rule = Config.Regras.FirstOrDefault(r => r.Id == Str(a, "regra"));
        if (rule == null || !rule.Ativa || !Config.Ativo) return;
        long preco = a.TryGetProperty("preco", out var p) ? Num(p) : 0;
        bool gems = Str(a, "moeda") == "orb";
        long offer = a.TryGetProperty("id", out var oid) ? Num(oid) : 0;
        if (offer != 0 && notified.Add(offer))
        {
            if (notified.Count > 5000) notified.Clear();
            if (Config.Notificar)
            {
                long ms = a.TryGetProperty("compravelEm", out var ce) ? Num(ce) : 0;
                var libera = ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : DateTime.Now;
                Found?.Invoke(new SniperFound(offer, rule.ItemId, rule.Nome, preco, gems,
                    a.TryGetProperty("qtd", out var q) ? Num(q) : 1, Str(a, "vendedor"), libera));
            }
        }
        var eligible = Buyers().Where(b => rule.Contas.Count == 0 || rule.Contas.Contains(b.S.Profile)).ToList();
        if (eligible.Count == 0) return;
        if (Config.Dividir)
        {
            // Uma conta só, em rodízio; pula quem já se sabe sem saldo para o anúncio.
            int start = turn.GetValueOrDefault(rule.Id) % eligible.Count;
            var pick = eligible[start];
            for (int k = 0; k < eligible.Count; k++)
            {
                var c = eligible[(start + k) % eligible.Count];
                if (!Info.TryGetValue(c.S.Profile, out var i) || (gems ? i.Orbs : i.Gold) < 0 || (gems ? i.Orbs : i.Gold) >= preco)
                {
                    pick = c;
                    turn[rule.Id] = start + k + 1;
                    break;
                }
            }
            eligible = new() { pick };
        }
        var json = a.GetRawText();
        foreach (var (_, c) in eligible) Run(c, $"window.__pmSniper && window.__pmSniper.comprar({json})");
    }

    static void Run(CoreWebView2 core, string script)
    {
        try { _ = core.ExecuteScriptAsync(script); } catch { }
    }

    static long Num(JsonElement e) => e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out double d) ? (long)d : 0;
    static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()) ?? "" : "";

    void LearnCatalog(JsonElement cat)
    {
        bool changed = false;
        foreach (var c in cat.EnumerateArray())
        {
            int id = (int)(c.TryGetProperty("id", out var i) ? Num(i) : 0);
            var nome = Str(c, "nome").Trim();
            if (id <= 0 || nome.Length == 0) continue;
            if (!Config.Catalogo.TryGetValue(id, out var old) || old != nome) { Config.Catalogo[id] = nome; changed = true; }
            var icone = Str(c, "icone").Trim();
            if (icone.Length > 0 && (!Config.Icones.TryGetValue(id, out var oldIcon) || oldIcon != icone))
            {
                Config.Icones[id] = icone;
                icons.Remove(id); // foto nova: baixa de novo
                changed = true;
            }
        }
        foreach (var r in Config.Regras)
            if (Config.Catalogo.TryGetValue(r.ItemId, out var n) && r.Nome != n) { r.Nome = n; changed = true; }
        if (!changed) return;
        save();
        Changed?.Invoke();
    }

    void AddEvent(SlotState s, JsonElement ev)
    {
        var e = new SniperEvent
        {
            Ts = DateTime.Now,
            Perfil = s.Profile,
            Conta = s.Name,
            Status = Str(ev, "st"),
            RegraId = Str(ev, "regra"),
            OfferId = ev.TryGetProperty("id", out var id) ? Num(id) : 0,
            ItemId = (int)(ev.TryGetProperty("item", out var it) ? Num(it) : 0),
            Nome = Str(ev, "nome"),
            Preco = ev.TryGetProperty("preco", out var p) ? Num(p) : 0,
            Moeda = Str(ev, "moeda") == "orb" ? "orb" : "gold",
            Qtd = ev.TryGetProperty("qtd", out var q) ? Num(q) : 0,
            Vendedor = Str(ev, "vendedor"),
            Detalhe = Str(ev, "det"),
            Disputa = (int)(ev.TryGetProperty("disputa", out var d) ? Num(d) : 0),
            Levou = Str(ev, "levou"),
        };
        if (e.Status.Length == 0) return;
        Log.Add(e);
        if (Log.Count > MaxLog) Log.RemoveRange(0, Log.Count - MaxLog);
        logDirty = true;
        if (e.Status == "COMPROU")
        {
            var rule = Config.Regras.FirstOrDefault(r => r.Id == e.RegraId);
            if (rule != null)
            {
                rule.Comprados += Math.Max(1, e.Qtd);
                save();
                PushAll(); // a quantidade que falta mudou para todas as contas
            }
        }
        ProcessMonitor.Event($"sniper {s.Profile}: {e.Status} {e.Nome} {e.Preco} {e.Moeda} x{e.Qtd} {e.Detalhe}" +
            (e.Disputa > 0 ? $" · {e.Disputa} na disputa" : "") + (e.Levou.Length > 0 ? $" · levou {e.Levou}" : ""));
        EventAdded?.Invoke(e);
    }

    /// <summary>Manda as regras para todas as contas abertas (chame depois de qualquer mudança).</summary>
    public void PushAll()
    {
        ChooseObserver();
        foreach (var (s, core) in accounts()) Push(s, core);
        Changed?.Invoke();
    }

    void Push(SlotState s, CoreWebView2 core)
    {
        if (core == null) return;
        bool buyer = Config.Ativo && Config.Contas.Contains(s.Profile);
        bool observer = Config.Ativo && s.Profile == Observer;
        // A observadora precisa de todos os itens; a compradora, só dos que ela compra.
        var rules = Config.Regras.Where(r => r.Ativa && (r.TetoGold > 0 || r.TetoGemas > 0) &&
                                             (observer || (buyer && (r.Contas.Count == 0 || r.Contas.Contains(s.Profile)))));
        var cfg = new
        {
            observar = observer,
            comprar = buyer,
            varreduraMs = Config.VarreduraMs,
            tag = Config.Tag,
            regras = observer || buyer
                ? rules.Select(r => new
                {
                    id = r.Id,
                    itemId = r.ItemId,
                    nome = r.Nome,
                    tetoGold = r.TetoGold,
                    tetoGemas = r.TetoGemas,
                    restante = r.Quantidade <= 0 ? -1 : Math.Max(0, r.Quantidade - r.Comprados),
                }).ToArray<object>()
                : Array.Empty<object>(),
        };
        Run(core, $"window.__pmSniper && window.__pmSniper.config({JsonSerializer.Serialize(cfg)})");
    }

    // ================= Fotos dos itens =================
    // Vêm do site do jogo (as mesmas imagens que ele mostra) e ficam guardadas em data\sniper-icones.

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static string IconDir => Path.Combine(AppState.DataDir, "sniper-icones");
    readonly Dictionary<int, Image> icons = new();
    readonly HashSet<int> downloading = new();

    /// <summary>Foto do item em 32x32 (null enquanto baixa ou se o jogo não informou a foto).</summary>
    public Image Icon(int itemId)
    {
        if (icons.TryGetValue(itemId, out var img)) return img;
        if (!Config.Icones.TryGetValue(itemId, out var file) || string.IsNullOrWhiteSpace(file)) return null;
        var safe = string.Concat(file.Split(Path.GetInvalidFileNameChars())).Replace("/", "_");
        var path = Path.Combine(IconDir, $"{itemId}_{safe}");
        if (File.Exists(path))
        {
            img = LoadIcon(path);
            if (img != null) { icons[itemId] = img; return img; }
        }
        if (downloading.Add(itemId)) _ = DownloadIconAsync(itemId, file, path);
        return null;
    }

    async Task DownloadIconAsync(int itemId, string file, string path)
    {
        try
        {
            // O motor manda o caminho no site ("/assets/site/..." ou "/img/...").
            if (!file.StartsWith("/")) return;
            var bytes = await http.GetByteArrayAsync("https://pokeidle.io" + file);
            Directory.CreateDirectory(IconDir);
            await File.WriteAllBytesAsync(path, bytes);
            var img = LoadIcon(path);
            if (img != null) { icons[itemId] = img; Changed?.Invoke(); }
        }
        catch { }
        finally { downloading.Remove(itemId); }
    }

    static Image LoadIcon(string path)
    {
        try
        {
            using var ms = new MemoryStream(File.ReadAllBytes(path));
            using var src = Image.FromStream(ms);
            // Cópia em 32x32, sem animação e sem prender o arquivo.
            var bmp = new Bitmap(32, 32);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = src.Width <= 32 ? System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor
                                                  : System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            float k = Math.Min(32f / src.Width, 32f / src.Height);
            float w = src.Width * k, h = src.Height * k;
            g.DrawImage(src, (32 - w) / 2, (32 - h) / 2, w, h);
            return bmp;
        }
        catch { return null; }
    }

    public void ClearLog()
    {
        Log.Clear();
        logDirty = true;
        SaveLog();
    }

    void SaveLog()
    {
        if (!logDirty) return;
        logDirty = false;
        try
        {
            Directory.CreateDirectory(AppState.DataDir);
            var tmp = LogPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Log, JsonOpts));
            File.Move(tmp, LogPath, true);
        }
        catch { logDirty = true; }
    }

    public void Dispose()
    {
        logTimer.Stop();
        watchdog.Stop();
        SaveLog();
        logTimer.Dispose();
        watchdog.Dispose();
    }
}
