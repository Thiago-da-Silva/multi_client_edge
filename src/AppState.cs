using System.Text.Json;

namespace PokeIdleMulti;

/// <summary>Estado de uma conta (aba).</summary>
public class SlotState
{
    /// <summary>Perfil do navegador desta conta (pasta WV2Profile_&lt;Profile&gt;): é onde ficam login e cookies.</summary>
    public string Profile { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#3B82F6";
    public string Url { get; set; } = "";
    public double ZoomTabs { get; set; } = 1.0;
    public double ZoomGrid { get; set; } = 0.6;
    public bool Muted { get; set; }
    /// <summary>Assistir as lives da lista (Twitch/Kick) com o login desta conta, para juntar pontos do canal.</summary>
    public bool WatchLives { get; set; }
}

/// <summary>Saldo de pontos de uma conta num canal.</summary>
public class PointsEntry
{
    /// <summary>Saldo na última leitura (-1 = ainda não lido).</summary>
    public long Balance { get; set; } = -1;
    /// <summary>Soma do que entrou desde a primeira leitura (resgates não descontam).</summary>
    public long Farmed { get; set; }
    /// <summary>O que entrou hoje (zera à meia-noite; vale só se TodayDate é hoje).</summary>
    public long FarmedToday { get; set; }
    public DateTime TodayDate { get; set; }
    /// <summary>Ganho de hoje, já considerando a virada do dia.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Today => TodayDate == DateTime.Today ? FarmedToday : 0;
    /// <summary>Primeira leitura (o "farmado" conta a partir daqui).</summary>
    public DateTime Since { get; set; }
    public DateTime Updated { get; set; }
    /// <summary>Última vez que a conta assistiu este canal (só os assistidos no dia são lidos).</summary>
    public DateTime Watched { get; set; }
}

/// <summary>Tudo que o app lembra entre execuções. Salvo em data\state.json ao lado do .exe.</summary>
/// <summary>Uma regra do sniper: compra o item quando o preço estiver no teto (coins e/ou gemas).</summary>
public class SniperRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public int ItemId { get; set; }
    public string Nome { get; set; } = "";
    /// <summary>Preço máximo por unidade em coins (0 = não compra em coins).</summary>
    public long TetoGold { get; set; }
    /// <summary>Preço máximo por unidade em gemas (0 = não compra em gemas).</summary>
    public long TetoGemas { get; set; }
    /// <summary>Quantas unidades comprar no total (0 = sem limite, compra sempre).</summary>
    public long Quantidade { get; set; }
    /// <summary>Quantas já foram compradas por esta regra (somando todas as contas).</summary>
    public long Comprados { get; set; }
    public bool Ativa { get; set; } = true;
    /// <summary>Contas que compram este item (vazio = todas as contas que compram).</summary>
    public List<string> Contas { get; set; } = new();
}

public class SniperConfig
{
    public bool Ativo { get; set; }
    /// <summary>Perfis das contas que compram.</summary>
    public List<string> Contas { get; set; } = new();
    /// <summary>Cada anúncio fica com uma conta só (desligado: todas as contas tentam o mesmo anúncio).</summary>
    public bool Dividir { get; set; }
    /// <summary>Pedido de compra: "com" (sorteioUi, igual ao jogo), "sem" ou "ambos" (os dois juntos, para comparar).</summary>
    public string Tag { get; set; } = "ambos";
    /// <summary>De quanto em quanto tempo olhar o mercado (ms).</summary>
    public int VarreduraMs { get; set; } = 3000;
    /// <summary>Aviso do Windows quando aparece um anúncio dentro do teto (uma vez por anúncio).</summary>
    public bool Notificar { get; set; } = true;
    public List<SniperRule> Regras { get; set; } = new();
    /// <summary>Itens que o mercado aceita (id -> nome), aprendidos do jogo.</summary>
    public Dictionary<int, string> Catalogo { get; set; } = new();
    /// <summary>Arquivo da foto de cada item no site do jogo (id -> ex.: "earth_stone.gif").</summary>
    public Dictionary<int, string> Icones { get; set; } = new();

