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
    public int SlotCount, ActiveFps, OtherFps;
    public bool MaxEconomy, KeepAllActive, ShowAddressBar, FlashOnAlert, MinimizeToTray, TrayNotify;
}

/// <summary>Todas as configurações numa janela só.</summary>
sealed class SettingsForm : DarkDialog
{
    static readonly int[] ActiveFpsOptions = { 0, 60, 30, 20 };
    static readonly int[] OtherFpsOptions = { 30, 15, 10, 5, 2 };

    readonly TextBox url;
    readonly ComboBox slotCount, activeFps, otherFps;
    readonly CheckBox maxEco, keepAll, showAddress, flash, toTray, trayNotify;

    public SettingsResult Result { get; private set; }

    public SettingsForm(AppState s, Action showShortcuts)
    {
        Text = "Configurações";
        ClientSize = new Size(500, 560);
        int x = 20, w = 460, y = 16;

        Controls.Add(SectionLabel("Jogo", x, y)); y += 22;
        Controls.Add(new Label { Text = "Endereço (URL) do jogo — onde as contas novas abrem:", Location = new Point(x, y), AutoSize = true }); y += 22;
        url = new TextBox { Text = s.HomeUrl, Location = new Point(x, y), Width = w, BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(url); y += 34;

        Controls.Add(new Label { Text = "Quantidade de contas:", Location = new Point(x, y + 4), AutoSize = true });
        slotCount = Combo(new[] { "1", "2", "3", "4" }, s.SlotCount - 1, x + 300, y, 160);
        Controls.Add(slotCount); y += 26;
        Controls.Add(Hint("Exige reabrir o app. Os logins das contas removidas continuam guardados.", x, y, w)); y += 30;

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
        showAddress = Check("Mostrar a barra de endereço (Ctrl+L mostra temporariamente)", s.ShowAddressBar, x, y); y += 40;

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
            SlotCount = slotCount.SelectedIndex + 1,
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
        ("Ctrl+1 … Ctrl+4", "Ir para a conta"),
        ("Ctrl+Tab / Ctrl+Shift+Tab", "Próxima / anterior"),
        ("Ctrl+G", "Alternar abas / grade"),
        ("Ctrl+M", "Mudo na conta atual"),
        ("Ctrl+L", "Barra de endereço"),
        ("F5", "Recarregar a conta atual"),
        ("Ctrl+Shift+R", "Recarregar todas as contas"),
        ("Ctrl + roda do mouse", "Zoom da conta"),
        ("Ctrl+,", "Configurações"),
        ("F1", "Esta ajuda"),
        ("Duplo clique na aba", "Renomear a conta"),
        ("Botão direito na aba", "Renomear, cor, mudo, recarregar"),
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
