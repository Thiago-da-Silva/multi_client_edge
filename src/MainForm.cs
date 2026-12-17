using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PokeIdleMulti;

public class MainForm : Form
{
    // Normal: impede o motor de "frear" timers e processos das contas que não estão em primeiro plano.
    const string BrowserArgsNormal =
        "--disable-background-timer-throttling " +
        "--disable-renderer-backgrounding " +
        "--disable-backgrounding-occluded-windows " +
        "--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling";

    // Economia máxima: deixa o motor frear as contas escondidas como o Edge faz com abas em 2º plano
    // (timers no máximo ~1x por segundo, prioridade baixa). Só evita o congelamento pesado de 1x por minuto.
    const string BrowserArgsMaxEconomy =
        "--disable-features=IntensiveWakeUpThrottling";

    string BrowserArgs => (state.MaxEconomy ? BrowserArgsMaxEconomy : BrowserArgsNormal) +
        (Program.Diagnostic ? " --remote-debugging-address=127.0.0.1 --remote-debugging-port=9222" : "");

    static readonly int[] RetryDelaysSec = { 5, 15, 30, 60 };

    sealed class Slot
    {
        public int Index;
        public SlotState S;
        public Panel Host;
        public GridHeader Header;
        public WebView2 View;
        public TabButton Tab;
        public ContextMenuStrip Menu;
        public int Alerts; // sons tocados enquanto você não estava olhando esta conta
        public int AppliedFps = -1;
        public string FpsScriptId;
        public CoreWebView2 Core; // null até inicializar
        public SlotStatus Status = SlotStatus.Loading;
        public int Retries;
        public System.Windows.Forms.Timer RetryTimer;
        public DateTime RetryAt;
        public bool Closed; // a aba foi fechada (tarefas em andamento param)
        public Dictionary<string, string> ExtIds = new(); // pasta da extensão -> id dela neste perfil
    }

    readonly AppState state;
    readonly List<Slot> slots = new();
    readonly Panel bar, content, centerHost;
    readonly FlowLayoutPanel tabsFlow, rightFlow;
    readonly TextBox address;
    readonly AddressPill addressPill;
    readonly Label infoLabel;
    readonly IconButton gridButton, muteButton, keepActiveButton, zoomButton, addButton, livesButton, sniperButton;
    LiveWatcher lives;
    readonly Sniper sniper;
    SniperForm sniperForm;
    List<string> extensions = new();
    readonly ToolTip tips = DarkTips.Create();
    readonly System.Windows.Forms.Timer saveTimer;
    readonly NotifyIcon tray;
    CoreWebView2Environment env;
    bool dirty, initializing = true, applyingZoom, addressTemporary, inTray;
    FormWindowState lastVisibleState = FormWindowState.Normal;
    DateTime lastBalloon = DateTime.MinValue;
    Slot balloonSlot;
    bool balloonSniper;
    readonly List<SniperFound> foundQueue = new();
    System.Windows.Forms.Timer foundTimer, trayHideTimer;

    Slot Active => slots[state.ActiveSlot];