    public void Normalize()
    {
        Contas ??= new();
        Regras ??= new();
        Catalogo ??= new();
        Icones ??= new();
        Regras.RemoveAll(r => r == null || r.ItemId <= 0);
        foreach (var r in Regras) r.Contas ??= new();
        if (Tag is not ("com" or "sem" or "ambos")) Tag = "ambos";
        VarreduraMs = Math.Clamp(VarreduraMs, 1500, 30000);
    }
}

public class AppState
{
    public const int MaxSlots = 8;
    static readonly string[] DefaultColors =
        { "#3B82F6", "#EF4444", "#22C55E", "#EAB308", "#A855F7", "#EC4899", "#14B8A6", "#F97316" };

    public static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");
    public static string WebDataDir => Path.Combine(DataDir, "WebView2");
    static string StatePath => Path.Combine(DataDir, "state.json");

    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public string HomeUrl { get; set; } = "";
    /// <summary>Só para ler arquivos antigos (quantidade fixa de contas); não é mais gravado.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SlotCount { get; set; }
    public int ActiveSlot { get; set; }
    public bool GridMode { get; set; }
    public bool KeepAllActive { get; set; } = false;
    /// <summary>Deixa o motor frear timers das contas escondidas (como abas em 2º plano no Edge). Requer reiniciar.</summary>
    public bool MaxEconomy { get; set; }

    /// <summary>Esconder a barra de endereço (padrão: visível; escondida, Ctrl+L mostra temporariamente).</summary>
    public bool HideAddressBar { get; set; }
    /// <summary>Piscar o ícone na barra de tarefas quando uma conta tocar som fora da sua vista.</summary>
    public bool FlashOnAlert { get; set; } = true;
    /// <summary>Ao minimizar, esconder na bandeja (perto do relógio) em vez da barra de tarefas.</summary>
    public bool MinimizeToTray { get; set; }
    /// <summary>Balão na bandeja dizendo qual conta tocou som (quando o app está na bandeja).</summary>
    public bool TrayNotify { get; set; } = true;
    /// <summary>FPS máximo da conta que você está olhando (0 = sem limite).</summary>
    public int ActiveFps { get; set; } = 30;
    /// <summary>FPS máximo das outras contas: na grade, atrás da aba ativa ou com o app minimizado (0 = sem limite).</summary>
    public int OtherFps { get; set; } = 10;

    /// <summary>Canais da Twitch para assistir, em ordem de preferência (só os 2 primeiros ao vivo contam).</summary>
    public List<string> TwitchChannels { get; set; } = new();
    /// <summary>Canais da Kick para assistir, em ordem de preferência.</summary>
    public List<string> KickChannels { get; set; } = new();
    /// <summary>Quantas lives cada conta assiste por plataforma (1 ou 2; a Twitch só conta 2).</summary>
    public int LivesPerPlatform { get; set; } = 2;
    /// <summary>Pontos de canal de cada conta: "perfil|twitch|canal" -> saldo e quanto já entrou.</summary>
    public Dictionary<string, PointsEntry> Points { get; set; } = new();

    public int WinX { get; set; }
    public int WinY { get; set; }
    public int WinW { get; set; }
    public int WinH { get; set; }
    public bool Maximized { get; set; }

    /// <summary>Sniper do mercado: regras, contas que compram e catálogo de itens visto no jogo.</summary>
    public SniperConfig Sniper { get; set; } = new();

    /// <summary>Contas abertas, na ordem das abas.</summary>
    public List<SlotState> Slots { get; set; } = new();
    /// <summary>Contas fechadas: o login continua guardado e dá para reabrir pelo botão +.</summary>
    public List<SlotState> ClosedSlots { get; set; } = new();

