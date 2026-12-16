using System.Diagnostics;

namespace PokeIdleMulti;

/// <summary>Base das janelas de diálogo: tema escuro e barra de título escura.</summary>
class DarkDialog : Form
{
    public DarkDialog()
    {
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Bar;
        ForeColor = Theme.Text;
        Font = Theme.UiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.UseDarkTitleBar(Handle);
    }

    protected static Button DialogButton(string text, DialogResult result, bool primary = false)
    {
        var b = new Button
        {
            Text = text,
            DialogResult = result,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Theme.Mix(Theme.Surface, Theme.Accent, 0.35) : Theme.Surface,
            ForeColor = Theme.Text,
            Size = new Size(96, 30),
            Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = primary ? Theme.Accent : Theme.Border;
        b.FlatAppearance.MouseOverBackColor = Theme.Hover;
        return b;
    }

    protected static Label SectionLabel(string text, int x, int y) => new()
    {
        Text = text.ToUpperInvariant(),
        Location = new Point(x, y),
        AutoSize = true,
        ForeColor = Theme.Accent,
        Font = new Font("Segoe UI Semibold", 8f),
    };

    protected static Label Hint(string text, int x, int y, int width) => new()
    {
        Text = text,
        Location = new Point(x, y),
        Size = new Size(width, 30),
        ForeColor = Theme.TextDim,
        Font = Theme.SmallFont,
    };
}

/// <summary>Resultado da janela de configurações.</summary>
sealed class SettingsResult
{
    public string HomeUrl;
    public int ActiveFps, OtherFps;
    public bool MaxEconomy, KeepAllActive, ShowAddressBar, FlashOnAlert, MinimizeToTray, TrayNotify;
}

/// <summary>Todas as configurações numa janela só.</summary>
sealed class SettingsForm : DarkDialog
{
    static readonly int[] ActiveFpsOptions = { 0, 60, 30, 20 };
    static readonly int[] OtherFpsOptions = { 30, 15, 10, 5, 2 };

    readonly TextBox url;
    readonly ComboBox activeFps, otherFps;
    readonly CheckBox maxEco, keepAll, showAddress, flash, toTray, trayNotify;

    public SettingsResult Result { get; private set; }

