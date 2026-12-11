using System.Text.Json;

namespace PokeIdleMulti;

/// <summary>Estado de uma conta (aba).</summary>
public class SlotState
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#3B82F6";
    public string Url { get; set; } = "";
    public double ZoomTabs { get; set; } = 1.0;
    public double ZoomGrid { get; set; } = 0.6;
    public bool Muted { get; set; }
}

/// <summary>Tudo que o app lembra entre execuções. Salvo em data\state.json ao lado do .exe.</summary>
public class AppState
{
    public const int MaxSlots = 4;
    static readonly string[] DefaultColors = { "#3B82F6", "#EF4444", "#22C55E", "#EAB308" };

    public static string DataDir => Path.Combine(AppContext.BaseDirectory, "data");
    public static string WebDataDir => Path.Combine(DataDir, "WebView2");
    static string StatePath => Path.Combine(DataDir, "state.json");

    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public string HomeUrl { get; set; } = "";
    public int SlotCount { get; set; } = MaxSlots;
    public int ActiveSlot { get; set; }
    public bool GridMode { get; set; }
    public bool KeepAllActive { get; set; } = false;
    /// <summary>Deixa o motor frear timers das contas escondidas (como abas em 2º plano no Edge). Requer reiniciar.</summary>
    public bool MaxEconomy { get; set; }

    /// <summary>Barra de endereço sempre visível (padrão: escondida; Ctrl+L mostra temporariamente).</summary>
    public bool ShowAddressBar { get; set; }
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

    public int WinX { get; set; }
    public int WinY { get; set; }
    public int WinW { get; set; }
    public int WinH { get; set; }
    public bool Maximized { get; set; }

    public List<SlotState> Slots { get; set; } = new();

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
        SlotCount = Math.Clamp(SlotCount, 1, MaxSlots);
        Slots ??= new();
        for (int i = Slots.Count; i < MaxSlots; i++)
            Slots.Add(new SlotState { Name = $"Conta {i + 1}", Color = DefaultColors[i] });
        foreach (var slot in Slots)
        {
            slot.ZoomTabs = Math.Clamp(slot.ZoomTabs, 0.25, 3);
            slot.ZoomGrid = Math.Clamp(slot.ZoomGrid, 0.25, 3);
        }
        ActiveSlot = Math.Clamp(ActiveSlot, 0, SlotCount - 1);
        ActiveFps = Math.Clamp(ActiveFps, 0, 240);
        OtherFps = Math.Clamp(OtherFps, 0, 240);
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        var tmp = StatePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
        File.Move(tmp, StatePath, true); // troca atômica: nunca deixa o arquivo pela metade
    }
}