    public static AppState Load()
    {
        AppState s = null;
        try
        {
            if (File.Exists(StatePath))
                s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(StatePath), JsonOpts);
        }
        catch
        {
            // Arquivo corrompido: começa do zero, mas guarda uma cópia para não perder nada.
            try { File.Copy(StatePath, StatePath + ".bad", true); } catch { }
        }
        s ??= new AppState();
        s.Normalize();
        return s;
    }

    void Normalize()
    {
        Slots ??= new();
        ClosedSlots ??= new();

        // Arquivo da versão antiga: as contas eram sempre 4 posições fixas (perfil "contaN" pela posição)
        // e SlotCount dizia quantas estavam abertas. As que sobravam viram contas fechadas.
        if (Slots.Any(s => string.IsNullOrEmpty(s.Profile)))
        {
            for (int i = 0; i < Slots.Count; i++)
                if (string.IsNullOrEmpty(Slots[i].Profile)) Slots[i].Profile = $"conta{i + 1}";
            int open = SlotCount > 0 ? Math.Clamp(SlotCount, 1, Slots.Count) : Slots.Count;
            ClosedSlots.AddRange(Slots.Skip(open));
            Slots.RemoveRange(open, Slots.Count - open);
        }
        SlotCount = 0;
        ClosedSlots.RemoveAll(c => string.IsNullOrEmpty(c.Profile) || Slots.Any(s => s.Profile == c.Profile));

        if (Slots.Count > MaxSlots)
        {
            ClosedSlots.AddRange(Slots.Skip(MaxSlots));
            Slots.RemoveRange(MaxSlots, Slots.Count - MaxSlots);
        }
        if (Slots.Count == 0) Slots.Add(NewSlot());

        foreach (var slot in Slots.Concat(ClosedSlots))
        {
            slot.ZoomTabs = Math.Clamp(slot.ZoomTabs, 0.25, 3);
            slot.ZoomGrid = Math.Clamp(slot.ZoomGrid, 0.25, 3);
        }
        ActiveSlot = Math.Clamp(ActiveSlot, 0, Slots.Count - 1);
        ActiveFps = Math.Clamp(ActiveFps, 0, 240);
        OtherFps = Math.Clamp(OtherFps, 0, 240);
        TwitchChannels = CleanChannels(TwitchChannels);
        KickChannels = CleanChannels(KickChannels);
        LivesPerPlatform = Math.Clamp(LivesPerPlatform, 1, LiveWatcher.MaxPerPlatform);
        Points ??= new();
        Sniper ??= new();
        Sniper.Normalize();
        foreach (var k in Points.Where(p => p.Value == null || p.Value.Watched == default).Select(p => p.Key).ToList())
            Points.Remove(k); // canal nunca assistido (lido por engano numa versão anterior)
    }

    public static List<string> CleanChannels(IEnumerable<string> list) =>
        (list ?? Enumerable.Empty<string>()).Select(LiveWatcher.ParseChannel).Where(c => c != null).Distinct().ToList();

    /// <summary>Conta nova, com um perfil ainda não usado por nenhuma conta (aberta ou fechada): login limpo.</summary>
    public SlotState NewSlot()
    {
        var used = Slots.Concat(ClosedSlots).Select(s => s.Profile).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Também pula perfis que existem no disco sem estar na lista (sobras antigas): conta nova = login limpo.
        int n = 1;
        while (used.Contains($"conta{n}") ||
               Directory.Exists(Path.Combine(WebDataDir, "EBWebView", $"WV2Profile_conta{n}")))
            n++;
        return new SlotState
        {
            Profile = $"conta{n}",
            Name = $"Conta {n}",
            Color = DefaultColors[(n - 1) % DefaultColors.Length],
        };
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        var tmp = StatePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        File.Move(tmp, StatePath, true); // troca atômica: nunca deixa o arquivo pela metade
    }
}