    public SettingsForm(AppState s, Action showShortcuts)
    {
        Text = "Configurações";
        ClientSize = new Size(500, 530);
        int x = 20, w = 460, y = 16;

        Controls.Add(SectionLabel("Jogo", x, y)); y += 22;
        Controls.Add(new Label { Text = "Página inicial (URL) — onde as contas novas abrem:", Location = new Point(x, y), AutoSize = true }); y += 22;
        url = new TextBox { Text = s.HomeUrl, Location = new Point(x, y), Width = w, BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(url); y += 26;
        Controls.Add(Hint("Para abrir ou fechar contas, use o botão + ao lado das abas e o botão direito na aba.", x, y, w)); y += 30;

        Controls.Add(SectionLabel("Desempenho", x, y)); y += 22;
        Controls.Add(new Label { Text = "FPS da conta que você está vendo:", Location = new Point(x, y + 4), AutoSize = true });
        activeFps = Combo(ActiveFpsOptions.Select(FpsText).ToArray(), Math.Max(0, Array.IndexOf(ActiveFpsOptions, s.ActiveFps)), x + 300, y, 160);
        Controls.Add(activeFps); y += 32;
        Controls.Add(new Label { Text = "FPS das outras contas (grade / minimizado):", Location = new Point(x, y + 4), AutoSize = true });
        otherFps = Combo(OtherFpsOptions.Select(FpsText).ToArray(), Math.Max(0, Array.IndexOf(OtherFpsOptions, s.OtherFps)), x + 300, y, 160);
        Controls.Add(otherFps); y += 34;
        keepAll = Check("Contas fora da tela continuam desenhando (⚡) — gasta bem mais CPU", s.KeepAllActive, x, y); y += 26;
        maxEco = Check("Economia máxima — frear timers das contas escondidas (exige reabrir)", s.MaxEconomy, x, y); y += 24;
        Controls.Add(Hint("Só use se o jogo continuar progredindo normalmente com ela ligada.", x + 18, y, w - 18)); y += 30;

        Controls.Add(SectionLabel("Notificações", x, y)); y += 22;
        flash = Check("Piscar o ícone na barra de tarefas quando uma conta tocar som", s.FlashOnAlert, x, y); y += 26;
        toTray = Check("Minimizar para a bandeja (perto do relógio)", s.MinimizeToTray, x, y); y += 26;
        trayNotify = Check("Avisar na bandeja qual conta tocou som (quando minimizado)", s.TrayNotify, x, y); y += 34;

        Controls.Add(SectionLabel("Interface", x, y)); y += 22;
        showAddress = Check("Mostrar a barra de endereço (se desligada, Ctrl+L mostra temporariamente)", !s.HideAddressBar, x, y); y += 40;

        var folder = DialogButton("Pasta de dados", DialogResult.None);
        folder.Size = new Size(120, 30);
        folder.Location = new Point(x, ClientSize.Height - 46);
        folder.Click += (_, _) =>
        {
            Directory.CreateDirectory(AppState.DataDir);
            Process.Start("explorer.exe", AppState.DataDir);
        };
        var help = DialogButton("Atalhos (F1)", DialogResult.None);
        help.Size = new Size(110, 30);
        help.Location = new Point(x + 126, ClientSize.Height - 46);
        help.Click += (_, _) => showShortcuts();

        var ok = DialogButton("Salvar", DialogResult.OK, primary: true);
        ok.Location = new Point(ClientSize.Width - 20 - 96 * 2 - 8, ClientSize.Height - 46);
        var cancel = DialogButton("Cancelar", DialogResult.Cancel);
        cancel.Location = new Point(ClientSize.Width - 20 - 96, ClientSize.Height - 46);
        Controls.AddRange(new Control[] { folder, help, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;

        ok.Click += (_, _) => Result = new SettingsResult
        {
            HomeUrl = url.Text.Trim(),
            ActiveFps = ActiveFpsOptions[activeFps.SelectedIndex],
            OtherFps = OtherFpsOptions[otherFps.SelectedIndex],
            MaxEconomy = maxEco.Checked,
            KeepAllActive = keepAll.Checked,
            ShowAddressBar = showAddress.Checked,
            FlashOnAlert = flash.Checked,
            MinimizeToTray = toTray.Checked,
            TrayNotify = trayNotify.Checked,
        };
    }

    static string FpsText(int v) => v == 0 ? "Sem limite" : $"{v} FPS";

    static ComboBox Combo(string[] items, int selected, int x, int y, int width)
    {
        var c = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Location = new Point(x, y),
            Width = width,
        };
        c.Items.AddRange(items);
        c.SelectedIndex = Math.Clamp(selected, 0, items.Length - 1);
        return c;
    }

    CheckBox Check(string text, bool value, int x, int y)
    {
        var c = new CheckBox
        {
            Text = text,
            Checked = value,
            Location = new Point(x, y),
            AutoSize = true,
            ForeColor = Theme.Text,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
        };
        c.FlatAppearance.BorderColor = Theme.TextDim;
        c.FlatAppearance.CheckedBackColor = Theme.Mix(Theme.Surface, Theme.Accent, 0.5);
        Controls.Add(c);
        return c;
    }
}

/// <summary>Lista de atalhos (F1).</summary>
sealed class ShortcutsForm : DarkDialog
{
    static readonly (string Keys, string What)[] Items =
    {
        ("Ctrl+1 … Ctrl+8", "Ir para a conta"),
        ("Ctrl+Tab / Ctrl+Shift+Tab", "Próxima / anterior"),
        ("Ctrl+T  ou  botão +", "Abrir conta nova / reabrir fechada"),
        ("Ctrl+W  ou  botão do meio", "Fechar a conta (login fica guardado)"),
        ("Ctrl+G", "Alternar abas / grade"),
        ("Ctrl+M", "Mudo na conta atual"),
        ("Ctrl+L", "Barra de endereço"),
        ("F5", "Recarregar a conta atual"),
        ("Ctrl+Shift+R", "Recarregar todas as contas"),
        ("Ctrl + roda do mouse", "Zoom da conta"),
        ("Ctrl+,", "Configurações"),
        ("F1", "Esta ajuda"),
        ("Duplo clique na aba", "Renomear a conta"),
        ("Botão direito na aba", "Renomear, cor, mudo, recarregar, fechar"),
        ("Grade: clique no cabeçalho", "Selecionar a conta"),
        ("Grade: duplo clique / ⤢", "Abrir a conta em tela cheia"),
    };

    public ShortcutsForm()
    {
        Text = "Atalhos";
        int rowH = 26, y = 16;
        ClientSize = new Size(470, 16 + Items.Length * rowH + 64);
        foreach (var (keys, what) in Items)
        {
            var k = new Label
            {
                Text = keys,
                Location = new Point(20, y),
                Size = new Size(210, rowH - 4),
                ForeColor = Theme.Accent,
                Font = new Font("Segoe UI Semibold", 9f),
            };
            var d = new Label { Text = what, Location = new Point(236, y), Size = new Size(220, rowH - 4), ForeColor = Theme.Text };
            Controls.Add(k);
            Controls.Add(d);
            y += rowH;
        }
        var ok = DialogButton("OK", DialogResult.OK, primary: true);
        ok.Location = new Point(ClientSize.Width - 20 - 96, ClientSize.Height - 46);
        Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;
    }
}

/// <summary>Canais da Twitch/Kick para assistir e quais contas assistem.</summary>
sealed class LivesForm : DarkDialog
{
    readonly TextBox twitch, kick;
    readonly CheckedListBox accounts;
    readonly List<SlotState> slots;

    public List<string> TwitchChannels { get; private set; }
    public List<string> KickChannels { get; private set; }
    /// <summary>Perfis das contas marcadas para assistir.</summary>
    public HashSet<string> WatchingProfiles { get; private set; }
    public int PerPlatform { get; private set; }
    readonly ComboBox perPlatform;

    public LivesForm(AppState s, List<SlotState> openSlots)
    {
        slots = openSlots;
        Text = "Lives — pontos do canal";
        ClientSize = new Size(560, 580);
        int x = 20, w = 520, half = 252, y = 16;

        Controls.Add(SectionLabel("Canais", x, y)); y += 22;
        var help = Hint("Um canal por linha (nome ou link), na ordem de preferência. Em cada conta marcada o app " +
                        "assiste os primeiros que estiverem ao vivo em cada plataforma — a Twitch só conta 2 canais " +
                        "ao mesmo tempo.", x, y, w);
        help.Height = 44;
        Controls.Add(help); y += 46;
        Controls.Add(new Label { Text = "Twitch", Location = new Point(x, y), AutoSize = true });
        Controls.Add(new Label { Text = "Kick", Location = new Point(x + half + 16, y), AutoSize = true }); y += 20;
        twitch = ListBox(string.Join(Environment.NewLine, s.TwitchChannels), x, y, half);
        kick = ListBox(string.Join(Environment.NewLine, s.KickChannels), x + half + 16, y, half);
        Controls.Add(twitch);
        Controls.Add(kick); y += twitch.Height + 6;
        Controls.Add(Hint("Use os canais oficiais do PokeIdle com \"pontos ativos\" (no jogo: Bônus Twitch / Bônus na Kick).", x, y, w)); y += 28;
        Controls.Add(new Label { Text = "Lives por plataforma em cada conta:", Location = new Point(x, y + 4), AutoSize = true });
        perPlatform = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Location = new Point(x + 300, y),
            Width = 220,
        };
        perPlatform.Items.AddRange(new object[] { "1 (mais leve)", "2 (mais pontos)" });
        perPlatform.SelectedIndex = Math.Clamp(s.LivesPerPlatform, 1, 2) - 1;
        Controls.Add(perPlatform); y += 36;

        Controls.Add(SectionLabel("Contas que assistem", x, y)); y += 22;
        accounts = new CheckedListBox
        {
            Location = new Point(x, y),
            Size = new Size(w, 118),
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            CheckOnClick = true,
            IntegralHeight = false,
        };
        foreach (var slot in slots) accounts.Items.Add(slot.Name, slot.WatchLives);
        Controls.Add(accounts); y += accounts.Height + 4;
        var help2 = Hint("Cada conta usa o próprio login: entre na Twitch e na Kick pelo botão Lives com a conta selecionada " +
                         "e vincule no jogo. Cada live roda escondida, sem som, sem chat e na menor qualidade.", x, y, w);
        help2.Height = 34;
        Controls.Add(help2);

        var ok = DialogButton("Salvar", DialogResult.OK, primary: true);
        ok.Location = new Point(ClientSize.Width - 20 - 96 * 2 - 8, ClientSize.Height - 46);
        var cancel = DialogButton("Cancelar", DialogResult.Cancel);
        cancel.Location = new Point(ClientSize.Width - 20 - 96, ClientSize.Height - 46);
        Controls.AddRange(new Control[] { ok, cancel });
        CancelButton = cancel; // Enter fica para as caixas de texto (uma linha por canal)

        ok.Click += (_, _) =>
        {
            TwitchChannels = AppState.CleanChannels(twitch.Lines);
            KickChannels = AppState.CleanChannels(kick.Lines);
            PerPlatform = perPlatform.SelectedIndex + 1;
            WatchingProfiles = new HashSet<string>();
            for (int i = 0; i < slots.Count; i++)
                if (accounts.GetItemChecked(i)) WatchingProfiles.Add(slots[i].Profile);
        };
    }

    static TextBox ListBox(string text, int x, int y, int width) => new()
    {
        Text = text,
        Multiline = true,
        AcceptsReturn = true,
        ScrollBars = ScrollBars.Vertical,
        Location = new Point(x, y),
        Size = new Size(width, 150),
        BackColor = Theme.Surface,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
    };
}

/// <summary>Pontos de canal de cada conta: cartões com os totais e uma lista desenhada à mão (sem grade antiga).</summary>
sealed class PointsForm : DarkDialog
{
    readonly AppState state;
    readonly List<SlotState> accounts;
    readonly Func<IReadOnlyList<string>, Task> refresh;
    readonly FlowLayoutPanel chips;
    readonly List<IconButton> chipButtons = new();
    readonly IconButton update;
    readonly MetricCard balanceCard, todayCard, farmedCard;
    readonly PointsList list;
    readonly Label footer;
    int selected; // 0 = todas as contas; i = accounts[i - 1]
    bool busy;