    public MainForm()
    {
        state = AppState.Load();
        sniper = new Sniper(state, () => slots.Where(s => !s.Closed && s.Core != null).Select(s => (s.S, s.Core)), SaveNow);

        Text = "PokeIdle Multi" + (Program.Diagnostic ? "  [DIAGNÓSTICO]" : "");
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        BackColor = Theme.Content;
        Font = Theme.UiFont;
        MinimumSize = new Size(720, 420);
        RestoreWindow();

        // ---- Barra superior ----
        bar = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Theme.Bar, Padding = new Padding(8, 6, 8, 6) };
        tabsFlow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Theme.Bar, Padding = Padding.Empty };
        var right = rightFlow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Theme.Bar, Padding = Padding.Empty };

        // Botão + logo depois das abas: conta nova ou reabrir uma fechada.
        addButton = new IconButton(Glyph.Add) { Margin = new Padding(2, 3, 0, 0) };
        addButton.Click += (_, _) => ShowAddMenu();

        // Centro: barra de endereço (opcional) ou o título da conta ativa.
        centerHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0), BackColor = Theme.Bar };
        addressPill = new AddressPill { Visible = false };
        address = addressPill.Box;
        // Pílula com no máximo 520 px, centralizada no espaço entre as abas e os botões.
        centerHost.Resize += (_, _) =>
        {
            int w = Math.Min(AddressPill.MaxWidth, centerHost.ClientSize.Width - 24);
            addressPill.SetBounds((centerHost.ClientSize.Width - w) / 2, (centerHost.ClientSize.Height - addressPill.Height) / 2,
                Math.Max(40, w), addressPill.Height);
        };
        address.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Navigate(Active, address.Text);
                EndAddressEdit();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                EndAddressEdit();
            }
        };
        address.Leave += (_, _) => { if (addressTemporary) EndAddressEdit(focusPage: false); };
        infoLabel = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Theme.TextDim,
            Font = Theme.SmallFont,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoEllipsis = true,
        };
        centerHost.Controls.Add(infoLabel);
        centerHost.Controls.Add(addressPill);

        var zoomOut = Button(Glyph.ZoomOut, "Diminuir zoom (Ctrl + -)", () => ChangeZoom(-0.1));
        zoomButton = new IconButton("", "100%") { Width = 46 };
        zoomButton.Click += (_, _) => SetZoom(1.0);
        tips.SetToolTip(zoomButton, "Zoom desta conta neste modo — clique para voltar a 100%");
        var zoomIn = Button(Glyph.ZoomIn, "Aumentar zoom (Ctrl + =)", () => ChangeZoom(+0.1));
        muteButton = Button(Glyph.Volume, "Mudo nesta conta (Ctrl+M)", ToggleMute);
        muteButton.ToggledColor = Theme.StatusError;
        var reload = Button(Glyph.Refresh, "Recarregar esta conta (F5)", () => { Active.Core?.Reload(); FocusActive(); });
        var reloadAll = Button(Glyph.RefreshAll, "Recarregar todas as contas (Ctrl+Shift+R)", ReloadAll);
        var home = Button(Glyph.Home, "Ir para a página inicial", () => { Navigate(Active, state.HomeUrl); FocusActive(); });
        gridButton = new IconButton(Glyph.Grid);
        gridButton.Click += (_, _) => ToggleGrid();
        tips.SetToolTip(gridButton, "Alternar entre abas e grade (Ctrl+G)");
        keepActiveButton = Button(Glyph.Bolt, "", ToggleKeepActive);
        var extButton = new IconButton(Glyph.Puzzle);
        extButton.Click += (_, _) => ShowExtensionsMenu(extButton);
        tips.SetToolTip(extButton, "Páginas das extensões instaladas (ex.: Cockpit), com o login da conta ativa");
        sniperButton = new IconButton(Glyph.Shop, "Sniper");
        sniperButton.Click += (_, _) => OpenSniper();
        tips.SetToolTip(sniperButton, "Sniper do mercado: compra itens no preço que você definir");
        livesButton = new IconButton(Glyph.Video, "Lives");
        livesButton.Click += (_, _) => ShowLivesMenu(livesButton);
        tips.SetToolTip(livesButton, "Assistir lives da Twitch e da Kick para juntar pontos do canal");
        var settings = Button(Glyph.Settings, "Configurações (Ctrl+,)", OpenSettings);
        var help = Button(Glyph.Help, "Atalhos (F1)", ShowShortcuts);

        // Botões em grupos: zoom e som da conta · recarregar e início · modo e ferramentas.
        right.Controls.AddRange(new Control[]
        {
            new ToolGroup(zoomOut, zoomButton, zoomIn, muteButton),
            new ToolGroup(reload, reloadAll, home),
            new ToolGroup(gridButton, keepActiveButton, sniperButton, livesButton, extButton, settings, help),
        });

        // Ordem importa no WinForms: o último adicionado é encaixado primeiro.
        bar.Controls.Add(centerHost);
        bar.Controls.Add(right);
        bar.Controls.Add(tabsFlow);

        // Janela estreita: as abas encolhem para não ficarem embaixo dos botões
        // (também quando os botões mudam de largura, ex.: "Lives" -> "4 lives").
        bar.Resize += (_, _) => ResizeTabs();
        rightFlow.SizeChanged += (_, _) => ResizeTabs();

        // ---- Área das contas ----
        content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Content };
        content.Resize += (_, _) => LayoutSlots();

        tabsFlow.Controls.Add(addButton);
        foreach (var ss in state.Slots) CreateSlot(ss);

        Controls.Add(content);
        Controls.Add(bar);

        // ---- Bandeja ----
        var trayMenu = DarkMenuRenderer.NewMenu();
        trayMenu.Items.Add("Abrir PokeIdle Multi", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Sair", null, (_, _) => Close());
        tray = new NotifyIcon { Icon = Icon, Text = "PokeIdle Multi", ContextMenuStrip = trayMenu, Visible = false };
        tray.DoubleClick += (_, _) => RestoreFromTray();
        tray.BalloonTipClicked += (_, _) =>
        {
            if (balloonSniper)
            {
                if (inTray) RestoreFromTray();
                OpenSniper(history: true);
                return;
            }
            RestoreFromTray();
            if (balloonSlot != null && slots.Contains(balloonSlot)) SetActive(balloonSlot.Index);
        };

        saveTimer = new System.Windows.Forms.Timer { Interval = 15000 };
        saveTimer.Tick += (_, _) => { if (dirty) SaveNow(); };
        saveTimer.Start();

        Shown += async (_, _) => await InitAsync();
        FormClosing += (_, _) => { CaptureWindow(); SaveNow(); lives?.Dispose(); sniper.Dispose(); };
        FormClosed += (_, _) => tray.Dispose();
        // Voltou para a janela: a conta que está na tela já foi "vista".
        Activated += (_, _) => ClearAlerts(Active);
        Resize += (_, _) => OnWindowResized();

        UpdateAddressBar();
        UpdateAllSlotVisuals();
        UpdateToolbar();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.UseDarkTitleBar(Handle);
    }

    IconButton Button(string glyph, string tip, Action click)
    {
        var b = new IconButton(glyph);
        b.Click += (_, _) => click();
        if (!string.IsNullOrEmpty(tip)) tips.SetToolTip(b, tip);
        return b;
    }

    // ================= Inicialização =================

    async Task InitAsync()
    {
        if (string.IsNullOrWhiteSpace(state.HomeUrl))
            AskHomeUrl();

        LayoutSlots(); // durante a inicialização todas ficam visíveis (o WebView2 precisa da janela criada)

        try
        {
            Directory.CreateDirectory(AppState.WebDataDir);
            var opts = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = BrowserArgs,
                AreBrowserExtensionsEnabled = true, // extensões da pasta data\extensions
            };
            env = await CoreWebView2Environment.CreateAsync(null, AppState.WebDataDir, opts);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this,
                "O Microsoft Edge WebView2 Runtime não foi encontrado.\nInstale em: https://developer.microsoft.com/microsoft-edge/webview2/",
                "PokeIdle Multi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        extensions = FindExtensions();
        var extErrors = new List<string>();

        foreach (var slot in slots.ToList())
            await InitSlotAsync(slot, extErrors);

        initializing = false;
        LayoutSlots();
        UpdateToolbar();
        FocusActive();
        ShowExtensionErrors(extErrors);

        // Lives (pontos do canal): só abre alguma coisa se houver conta marcada e canais na lista.
        lives = new LiveWatcher(this, state, () => slots.Select(s => s.S),
            profile => slots.FirstOrDefault(s => s.S.Profile == profile && !s.Closed)?.Core?.CookieManager);
        lives.Changed += UpdateLivesButton;
        sniper.Changed += UpdateSniperButton;
        sniper.Found += OnSniperFound;
        UpdateSniperButton();
        UpdateLivesButton();
        ProcessMonitor.Start(() => new[] { ("jogo", env), ("lives", lives?.Env) });
    }

    void ShowExtensionErrors(List<string> errors)
    {
        if (errors.Count > 0)
            MessageBox.Show(this, "Não foi possível carregar uma extensão:\n\n" + string.Join("\n", errors.Distinct()),
                "PokeIdle Multi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>Liga a conta ao navegador: perfil próprio, limite de FPS, extensões e então abre o jogo.</summary>
    async Task InitSlotAsync(Slot slot, List<string> extErrors)
    {
        // Mesmo ambiente (um só processo principal), mas um PERFIL por conta:
        // cookies, localStorage, IndexedDB e cache totalmente separados e persistentes.
        var co = env.CreateCoreWebView2ControllerOptions();
        co.ProfileName = slot.S.Profile;
        try
        {
            await slot.View.EnsureCoreWebView2Async(env, co);
        }
        catch (Exception ex)
        {
            if (slot.Closed) return;
            SetStatus(slot, SlotStatus.Error);
            MessageBox.Show(this, $"Falha ao iniciar {slot.S.Name}:\n{ex.Message}", "PokeIdle Multi",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (slot.Closed) return;
        try
        {
            SetupSlot(slot);
            await ApplyFpsAsync(slot); // limite de FPS registrado ANTES de carregar o jogo
            if (state.MaxEconomy) await SetupExtTimersAsync(slot); // extensões com hora exata mesmo na economia
            await sniper.AttachAsync(slot.S, slot.Core); // sniper do mercado (só age com regras e ligado)
            await LoadExtensionsAsync(slot, extensions, extErrors); // idem: extensões entram antes da página
            if (slot.Closed) return;
            // Diagnóstico: marca cada página com o número da conta, para o script de medição saber quem é quem.
            if (Program.Diagnostic)
                await slot.Core.AddScriptToExecuteOnDocumentCreatedAsync($"window.__pmConta = {slot.Index + 1};");
            Navigate(slot, string.IsNullOrEmpty(slot.S.Url) ? state.HomeUrl : slot.S.Url);
            if (slot == Active) FocusActive();
        }
        catch when (slot.Closed)
        {
            // A conta foi fechada enquanto ainda carregava: o navegador dela já foi descartado.
        }
    }

    // ================= Abrir / fechar contas =================

    /// <summary>Cria a aba e a área da conta (o navegador dela é ligado depois, em InitSlotAsync).</summary>
    Slot CreateSlot(SlotState ss)
    {
        var slot = new Slot { Index = slots.Count, S = ss };
        slot.Menu = BuildSlotMenu(slot);

        slot.Tab = new TabButton { ContextMenuStrip = slot.Menu };
        slot.Tab.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) SetActive(slot.Index);
            else if (e.Button == MouseButtons.Middle) CloseSlot(slot); // botão do meio fecha, como no navegador
        };
        slot.Tab.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) RenameSlot(slot.Index); };

        slot.Header = new GridHeader { ContextMenuStrip = slot.Menu, Visible = false };
        slot.Header.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) SetActive(slot.Index); };
        slot.Header.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenInTabs(slot.Index); };
        slot.Header.ExpandClicked += (_, _) => OpenInTabs(slot.Index);

        slot.Host = new Panel { BackColor = Theme.Content, Bounds = content.ClientRectangle };
        slot.View = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Content };
        slot.Host.Controls.Add(slot.View);
        slot.Host.Controls.Add(slot.Header);
        content.Controls.Add(slot.Host);

        // A aba entra logo antes do botão +.
        tabsFlow.Controls.Add(slot.Tab);
        tabsFlow.Controls.SetChildIndex(addButton, tabsFlow.Controls.Count - 1);
        slots.Add(slot);
        // Ao abrir o app as abas são criadas uma a uma e a ativa pode ainda não existir
        // (o construtor atualiza todas no fim).
        if (state.ActiveSlot < slots.Count) UpdateSlotVisuals(slot);
        ResizeTabs();
        return slot;
    }

    void ShowAddMenu()
    {
        if (slots.Count >= AppState.MaxSlots)
        {
            MessageBox.Show(this, $"O máximo é de {AppState.MaxSlots} contas abertas ao mesmo tempo.\nFeche uma para abrir outra.",
                "PokeIdle Multi", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (state.ClosedSlots.Count == 0) { AddSlot(state.NewSlot()); return; }

        var m = DarkMenuRenderer.NewMenu();
        m.Items.Add("Nova conta (login limpo)", null, (_, _) => AddSlot(state.NewSlot()));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("Reabrir conta fechada (continua logada):") { Enabled = false });
        foreach (var closed in state.ClosedSlots)
        {
            var c = closed;
            m.Items.Add("    " + c.Name, null, (_, _) => AddSlot(c));
        }
        // Apagar de vez uma conta fechada (login e dados), para a lista não crescer sem fim.
        m.Items.Add(new ToolStripSeparator());
        var forget = new ToolStripMenuItem("Apagar conta fechada");
        foreach (var closed in state.ClosedSlots)
        {
            var c = closed;
            forget.DropDownItems.Add(c.Name + "…", null, (_, _) => DeleteClosedAccount(c));
        }
        m.Items.Add(forget);
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(addButton, new Point(0, addButton.Height));
    }

    async void AddSlot(SlotState ss)
    {
        if (slots.Count >= AppState.MaxSlots || env == null) return;
        state.ClosedSlots.Remove(ss);
        state.Slots.Add(ss);
        var slot = CreateSlot(ss);
        SetActive(slot.Index); // visível já, para o navegador dela poder ser criado
        SaveNow();
        var errors = new List<string>();
        await InitSlotAsync(slot, errors);
        if (!slot.Closed) LayoutSlots();
        ShowExtensionErrors(errors);
        if (ss.WatchLives) lives?.CheckNow();
    }

    /// <param name="forget">Apaga também o login e os dados da conta (não vai para as fechadas).</param>
    async void CloseSlot(Slot slot, bool forget = false)
    {
        if (slot.Closed) return;
        if (slots.Count == 1)
        {
            MessageBox.Show(this, "Precisa ficar pelo menos uma conta aberta.", "PokeIdle Multi",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, forget
                    ? $"Fechar a conta \"{slot.S.Name}\" e apagar o login?\n\nO login do jogo, da Twitch e da Kick, os dados " +
                      "das extensões e os pontos desta conta são apagados. Não dá para desfazer."
                    : $"Fechar a conta \"{slot.S.Name}\"?\n\nO login dela fica guardado: dá para reabrir pelo botão +.",
                forget ? "Fechar e apagar o login" : "Fechar conta", MessageBoxButtons.OKCancel,
                forget ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.OK)
            return;

        var wasActive = slot == Active;
        int index = slot.Index;
        slot.Closed = true;
        slot.RetryTimer?.Stop();
        slot.RetryTimer?.Dispose();
        if (balloonSlot == slot) balloonSlot = null;

        // Guarda a URL atual e move para as fechadas (a mais recente primeiro) — ou apaga tudo dela.
        state.Slots.Remove(slot.S);
        if (forget)
            try { slot.Core?.Profile.Delete(); } catch { } // o motor fecha o navegador dela e apaga a pasta do perfil
        else
            state.ClosedSlots.Insert(0, slot.S);
        slots.Remove(slot);
        for (int i = 0; i < slots.Count; i++) slots[i].Index = i;

        tabsFlow.Controls.Remove(slot.Tab);
        content.Controls.Remove(slot.Host);
        slot.View.Dispose(); // fecha o navegador desta conta (o perfil fica no disco)
        slot.Host.Dispose();
        slot.Tab.Dispose();
        slot.Menu.Dispose();

        if (state.ActiveSlot > index || (wasActive && state.ActiveSlot >= slots.Count))
            state.ActiveSlot = Math.Max(0, state.ActiveSlot - 1);
        state.ActiveSlot = Math.Clamp(state.ActiveSlot, 0, slots.Count - 1);
        ResizeTabs();
        UpdateTitle();
        SetActive(state.ActiveSlot);
        SaveNow();
        sniper.PushAll(); // as contas que compram mudaram (divisão dos anúncios)
        if (forget && lives != null) { await lives.ForgetAccountAsync(slot.S.Profile); SaveNow(); }
        else if (slot.S.WatchLives) lives?.CheckNow(); // as lives desta conta fecham junto
    }

    /// <summary>Apaga de vez uma conta fechada: login e dados no disco, pontos e logins das lives.</summary>
    async void DeleteClosedAccount(SlotState c)
    {
        if (env == null) return;
        if (MessageBox.Show(this,
                $"Apagar a conta fechada \"{c.Name}\"?\n\nO login do jogo, da Twitch e da Kick, os dados das extensões " +
                "e os pontos desta conta são apagados. Não dá para desfazer.",
                "Apagar conta", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            return;
        state.ClosedSlots.Remove(c);
        SaveNow();
        try
        {
            var co = env.CreateCoreWebView2ControllerOptions();
            co.ProfileName = c.Profile;
            var ctl = await env.CreateCoreWebView2ControllerAsync(Handle, co);
            ctl.IsVisible = false;
            try { ctl.CoreWebView2.Profile.Delete(); }
            finally { try { ctl.Close(); } catch { } }
        }
        catch { }
        if (lives != null) { await lives.ForgetAccountAsync(c.Profile); SaveNow(); }
        ResizeTabs();
    }

    /// <summary>As abas encolhem (entre 64 e 150 px) para caberem ao lado dos botões.</summary>
    void ResizeTabs()
    {
        if (slots.Count == 0) return;
        int free = bar.ClientSize.Width - rightFlow.Width - bar.Padding.Horizontal - addButton.Width - 150;
        int w = Math.Clamp(free / slots.Count - 2, 64, 150);
        foreach (var s in slots) if (s.Tab.Width != w) s.Tab.Width = w;
        addButton.Enabled = true;
        tips.SetToolTip(addButton, slots.Count >= AppState.MaxSlots
            ? $"Máximo de {AppState.MaxSlots} contas abertas"
            : state.ClosedSlots.Count > 0 ? "Abrir uma conta nova ou reabrir uma fechada (Ctrl+T)" : "Abrir uma conta nova (Ctrl+T)");
    }

    // ================= Extensões =================
    // Cada extensão fica DESEMPACOTADA em data\extensions\<pasta> (com o manifest.json dentro).
    // Ficam junto com os dados do usuário: fora do git, e cada conta guarda os dados da extensão no próprio perfil.

    static string ExtensionsDir => Path.Combine(AppState.DataDir, "extensions");

    static List<string> FindExtensions()
    {
        var list = new List<string>();
        if (!Directory.Exists(ExtensionsDir)) return list;
        foreach (var dir in Directory.GetDirectories(ExtensionsDir))
        {
            if (!File.Exists(Path.Combine(dir, "manifest.json"))) continue;
            // Pacotes da Chrome Web Store trazem _metadata (assinatura da loja); o motor recusa pastas com "_".
            var meta = Path.Combine(dir, "_metadata");
            try { if (Directory.Exists(meta)) Directory.Delete(meta, true); } catch { }
            list.Add(dir);
        }
        return list;
    }

    /// <summary>Nome da extensão e as páginas próprias dela que dá para abrir numa janela.</summary>
    static (string Name, List<(string Label, string Page)> Pages) ReadExtensionInfo(string dir)
    {
        string name = Path.GetFileName(dir);
        var pages = new List<(string Label, string Page)>();
        void Add(string label, string page)
        {
            if (string.IsNullOrWhiteSpace(page)) return;
            page = page.Replace('\\', '/').TrimStart('/');
            if (!pages.Any(p => p.Page.Equals(page, StringComparison.OrdinalIgnoreCase))) pages.Add((label, page));
        }
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")));
            var root = doc.RootElement;
            string Str(params string[] path)
            {
                var e = root;
                foreach (var p in path)
                    if (e.ValueKind != System.Text.Json.JsonValueKind.Object || !e.TryGetProperty(p, out e)) return null;
                return e.ValueKind == System.Text.Json.JsonValueKind.String ? e.GetString() : null;
            }
            var n = Str("short_name") ?? Str("name");
            if (!string.IsNullOrWhiteSpace(n) && !n.StartsWith("__MSG_")) name = n;
            Add("Janela da extensão", Str("action", "default_popup") ?? Str("browser_action", "default_popup"));
            Add("Opções", Str("options_ui", "page") ?? Str("options_page"));
        }
        catch { }
        // Páginas .html na raiz (ex.: cockpit.html, que a extensão abriria pelo ícone na barra do navegador).
        foreach (var f in Directory.GetFiles(dir, "*.html"))
        {
            var label = Path.GetFileNameWithoutExtension(f);
            label = label.Length > 0 ? char.ToUpper(label[0]) + label[1..] : label;
            Add(label, Path.GetFileName(f));
        }
        return (name, pages);
    }

    readonly Dictionary<string, ProfileWindow> profileWindows = new();

    void ShowExtensionsMenu(Control anchor)
    {
        var m = DarkMenuRenderer.NewMenu();
        var slot = Active;
        m.Items.Add(new ToolStripMenuItem($"Conta: {slot.S.Name}") { Enabled = false });
        if (extensions.Count == 0)
            m.Items.Add(new ToolStripMenuItem("Nenhuma extensão instalada") { Enabled = false });
        foreach (var dir in extensions)
        {
            var (name, pages) = ReadExtensionInfo(dir);
            if (pages.Count == 0)
                m.Items.Add(new ToolStripMenuItem($"{name} (age só dentro do jogo)") { Enabled = false });
            foreach (var (label, page) in pages)
            {
                var d = dir; var n = name; var p = page;
                m.Items.Add($"{name}: abrir {label}", null, (_, _) => OpenExtensionPage(slot, d, n, p));
            }
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Abrir a pasta de extensões", null, (_, _) =>
        {
            Directory.CreateDirectory(ExtensionsDir);
            System.Diagnostics.Process.Start("explorer.exe", ExtensionsDir);
        });
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(anchor, new Point(0, anchor.Height));
    }

    async void OpenExtensionPage(Slot s, string dir, string name, string page)
    {
        if (env == null || s.Core == null || s.Closed)
        {
            MessageBox.Show(this, "Esta conta ainda está carregando. Tente de novo em alguns segundos.", "PokeIdle Multi");
            return;
        }
        if (!s.ExtIds.TryGetValue(dir, out var id))
        {
            MessageBox.Show(this, $"A extensão {name} não carregou nesta conta.", "PokeIdle Multi",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        await OpenProfileWindow(env, s, $"{name} — {s.S.Name}", $"chrome-extension://{id}/{page}");
    }

    /// <summary>
    /// Janela avulsa com o login desta conta (no navegador do jogo ou no das lives, conforme <paramref name="e"/>).
    /// Uma por conta e endereço: se já estiver aberta, vem para frente.
    /// </summary>
    async Task OpenProfileWindow(CoreWebView2Environment e, Slot s, string title, string url, Action closed = null)
    {
        if (e == null || s.Closed) return;
        var key = s.S.Profile + "|" + url;
        if (profileWindows.TryGetValue(key, out var open) && !open.IsDisposed)
        {
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            open.Activate();
            return;
        }
        var w = new ProfileWindow(title, Icon);
        profileWindows[key] = w;
        w.FormClosed += (_, _) => { profileWindows.Remove(key); closed?.Invoke(); };
        w.Show();
        await w.LoadAsync(e, s.S.Profile, url);
    }

    // ================= Lives (pontos do canal na Twitch / Kick) =================

    /// <summary>
    /// Menu Lives, enxuto: o que esta conta está assistindo (clique abre o canal para resgatar), ligar/desligar,
    /// login, pontos e configuração. Assistir/parar em todas aparece só quando faz sentido.
    /// </summary>
    void ShowLivesMenu(Control anchor)
    {
        var m = DarkMenuRenderer.NewMenu();
        m.ShowItemToolTips = true;
        var slot = Active;
        var mine = lives?.LivesOf(slot.S.Profile) ?? new();
        var login = lives?.LoginOf(slot.S.Profile);

        m.Items.Add(new ToolStripMenuItem(slot.S.Name) { Enabled = false, Font = Theme.UiFontBold });
        string idle = !slot.S.WatchLives ? "Não está assistindo lives"
            : login is { Twitch: false, Kick: false } ? "Sem login na Twitch nem na Kick"
            : mine.Count > 0 ? null
            : lives?.LastCheck == default ? "Procurando lives ao vivo…" : "Nenhum canal da lista ao vivo agora";
        if (idle != null) m.Items.Add(new ToolStripMenuItem(idle) { Enabled = false });
        foreach (var l in mine.OrderBy(l => l.Platform))
        {
            var live = l;
            var text = $"{(live.Playing ? "●" : "○")}  {(live.Platform == LivePlatform.Twitch ? "Twitch" : "Kick")} · {live.Channel}";
            if (live.Balance.Length > 0) text += $"   {live.Balance} pts";
            else if (!live.Playing) text += "   carregando";
            var item = m.Items.Add(text, null, (_, _) => OpenChannel(slot, live.Platform, live.Channel));
            item.ToolTipText = "Abrir o canal para resgatar";
        }

        m.Items.Add(new ToolStripSeparator());
        var watch = new ToolStripMenuItem("Assistir nesta conta") { Checked = slot.S.WatchLives };
        watch.Click += (_, _) =>
        {
            slot.S.WatchLives = !slot.S.WatchLives;
            SaveNow();
            if (slot.S.WatchLives && state.TwitchChannels.Count + state.KickChannels.Count == 0) OpenLivesDialog();
            else lives?.CheckNow();
            UpdateLivesButton();
        };
        m.Items.Add(watch);
        var account = new ToolStripMenuItem("Login desta conta");
        account.DropDownItems.Add(new ToolStripMenuItem("Twitch…", null,
            (_, _) => OpenLivePage(slot, $"Twitch — {slot.S.Name}", "https://www.twitch.tv/login")) { Checked = login?.Twitch == true });
        account.DropDownItems.Add(new ToolStripMenuItem("Kick…", null,
            (_, _) => OpenLivePage(slot, $"Kick — {slot.S.Name}", "https://kick.com/")) { Checked = login?.Kick == true });
        m.Items.Add(account);

        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Pontos por conta…", null, (_, _) => OpenPointsWindow());
        m.Items.Add("Canais e contas…", null, (_, _) => OpenLivesDialog());
        if (slots.Any(s => !s.S.WatchLives))
            m.Items.Add("Assistir em todas as contas logadas", null, (_, _) => WatchAllLogged());
        if (slots.Any(s => s.S.WatchLives))
            m.Items.Add("Parar em todas as contas", null, (_, _) => StopAllLives());

        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(anchor, new Point(0, anchor.Height + 4));
    }

    void OpenChannel(Slot s, LivePlatform p, string ch) =>
        OpenLivePage(s, $"{(p == LivePlatform.Twitch ? "Twitch" : "Kick")}: {ch} — {s.S.Name}", LiveWatcher.Url(p, ch));

    /// <summary>Página da Twitch/Kick com o login desta conta no navegador das lives (é onde as lives rodam).</summary>
    async void OpenLivePage(Slot s, string title, string url)
    {
        if (lives == null)
        {
            MessageBox.Show(this, "O app ainda está carregando. Tente de novo em alguns segundos.", "PokeIdle Multi");
            return;
        }
        try
        {
            // Ao fechar a janela (ex.: depois de entrar na conta), o login é conferido de novo.
            await OpenProfileWindow(await lives.GetEnvAsync(), s, title, url, () =>
            {
                lives?.ForgetLogin(s.S.Profile);
                if (s.S.WatchLives) lives?.CheckNow();
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível abrir o navegador das lives:\n" + ex.Message, "PokeIdle Multi",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Marca para assistir todas as contas abertas com login na Twitch ou na Kick; desmarca as sem login.</summary>
    async void WatchAllLogged()
    {
        if (lives == null) return;
        Cursor = Cursors.WaitCursor;
        var with = new List<string>();
        var without = new List<string>();
        try
        {
            foreach (var s in slots.ToList())
            {
                var (t, k) = await lives.RefreshLoginAsync(s.S.Profile);
                if (s.Closed) continue;
                s.S.WatchLives = t || k;
                if (t || k) with.Add($"{s.S.Name} ({(t && k ? "Twitch e Kick" : t ? "Twitch" : "Kick")})");
                else without.Add(s.S.Name);
            }
        }
        finally { Cursor = Cursors.Default; }
        SaveNow();
        UpdateLivesButton();

        var msg = with.Count == 0
            ? "Nenhuma conta aberta tem login na Twitch ou na Kick.\nUse \"Entrar na Twitch/Kick nesta conta\" no menu Lives."
            : "Assistindo em:\n  " + string.Join("\n  ", with);
        if (with.Count > 0 && without.Count > 0) msg += "\n\nSem login (não abre lives):\n  " + string.Join("\n  ", without);
        MessageBox.Show(this, msg, "Lives", MessageBoxButtons.OK, MessageBoxIcon.Information);

        if (with.Count > 0 && state.TwitchChannels.Count + state.KickChannels.Count == 0) OpenLivesDialog();
        else lives.CheckNow();
    }

    void StopAllLives()
    {
        foreach (var s in slots) s.S.WatchLives = false;
        SaveNow();
        lives?.CheckNow(); // fecha todas as lives
        UpdateLivesButton();
    }

    /// <summary>Janela com o saldo e o que cada conta já farmou em cada canal da lista.</summary>
    void OpenPointsWindow()
    {
        if (lives == null) return;
        // Contas abertas e fechadas (o login das fechadas continua guardado no perfil).
        var all = slots.Select(s => s.S).Concat(state.ClosedSlots).ToList();
        using var f = new PointsForm(state, all, Active?.S.Profile, async profiles =>
        {
            foreach (var p in profiles) await lives.RefreshPointsAsync(p);
        });
        f.ShowDialog(this);
        if (f.ChosenChannel is { } c)
        {
            // Conta fechada: abre do mesmo jeito, com o login guardado no perfil dela.
            var slot = slots.FirstOrDefault(s => s.S.Profile == c.Profile && !s.Closed) ??
                       new Slot { S = all.First(a => a.Profile == c.Profile) };
            OpenChannel(slot, c.Platform, c.Channel);
        }
        else FocusActive();
    }

    void OpenLivesDialog()
    {
        using var f = new LivesForm(state, slots.Select(s => s.S).ToList());
        if (f.ShowDialog(this) != DialogResult.OK || f.TwitchChannels == null) { FocusActive(); return; }
        state.TwitchChannels = f.TwitchChannels;
        state.KickChannels = f.KickChannels;
        state.LivesPerPlatform = f.PerPlatform;
        foreach (var s in slots) s.S.WatchLives = f.WatchingProfiles.Contains(s.S.Profile);
        SaveNow();
        lives?.CheckNow();
        UpdateLivesButton();
        FocusActive();
    }

    string LivesSummary()
    {
        int n = lives?.Lives.Count ?? 0;
        int accounts = lives?.Lives.Select(l => l.Profile).Distinct().Count() ?? 0;
        return n == 0 ? "Nenhuma live aberta" : $"{n} live{(n > 1 ? "s" : "")} em {accounts} conta{(accounts > 1 ? "s" : "")}";
    }

    // ================= Sniper do mercado =================

    void OpenSniper(bool history = false)
    {
        if (sniperForm != null && !sniperForm.IsDisposed)
        {
            if (sniperForm.WindowState == FormWindowState.Minimized) sniperForm.WindowState = FormWindowState.Normal;
            if (history) sniperForm.ShowHistory();
            sniperForm.Activate();
            return;
        }
        sniperForm = new SniperForm(sniper, () => slots.Where(s => !s.Closed).Select(s => s.S).ToList(),
            () => state.ClosedSlots.ToList(), SaveNow);
        sniperForm.FormClosed += (_, _) => sniperForm = null;
        if (history) sniperForm.ShowHistory();
        sniperForm.Show(this);
    }

    // ---- Aviso do Windows: anúncio dentro do teto ----
    // Junta o que chegar em 1,5 s num aviso só (vários anúncios de uma vez não viram uma fila de avisos).
    void OnSniperFound(SniperFound f)
    {
        foundQueue.Add(f);
        if (foundTimer == null)
        {
            foundTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            foundTimer.Tick += (_, _) => { foundTimer.Stop(); ShowFound(); };
        }
        if (!foundTimer.Enabled) foundTimer.Start();
    }

    void ShowFound()
    {
        if (foundQueue.Count == 0 || !state.Sniper.Notificar) { foundQueue.Clear(); return; }
        var list = foundQueue.ToList();
        foundQueue.Clear();
        var br = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        string Price(SniperFound x) => $"{x.Preco.ToString("N0", br)} {(x.Gemas ? "gemas" : "coins")}";
        string title, text;
        if (list.Count == 1)
        {
            var x = list[0];
            int secs = (int)Math.Round((x.LiberaEm - DateTime.Now).TotalSeconds);
            title = $"Sniper: {x.Nome} no seu teto";
            text = $"{Price(x)}{(x.Qtd > 1 ? $" × {x.Qtd.ToString("N0", br)}" : "")}" +
                   (secs > 1 ? $" · libera em {(secs >= 60 ? $"{secs / 60} min {secs % 60:00} s" : $"{secs} s")}" : " · já liberado") +
                   (x.Vendedor.Length > 0 ? $" · de {x.Vendedor}" : "");
        }
        else
        {
            title = $"Sniper: {list.Count} anúncios no seu teto";
            text = string.Join("\n", list.Take(4).Select(x => $"{x.Nome}: {Price(x)}")) + (list.Count > 4 ? $"\n+ {list.Count - 4} outro(s)" : "");
        }
        text += "\nClique para ver o histórico.";
        // O aviso sai pelo ícone da bandeja; se ele estiver escondido, aparece só enquanto o aviso estiver na tela.
        if (!tray.Visible)
        {
            tray.Visible = true;
            if (trayHideTimer == null)
            {
                trayHideTimer = new System.Windows.Forms.Timer { Interval = 12000 };
                trayHideTimer.Tick += (_, _) => { trayHideTimer.Stop(); if (!inTray) tray.Visible = false; };
            }
            trayHideTimer.Stop();
            trayHideTimer.Start();
        }
        else if (trayHideTimer?.Enabled == true) { trayHideTimer.Stop(); trayHideTimer.Start(); }
        balloonSniper = true;
        lastBalloon = DateTime.Now;
        tray.ShowBalloonTip(6000, title, text, ToolTipIcon.Info);
    }

    void UpdateSniperButton()
    {
        var c = state.Sniper;
        bool on = c.Ativo && c.Contas.Count > 0 && c.Regras.Any(r => r.Ativa);
        sniperButton.Toggled = on;
        tips.SetToolTip(sniperButton, on
            ? $"Sniper ligado: {c.Regras.Count(r => r.Ativa)} itens, {c.Contas.Count} conta(s) comprando"
            : "Sniper do mercado: compra itens no preço que você definir");
    }

    void UpdateLivesButton()
    {
        if (IsDisposed) return;
        int n = lives?.Lives.Count ?? 0;
        livesButton.Toggled = n > 0;
        livesButton.Text = n == 0 ? "Lives" : $"{n} live{(n > 1 ? "s" : "")}";
        int marked = slots.Count(s => s.S.WatchLives);
        tips.SetToolTip(livesButton, marked == 0
            ? "Assistir lives da Twitch e da Kick para juntar pontos do canal (nenhuma conta marcada)"
            : $"Lives: {LivesSummary()} ({marked} conta{(marked > 1 ? "s" : "")} marcada{(marked > 1 ? "s" : "")}).\nCada live roda escondida, sem som, sem chat e na menor qualidade.");
    }

    /// <summary>
    /// Instala (ou confirma) as extensões da pasta no perfil desta conta e remove as que saíram da pasta.
    /// O motor guarda a extensão no perfil, mas a desinstala sozinho se os arquivos mudarem (atualização):
    /// por isso ela é adicionada de novo a cada abertura.
    /// </summary>
    async Task LoadExtensionsAsync(Slot slot, List<string> folders, List<string> errors)
    {
        var profile = slot.Core.Profile;
        var keep = new HashSet<string>();
        bool allOk = true;
        foreach (var dir in folders)
        {
            try
            {
                var ext = await profile.AddBrowserExtensionAsync(dir);
                keep.Add(ext.Id);
                slot.ExtIds[dir] = ext.Id;
                if (!ext.IsEnabled) await ext.EnableAsync(true);
            }
            catch (Exception ex)
            {
                allOk = false;
                errors.Add($"{Path.GetFileName(dir)}: {ex.Message}");
            }
        }
        if (!allOk) return; // na dúvida, não remove nada
        try
        {
            foreach (var ext in await profile.GetBrowserExtensionsAsync())
                if (!keep.Contains(ext.Id)) await ext.RemoveAsync();
        }
        catch { }
    }

    void SetupSlot(Slot slot)
    {
        var core = slot.View.CoreWebView2;
        slot.Core = core;
        core.Settings.IsStatusBarEnabled = false;
        core.IsMuted = slot.S.Muted;

        // Cada vez que a conta COMEÇA a tocar som (mesmo no mudo) e você não está olhando para ela,
        // soma um alerta no selo da aba (e pisca a barra de tarefas / avisa na bandeja, se ligado).
        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            if (!core.IsDocumentPlayingAudio || IsWatching(slot)) return;
            slot.Alerts++;
            UpdateSlotVisuals(slot);
            UpdateTitle();
            NotifyAlert(slot);
        };

        slot.View.SourceChanged += (_, _) =>
        {
            var url = slot.View.Source?.ToString() ?? "";
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                slot.S.Url = url;
                dirty = true;
            }
            if (slot == Active && !address.Focused) address.Text = url;
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            UpdateSlotVisuals(slot);
            if (slot == Active) UpdateInfo();
        };

        // ---- Status da conta (bolinha na aba) ----
        core.NavigationStarting += (_, _) => SetStatus(slot, SlotStatus.Loading);
        core.NavigationCompleted += (_, e) =>
        {
            if (e.IsSuccess)
            {
                slot.Retries = 0;
                SetStatus(slot, SlotStatus.Ok);
                return;
            }
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return; // outra navegação começou
            bool offline = e.WebErrorStatus is CoreWebView2WebErrorStatus.Disconnected
                or CoreWebView2WebErrorStatus.CannotConnect
                or CoreWebView2WebErrorStatus.HostNameNotResolved
                or CoreWebView2WebErrorStatus.ConnectionAborted
                or CoreWebView2WebErrorStatus.ConnectionReset
                or CoreWebView2WebErrorStatus.Timeout;
            SetStatus(slot, offline ? SlotStatus.Offline : SlotStatus.Error);
            ScheduleRetry(slot);
        };

        // Se a página da conta travar e morrer, recarrega sozinha (importante para idle).
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
            {
                SetStatus(slot, SlotStatus.Crashed);
                ScheduleRetry(slot, immediateSeconds: 2);
            }
        };

        // Ctrl+roda do mouse / Ctrl+= / Ctrl+- dentro da página também ficam salvos.
        slot.View.ZoomFactorChanged += (_, _) =>
        {
            if (applyingZoom) return;
            if (state.GridMode) slot.S.ZoomGrid = slot.View.ZoomFactor;
            else slot.S.ZoomTabs = slot.View.ZoomFactor;
            dirty = true;
            if (slot == Active) UpdateToolbar();
        };

        // Na grade, clicar dentro de uma conta a torna a ativa.
        slot.View.GotFocus += (_, _) =>
        {
            if (state.GridMode && slot != Active) SetActive(slot.Index, focus: false);
        };

        ApplyZoom(slot);
    }

    // ================= Status e recarga automática =================

    void SetStatus(Slot s, SlotStatus status)
    {
        if (s.Status == status) return;
        s.Status = status;
        if (status is SlotStatus.Ok or SlotStatus.Loading) s.RetryTimer?.Stop();
        UpdateSlotVisuals(s);
        if (s == Active) UpdateInfo();
    }

    /// <summary>Tenta recarregar a conta que falhou: 5s, 15s, 30s e depois a cada 60s.</summary>
    void ScheduleRetry(Slot s, int? immediateSeconds = null)
    {
        int secs = immediateSeconds ?? RetryDelaysSec[Math.Min(s.Retries, RetryDelaysSec.Length - 1)];
        s.Retries++;
        s.RetryTimer ??= new System.Windows.Forms.Timer();
        s.RetryTimer.Stop();
        s.RetryTimer.Interval = secs * 1000;
        s.RetryAt = DateTime.Now.AddSeconds(secs);
        s.RetryTimer.Tick -= RetryTick;
        s.RetryTimer.Tag = s;
        s.RetryTimer.Tick += RetryTick;
        s.RetryTimer.Start();
        UpdateSlotVisuals(s);
        if (s == Active) UpdateInfo();
    }

    void RetryTick(object sender, EventArgs e)
    {
        var timer = (System.Windows.Forms.Timer)sender;
        timer.Stop();
        if (timer.Tag is not Slot s || s.Core == null || s.Closed) return;
        if (s.Status is SlotStatus.Ok or SlotStatus.Loading) return;
        var url = string.IsNullOrEmpty(s.S.Url) ? state.HomeUrl : s.S.Url;
        if (s.Status == SlotStatus.Crashed) s.Core.Reload();
        else Navigate(s, url);
    }

    string StatusText(Slot s)
    {
        int wait = Math.Max(0, (int)Math.Ceiling((s.RetryAt - DateTime.Now).TotalSeconds));
        return s.Status switch
        {
            SlotStatus.Ok => "Online",
            SlotStatus.Loading => "Carregando…",
            SlotStatus.Offline => $"Sem conexão — tentando de novo em {wait}s",
            SlotStatus.Crashed => "A página caiu — recarregando",
            _ => $"Erro ao carregar — tentando de novo em {wait}s",
        };
    }

    // ================= Limite de FPS =================
    // A grade mostra 4 jogos desenhando a 60+ quadros por segundo ao mesmo tempo: é isso que pesa
    // na CPU/GPU. Este script, injetado em cada página, limita o requestAnimationFrame (o "loop de
    // desenho" dos jogos) a N quadros por segundo. Timers (setInterval/setTimeout) não são tocados,
    // então a lógica do jogo continua rodando normalmente — só desenha menos vezes.
    const string FpsScript = """
        (() => {
          if (window.__pmSetFps) { window.__pmSetFps(__FPS__); return; }
          const nativeRaf = window.requestAnimationFrame.bind(window);
          let fps = __FPS__, last = 0, scheduled = false, nextId = 1, queue = new Map();
          function run(ts) {
            scheduled = false;
            if (!queue.size) return;
            const min = fps > 0 ? 1000 / fps : 0;
            if (min && ts - last < min - 2) { schedule(min - (ts - last)); return; }
            last = ts;
            const cbs = queue; queue = new Map();
            cbs.forEach(cb => { try { cb(ts); } catch (e) { setTimeout(() => { throw e; }); } });
          }
          function schedule(delay) {
            if (scheduled) return;
            scheduled = true;
            if (document.hidden) {
              // Conta escondida: o navegador não desenha nada, mas o loop do jogo continua
              // rodando devagar (2x por segundo) para a lógica não parar.
              setTimeout(() => run(performance.now()), Math.max(delay, 500));
              return;
            }
            // Espera com timer (não pede quadros ao compositor enquanto espera) e só então pede um quadro.
            if (delay > 4) setTimeout(() => nativeRaf(run), delay - 4); else nativeRaf(run);
          }
          // Ficou escondida com um quadro pendente: o quadro nativo não viria mais, então reagenda.
          document.addEventListener('visibilitychange', () => {
            if (document.hidden && queue.size) { scheduled = false; schedule(0); }
          });
          window.requestAnimationFrame = cb => { const id = nextId++; queue.set(id, cb); schedule(0); return id; };
          window.cancelAnimationFrame = id => { queue.delete(id); };

          // Animações CSS decorativas em loop infinito (brilhos, pulsos, selos pulando) fazem o navegador
          // recalcular estilo/layout a cada quadro da tela (~110x/s medido). Aqui elas são "pausadas" e
          // avançadas manualmente no mesmo FPS do limite. Animações finitas (efeitos de um evento) não mudam.
          // Tempo "virtual" de cada animação capturada (guardado aqui para não precisar ler do navegador:
          // ler currentTime/playState logo depois de escrever força um recálculo de estilo a cada animação).
          const captured = new Map();
          let lastTick = performance.now(), lastScan = 0;
          function animTick() {
            const now = performance.now(), dt = now - lastTick;
            lastTick = now;
            if (fps > 0 && document.getAnimations) {
              // 1) Só leituras: novas animações em loop e limpeza das que o jogo mudou/removeu.
              if (now - lastScan > 500) {
                lastScan = now;
                for (const a of document.getAnimations()) {
                  if (a.playState === 'running' && !captured.has(a) &&
                      a.effect && a.effect.getComputedTiming().iterations === Infinity) {
                    captured.set(a, a.currentTime ?? 0);
                  }
                }
                for (const a of captured.keys()) {
                  const st = a.playState;
                  if ((st !== 'paused' && st !== 'running') || !a.effect?.target?.isConnected) captured.delete(a);
                }
              }
              // 2) Só escritas: pausa as novas e avança todas de uma vez (um único recálculo no próximo quadro).
              if (!document.hidden) {
                for (const [a, t] of captured) {
                  const next = t + dt * a.playbackRate;
                  captured.set(a, next);
                  a.pause();
                  a.currentTime = next;
                }
              }
            }
            setTimeout(animTick, fps > 0 ? 1000 / fps : 1000);
          }
          setTimeout(animTick, 1000);

          window.__pmSetFps = v => {
            fps = v;
            if (v === 0) { // sem limite: devolve as animações ao navegador
              for (const a of captured.keys()) if (a.playState === 'paused') a.play();
              captured.clear();
            }
          };
        })();
        """;

    /// <summary>A conta que você está olhando usa o FPS "ativo"; as outras, o FPS reduzido. 0 = sem limite.</summary>
    int TargetFps(Slot s) =>
        s == Active && WindowState != FormWindowState.Minimized && !inTray ? state.ActiveFps : state.OtherFps;

    async Task ApplyFpsAsync(Slot s)
    {
        if (s.Core == null) return;
        int fps = TargetFps(s);
        if (fps == s.AppliedFps) return;
        s.AppliedFps = fps;
        try
        {
            // Script para as próximas páginas/frames (recarregar, trocar de página)...
            var id = await s.Core.AddScriptToExecuteOnDocumentCreatedAsync(FpsScript.Replace("__FPS__", fps.ToString()));
            if (s.AppliedFps != fps) { s.Core.RemoveScriptToExecuteOnDocumentCreated(id); return; } // mudou no meio
            if (s.FpsScriptId != null) s.Core.RemoveScriptToExecuteOnDocumentCreated(s.FpsScriptId);
            s.FpsScriptId = id;
            // ...e ajuste imediato na página que já está aberta.
            await s.Core.ExecuteScriptAsync($"window.__pmSetFps && window.__pmSetFps({fps})");
        }
        catch
        {
            s.AppliedFps = -1; // tenta de novo na próxima mudança
        }
    }

    void ApplyFpsAll()
    {
        foreach (var s in slots) _ = ApplyFpsAsync(s);
    }

    // ================= Timers pontuais para extensões (com a Economia máxima) =================
    // Na Economia máxima o navegador só roda os timers das contas escondidas ~1x por segundo. Para o jogo
    // tudo bem, mas extensões que agem na hora exata (ex.: o sniper do Rotom, que tenta comprar 0,1 s,
    // 0,7 s e 1,5 s depois de um anúncio liberar) chegam atrasadas. Este script desvia só os setTimeout
    // curtos chamados por EXTENSÕES, e só com a conta escondida: quem conta o tempo é o app, que avisa a
    // página por mensagem (mensagens não são freadas). O resto da página continua na economia.
    const string ExtTimerScript = """
        (() => {
          if (window !== window.top || window.__pmExtTimers || !(window.chrome && window.chrome.webview)) return;
          window.__pmExtTimers = true;
          const wv = window.chrome.webview;
          const nativeSet = window.setTimeout, nativeClear = window.clearTimeout;
          const pending = new Map();
          let nextId = 2000000000; // longe dos ids do navegador
          wv.addEventListener('message', e => {
            const d = e.data;
            if (!d || typeof d.pmTimer !== 'number') return;
            const run = pending.get(d.pmTimer);
            if (!run) return;
            pending.delete(d.pmTimer);
            try { run(); } catch (err) { nativeSet(() => { throw err; }); }
          });
          // Quem chamou? Só a pilha curta: [este teste, setTimeout, quem chamou].
          const fromExtension = () => {
            const lim = Error.stackTraceLimit;
            Error.stackTraceLimit = 4;
            const st = new Error().stack || '';
            Error.stackTraceLimit = lim;
            const lines = st.split('\n');
            return lines.length > 3 && lines[3].includes('chrome-extension://');
          };
          window.setTimeout = function (fn, ms, ...args) {
            if (document.hidden && typeof fn === 'function' && ms > 0 && ms <= 10000 && fromExtension()) {
              const id = nextId++;
              pending.set(id, () => fn.apply(window, args));
              wv.postMessage({ pmTimer: id, ms: Math.round(ms) });
              return id;
            }
            return nativeSet.apply(window, arguments);
          };
          window.clearTimeout = function (id) {
            if (pending.delete(id)) return;
            return nativeClear.apply(window, arguments);
          };
        })();
        """;

    /// <summary>Liga os timers pontuais das extensões nesta conta (só faz sentido com a Economia máxima).</summary>
    async Task SetupExtTimersAsync(Slot slot)
    {
        var core = slot.Core;
        core.WebMessageReceived += async (_, e) =>
        {
            int id, ms;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
                var r = doc.RootElement;
                if (r.ValueKind != System.Text.Json.JsonValueKind.Object
                    || !r.TryGetProperty("pmTimer", out var idEl) || !idEl.TryGetInt32(out id)
                    || !r.TryGetProperty("ms", out var msEl) || !msEl.TryGetInt32(out ms)) return;
            }
            catch { return; }
            if (!e.Source.StartsWith("https://pokeidle.io/", StringComparison.OrdinalIgnoreCase)) return;
            await Task.Delay(Math.Clamp(ms, 1, 10000));
            if (slot.Closed || slot.Core != core) return;
            try { core.PostWebMessageAsJson($"{{\"pmTimer\":{id}}}"); } catch { }
        };
        await core.AddScriptToExecuteOnDocumentCreatedAsync(ExtTimerScript);
    }

    // ================= Layout =================

    void LayoutSlots()
    {
        var r = content.ClientRectangle;
        if (r.Width <= 0 || r.Height <= 0) return;
        content.SuspendLayout();

        if (state.GridMode)
        {
            // 1 | 2 lado a lado | 2x2 | 3x2 | 4x2
            int n = slots.Count;
            int cols = n switch { 1 => 1, <= 4 => 2, <= 6 => 3, _ => 4 };
            int rows = (n + cols - 1) / cols;
            for (int i = 0; i < n; i++)
            {
                var s = slots[i];
                int c = i % cols, row = i / cols;
                int x0 = r.Width * c / cols, x1 = r.Width * (c + 1) / cols;
                int y0 = r.Height * row / rows, y1 = r.Height * (row + 1) / rows;
                s.Host.Bounds = new Rectangle(x0, y0, x1 - x0, y1 - y0);
                s.Host.Padding = new Padding(1);
                s.Host.BackColor = s == Active ? Theme.ParseColor(s.S.Color) : Theme.Border;
                s.Header.Visible = true;
                s.Host.Visible = true;
                s.View.Visible = true;
                SetPageVisible(s, true);
            }
        }
        else
        {
            foreach (var s in slots)
            {
                s.Host.Bounds = r;
                s.Host.Padding = Padding.Empty;
                s.Host.BackColor = Theme.Content;
                s.Header.Visible = false;
                // "Todas desenhando" (⚡): as outras ficam empilhadas atrás, ainda desenhando.
                // Padrão: as outras ficam ocultas — não desenham nada (economiza CPU/GPU),
                // mas o jogo continua rodando (timers livres + loop emulado a 2x/seg).
                bool show = s == Active || state.KeepAllActive || initializing;
                s.Host.Visible = show;
                s.View.Visible = show;
                SetPageVisible(s, show);
            }
            Active.Host.BringToFront();
        }

        content.ResumeLayout();
        foreach (var s in slots) ApplyZoom(s);
        ApplyMemoryTargets();
        ApplyFpsAll();
    }

    // O controle WinForms do WebView2 não expõe o controlador; sem avisá-lo diretamente, a página
    // escondida continuava "visible" (medido) e o motor seguia desenhando e recalculando layout.
    static readonly System.Reflection.FieldInfo ControllerField =
        typeof(WebView2).GetField("_coreWebView2Controller",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    void SetPageVisible(Slot s, bool visible)
    {
        if (ControllerField?.GetValue(s.View) is CoreWebView2Controller ctl)
        {
            if (ctl.IsVisible != visible) ctl.IsVisible = visible;
            if (Program.Diagnostic && s.Core != null)
                _ = s.Core.ExecuteScriptAsync($"window.__pmCtlVisible = {(ctl.IsVisible ? "true" : "false")}");
        }
    }

    void ApplyMemoryTargets()
    {
        foreach (var s in slots)
        {
            if (s.Core == null) continue;
            bool onScreen = state.GridMode || s == Active || state.KeepAllActive;
            s.Core.MemoryUsageTargetLevel = onScreen
                ? CoreWebView2MemoryUsageTargetLevel.Normal
                : CoreWebView2MemoryUsageTargetLevel.Low;
        }
    }

    // ================= Ações =================

    void SetActive(int index, bool focus = true)
    {
        if (index < 0 || index >= slots.Count) return;
        state.ActiveSlot = index;
        ClearAlerts(slots[index]);
        dirty = true;
        UpdateAllSlotVisuals();
        LayoutSlots();
        UpdateToolbar();
        if (focus) FocusActive();
    }

    void FocusActive()
    {
        if (!address.Focused) Active.View.Focus();
    }

    void ToggleGrid()
    {
        state.GridMode = !state.GridMode;
        dirty = true;
        LayoutSlots();
        UpdateToolbar();
        FocusActive();
    }

    /// <summary>Na grade: abre a conta sozinha, em modo abas.</summary>
    void OpenInTabs(int index)
    {
        state.GridMode = false;
        SetActive(index);
    }

    void ToggleKeepActive()
    {
        state.KeepAllActive = !state.KeepAllActive;
        dirty = true;
        LayoutSlots();
        UpdateToolbar();
        FocusActive();
    }

    void ToggleMute() => ToggleMute(Active);

    void ToggleMute(Slot s)
    {
        s.S.Muted = !s.S.Muted;
        if (s.Core != null) s.Core.IsMuted = s.S.Muted;
        dirty = true;
        UpdateSlotVisuals(s);
        UpdateToolbar();
    }

    void ReloadAll()
    {
        foreach (var s in slots) s.Core?.Reload();
        FocusActive();
    }

    double CurrentZoom(Slot s) => state.GridMode ? s.S.ZoomGrid : s.S.ZoomTabs;

    void SetZoom(double z)
    {
        z = Math.Round(Math.Clamp(z, 0.25, 3), 2);
        if (state.GridMode) Active.S.ZoomGrid = z; else Active.S.ZoomTabs = z;
        dirty = true;
        ApplyZoom(Active);
        UpdateToolbar();
        FocusActive();
    }

    void ChangeZoom(double delta) => SetZoom(CurrentZoom(Active) + delta);

    void ApplyZoom(Slot s)
    {
        if (s.Core == null) return;
        double z = CurrentZoom(s);
        if (Math.Abs(s.View.ZoomFactor - z) < 0.001) return;
        applyingZoom = true;
        try { s.View.ZoomFactor = z; }
        finally { applyingZoom = false; }
    }

    void Navigate(Slot s, string url)
    {
        if (s.Core == null || string.IsNullOrWhiteSpace(url)) return;
        url = NormalizeUrl(url);
        try { s.Core.Navigate(url); }
        catch (ArgumentException) { MessageBox.Show(this, $"Endereço inválido:\n{url}", "PokeIdle Multi"); }
    }

    static string NormalizeUrl(string url)
    {
        url = url.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        return url;
    }

    void AskHomeUrl()
    {
        var url = InputDialog.Show(this, "URL do jogo",
            "Cole o endereço (URL) do PokeIdle — as contas novas abrem nele:", state.HomeUrl);
        if (string.IsNullOrWhiteSpace(url)) return;
        state.HomeUrl = NormalizeUrl(url);
        SaveNow();
    }

    void RenameSlot(int i)
    {
        var name = InputDialog.Show(this, "Renomear conta", "Nome desta conta:", slots[i].S.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        slots[i].S.Name = name;
        dirty = true;
        UpdateSlotVisuals(slots[i]);
        if (slots[i] == Active) UpdateInfo();
    }

    void RecolorSlot(int i)
    {
        using var dlg = new ColorDialog { Color = Theme.ParseColor(slots[i].S.Color), FullOpen = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var c = dlg.Color;
        slots[i].S.Color = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        dirty = true;
        UpdateSlotVisuals(slots[i]);
        LayoutSlots();
    }

    // ================= Barra de endereço =================

    // Guardado em campo: Control.Visible devolve false enquanto a janela ainda não apareceu.
    bool addressShown;

    void UpdateAddressBar()
    {
        addressShown = !state.HideAddressBar || addressTemporary;
        addressPill.Visible = addressShown;
        infoLabel.Visible = !addressShown;
        if (addressShown && !address.Focused) address.Text = Active.View.Source?.ToString() ?? Active.S.Url;
        UpdateInfo();
    }

    void BeginAddressEdit()
    {
        if (state.HideAddressBar) addressTemporary = true;
        UpdateAddressBar();
        address.Focus();
        address.SelectAll();
    }

    void EndAddressEdit(bool focusPage = true)
    {
        addressTemporary = false;
        UpdateAddressBar();
        if (focusPage) Active.View.Focus();
    }

    void UpdateInfo()
    {
        if (addressShown) return;
        var title = Active.Core?.DocumentTitle;
        infoLabel.Text = string.IsNullOrWhiteSpace(title)
            ? $"{Active.S.Name} — {StatusText(Active)}"
            : $"{Active.S.Name} — {title}   ·   {StatusText(Active)}";
    }

    // ================= Alertas de som =================

    /// <summary>Você está de fato vendo esta conta agora? (aba ativa + janela em foco e não minimizada)</summary>
    bool IsWatching(Slot s) =>
        s == Active && ActiveForm == this && WindowState != FormWindowState.Minimized && !inTray;

    void ClearAlerts(Slot s)
    {
        if (s.Alerts == 0) return;
        s.Alerts = 0;
        UpdateSlotVisuals(s);
        UpdateTitle();
    }

    void NotifyAlert(Slot s)
    {
        if (state.FlashOnAlert && ActiveForm != this && !inTray)
            Native.FlashTaskbar(Handle);

        // Balão na bandeja: no máximo um a cada 8 segundos, para não virar spam.
        if (inTray && state.TrayNotify && (DateTime.Now - lastBalloon).TotalSeconds >= 8)
        {
            lastBalloon = DateTime.Now;
            balloonSlot = s;
            balloonSniper = false;
            string vezes = s.Alerts == 1 ? "1 vez" : $"{s.Alerts} vezes";
            tray.ShowBalloonTip(4000, s.S.Name, $"Tocou um som ({vezes}). Clique para abrir.", ToolTipIcon.Info);
        }
    }

    void UpdateTitle()
    {
        int total = slots.Sum(s => s.Alerts);
        Text = (total > 0 ? $"({total}) PokeIdle Multi" : "PokeIdle Multi") +
               (Program.Diagnostic ? "  [DIAGNÓSTICO]" : "");
        var trayText = total > 0 ? $"PokeIdle Multi — {total} alerta(s)" : "PokeIdle Multi";
        tray.Text = trayText.Length > 63 ? trayText[..63] : trayText;
    }

    // ================= Bandeja / janela =================

    void OnWindowResized()
    {
        if (WindowState == FormWindowState.Minimized)
        {
            if (state.MinimizeToTray && !inTray)
            {
                inTray = true;
                tray.Visible = true;
                Hide();
            }
        }
        else
        {
            lastVisibleState = WindowState;
        }
        // Minimizou/restaurou: o FPS da conta ativa muda (ninguém está vendo quando minimizado).
        ApplyFpsAll();
    }

    void RestoreFromTray()
    {
        if (inTray)
        {
            inTray = false;
            Show();
            tray.Visible = false;
        }
        if (WindowState == FormWindowState.Minimized) WindowState = lastVisibleState;
        Activate();
        LayoutSlots(); // garante que só as contas certas fiquem visíveis depois de reaparecer
    }

    // ================= Configurações / ajuda =================

    void OpenSettings()
    {
        using var f = new SettingsForm(state, ShowShortcuts);
        if (f.ShowDialog(this) != DialogResult.OK || f.Result == null) { FocusActive(); return; }
        var r = f.Result;

        bool needsRestart = r.MaxEconomy != state.MaxEconomy;
        bool fpsChanged = r.ActiveFps != state.ActiveFps || r.OtherFps != state.OtherFps;

        if (!string.IsNullOrWhiteSpace(r.HomeUrl)) state.HomeUrl = NormalizeUrl(r.HomeUrl);
        state.MaxEconomy = r.MaxEconomy;
        state.ActiveFps = r.ActiveFps;
        state.OtherFps = r.OtherFps;
        state.KeepAllActive = r.KeepAllActive;
        state.HideAddressBar = !r.ShowAddressBar;
        state.FlashOnAlert = r.FlashOnAlert;
        state.MinimizeToTray = r.MinimizeToTray;
        state.TrayNotify = r.TrayNotify;
        SaveNow();

        if (fpsChanged) foreach (var s in slots) s.AppliedFps = -1;
        UpdateAddressBar();
        LayoutSlots();
        UpdateToolbar();

        if (needsRestart)
            MessageBox.Show(this, "A economia máxima só muda depois de fechar e abrir o app.",
                "PokeIdle Multi", MessageBoxButtons.OK, MessageBoxIcon.Information);
        FocusActive();
    }

    void ShowShortcuts()
    {
        using var f = new ShortcutsForm();
        f.ShowDialog(this);
    }

    // ================= Atalhos =================

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.G: ToggleGrid(); return true;
            case Keys.Control | Keys.M: ToggleMute(); return true;
            case Keys.Control | Keys.L: BeginAddressEdit(); return true;
            case Keys.Control | Keys.Shift | Keys.R: ReloadAll(); return true;
            case Keys.Control | Keys.Oemcomma: OpenSettings(); return true;
            case Keys.F1: ShowShortcuts(); return true;
            case Keys.Control | Keys.T: ShowAddMenu(); return true;
            case Keys.Control | Keys.W: CloseSlot(Active); return true;
            case Keys.Control | Keys.Tab: SetActive((state.ActiveSlot + 1) % slots.Count); return true;
            case Keys.Control | Keys.Shift | Keys.Tab: SetActive((state.ActiveSlot + slots.Count - 1) % slots.Count); return true;
        }
        for (int i = 0; i < Math.Min(slots.Count, 9); i++)
        {
            if (keyData == (Keys.Control | (Keys.D1 + i)) || keyData == (Keys.Control | (Keys.NumPad1 + i)))
            {
                SetActive(i);
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ================= Visual =================

    void UpdateAllSlotVisuals()
    {
        foreach (var s in slots) UpdateSlotVisuals(s);
    }

    void UpdateSlotVisuals(Slot s)
    {
        if (s.Closed) return;
        var color = Theme.ParseColor(s.S.Color);
        bool active = s == Active;

        s.Tab.Text = s.S.Name;
        s.Tab.Accent = color;
        s.Tab.Active = active;
        s.Tab.Status = s.Status;
        s.Tab.Alerts = s.Alerts;
        s.Tab.Muted = s.S.Muted;

        s.Header.Text = s.S.Name;
        s.Header.Accent = color;
        s.Header.Active = active;
        s.Header.Status = s.Status;
        s.Header.Alerts = s.Alerts;
        s.Header.Muted = s.S.Muted;
        s.Header.Invalidate();

        var title = s.Core?.DocumentTitle;
        var tip = $"{s.S.Name} — {StatusText(s)}" +
                  (string.IsNullOrWhiteSpace(title) ? "" : $"\n{title}") +
                  $"\nCtrl+{s.Index + 1}  •  duplo clique: renomear  •  botão direito: opções";
        tips.SetToolTip(s.Tab, tip);
        tips.SetToolTip(s.Header, tip + "\nDuplo clique: abrir esta conta em tela cheia");
    }

    void UpdateToolbar()
    {
        gridButton.GlyphText = state.GridMode ? Glyph.Single : Glyph.Grid;
        tips.SetToolTip(gridButton, state.GridMode ? "Voltar para as abas (Ctrl+G)" : "Ver todas as contas em grade (Ctrl+G)");
        zoomButton.Text = $"{CurrentZoom(Active) * 100:0}%";
        muteButton.GlyphText = Active.S.Muted ? Glyph.Mute : Glyph.Volume;
        muteButton.Toggled = Active.S.Muted;
        keepActiveButton.Toggled = state.KeepAllActive;
        tips.SetToolTip(keepActiveButton, state.KeepAllActive
            ? "⚡ LIGADO: as contas fora da tela continuam DESENHANDO (gasta bem mais CPU/GPU).\nClique para desligar: elas param de desenhar, mas o jogo continua rodando."
            : "⚡ desligado (recomendado): contas fora da tela não desenham, mas o jogo continua rodando.\nClique para fazê-las continuar desenhando (gasta bem mais CPU/GPU).");
        if (addressShown && !address.Focused) address.Text = Active.View.Source?.ToString() ?? Active.S.Url;
        UpdateInfo();
    }

    ContextMenuStrip BuildSlotMenu(Slot s)
    {
        var m = DarkMenuRenderer.NewMenu();
        var mute = new ToolStripMenuItem("Mudo");
        m.Items.Add("Renomear…", null, (_, _) => RenameSlot(s.Index));
        m.Items.Add("Mudar cor…", null, (_, _) => RecolorSlot(s.Index));
        m.Items.Add(mute);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Recarregar", null, (_, _) => s.Core?.Reload());
        m.Items.Add("Ir para a página inicial", null, (_, _) => Navigate(s, state.HomeUrl));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Fechar conta…", null, (_, _) => CloseSlot(s));
        m.Items.Add("Fechar e apagar o login…", null, (_, _) => CloseSlot(s, forget: true));
        mute.Click += (_, _) => ToggleMute(s);
        m.Opening += (_, _) => mute.Checked = s.S.Muted;
        return m;
    }

    // ================= Janela / persistência =================

    void RestoreWindow()
    {
        var rect = new Rectangle(state.WinX, state.WinY, state.WinW, state.WinH);
        bool onScreen = rect.Width >= 400 && rect.Height >= 300 &&
                        Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect));
        if (onScreen)
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = rect;
        }
        else
        {
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1280, 800);
        }
        if (state.Maximized)
        {
            WindowState = FormWindowState.Maximized;
            lastVisibleState = FormWindowState.Maximized;
        }
    }

    void CaptureWindow()
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        state.WinX = b.X; state.WinY = b.Y; state.WinW = b.Width; state.WinH = b.Height;
        state.Maximized = WindowState == FormWindowState.Maximized ||
                          (WindowState == FormWindowState.Minimized && lastVisibleState == FormWindowState.Maximized);
    }

    void SaveNow()
    {
        try
        {
            if (WindowState != FormWindowState.Minimized && !inTray) CaptureWindow();
            state.Save();
            dirty = false;
        }
        catch { /* tenta de novo no próximo ciclo */ }
    }
}
