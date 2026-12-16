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

/// <summary>Pontos de canal de cada conta: saldo e quanto já farmou em cada canal da lista.</summary>
sealed class PointsForm : DarkDialog
{
    const string AllAccounts = "Todas as contas";

    readonly AppState state;
    readonly List<SlotState> accounts;
    readonly Func<IReadOnlyList<string>, Task> refresh;
    readonly ComboBox account;
    readonly DataGridView grid;
    readonly Label total, status;
    readonly Button update;

    /// <summary>Canal escolhido com duplo clique (para abrir e resgatar): perfil, plataforma, canal.</summary>
    public (string Profile, LivePlatform Platform, string Channel)? ChosenChannel { get; private set; }

    /// <param name="refresh">Lê os saldos de novo das contas passadas.</param>
    public PointsForm(AppState s, List<SlotState> accounts, string selectedProfile, Func<IReadOnlyList<string>, Task> refresh)
    {
        state = s;
        this.accounts = accounts;
        this.refresh = refresh;
        Text = "Pontos dos canais";
        ClientSize = new Size(620, 500);
        int x = 20, w = 580, y = 16;

        Controls.Add(new Label { Text = "Conta:", Location = new Point(x, y + 4), AutoSize = true });
        account = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Location = new Point(x + 56, y),
            Width = 240,
        };
        account.Items.Add(AllAccounts);
        foreach (var a in accounts) account.Items.Add(a.Name);
        int sel = accounts.FindIndex(a => a.Profile == selectedProfile);
        account.SelectedIndex = sel >= 0 ? sel + 1 : 0;
        Controls.Add(account);

        update = DialogButton("Atualizar", DialogResult.None);
        update.Location = new Point(x + w - 96, y - 2);
        Controls.Add(update);
        y += 38;

        grid = new DataGridView
        {
            Location = new Point(x, y),
            Size = new Size(w, 300),
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Theme.Surface,
            GridColor = Theme.Border,
            BorderStyle = BorderStyle.FixedSingle,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 28,
            EnableHeadersVisualStyles = false,
        };
        grid.RowTemplate.Height = 26;
        grid.DefaultCellStyle.BackColor = Theme.Surface;
        grid.DefaultCellStyle.ForeColor = Theme.Text;
        grid.DefaultCellStyle.SelectionBackColor = Theme.Hover;
        grid.DefaultCellStyle.SelectionForeColor = Theme.Text;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Bar;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextDim;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Bar;
        grid.ColumnHeadersDefaultCellStyle.Font = Theme.UiFontBold;
        AddColumn("conta", "Conta", typeof(string), 20);
        AddColumn("plataforma", "Plataforma", typeof(string), 15);
        AddColumn("canal", "Canal", typeof(string), 20);
        AddColumn("pontos", "Pontos", typeof(long), 17, right: true);
        AddColumn("hoje", "Hoje", typeof(long), 14, right: true);
        AddColumn("farmado", "Farmado", typeof(long), 17, right: true);
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || grid.Rows[e.RowIndex].Tag is not ValueTuple<string, LivePlatform, string> t) return;
            ChosenChannel = t;
            DialogResult = DialogResult.OK;
        };
        Controls.Add(grid);
        y += grid.Height + 8;

        total = new Label { Location = new Point(x, y), Size = new Size(w, 20), Font = Theme.UiFontBold };
        Controls.Add(total); y += 22;
        status = Hint("", x, y, w);
        status.Height = 58;
        Controls.Add(status);

        var close = DialogButton("Fechar", DialogResult.Cancel);
        close.Location = new Point(ClientSize.Width - 20 - 96, ClientSize.Height - 46);
        Controls.Add(close);
        CancelButton = close;

        account.SelectedIndexChanged += (_, _) => { Fill(); _ = UpdateAsync(); };
        update.Click += (_, _) => _ = UpdateAsync();
        Shown += (_, _) => _ = UpdateAsync();
        Fill();
    }

    void AddColumn(string name, string header, Type type, int weight, bool right = false)
    {
        var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, ValueType = type, FillWeight = weight };
        if (type == typeof(long)) c.DefaultCellStyle.Format = "N0";
        if (right)
        {
            c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        grid.Columns.Add(c);
    }

    List<SlotState> Selected() =>
        account.SelectedIndex <= 0 ? accounts : new List<SlotState> { accounts[account.SelectedIndex - 1] };

    async Task UpdateAsync()
    {
        if (!update.Enabled) return;
        update.Enabled = false;
        status.Text = "Lendo os saldos na Twitch e na Kick…";
        try { await refresh(Selected().Select(a => a.Profile).ToList()); }
        catch { }
        if (IsDisposed) return;
        update.Enabled = true;
        Fill();
    }

    void Fill()
    {
        var sel = Selected();
        grid.Columns["conta"].Visible = account.SelectedIndex <= 0;
        grid.Rows.Clear();
        long sumBalance = 0, sumFarmed = 0, sumToday = 0;
        DateTime since = DateTime.MaxValue, updated = default;
        foreach (var a in sel)
            foreach (var (p, list) in new[] { (LivePlatform.Twitch, state.TwitchChannels), (LivePlatform.Kick, state.KickChannels) })
                foreach (var ch in list)
                {
                    if (!state.Points.TryGetValue(LiveWatcher.PointsKey(a.Profile, p, ch), out var e) ||
                        e.Balance <= 0 || e.Watched == default) continue;
                    int r = grid.Rows.Add(a.Name, p == LivePlatform.Twitch ? "Twitch" : "Kick", ch, e.Balance, e.Today, e.Farmed);
                    grid.Rows[r].Tag = (a.Profile, p, ch);
                    grid.Rows[r].Cells["hoje"].Style.ForeColor = e.Today > 0 ? Theme.StatusOk : Theme.TextDim;
                    grid.Rows[r].Cells["farmado"].Style.ForeColor = e.Farmed > 0 ? Theme.StatusOk : Theme.TextDim;
                    sumToday += e.Today;
                    sumBalance += e.Balance;
                    sumFarmed += e.Farmed;
                    if (e.Since < since) since = e.Since;
                    if (e.Updated > updated) updated = e.Updated;
                }
        grid.ClearSelection();
        if (grid.Rows.Count == 0)
        {
            total.Text = "Nenhum ponto farmado ainda";
            status.Text = "Aparecem os canais que a conta já assistiu pelo app e onde tem pontos. A conta precisa estar " +
                          "logada na Twitch/Kick (botão Lives → Entrar…) e marcada para assistir.";
            return;
        }
        total.Text = $"Total: {sumBalance:N0} pontos  ·  hoje: +{sumToday:N0}  ·  farmado: +{sumFarmed:N0}";
        status.Text = $"Hoje = o que entrou desde a meia-noite. Farmado = o que entrou desde {since:dd/MM HH:mm}. " +
                      "Resgates não descontam. Os saldos são lidos " +
                      $"só dos canais assistidos hoje; última leitura às {updated:HH:mm}. Duplo clique abre o canal para resgatar.";
    }
}