    /// <summary>Canal escolhido com duplo clique (para abrir e resgatar): perfil, plataforma, canal.</summary>
    public (string Profile, LivePlatform Platform, string Channel)? ChosenChannel { get; private set; }

    /// <param name="refresh">Lê os saldos de novo das contas passadas.</param>
    public PointsForm(AppState s, List<SlotState> accounts, string selectedProfile, Func<IReadOnlyList<string>, Task> refresh)
    {
        state = s;
        this.accounts = accounts;
        this.refresh = refresh;
        Text = "Pontos dos canais";
        ClientSize = new Size(640, 580);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        int x = 20, w = 600;

        // Contas como "chips" (em vez de lista suspensa) + atualizar.
        chips = new FlowLayoutPanel
        {
            Location = new Point(x, 16), Size = new Size(w - 40, 64),
            WrapContents = true, BackColor = Theme.Bar, Padding = Padding.Empty,
        };
        AddChip("Todas as contas");
        foreach (var a in accounts) AddChip(a.Name);
        Controls.Add(chips);
        update = new IconButton(Glyph.Refresh) { Location = new Point(x + w - 28, 16), BackColor = Theme.Bar };
        update.Click += (_, _) => _ = UpdateAsync();
        Controls.Add(update);
        int sel = accounts.FindIndex(a => a.Profile == selectedProfile);
        selected = sel >= 0 ? sel + 1 : 0;
        // Altura real dos chips (1 ou 2 linhas).
        chips.Height = chips.GetPreferredSize(new Size(chips.Width, 0)).Height;
        int y = chips.Bottom + 14;

        int cw = (w - 24) / 3;
        balanceCard = new MetricCard("Saldo total", Theme.Text) { Bounds = new Rectangle(x, y, cw, 74) };
        todayCard = new MetricCard("Hoje", Theme.StatusOk) { Bounds = new Rectangle(x + cw + 12, y, cw, 74) };
        farmedCard = new MetricCard("Farmado", Theme.Accent) { Bounds = new Rectangle(x + 2 * (cw + 12), y, w - 2 * (cw + 12), 74) };
        Controls.AddRange(new Control[] { balanceCard, todayCard, farmedCard });
        y += 74 + 14;

        list = new PointsList { Bounds = new Rectangle(x, y, w, ClientSize.Height - y - 58) };
        list.RowActivated += r => { ChosenChannel = r; DialogResult = DialogResult.OK; };
        Controls.Add(list);

        footer = new Label
        {
            Location = new Point(x, list.Bottom + 10), Size = new Size(w, 36),
            ForeColor = Theme.TextDim, Font = Theme.SmallFont,
        };
        Controls.Add(footer);

        Shown += (_, _) => _ = UpdateAsync();
        Fill();
    }

