using System.Diagnostics;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PokeIdleMulti;

public class MainForm : Form
{
    // Impede o motor de "congelar" timers e renderização das contas que não estão em primeiro plano.
    const string BrowserArgs =
        "--disable-background-timer-throttling " +
        "--disable-renderer-backgrounding " +
        "--disable-backgrounding-occluded-windows " +
        "--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling";

    static readonly Color BarColor = Color.FromArgb(32, 33, 36);
    static readonly Color ButtonColor = Color.FromArgb(48, 49, 52);
    static readonly Color HoverColor = Color.FromArgb(70, 71, 75);
    static readonly Color ContentColor = Color.FromArgb(24, 24, 26);

    sealed class Slot
    {
        public int Index;
        public SlotState S;
        public Panel Host;
        public WebView2 View;
        public Button Tab;
        public CoreWebView2 Core; // null até inicializar
    }

    readonly AppState state;
    readonly List<Slot> slots = new();
    readonly Panel content;
    readonly TextBox address;
    readonly Button gridButton, muteButton, keepActiveButton, zoomButton;
    readonly ToolTip tips = new();
    readonly System.Windows.Forms.Timer saveTimer;
    CoreWebView2Environment env;
    bool dirty, initializing = true, applyingZoom;

    Slot Active => slots[state.ActiveSlot];

