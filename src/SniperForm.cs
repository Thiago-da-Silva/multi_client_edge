using System.Globalization;

namespace PokeIdleMulti;

/// <summary>
/// Janela do sniper: liga/desliga, escolhe as contas que compram e o tipo de pedido, e tem duas páginas com os
/// cartões do dia em cima: "Itens" (fotos, tetos em coins e gemas, quantidade ou ∞, contas por item) e
/// "Histórico" (um anúncio por linha, com o que cada conta conseguiu). Fechar a janela não desliga o sniper.
/// </summary>
sealed class SniperForm : Form
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    static readonly int[] ScanOptions = { 2000, 3000, 5000, 10000 };
    static readonly string[] TagOptions = { "ambos", "com", "sem" };
    static readonly Bitmap NoImage = new(1, 1);

    readonly Sniper sniper;
    readonly Func<List<SlotState>> openAccounts, closedAccounts;
    readonly Action save;
    readonly IconButton power, divide, notify, itemsTab, historyTab;
    readonly DropPill scanPill, tagPill;
    readonly Label observerLabel;
    readonly FlowLayoutPanel chips, itemsTools, historyTools;
    readonly Panel tabsBar;
    readonly MetricCard buysCard, lostCard, goneCard, rateCard, goldCard, gemsCard;
    readonly Panel itemsPage, historyPage;
    readonly DataGridView grid;
    readonly SniperFeed feed;
    readonly List<IconButton> filterButtons = new();
    readonly ToolTip tips = DarkTips.Create();
    bool filling;

    public SniperForm(Sniper sniper, Func<List<SlotState>> openAccounts, Func<List<SlotState>> closedAccounts, Action save)
    {
        this.sniper = sniper;
        this.openAccounts = openAccounts;
        this.closedAccounts = closedAccounts;
        this.save = save;
        Text = "Sniper do mercado";
        BackColor = Theme.Bar;
        ForeColor = Theme.Text;
        Font = Theme.UiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1080, 800);
        MinimumSize = new Size(920, 640);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && !grid.IsCurrentCellInEditMode) Close(); };
        var c = sniper.Config;

        // ---------- Topo: ligar, varredura, divisão, pedido e contas ----------
        var top = new Panel { Dock = DockStyle.Top, Height = 112, BackColor = Theme.Bar };
        power = new IconButton(Glyph.Bolt, "Desligado") { BackColor = Theme.Bar, Location = new Point(18, 14), ToggledColor = Theme.StatusOk };
        power.Click += (_, _) => TogglePower();
        scanPill = new DropPill("Olhar o mercado a cada", ScanOptions.Select(ms => $"{ms / 1000} s").ToArray())
        {
            Location = new Point(150, 14),
            SelectedIndex = Math.Max(0, Array.IndexOf(ScanOptions, c.VarreduraMs)),
        };
        scanPill.SelectedChanged += () => { c.VarreduraMs = ScanOptions[scanPill.SelectedIndex]; Changed(); };
        divide = new IconButton("", "Dividir anúncios") { BackColor = Theme.Bar, ToggledColor = Theme.Accent };
        divide.Width = TextRenderer.MeasureText(divide.Text, Theme.UiFont).Width + 26;
        divide.Location = new Point(scanPill.Right + 10, 14);
        divide.Click += (_, _) => { c.Dividir = !c.Dividir; divide.Toggled = c.Dividir; Changed(); };
        tips.SetToolTip(divide, "Desligado: todas as contas do item tentam o mesmo anúncio (mais chance, mas podem comprar a mais).\n" +
                                "Ligado: cada anúncio vai para uma conta só, em rodízio (pula quem está sem saldo).");
        tagPill = new DropPill("Pedido", new[] { "Com e sem tag (teste)", "Com tag (igual ao jogo)", "Sem tag" })
        {
            Location = new Point(divide.Right + 10, 14),
            SelectedIndex = Math.Max(0, Array.IndexOf(TagOptions, c.Tag)),
        };
        tagPill.SelectedChanged += () => { c.Tag = TagOptions[tagPill.SelectedIndex]; Changed(); };
        notify = new IconButton("\uEA8F", "Avisar no Windows") { BackColor = Theme.Bar, ToggledColor = Theme.Accent };
        notify.Location = new Point(tagPill.Right + 10, 14);
        notify.Toggled = c.Notificar;
        notify.Click += (_, _) => { c.Notificar = !c.Notificar; notify.Toggled = c.Notificar; save(); };
        tips.SetToolTip(notify, "Aviso do Windows quando aparece um anúncio dentro do teto de algum item (uma vez por anúncio).\n" +
                                "Funciona com o sniper ligado. Clique no aviso para abrir o histórico.");
        tips.SetToolTip(tagPill, "Com tag = sorteioUi, o mesmo pedido do botão do jogo (entra no sorteio da liberação).\n" +
                                 "Com e sem: manda os dois juntos; o histórico mostra o que cada um respondeu.");
        var buyersLabel = new Label { Text = "Contas que compram", AutoSize = true, ForeColor = Theme.TextDim, Location = new Point(18, 62) };
        chips = new FlowLayoutPanel
        {
            Location = new Point(150, 56), Size = new Size(900, 30), WrapContents = false, BackColor = Theme.Bar,
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
        };
        observerLabel = new Label { AutoSize = true, ForeColor = Theme.TextDim, Font = Theme.SmallFont, Location = new Point(152, 90) };
        top.Controls.AddRange(new Control[] { power, scanPill, divide, tagPill, notify, buyersLabel, chips, observerLabel });

        // ---------- Cartões do dia (valem para as duas páginas) ----------
        var cards = new TableLayoutPanel
        {
            Dock = DockStyle.Top, Height = 88, ColumnCount = 6, RowCount = 1, BackColor = Theme.Bar, Padding = new Padding(14, 4, 14, 4),
        };
        for (int k = 0; k < 6; k++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6));
        MetricCard Card(string label, Color color) => new(label, color) { Dock = DockStyle.Fill, Margin = new Padding(4) };
        buysCard = Card("Compras hoje", Theme.StatusOk);
        lostCard = Card("Perdeu o sorteio hoje", Theme.StatusWarn);
        goneCard = Card("Já tinha saído hoje", Color.FromArgb(251, 146, 60));
        rateCard = Card("Acerto por anúncio", Theme.Text);
        goldCard = Card("Coins gastos hoje", Theme.Accent);
        gemsCard = Card("Gemas gastas hoje", Color.FromArgb(96, 165, 250));
        cards.Controls.AddRange(new Control[] { buysCard, lostCard, goneCard, rateCard, goldCard, gemsCard });
        tips.SetToolTip(lostCard, "Anúncios em que alguma conta entrou no sorteio e perdeu. Entre parênteses: as tentativas somando as contas.");
        tips.SetToolTip(goneCard, "Anúncios que já tinham saído quando o pedido chegou. Entre parênteses: as tentativas somando as contas.");
        tips.SetToolTip(rateCard, "Anúncios comprados ÷ (comprados + sorteios perdidos) hoje. Os que já tinham saído não contam.");

        // ---------- Abas: Itens | Histórico (com as ferramentas de cada uma à direita) ----------
        tabsBar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.Bar };
        itemsTab = new IconButton("", "Itens") { BackColor = Theme.Bar, ToggledColor = Theme.Accent, Location = new Point(18, 8) };
        historyTab = new IconButton("", "Histórico") { BackColor = Theme.Bar, ToggledColor = Theme.Accent };
        historyTab.Width = TextRenderer.MeasureText("Histórico", Theme.UiFont).Width + 30;
        itemsTab.Click += (_, _) => ShowPage(items: true);
        historyTab.Click += (_, _) => ShowPage(items: false);

        itemsTools = Tools();
        var add = new IconButton(Glyph.Add, "Adicionar itens") { BackColor = Theme.Bar, Margin = new Padding(6, 0, 0, 0) };
        var remove = new IconButton(Glyph.Delete, "Remover") { BackColor = Theme.Bar, Margin = new Padding(6, 0, 0, 0) };
        var reset = new IconButton(Glyph.Refresh, "Zerar comprados") { BackColor = Theme.Bar, Margin = new Padding(6, 0, 0, 0) };
        add.Click += (_, _) => AddItems();
        remove.Click += (_, _) => RemoveItems();
        reset.Click += (_, _) => ResetBought();
        itemsTools.Controls.AddRange(new Control[] { add, remove, reset });

        historyTools = Tools();
        foreach (var (label, filter) in new (string, Func<SniperFeed.Row, bool>)[]
                 {
                     ("Tudo", null),
                     ("Compras", r => r.Status == "COMPROU"),
                     ("Perdeu o sorteio", r => r.Status == "PERDEU"),
                     ("Já tinha saído", r => r.Status == "JA_SAIU"),
                     ("Em andamento", r => !r.Final),
                 })
        {
            var b = new IconButton("", label) { BackColor = Theme.Bar, ToggledColor = Theme.Accent, Margin = new Padding(4, 0, 0, 0) };
            b.Width = TextRenderer.MeasureText(label, Theme.UiFont).Width + 24;
            var f = filter;
            b.Click += (_, _) =>
            {
                foreach (var o in filterButtons) o.Toggled = o == b;
                feed.Filter = f;
            };
            filterButtons.Add(b);
            historyTools.Controls.Add(b);
        }
        filterButtons[0].Toggled = true;
        var clear = new IconButton(Glyph.Delete, "Limpar") { BackColor = Theme.Bar, Margin = new Padding(14, 0, 0, 0) };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Apagar todo o histórico do sniper? Os números de hoje também zeram.", "Sniper",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            sniper.ClearLog();
            feed.SetEvents(sniper.Log);
            UpdateCards();
        };
        historyTools.Controls.Add(clear);
        tabsBar.Controls.AddRange(new Control[] { itemsTab, historyTab, itemsTools, historyTools });
        tabsBar.Resize += (_, _) => LayoutTabs();
        tabsBar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 18, tabsBar.Height - 1, tabsBar.Width - 18, tabsBar.Height - 1);
        };

        // ---------- Páginas ----------
        itemsPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bar, Padding = new Padding(18, 12, 18, 0) };
        grid = BuildGrid();
        itemsPage.Controls.Add(new RoundFrame(grid) { Dock = DockStyle.Fill });
        historyPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bar, Padding = new Padding(18, 12, 18, 0) };
        feed = new SniperFeed(sniper.Icon) { Dock = DockStyle.Fill };
        historyPage.Controls.Add(feed);

        var footer = new Label
        {
            Dock = DockStyle.Bottom, Height = 36, ForeColor = Theme.TextDim, Font = Theme.SmallFont, Padding = new Padding(18, 9, 18, 0),
            Text = "Teto por unidade; 0 = não compra naquela moeda. Quantidade ∞ = compra sempre. Compra na liberação do anúncio " +
                   "(relógio do servidor). Uma conta olha o mercado e avisa as outras.",
        };

        Controls.Add(itemsPage);
        Controls.Add(historyPage);
        Controls.Add(footer);
        Controls.Add(tabsBar);
        Controls.Add(cards);
        Controls.Add(top);

        sniper.EventAdded += OnEvent;
        sniper.Changed += OnSniperChanged;
        FormClosed += (_, _) => { sniper.EventAdded -= OnEvent; sniper.Changed -= OnSniperChanged; };

        Fill();
        feed.SetEvents(sniper.Log);
        UpdateCards();
        UpdateAccountTips();
        UpdateObserver();
        ShowPage(items: true);
    }

    static FlowLayoutPanel Tools() => new()
    {
        WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.Bar,
        Padding = Padding.Empty, Margin = Padding.Empty,
    };

    void LayoutTabs()
    {
        historyTab.Location = new Point(itemsTab.Right + 4, 8);
        foreach (var t in new[] { itemsTools, historyTools })
            t.Location = new Point(tabsBar.Width - 18 - t.PreferredSize.Width, 8);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.UseDarkTitleBar(Handle);
    }

    /// <summary>Abre na página do histórico (clique no aviso do Windows).</summary>
    public void ShowHistory()
    {
        foreach (var o in filterButtons) o.Toggled = o == filterButtons[0];
        feed.Filter = null;
        ShowPage(items: false);
    }

    void ShowPage(bool items)
    {
        itemsTab.Toggled = items;
        historyTab.Toggled = !items;
        itemsPage.Visible = items;
        historyPage.Visible = !items;
        itemsTools.Visible = items;
        historyTools.Visible = !items;
        LayoutTabs();
    }

    // ---------- Tabela de itens ----------

    DataGridView BuildGrid()
    {
        var g = new DataGridView
        {
            BackgroundColor = Theme.Group, BorderStyle = BorderStyle.None, GridColor = Theme.Border,
            RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = 34,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
        };
        g.RowTemplate.Height = 44;
        g.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Group, ForeColor = Theme.Text, SelectionBackColor = Theme.Hover, SelectionForeColor = Theme.Text,
            Font = Theme.UiFont, Padding = new Padding(6, 0, 6, 0),
        };
        g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Group, ForeColor = Theme.TextDim, SelectionBackColor = Theme.Group, SelectionForeColor = Theme.TextDim,
            Font = Theme.SmallFont, Padding = new Padding(6, 0, 6, 0),
        };
        var right = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleRight };
        var editable = new DataGridViewCellStyle
        {
            Alignment = DataGridViewContentAlignment.MiddleRight, BackColor = Theme.Surface, SelectionBackColor = Theme.Pressed,
        };
        g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "ativo", HeaderText = "", FillWeight = 5 });
        g.Columns.Add(new DataGridViewImageColumn
        {
            Name = "foto", HeaderText = "", FillWeight = 5, ImageLayout = DataGridViewImageCellLayout.Normal,
            DefaultCellStyle = new DataGridViewCellStyle { NullValue = NoImage, Alignment = DataGridViewContentAlignment.MiddleCenter },
        });
        g.Columns.Add(new DataGridViewTextBoxColumn { Name = "item", HeaderText = "ITEM", ReadOnly = true, FillWeight = 24 });
        g.Columns.Add(new DataGridViewTextBoxColumn { Name = "menor", HeaderText = "MENOR PREÇO AGORA", ReadOnly = true, FillWeight = 19, DefaultCellStyle = right });
        g.Columns.Add(new DataGridViewTextBoxColumn { Name = "tetoGold", HeaderText = "TETO COINS", FillWeight = 12, DefaultCellStyle = editable });
        g.Columns.Add(new DataGridViewTextBoxColumn { Name = "tetoGemas", HeaderText = "TETO GEMAS", FillWeight = 11, DefaultCellStyle = editable });
        g.Columns.Add(new DataGridViewTextBoxColumn { Name = "qtd", HeaderText = "QUANTIDADE", FillWeight = 10, DefaultCellStyle = editable });
        g.Columns.Add(new DataGridViewTextBoxColumn { Name = "comprados", HeaderText = "COMPRADOS", ReadOnly = true, FillWeight = 10, DefaultCellStyle = right });
        g.Columns.Add(new DataGridViewTextBoxColumn { Name = "contas", HeaderText = "CONTAS", ReadOnly = true, FillWeight = 14 });
        foreach (DataGridViewColumn col in g.Columns) col.SortMode = DataGridViewColumnSortMode.NotSortable;
        g.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            var name = g.Columns[e.ColumnIndex].Name;
            if (name is "tetoGold" or "tetoGemas" or "qtd") g.BeginEdit(true);
            if (name == "contas" && g.Rows[e.RowIndex].Tag is SniperRule r) ShowAccountsMenu(r, e.RowIndex);
        };
        g.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (g.CurrentCell is DataGridViewCheckBoxCell) g.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        g.EditingControlShowing += (_, e) =>
        {
            if (e.Control is TextBox t) { t.BackColor = Theme.Pressed; t.ForeColor = Theme.Text; t.BorderStyle = BorderStyle.None; }
        };
        g.CellValueChanged += (_, e) => OnCellChanged(e.RowIndex, e.ColumnIndex);
        g.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete && !g.IsCurrentCellInEditMode) { RemoveSelected(); e.Handled = true; } };
        g.DataError += (_, e) => e.ThrowException = false;
        // Caixa de marcar no tema escuro (a do Windows fica branca).
        g.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || g.Columns[e.ColumnIndex].Name != "ativo") return;
            e.PaintBackground(e.ClipBounds, true);
            bool on = e.Value is true;
            var box = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - 16) / 2, e.CellBounds.Y + (e.CellBounds.Height - 16) / 2, 16, 16);
            DrawCheck(e.Graphics, box, on);
            e.Handled = true;
        };
        return g;
    }

    public static void DrawCheck(Graphics gr, Rectangle box, bool on)
    {
        gr.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = Theme.RoundRect(box, 4))
        {
            using (var b = new SolidBrush(on ? Theme.Accent : Theme.Surface)) gr.FillPath(b, path);
            using (var pen = new Pen(on ? Theme.Accent : Theme.Pressed)) gr.DrawPath(pen, path);
        }
        if (on)
            TextRenderer.DrawText(gr, "", Theme.IconFontSmall, box, Theme.Bar,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    static string Fmt(long v) => v.ToString("N0", Br);

    static long ParseNum(object v)
    {
        var digits = new string((v?.ToString() ?? "").Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? 0 : long.TryParse(digits.Length > 15 ? digits[..15] : digits, out long n) ? n : 0;
    }

    string PriceText(int itemId) =>
        sniper.Precos.TryGetValue(itemId, out var p)
            ? $"{(p.Gold > 0 ? Fmt(p.Gold) + " c" : "—")}   ·   {(p.Orb > 0 ? Fmt(p.Orb) + " g" : "—")}"
            : "—";

    void Fill()
    {
        filling = true;
        var c = sniper.Config;
        power.Toggled = c.Ativo;
        power.Text = c.Ativo ? "Ligado" : "Desligado";
        divide.Toggled = c.Dividir;

        // Chips das contas abertas (a seleção fica guardada por perfil).
        chips.SuspendLayout();
        chips.Controls.Clear();
        var accounts = openAccounts();
        foreach (var a in accounts)
        {
            var acc = a;
            var b = new IconButton("", a.Name) { BackColor = Theme.Bar, Margin = new Padding(0, 0, 6, 0), ToggledColor = Theme.Accent };
            b.Width = TextRenderer.MeasureText(a.Name, Theme.UiFont).Width + 26;
            b.Toggled = c.Contas.Contains(a.Profile);
            b.Click += (_, _) =>
            {
                if (!c.Contas.Remove(acc.Profile)) c.Contas.Add(acc.Profile);
                b.Toggled = c.Contas.Contains(acc.Profile);
                Changed();
            };
            chips.Controls.Add(b);
        }
        if (accounts.Count == 0) chips.Controls.Add(new Label { Text = "Nenhuma conta aberta", AutoSize = true, ForeColor = Theme.TextDim });
        chips.ResumeLayout();

        grid.Rows.Clear();
        foreach (var r in c.Regras)
        {
            int i = grid.Rows.Add(r.Ativa, sniper.Icon(r.ItemId), r.Nome.Length > 0 ? r.Nome : $"Item #{r.ItemId}", PriceText(r.ItemId),
                Fmt(r.TetoGold), Fmt(r.TetoGemas), r.Quantidade > 0 ? Fmt(r.Quantidade) : "∞", BoughtText(r), AccountsText(r));
            grid.Rows[i].Tag = r;
            StyleRow(grid.Rows[i], r);
        }
        itemsTab.Text = $"Itens ({c.Regras.Count})";
        itemsTab.Width = TextRenderer.MeasureText(itemsTab.Text, Theme.UiFont).Width + 30;
        LayoutTabs();
        filling = false;
    }

    static string BoughtText(SniperRule r) => r.Quantidade > 0 ? $"{r.Comprados:N0} / {r.Quantidade:N0}" : r.Comprados.ToString("N0");

    string AccountsText(SniperRule r)
    {
        if (r.Contas.Count == 0) return "Todas  ▾";
        var names = openAccounts().Concat(closedAccounts()).Where(a => r.Contas.Contains(a.Profile)).Select(a => a.Name).Distinct().ToList();
        return (names.Count == 0 ? "Nenhuma aberta" : string.Join(", ", names)) + "  ▾";
    }

    static void StyleRow(DataGridViewRow row, SniperRule r)
    {
        bool done = r.Quantidade > 0 && r.Comprados >= r.Quantidade;
        bool noCeiling = r.TetoGold <= 0 && r.TetoGemas <= 0;
        var fg = !r.Ativa || done || noCeiling ? Theme.TextDim : Theme.Text;
        row.DefaultCellStyle.ForeColor = fg;
        row.Cells["item"].Style.Font = Theme.UiFontBold;
        row.Cells["comprados"].Style.ForeColor = done ? Theme.StatusOk : fg;
        row.Cells["contas"].Style.ForeColor = Theme.TextDim;
        row.Cells["item"].ToolTipText = noCeiling ? "Sem teto: defina o preço máximo em coins e/ou em gemas"
            : done ? "Quantidade completa: aumente a quantidade ou zere os comprados" : "";
    }

    void OnCellChanged(int row, int col)
    {
        if (filling || row < 0 || grid.Rows[row].Tag is not SniperRule r) return;
        var cell = grid.Rows[row].Cells[col];
        switch (grid.Columns[col].Name)
        {
            case "ativo": r.Ativa = cell.Value is true; break;
            case "tetoGold": r.TetoGold = ParseNum(cell.Value); break;
            case "tetoGemas": r.TetoGemas = ParseNum(cell.Value); break;
            case "qtd": r.Quantidade = ParseNum(cell.Value); break;
            default: return;
        }
        filling = true;
        var cells = grid.Rows[row].Cells;
        cells["tetoGold"].Value = Fmt(r.TetoGold);
        cells["tetoGemas"].Value = Fmt(r.TetoGemas);
        cells["qtd"].Value = r.Quantidade > 0 ? Fmt(r.Quantidade) : "∞";
        cells["comprados"].Value = BoughtText(r);
        StyleRow(grid.Rows[row], r);
        filling = false;
        Changed();
    }

    /// <summary>Escolhe as contas que compram este item (nenhuma marcada = todas as que compram).</summary>
    void ShowAccountsMenu(SniperRule r, int row)
    {
        var m = DarkMenuRenderer.NewMenu();
        var all = new ToolStripMenuItem("Todas as contas que compram") { Checked = r.Contas.Count == 0 };
        all.Click += (_, _) => { r.Contas.Clear(); AfterAccounts(r, row); };
        m.Items.Add(all);
        m.Items.Add(new ToolStripSeparator());
        foreach (var a in openAccounts())
        {
            var acc = a;
            bool buys = sniper.Config.Contas.Contains(a.Profile);
            var item = new ToolStripMenuItem(a.Name + (buys ? "" : "  (não está comprando)")) { Checked = r.Contas.Contains(a.Profile) };
            item.Click += (_, _) =>
            {
                if (!r.Contas.Remove(acc.Profile)) r.Contas.Add(acc.Profile);
                AfterAccounts(r, row);
            };
            m.Items.Add(item);
        }
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        var rect = grid.GetCellDisplayRectangle(grid.Columns["contas"].Index, row, true);
        m.Show(grid, new Point(rect.Left, rect.Bottom));
    }

    void AfterAccounts(SniperRule r, int row)
    {
        if (row < grid.Rows.Count && grid.Rows[row].Tag == r)
        {
            filling = true;
            grid.Rows[row].Cells["contas"].Value = AccountsText(r);
            filling = false;
        }
        Changed();
    }

    void AddItems()
    {
        var c = sniper.Config;
        if (c.Catalogo.Count == 0)
        {
            MessageBox.Show(this, "O app ainda não conhece os itens do mercado. Espere o jogo carregar em uma conta e tente de novo.",
                "Sniper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var have = c.Regras.Select(r => r.ItemId).ToHashSet();
        var options = c.Catalogo.Where(kv => !have.Contains(kv.Key))
            .Select(kv => new ItemPickerForm.Option(kv.Key, kv.Value, PriceText(kv.Key)))
            .OrderBy(x => x.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (options.Count == 0)
        {
            MessageBox.Show(this, "Todos os itens do mercado já estão na lista.", "Sniper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dlg = new ItemPickerForm(options, sniper.Icon, "Adicionar itens ao sniper", "Adicionar",
            preChecked: false);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Chosen.Count == 0) return;
        foreach (var id in dlg.Chosen)
            c.Regras.Add(new SniperRule { ItemId = id, Nome = c.Catalogo.GetValueOrDefault(id, $"Item #{id}") });
        Changed();
        Fill();
        ShowPage(items: true);
        int first = grid.Rows.Count - dlg.Chosen.Count;
        if (first >= 0 && first < grid.Rows.Count)
        {
            grid.ClearSelection();
            grid.CurrentCell = grid.Rows[first].Cells["tetoGold"];
            grid.FirstDisplayedScrollingRowIndex = Math.Max(0, first);
        }
    }

    /// <summary>Lista com todos os itens do sniper marcados: o que for desmarcado sai da lista.</summary>
    void RemoveItems()
    {
        var c = sniper.Config;
        if (c.Regras.Count == 0) return;
        var options = c.Regras
            .Select(r => new ItemPickerForm.Option(r.ItemId, r.Nome.Length > 0 ? r.Nome : $"Item #{r.ItemId}",
                $"teto {(r.TetoGold > 0 ? Fmt(r.TetoGold) + " c" : "—")} · {(r.TetoGemas > 0 ? Fmt(r.TetoGemas) + " g" : "—")}"))
            .ToList();
        using var dlg = new ItemPickerForm(options, sniper.Icon, "Remover itens do sniper", "Remover desmarcados",
            preChecked: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var keep = dlg.Chosen.ToHashSet();
        if (c.Regras.RemoveAll(r => !keep.Contains(r.ItemId)) == 0) return;
        Changed();
        Fill();
    }

    void RemoveSelected()
    {
        var rules = grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<SniperRule>().ToList();
        if (rules.Count == 0) return;
        if (MessageBox.Show(this, rules.Count == 1 ? $"Remover \"{rules[0].Nome}\"?" : $"Remover {rules.Count} itens?",
                "Sniper", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        sniper.Config.Regras.RemoveAll(rules.Contains);
        Changed();
        Fill();
    }

    void ResetBought()
    {
        var rules = grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<SniperRule>().ToList();
        if (rules.Count == 0) rules = sniper.Config.Regras.ToList();
        if (rules.Count == 0) return;
        if (MessageBox.Show(this, $"Zerar o contador de comprados de {(rules.Count == 1 ? $"\"{rules[0].Nome}\"" : $"{rules.Count} itens")}?\n\n" +
                                  "Com quantidade definida, ele volta a comprar até completar de novo.",
                "Sniper", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        foreach (var r in rules) r.Comprados = 0;
        Changed();
        Fill();
    }

    void TogglePower()
    {
        var c = sniper.Config;
        if (!c.Ativo)
        {
            if (!c.Contas.Any(p => openAccounts().Any(a => a.Profile == p)))
            {
                MessageBox.Show(this, "Escolha em \"Contas que compram\" pelo menos uma conta aberta.", "Sniper",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!c.Regras.Any(r => r.Ativa && (r.TetoGold > 0 || r.TetoGemas > 0)))
            {
                MessageBox.Show(this, "Adicione um item e defina o teto em coins ou em gemas.", "Sniper",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }
        c.Ativo = !c.Ativo;
        power.Toggled = c.Ativo;
        power.Text = c.Ativo ? "Ligado" : "Desligado";
        Changed();
    }

    /// <summary>Guarda e manda as regras novas para as contas.</summary>
    void Changed()
    {
        save();
        sniper.PushAll();
    }

    // ---------- Atualizações vindas do sniper ----------

    bool feedWaitingIcons = true;

    void OnSniperChanged()
    {
        if (IsDisposed) return;
        bool newIcon = false;
        filling = true;
        foreach (DataGridViewRow row in grid.Rows)
            if (row.Tag is SniperRule r)
            {
                var cells = row.Cells;
                var p = PriceText(r.ItemId);
                if (!Equals(cells["menor"].Value, p)) cells["menor"].Value = p;
                var b = BoughtText(r);
                if (!Equals(cells["comprados"].Value, b)) { cells["comprados"].Value = b; StyleRow(row, r); }
                var img = sniper.Icon(r.ItemId);
                if (img != null && !ReferenceEquals(cells["foto"].Value, img)) { cells["foto"].Value = img; newIcon = true; }
            }
        filling = false;
        if (newIcon || feedWaitingIcons) { feedWaitingIcons = false; feed.Invalidate(); } // fotos que acabaram de baixar
        UpdateAccountTips();
        UpdateObserver();
    }

    void UpdateObserver()
    {
        var obs = sniper.Observer;
        var name = obs == null ? null : openAccounts().FirstOrDefault(a => a.Profile == obs)?.Name;
        observerLabel.Text = !sniper.Config.Ativo ? "Ligue o sniper: uma das contas que compram passa a olhar o mercado e avisa as outras."
            : name == null ? "Procurando uma conta conectada para olhar o mercado…"
            : $"{name} olha o mercado e avisa as outras contas (se ela cair, outra assume).";
    }

    void UpdateAccountTips()
    {
        var accounts = openAccounts();
        for (int i = 0; i < chips.Controls.Count && i < accounts.Count; i++)
            if (chips.Controls[i] is IconButton b)
                tips.SetToolTip(b, sniper.Info.TryGetValue(accounts[i].Profile, out var inf)
                    ? $"{(inf.Ws ? "Conectada" : "Sem conexão com o jogo")} · {(inf.Gold >= 0 ? Fmt(inf.Gold) : "?")} coins · {(inf.Orbs >= 0 ? Fmt(inf.Orbs) : "?")} gemas"
                    : "Ligue o sniper para ver o saldo desta conta");
    }

    void OnEvent(SniperEvent e)
    {
        if (IsDisposed) return;
        feed.Add(e);
        if (e.Final) UpdateCards();
    }

    /// <summary>
    /// Números do dia contados por ANÚNCIO (o mesmo anúncio tentado por 4 contas conta 1); entre parênteses, as
    /// tentativas somando as contas, quando forem mais que os anúncios.
    /// </summary>
    void UpdateCards()
    {
        var today = sniper.Log.Where(e => e.Ts.Date == DateTime.Today && e.Final).ToList();
        var buys = today.Where(e => e.Status == "COMPROU").ToList();
        (int offers, int tries) Count(string st)
        {
            var l = today.Where(e => e.Status == st).ToList();
            return (l.Select(e => e.OfferId).Distinct().Count(), l.Count);
        }
        string Pair((int offers, int tries) x) => x.tries > x.offers ? $"{x.offers:N0} ({x.tries:N0})" : x.offers.ToString("N0");
        buysCard.Value = buys.Count == 0 ? "0" : $"{buys.Count:N0} ({buys.Sum(b => b.Qtd):N0} un.)";
        lostCard.Value = Pair(Count("PERDEU"));
        goneCard.Value = Pair(Count("JA_SAIU"));
        // Acerto: só anúncios em que alguma conta entrou na disputa (comprou ou perdeu o sorteio). Os que já
        // tinham saído não contam. Anúncio em que uma conta perdeu e outra comprou conta como acerto.
        var wonSet = buys.Select(e => e.OfferId).ToHashSet();
        int won = wonSet.Count;
        int disputed = won + today.Where(e => e.Status == "PERDEU" && !wonSet.Contains(e.OfferId)).Select(e => e.OfferId).Distinct().Count();
        rateCard.Value = disputed == 0 ? "—" : $"{100.0 * won / disputed:0}%  ({won}/{disputed})";
        goldCard.Value = Fmt(buys.Where(b => !b.Gemas).Sum(b => b.Preco * b.Qtd));
        gemsCard.Value = Fmt(buys.Where(b => b.Gemas).Sum(b => b.Preco * b.Qtd));
    }
}

/// <summary>Moldura arredondada em volta de um controle (a tabela fica com cantos e borda do tema).</summary>
sealed class RoundFrame : Panel
{
    public RoundFrame(Control inner)
    {
        BackColor = Theme.Bar;
        Padding = new Padding(2, 6, 2, 6);
        inner.Dock = DockStyle.Fill;
        Controls.Add(inner);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bar);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10);
        using (var b = new SolidBrush(Theme.Group)) g.FillPath(b, path);
        using (var pen = new Pen(Theme.GroupBorder)) g.DrawPath(pen, path);
    }
}

/// <summary>Seletor no tema escuro no lugar da lista suspensa do Windows: "Rótulo  Valor ▾", que abre um menu escuro.</summary>
sealed class DropPill : Control
{
    readonly string label;
    readonly string[] options;
    int selected;
    bool hover;

    public event Action SelectedChanged;

    public DropPill(string label, string[] options)
    {
        this.label = label;
        this.options = options;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.Hand;
        BackColor = Theme.Bar;
        Height = 32;
        int widest = options.Max(o => TextRenderer.MeasureText(o, Theme.UiFontBold).Width);
        Width = TextRenderer.MeasureText(label, Theme.UiFont).Width + widest + 50;
    }

    public int SelectedIndex
    {
        get => selected;
        set { value = Math.Clamp(value, 0, options.Length - 1); if (selected != value) { selected = value; Invalidate(); } }
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        var m = DarkMenuRenderer.NewMenu();
        for (int i = 0; i < options.Length; i++)
        {
            int k = i;
            var item = new ToolStripMenuItem(options[i]) { Checked = i == selected };
            item.Click += (_, _) =>
            {
                if (selected == k) return;
                selected = k;
                Invalidate();
                SelectedChanged?.Invoke();
            };
            m.Items.Add(item);
        }
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(this, new Point(0, Height + 2));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8))
        {
            using (var b = new SolidBrush(hover ? Theme.Hover : Theme.Group)) g.FillPath(b, path);
            using (var pen = new Pen(Theme.GroupBorder)) g.DrawPath(pen, path);
        }
        int lw = TextRenderer.MeasureText(label, Theme.UiFont).Width;
        TextRenderer.DrawText(g, label, Theme.UiFont, new Rectangle(10, 0, lw, Height), Theme.TextDim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, options[selected], Theme.UiFontBold, new Rectangle(16 + lw, 0, Width - lw - 40, Height), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "", Theme.IconFontSmall, new Rectangle(Width - 26, 0, 16, Height), Theme.TextDim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>Escolher itens do catálogo do mercado: busca, foto, menor preço e marcar vários.</summary>
sealed class ItemPickerForm : DarkDialog
{
    public sealed record Option(int Id, string Nome, string Preco);

    readonly List<Option> all;
    readonly Func<int, Image> icon;
    readonly ListBox list;
    readonly TextBox search;
    readonly Label countLabel;
    readonly HashSet<int> chosen = new();
    readonly bool removing;
    readonly Button ok;

    /// <summary>Itens marcados ao fechar (para remover: os que ficam).</summary>
    public List<int> Chosen => all.Where(o => chosen.Contains(o.Id)).Select(o => o.Id).ToList();

    /// <param name="preChecked">true = começa com tudo marcado e o que for desmarcado sai (remover itens).</param>
    public ItemPickerForm(List<Option> options, Func<int, Image> icon, string title, string okText, bool preChecked)
    {
        all = options;
        this.icon = icon;
        removing = preChecked;
        if (preChecked) foreach (var o in options) chosen.Add(o.Id);
        Text = title;
        ClientSize = new Size(560, 600);
        int x = 18, w = 524;
        var searchBox = new Panel { Location = new Point(x, 16), Size = new Size(w, 34), BackColor = Theme.Surface };
        searchBox.Paint += (_, e) =>
            TextRenderer.DrawText(e.Graphics, Glyph.Search, Theme.IconFontSmall, new Rectangle(10, 0, 18, 34), Theme.TextDim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        search = new TextBox
        {
            Location = new Point(34, 9), Width = w - 46, BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
            PlaceholderText = "Buscar item (ex.: stone, token, house)",
        };
        search.TextChanged += (_, _) => Filter();
        searchBox.Controls.Add(search);
        Controls.Add(searchBox);

        list = new ListBox
        {
            Location = new Point(x, 60), Size = new Size(w, 460), BackColor = Theme.Group, ForeColor = Theme.Text,
            BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 44, IntegralHeight = false,
            SelectionMode = SelectionMode.None,
        };
        list.DrawItem += DrawItem;
        list.MouseDown += (_, e) =>
        {
            int i = list.IndexFromPoint(e.Location);
            if (i < 0 || list.Items[i] is not Option o) return;
            if (!chosen.Remove(o.Id)) chosen.Add(o.Id);
            list.Invalidate(list.GetItemRectangle(i));
            UpdateCount();
        };
        Controls.Add(list);

        countLabel = new Label { Location = new Point(x, 542), AutoSize = true, ForeColor = Theme.TextDim, Font = Theme.SmallFont };
        Controls.Add(countLabel);
        ok = DialogButton(okText, DialogResult.OK, primary: true);
        var cancel = DialogButton("Cancelar", DialogResult.Cancel);
        ok.Width = Math.Max(ok.Width, TextRenderer.MeasureText(okText, ok.Font).Width + 28);
        ok.Location = new Point(x + w - 96 - 8 - ok.Width, 534);
        cancel.Location = new Point(x + w - 96, 534);
        Controls.AddRange(new Control[] { ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
        // As fotos podem chegar depois de a janela abrir.
        var refresh = new System.Windows.Forms.Timer { Interval = 700 };
        refresh.Tick += (_, _) => list.Invalidate();
        refresh.Start();
        FormClosed += (_, _) => refresh.Dispose();
        Filter();
        UpdateCount();
    }

    void UpdateCount()
    {
        if (removing)
        {
            int gone = all.Count - chosen.Count;
            countLabel.Text = gone == 0 ? "Desmarque os itens que devem sair do sniper."
                : gone == 1 ? "1 item será removido" : $"{gone} itens serão removidos";
            countLabel.ForeColor = gone == 0 ? Theme.TextDim : Theme.StatusWarn;
            ok.Enabled = gone > 0;
        }
        else
        {
            countLabel.Text = chosen.Count == 0 ? "Clique nos itens para marcar. Depois defina o teto de cada um."
                : $"{chosen.Count} item(ns) marcado(s)";
            ok.Enabled = chosen.Count > 0;
        }
    }

    void Filter()
    {
        var q = search.Text.Trim();
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var o in all)
            if (q.Length == 0 || o.Nome.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                list.Items.Add(o);
        list.EndUpdate();
    }

    void DrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || list.Items[e.Index] is not Option o) return;
        var g = e.Graphics;
        var r = e.Bounds;
        bool on = chosen.Contains(o.Id);
        using (var b = new SolidBrush(on ? Theme.Mix(Theme.Group, Theme.Accent, 0.10) : Theme.Group)) g.FillRectangle(b, r);
        SniperForm.DrawCheck(g, new Rectangle(r.X + 12, r.Y + (r.Height - 18) / 2, 18, 18), on);
        var img = icon(o.Id);
        if (img != null) g.DrawImage(img, r.X + 42, r.Y + (r.Height - 32) / 2, 32, 32);
        TextRenderer.DrawText(g, o.Nome, Theme.UiFontBold, new Rectangle(r.X + 84, r.Y, r.Width - 300, r.Height), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, o.Preco, Theme.SmallFont, new Rectangle(r.Right - 216, r.Y, 200, r.Height), Theme.TextDim,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, r.X + 12, r.Bottom - 1, r.Right - 12, r.Bottom - 1);
    }
}

/// <summary>
/// Histórico do sniper com um ANÚNCIO por linha (as tentativas das várias contas no mesmo anúncio viram uma linha
/// só): foto, item, o resultado geral, o que cada conta conseguiu e o preço. Mais novo em cima.
/// </summary>
sealed class SniperFeed : Control
{
    public sealed class Row
    {
        public long OfferId;
        public int ItemId;
        public string Nome = "", Moeda = "gold", Vendedor = "", Detalhe = "", Status = "";
        public long Preco, Qtd;
        public DateTime Last;
        public bool Final;
        /// <summary>Jogadores no sorteio (o maior número que alguma conta viu) e quem levou.</summary>
        public int Disputa;
        public string Levou = "";
        /// <summary>Conta -> último status e detalhe dela neste anúncio (na ordem em que tentaram).</summary>
        public readonly Dictionary<string, (string Status, string Detalhe)> Contas = new();
    }

    const int RowH = 60;
    static readonly Font NameFont = new("Segoe UI Semibold", 10f);
    static readonly Font PillFont = new("Segoe UI Semibold", 7.5f);
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    // Do melhor para o pior: o resultado geral do anúncio é o melhor que alguma conta conseguiu.
    static readonly string[] Rank =
        { "COMPROU", "NO_SORTEIO", "DISPARADO", "AGENDADO", "PERDEU", "JA_SAIU", "RETIRADO", "SEM_SALDO", "RECUSADO", "SEM_RESPOSTA", "CANCELADO" };

    readonly Func<int, Image> icon;
    readonly List<SniperEvent> events = new();
    List<Row> rows = new(), shown = new();
    Func<Row, bool> filter;
    int scroll;

    public SniperFeed(Func<int, Image> icon)
    {
        this.icon = icon;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    }

    public Func<Row, bool> Filter { set { filter = value; scroll = 0; Apply(); } }

    public void SetEvents(IEnumerable<SniperEvent> log)
    {
        events.Clear();
        events.AddRange(log);
        Rebuild();
    }

    public void Add(SniperEvent e)
    {
        events.Add(e);
        if (events.Count > 3000) events.RemoveAt(0);
        int before = shown.Count;
        Rebuild();
        if (scroll > 0 && shown.Count > before) scroll += RowH * (shown.Count - before); // quem lê mais abaixo não perde o lugar
    }

    void Rebuild()
    {
        var byOffer = new Dictionary<long, Row>();
        var list = new List<Row>();
        foreach (var e in events)
        {
            if (e.OfferId == 0 || !byOffer.TryGetValue(e.OfferId, out var r))
            {
                r = new Row { OfferId = e.OfferId, ItemId = e.ItemId, Nome = e.Nome, Moeda = e.Moeda, Preco = e.Preco, Vendedor = e.Vendedor };
                if (e.OfferId != 0) byOffer[e.OfferId] = r;
                list.Add(r);
            }
            r.Last = e.Ts;
            r.Qtd = Math.Max(r.Qtd, e.Qtd);
            r.Contas[e.Conta] = (e.Status, e.Detalhe);
            int disputa = e.Disputa;
            // Histórico antigo: o número vinha só no texto ("430 na disputa").
            if (disputa == 0 && e.Detalhe is { Length: > 0 } det && DisputaTexto.Match(det) is { Success: true } m)
                disputa = int.Parse(m.Groups[1].Value);
            r.Disputa = Math.Max(r.Disputa, disputa);
            if (e.Levou.Length > 0) r.Levou = e.Levou;
        }
        foreach (var r in list)
        {
            var statuses = r.Contas.Values.Select(v => v.Status).ToList();
            r.Final = statuses.All(s => s is not ("AGENDADO" or "DISPARADO" or "NO_SORTEIO"));
            r.Status = statuses.OrderBy(s => Array.IndexOf(Rank, s) is var i && i >= 0 ? i : 99).First();
            r.Detalhe = r.Contas.Values.First(v => v.Status == r.Status).Detalhe ?? "";
            if (r.Disputa > 0) r.Detalhe = DisputaLine(r);
        }
        rows = list.OrderByDescending(r => r.Last).ToList();
        Apply();
    }

    static readonly System.Text.RegularExpressions.Regex DisputaTexto = new(@"(\d+) na disputa");

    /// <summary>"430 na disputa (3 suas) · levou Fulano": quantos pediram, quantas eram contas suas e quem levou.</summary>
    static string DisputaLine(Row r)
    {
        int nossas = r.Contas.Values.Count(v => v.Status is "NO_SORTEIO" or "PERDEU" or "COMPROU");
        var s = $"{r.Disputa.ToString("N0", Br)} na disputa";
        if (nossas > 0) s += nossas == 1 ? " (1 sua)" : $" ({nossas} suas)";
        if (r.Status == "COMPROU") return "Você levou · " + s;
        if (r.Levou.Length > 0) s += $" · levou {r.Levou}";
        return s;
    }

    void Apply()
    {
        shown = filter == null ? rows : rows.Where(filter).ToList();
        Invalidate();
    }

    int MaxScroll => Math.Max(0, shown.Count * RowH - Height);

    protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int s = Math.Clamp(scroll - Math.Sign(e.Delta) * RowH * 2, 0, MaxScroll);
        if (s != scroll) { scroll = s; Invalidate(); }
        base.OnMouseWheel(e);
    }

    public static (string Text, Color Color) StatusLook(string st) => st switch
    {
        "AGENDADO" => ("Agendado", Theme.StatusLoading),
        "DISPARADO" => ("Disparado", Theme.Accent),
        "NO_SORTEIO" => ("No sorteio", Color.FromArgb(96, 165, 250)),
        "COMPROU" => ("Comprou", Theme.StatusOk),
        "PERDEU" => ("Perdeu o sorteio", Theme.StatusWarn),
        "JA_SAIU" => ("Já tinha saído", Color.FromArgb(251, 146, 60)),
        "RETIRADO" => ("Retirado", Theme.TextDim),
        "CANCELADO" => ("Cancelado", Theme.TextDim),
        "SEM_SALDO" => ("Sem saldo", Theme.StatusError),
        "SEM_RESPOSTA" => ("Sem resposta", Theme.TextDim),
        _ => ("Recusado", Theme.StatusError),
    };

    protected override void OnPaint(PaintEventArgs pe)
    {
        var g = pe.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bar);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var frame = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 10))
        {
            using (var b = new SolidBrush(Theme.Group)) g.FillPath(b, frame);
            using (var pen = new Pen(Theme.GroupBorder)) g.DrawPath(pen, frame);
        }
        if (shown.Count == 0)
        {
            TextRenderer.DrawText(g, "Nada por aqui ainda", Theme.UiFontBold, new Rectangle(0, Height / 2 - 22, Width, 20),
                Theme.Text, TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, "Com o sniper ligado, cada anúncio no seu teto aparece aqui com o resultado de cada conta.",
                Theme.SmallFont, new Rectangle(0, Height / 2, Width, 18), Theme.TextDim, TextFormatFlags.HorizontalCenter);
            return;
        }
        scroll = Math.Clamp(scroll, 0, MaxScroll);
        g.SetClip(new Rectangle(1, 1, Width - 2, Height - 2));
        int first = scroll / RowH, right = Width - 16;
        const int priceW = 260, pillW = 132, tx = 130;
        for (int i = first; i < shown.Count; i++)
        {
            int top = i * RowH - scroll;
            if (top > Height) break;
            var r = shown[i];
            if (i > first)
                using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 14, top, Width - 14, top);
            int mid = top + RowH / 2;

            // Hora (com a data se não for hoje).
            var when = r.Last.Date == DateTime.Today ? r.Last.ToString("HH:mm:ss") : r.Last.ToString("dd/MM HH:mm");
            TextRenderer.DrawText(g, when, Theme.SmallFont, new Rectangle(16, top, 66, RowH), Theme.TextDim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // Foto do item.
            var slot = new Rectangle(84, mid - 19, 38, 38);
            using (var path = Theme.RoundRect(slot, 8))
            using (var b = new SolidBrush(Theme.Surface))
                g.FillPath(b, path);
            var img = icon(r.ItemId);
            if (img != null) g.DrawImage(img, slot.X + 3, slot.Y + 3, 32, 32);

            // Item e, embaixo, o que cada conta conseguiu.
            int textW = right - tx - priceW - pillW - 20;
            TextRenderer.DrawText(g, r.Nome.Length > 0 ? r.Nome : $"Item #{r.ItemId}", NameFont,
                new Rectangle(tx, mid - 22, textW, 20), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            var contas = string.Join("   ", r.Contas.Select(kv => $"{kv.Key}: {StatusLook(kv.Value.Status).Text.ToLowerInvariant()}"));
            var sub = contas + (r.Vendedor.Length > 0 ? $"   ·   de {r.Vendedor}" : "");
            TextRenderer.DrawText(g, sub, Theme.SmallFont, new Rectangle(tx, mid + 2, textW, 16), Theme.TextDim,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

            // Selo do resultado geral, com quantas contas tentaram.
            var (label, color) = StatusLook(r.Status);
            var pill = new RectangleF(right - priceW - pillW, mid - 12, pillW, 24);
            using (var path = Theme.RoundRect(pill, 12))
            {
                using (var b = new SolidBrush(Theme.Mix(Theme.Group, color, 0.18))) g.FillPath(b, path);
                using (var pen = new Pen(Theme.Mix(Theme.Group, color, 0.55))) g.DrawPath(pen, path);
            }
            var pillText = r.Contas.Count > 1 ? $"{label}  ×{r.Contas.Count}" : label;
            TextRenderer.DrawText(g, pillText, PillFont, Rectangle.Round(pill), color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // Preço: unitário × quantidade; embaixo, o detalhe do resultado.
            string coin = r.Moeda == "orb" ? "gemas" : "coins";
            TextRenderer.DrawText(g, $"{r.Preco.ToString("N0", Br)} {coin}  ×  {r.Qtd.ToString("N0", Br)}", Theme.UiFont,
                new Rectangle(right - priceW + 8, mid - 22, priceW - 8, 20), Theme.Text,
                TextFormatFlags.Right | TextFormatFlags.Bottom | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, r.Detalhe, Theme.SmallFont, new Rectangle(right - priceW + 8, mid + 2, priceW - 8, 16),
                r.Status == "COMPROU" ? Theme.StatusOk : Theme.TextDim,
                TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        g.ResetClip();
        if (MaxScroll > 0)
        {
            float h = Math.Max(24, Height * (float)Height / (shown.Count * RowH));
            float y = (Height - h) * scroll / MaxScroll;
            using var path = Theme.RoundRect(new RectangleF(Width - 7, y + 3, 3, h - 6), 1.5f);
            using var b = new SolidBrush(Theme.Pressed);
            g.FillPath(b, path);
        }
    }
}