    void AddChip(string text)
    {
        int index = chipButtons.Count;
        var b = new IconButton("", text) { BackColor = Theme.Bar, Margin = new Padding(0, 0, 6, 6) };
        b.Width = TextRenderer.MeasureText(text, Theme.UiFont).Width + 26;
        b.ToggledColor = Theme.Accent;
        b.Click += (_, _) =>
        {
            if (selected == index) return;
            selected = index;
            Fill();
            _ = UpdateAsync();
        };
        chipButtons.Add(b);
        chips.Controls.Add(b);
    }

    List<SlotState> Selected() => selected <= 0 ? accounts : new List<SlotState> { accounts[selected - 1] };

    async Task UpdateAsync()
    {
        if (busy) return;
        busy = true;
        update.Enabled = false;
        footer.Text = "Lendo os saldos na Twitch e na Kick…";
        try { await refresh(Selected().Select(a => a.Profile).ToList()); }
        catch { }
        busy = false;
        if (IsDisposed) return;
        update.Enabled = true;
        Fill();
    }

    void Fill()
    {
        for (int i = 0; i < chipButtons.Count; i++) chipButtons[i].Toggled = i == selected;
        bool all = selected <= 0;
        var rows = new List<PointsList.Row>();
        long sumBalance = 0, sumFarmed = 0, sumToday = 0;
        DateTime updated = default;
        foreach (var a in Selected())
            foreach (var (p, chans) in new[] { (LivePlatform.Twitch, state.TwitchChannels), (LivePlatform.Kick, state.KickChannels) })
                foreach (var ch in chans)
                {
                    if (!state.Points.TryGetValue(LiveWatcher.PointsKey(a.Profile, p, ch), out var e) ||
                        e.Balance <= 0 || e.Watched == default) continue;
                    rows.Add(new PointsList.Row
                    {
                        Profile = a.Profile, Account = all ? a.Name : null, Platform = p, Channel = ch,
                        Balance = e.Balance, Today = e.Today, Farmed = e.Farmed,
                    });
                    sumBalance += e.Balance;
                    sumFarmed += e.Farmed;
                    sumToday += e.Today;
                    if (e.Updated > updated) updated = e.Updated;
                }
        list.SetRows(rows.OrderByDescending(r => r.Today).ThenByDescending(r => r.Balance).ToList());
        balanceCard.Value = sumBalance.ToString("N0");
        todayCard.Value = "+" + sumToday.ToString("N0");
        farmedCard.Value = "+" + sumFarmed.ToString("N0");
        if (!busy)
            footer.Text = rows.Count == 0
                ? "A conta precisa estar logada na Twitch/Kick e marcada para assistir (botão Lives)."
                : $"Hoje zera à meia-noite; farmado soma desde a 1ª leitura. Resgates não descontam. " +
                  $"Última leitura às {updated:HH:mm}. Duplo clique num canal abre ele para resgatar.";
    }
}

/// <summary>Cartão de número: rótulo pequeno em cima e o valor grande embaixo.</summary>
sealed class MetricCard : Control
{
    static readonly Font ValueFont = new("Segoe UI Semibold", 17f);
    readonly string label;
    readonly Color valueColor;
    string value = "0";