    public MainForm()
    {
        state = AppState.Load();

        Text = "PokeIdle Multi";
        BackColor = ContentColor;
        Font = new Font("Segoe UI", 9f);
        MinimumSize = new Size(640, 400);
        RestoreWindow();

        // ---- Barra superior ----
        var bar = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = BarColor, Padding = new Padding(4, 4, 4, 0) };
        var tabsFlow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = BarColor };
        var right = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = BarColor };
        var addrHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 0), BackColor = BarColor };
        address = new TextBox
        {
            Dock = DockStyle.Top,
            BackColor = ButtonColor,
            ForeColor = Color.Gainsboro,
            BorderStyle = BorderStyle.FixedSingle,
        };
        address.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Navigate(Active, address.Text);
                Active.View.Focus();
            }
        };
        addrHost.Controls.Add(address);

        gridButton = MakeButton("", "Alternar entre abas e grade (Ctrl+G)", (_, _) => ToggleGrid(), 80);
        var reload = MakeButton("⟳", "Recarregar esta conta (F5)", (_, _) => { Active.Core?.Reload(); FocusActive(); });
        var reloadAll = MakeButton("⟳ Todas", "Recarregar todas as contas", (_, _) => { foreach (var s in slots) s.Core?.Reload(); FocusActive(); }, 70);
        var home = MakeButton("⌂", "Ir para a página do jogo", (_, _) => { Navigate(Active, state.HomeUrl); FocusActive(); });
        muteButton = MakeButton("", "Mudo nesta conta (Ctrl+M)", (_, _) => ToggleMute());
        var zoomOut = MakeButton("−", "Diminuir zoom (Ctrl + -)", (_, _) => ChangeZoom(-0.1));
        zoomButton = MakeButton("100%", "Zoom desta conta neste modo — clique para voltar a 100%", (_, _) => SetZoom(1.0), 52);
        var zoomIn = MakeButton("+", "Aumentar zoom (Ctrl + =)", (_, _) => ChangeZoom(+0.1));
        keepActiveButton = MakeButton("⚡", "", (_, _) => ToggleKeepActive());
        var settings = MakeButton("⚙", "Configurações", null);
        var settingsMenu = BuildSettingsMenu();
        settings.Click += (_, _) => settingsMenu.Show(settings, new Point(0, settings.Height));
        right.Controls.AddRange(new Control[] { zoomOut, zoomButton, zoomIn, muteButton, reload, reloadAll, home, gridButton, keepActiveButton, settings });

        // Ordem importa no WinForms: o último adicionado é encaixado primeiro.
        bar.Controls.Add(addrHost);
        bar.Controls.Add(right);
        bar.Controls.Add(tabsFlow);

        // ---- Área das contas ----
        content = new Panel { Dock = DockStyle.Fill, BackColor = ContentColor };
        content.Resize += (_, _) => LayoutSlots();

        for (int i = 0; i < state.SlotCount; i++)
        {
            int idx = i;
            var slot = new Slot { Index = i, S = state.Slots[i] };
            slot.Tab = MakeButton("", $"Ctrl+{i + 1}  •  botão direito: renomear, cor…", (_, _) => SetActive(idx), 110);
            slot.Tab.ContextMenuStrip = BuildTabMenu(idx);
            slot.Host = new Panel { BackColor = ContentColor, Bounds = content.ClientRectangle };
            slot.View = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = ContentColor };
            slot.Host.Controls.Add(slot.View);
            content.Controls.Add(slot.Host);
            tabsFlow.Controls.Add(slot.Tab);
            slots.Add(slot);
        }

        Controls.Add(content);
        Controls.Add(bar);

        saveTimer = new System.Windows.Forms.Timer { Interval = 15000 };
        saveTimer.Tick += (_, _) => { if (dirty) SaveNow(); };
        saveTimer.Start();

        Shown += async (_, _) => await InitAsync();
        FormClosing += (_, _) => { CaptureWindow(); SaveNow(); };

        UpdateTabs();
        UpdateToolbar();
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
            var opts = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = BrowserArgs };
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

        foreach (var slot in slots)
        {
            // Mesmo ambiente (um só processo principal), mas um PERFIL por conta:
            // cookies, localStorage, IndexedDB e cache totalmente separados e persistentes.
            var co = env.CreateCoreWebView2ControllerOptions();
            co.ProfileName = $"conta{slot.Index + 1}";
            try
            {
                await slot.View.EnsureCoreWebView2Async(env, co);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Falha ao iniciar {slot.S.Name}:\n{ex.Message}", "PokeIdle Multi",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                continue;
            }
            SetupSlot(slot);
        }

        initializing = false;
        LayoutSlots();
        UpdateToolbar();
        FocusActive();
    }

    void SetupSlot(Slot slot)
    {
        var core = slot.View.CoreWebView2;
        slot.Core = core;
        core.Settings.IsStatusBarEnabled = false;
        core.IsMuted = slot.S.Muted;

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
            tips.SetToolTip(slot.Tab, $"{core.DocumentTitle}\nCtrl+{slot.Index + 1}  •  botão direito: renomear, cor…");

        // Se a página da conta travar e morrer, recarrega sozinha (importante para idle).
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
                BeginInvoke(() => core.Reload());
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
        Navigate(slot, string.IsNullOrEmpty(slot.S.Url) ? state.HomeUrl : slot.S.Url);
    }

    // ================= Layout =================

    void LayoutSlots()
    {
        var r = content.ClientRectangle;
        if (r.Width <= 0 || r.Height <= 0) return;
        content.SuspendLayout();

        if (state.GridMode)
        {
            int n = slots.Count;
            int cols = n == 1 ? 1 : 2;
            int rows = n <= 2 ? 1 : 2;
            for (int i = 0; i < n; i++)
            {
                var s = slots[i];
                int c = i % cols, row = i / cols;
                int x0 = r.Width * c / cols, x1 = r.Width * (c + 1) / cols;
                int y0 = r.Height * row / rows, y1 = r.Height * (row + 1) / rows;
                s.Host.Bounds = new Rectangle(x0, y0, x1 - x0, y1 - y0);
                s.Host.Padding = new Padding(2);
                s.Host.BackColor = s == Active ? ParseColor(s.S.Color) : ContentColor;
                s.Host.Visible = true;
            }
        }
        else
        {
            foreach (var s in slots)
            {
                s.Host.Bounds = r;
                s.Host.Padding = Padding.Empty;
                s.Host.BackColor = ContentColor;
                // "Todas ativas": as outras ficam empilhadas atrás, ainda renderizando.
                // Modo economia: as outras ficam ocultas (não desenham, gastam menos CPU/GPU).
                s.Host.Visible = s == Active || state.KeepAllActive || initializing;
            }
            Active.Host.BringToFront();
        }

        content.ResumeLayout();
        foreach (var s in slots) ApplyZoom(s);
        ApplyMemoryTargets();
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
        dirty = true;
        UpdateTabs();
        LayoutSlots();
        UpdateToolbar();
        if (focus) FocusActive();
    }

    void FocusActive() => Active.View.Focus();

    void ToggleGrid()
    {
        state.GridMode = !state.GridMode;
        dirty = true;
        LayoutSlots();
        UpdateToolbar();
        FocusActive();
    }

    void ToggleKeepActive()
    {
        state.KeepAllActive = !state.KeepAllActive;
        dirty = true;
        LayoutSlots();
        UpdateToolbar();
        FocusActive();
    }

    void ToggleMute()
    {
        Active.S.Muted = !Active.S.Muted;
        if (Active.Core != null) Active.Core.IsMuted = Active.S.Muted;
        dirty = true;
        UpdateTabs();
        UpdateToolbar();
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
        UpdateTabs();
    }

    void RecolorSlot(int i)
    {
        using var dlg = new ColorDialog { Color = ParseColor(slots[i].S.Color), FullOpen = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var c = dlg.Color;
        slots[i].S.Color = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        dirty = true;
        UpdateTabs();
        LayoutSlots();
    }

    // ================= Atalhos =================

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.G: ToggleGrid(); return true;
            case Keys.Control | Keys.M: ToggleMute(); return true;
            case Keys.Control | Keys.L: address.Focus(); address.SelectAll(); return true;
            case Keys.Control | Keys.Tab: SetActive((state.ActiveSlot + 1) % slots.Count); return true;
            case Keys.Control | Keys.Shift | Keys.Tab: SetActive((state.ActiveSlot + slots.Count - 1) % slots.Count); return true;
        }
        for (int i = 0; i < slots.Count; i++)
        {
            if (keyData == (Keys.Control | (Keys.D1 + i)) || keyData == (Keys.Control | (Keys.NumPad1 + i)))
            {
                SetActive(i);
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ================= Visual da barra =================

    void UpdateTabs()
    {
        foreach (var s in slots)
        {
            var color = ParseColor(s.S.Color);
            s.Tab.Text = (s.S.Muted ? "🔇 " : "") + s.S.Name;
            bool active = s == Active;
            s.Tab.BackColor = active ? color : ButtonColor;
            s.Tab.ForeColor = active ? (Luminance(color) > 0.6 ? Color.Black : Color.White) : Lighten(color);
            s.Tab.Font = new Font(Font, active ? FontStyle.Bold : FontStyle.Regular);
            s.Tab.FlatAppearance.MouseOverBackColor = active ? color : HoverColor;
        }
    }

    void UpdateToolbar()
    {
        gridButton.Text = state.GridMode ? "▣ Abas" : "▦ Grade";
        zoomButton.Text = $"{CurrentZoom(Active) * 100:0}%";
        muteButton.Text = Active.S.Muted ? "🔇" : "🔊";
        keepActiveButton.BackColor = state.KeepAllActive ? Color.FromArgb(180, 140, 20) : ButtonColor;
        keepActiveButton.ForeColor = state.KeepAllActive ? Color.Black : Color.Gray;
        tips.SetToolTip(keepActiveButton, state.KeepAllActive
            ? "Todas ativas: as contas fora da tela continuam rodando a todo vapor.\nClique para o modo economia (contas fora da tela param de desenhar e usam menos memória)."
            : "Modo economia: contas fora da tela não desenham e usam menos memória (os timers continuam).\nClique para manter todas ativas.");
        if (!address.Focused) address.Text = Active.View.Source?.ToString() ?? Active.S.Url;
    }

    Button MakeButton(string text, string tip, EventHandler click, int width = 34)
    {
        var b = new Button
        {
            Text = text,
            Width = width,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            BackColor = ButtonColor,
            ForeColor = Color.Gainsboro,
            Margin = new Padding(2, 1, 2, 0),
            TabStop = false,
            Cursor = Cursors.Hand,
            UseMnemonic = false,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = HoverColor;
        if (click != null) b.Click += click;
        if (!string.IsNullOrEmpty(tip)) tips.SetToolTip(b, tip);
        return b;
    }

    ContextMenuStrip BuildTabMenu(int i)
    {
        var m = new ContextMenuStrip();
        m.Items.Add("Renomear…", null, (_, _) => RenameSlot(i));
        m.Items.Add("Mudar cor…", null, (_, _) => RecolorSlot(i));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Ir para a página do jogo", null, (_, _) => Navigate(slots[i], state.HomeUrl));
        m.Items.Add("Recarregar", null, (_, _) => slots[i].Core?.Reload());
        return m;
    }

    ContextMenuStrip BuildSettingsMenu()
    {
        var m = new ContextMenuStrip();
        m.Items.Add("Alterar URL do jogo…", null, (_, _) => AskHomeUrl());

        var count = new ToolStripMenuItem("Quantidade de contas");
        for (int n = 1; n <= AppState.MaxSlots; n++)
        {
            int value = n;
            var item = new ToolStripMenuItem(n.ToString()) { Checked = n == state.SlotCount };
            item.Click += (_, _) =>
            {
                if (value == state.SlotCount) return;
                state.SlotCount = value;
                SaveNow();
                foreach (ToolStripMenuItem it in count.DropDownItems) it.Checked = it == item;
                MessageBox.Show(this, "Feche e abra o app para aplicar.\n(Os logins das contas removidas continuam guardados.)",
                    "PokeIdle Multi", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            count.DropDownItems.Add(item);
        }
        m.Items.Add(count);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Abrir pasta de dados", null, (_, _) =>
        {
            Directory.CreateDirectory(AppState.DataDir);
            Process.Start("explorer.exe", AppState.DataDir);
        });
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
        if (state.Maximized) WindowState = FormWindowState.Maximized;
    }

    void CaptureWindow()
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        state.WinX = b.X; state.WinY = b.Y; state.WinW = b.Width; state.WinH = b.Height;
        state.Maximized = WindowState == FormWindowState.Maximized;
    }

    void SaveNow()
    {
        try
        {
            if (WindowState != FormWindowState.Minimized) CaptureWindow();
            state.Save();
            dirty = false;
        }
        catch { /* tenta de novo no próximo ciclo */ }
    }

    // ================= Cores =================

    static Color ParseColor(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); } catch { return Color.SteelBlue; }
    }

    static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

    static Color Lighten(Color c) =>
        Color.FromArgb(c.R + (255 - c.R) / 3, c.G + (255 - c.G) / 3, c.B + (255 - c.B) / 3);
}