    public MetricCard(string label, Color valueColor)
    {
        this.label = label;
        this.valueColor = valueColor;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    public string Value { get => value; set { if (this.value != value) { this.value = value; Invalidate(); } } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bar);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10))
        {
            using (var b = new SolidBrush(Theme.Group)) g.FillPath(b, path);
            using (var pen = new Pen(Theme.GroupBorder)) g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, label, Theme.SmallFont, new Rectangle(14, 12, Width - 28, 16), Theme.TextDim,
            TextFormatFlags.Left | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, value, ValueFont, new Rectangle(13, 30, Width - 26, 34), valueColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

/// <summary>
/// Lista de canais desenhada à mão: selo da plataforma, canal (e conta), saldo e ganhos. Rolagem pela roda do
/// mouse com uma barrinha fina (sem a barra de rolagem clara do Windows). Só redesenha quando algo muda.
/// </summary>
sealed class PointsList : Control
{
    public sealed class Row
    {
        public string Profile, Account, Channel;
        public LivePlatform Platform;
        public long Balance, Today, Farmed;
    }

    const int RowH = 58;
    static readonly Font NameFont = new("Segoe UI Semibold", 10f);
    static readonly Font BalanceFont = new("Segoe UI Semibold", 11f);
    static readonly Font BadgeLetter = new("Segoe UI", 10f, FontStyle.Bold);
    static readonly Color TwitchColor = Color.FromArgb(145, 70, 255);
    static readonly Color KickColor = Color.FromArgb(83, 252, 24);

    List<Row> rows = new();
    int scroll, hover = -1;

    public event Action<(string, LivePlatform, string)> RowActivated;

    public PointsList()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.StandardDoubleClick, true);
        Cursor = Cursors.Hand;
    }

    public void SetRows(List<Row> r)
    {
        rows = r;
        scroll = Math.Clamp(scroll, 0, MaxScroll);
        hover = -1;
        Invalidate();
    }

    int MaxScroll => Math.Max(0, rows.Count * RowH - Height);

    int RowAt(Point p)
    {
        int i = (p.Y + scroll) / RowH;
        return p.Y >= 0 && i >= 0 && i < rows.Count ? i : -1;
    }

    protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = RowAt(e.Location);
        if (h != hover) { hover = h; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int s = Math.Clamp(scroll - Math.Sign(e.Delta) * RowH, 0, MaxScroll);
        if (s != scroll) { scroll = s; hover = RowAt(e.Location); Invalidate(); }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        int i = RowAt(e.Location);
        if (i >= 0) RowActivated?.Invoke((rows[i].Profile, rows[i].Platform, rows[i].Channel));
        base.OnMouseDoubleClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bar);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var frame = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10))
        {
            using (var b = new SolidBrush(Theme.Group)) g.FillPath(b, frame);
            using (var pen = new Pen(Theme.GroupBorder)) g.DrawPath(pen, frame);
        }
        if (rows.Count == 0)
        {
            TextRenderer.DrawText(g, "Nenhum ponto farmado ainda", Theme.UiFontBold,
                new Rectangle(0, Height / 2 - 22, Width, 20), Theme.Text, TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, "Os canais aparecem aqui quando a conta assiste e junta pontos.", Theme.SmallFont,
                new Rectangle(0, Height / 2, Width, 18), Theme.TextDim, TextFormatFlags.HorizontalCenter);
            return;
        }

        g.SetClip(new Rectangle(1, 1, Width - 2, Height - 2));
        int first = scroll / RowH, right = Width - 18;
        for (int i = first; i < rows.Count; i++)
        {
            int top = i * RowH - scroll;
            if (top > Height) break;
            var r = rows[i];
            if (i == hover)
                using (var path = Theme.RoundRect(new RectangleF(5, top + 3, Width - 10, RowH - 6), 8))
                using (var b = new SolidBrush(Theme.Hover))
                    g.FillPath(b, path);
            else if (i > first)
                using (var pen = new Pen(Theme.Border))
                    g.DrawLine(pen, 16, top, Width - 16, top);

            // Selo da plataforma.
            bool tw = r.Platform == LivePlatform.Twitch;
            var badge = new RectangleF(16, top + (RowH - 32) / 2f, 32, 32);
            using (var path = Theme.RoundRect(badge, 8))
            using (var b = new SolidBrush(tw ? TwitchColor : KickColor))
                g.FillPath(b, path);
            TextRenderer.DrawText(g, tw ? "T" : "K", BadgeLetter, Rectangle.Round(badge), tw ? Color.White : Color.FromArgb(10, 30, 5),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // Canal e, embaixo, plataforma (e conta, em "Todas as contas").
            int tx = 60, mid = top + RowH / 2;
            TextRenderer.DrawText(g, r.Channel, NameFont, new Rectangle(tx, mid - 20, right - tx - 170, 20), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            var sub = (tw ? "Twitch" : "Kick") + (r.Account != null ? "  ·  " + r.Account : "");
            TextRenderer.DrawText(g, sub, Theme.SmallFont, new Rectangle(tx, mid + 2, right - tx - 170, 16), Theme.TextDim,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            // Saldo e ganhos à direita.
            TextRenderer.DrawText(g, r.Balance.ToString("N0") + " pts", BalanceFont, new Rectangle(right - 170, mid - 21, 170, 20), Theme.Text,
                TextFormatFlags.Right | TextFormatFlags.Bottom | TextFormatFlags.NoPadding);
            var gain = $"hoje +{r.Today:N0}  ·  total +{r.Farmed:N0}";
            TextRenderer.DrawText(g, gain, Theme.SmallFont, new Rectangle(right - 220, mid + 2, 220, 16),
                r.Today > 0 ? Theme.StatusOk : Theme.TextDim,
                TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        }
        g.ResetClip();

        // Barrinha de rolagem fina.
        if (MaxScroll > 0)
        {
            float h = Math.Max(24, Height * (float)Height / (rows.Count * RowH));
            float y = (Height - h) * scroll / MaxScroll;
            using var path = Theme.RoundRect(new RectangleF(Width - 7, y + 3, 3, h - 6), 1.5f);
            using var b = new SolidBrush(Theme.Pressed);
            g.FillPath(b, path);
        }
    }
}
