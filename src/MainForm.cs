using System.Diagnostics;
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
        public int Alerts; // sons tocados enquanto você não estava olhando esta conta
        public int AppliedFps = -1;
        public string FpsScriptId;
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

        Text = "PokeIdle Multi" + (Program.Diagnostic ? "  [DIAGNÓSTICO]" : "");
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
            slot.Tab.TextAlign = ContentAlignment.MiddleLeft;
            slot.Tab.Padding = new Padding(4, 0, 26, 0); // espaço à direita para o selo
            slot.Tab.Paint += (_, e) => DrawBadge(slot, e.Graphics);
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
        // Voltou para a janela: a conta que está na tela já foi "vista".
        Activated += (_, _) => ClearAlerts(Active);
        // Minimizou: nenhuma conta está sendo vista, todas caem para o FPS reduzido (e voltam ao restaurar).
        Resize += (_, _) => ApplyFpsAll();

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
            await ApplyFpsAsync(slot); // limite de FPS registrado ANTES de carregar o jogo
            // Diagnóstico: marca cada página com o número da conta, para o script de medição saber quem é quem.
            if (Program.Diagnostic)
                await slot.Core.AddScriptToExecuteOnDocumentCreatedAsync($"window.__pmConta = {slot.Index + 1};");
            Navigate(slot, string.IsNullOrEmpty(slot.S.Url) ? state.HomeUrl : slot.S.Url);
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

        // Cada vez que a conta COMEÇA a tocar som (mesmo no mudo) e você não está olhando para ela,
        // soma um alerta no selo da aba.
        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            if (!core.IsDocumentPlayingAudio || IsWatching(slot)) return;
            slot.Alerts++;
            slot.Tab.Invalidate();
            UpdateTitle();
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
        s == Active && WindowState != FormWindowState.Minimized ? state.ActiveFps : state.OtherFps;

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
                s.Host.BackColor = ContentColor;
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

    // ================= Alertas de som =================

    /// <summary>Você está de fato vendo esta conta agora? (aba ativa + janela em foco e não minimizada)</summary>
    bool IsWatching(Slot s) =>
        s == Active && ActiveForm == this && WindowState != FormWindowState.Minimized;

    void ClearAlerts(Slot s)
    {
        if (s.Alerts == 0) return;
        s.Alerts = 0;
        s.Tab.Invalidate();
        UpdateTitle();
    }

    void UpdateTitle()
    {
        int total = slots.Sum(s => s.Alerts);
        Text = (total > 0 ? $"({total}) PokeIdle Multi" : "PokeIdle Multi") +
               (Program.Diagnostic ? "  [DIAGNÓSTICO]" : "");
    }

    static readonly Color BadgeColor = Color.FromArgb(229, 57, 53);
    static readonly Font BadgeFont = new("Segoe UI", 7.5f, FontStyle.Bold);

    void DrawBadge(Slot s, Graphics g)
    {
        if (s.Alerts <= 0) return;
        string text = s.Alerts > 99 ? "99+" : s.Alerts.ToString();
        var size = TextRenderer.MeasureText(g, text, BadgeFont, Size.Empty, TextFormatFlags.NoPadding);
        int h = 16, w = Math.Max(h, size.Width + 8);
        var rect = new Rectangle(s.Tab.Width - w - 5, (s.Tab.Height - h) / 2, w, h);

        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        {
            int d = h; // cantos totalmente arredondados (pílula / círculo)
            path.AddArc(rect.X, rect.Y, d, d, 90, 180);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 180);
            path.CloseFigure();
            using var brush = new SolidBrush(BadgeColor);
            using var pen = new Pen(Color.White, 1.2f);
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, text, BadgeFont, rect, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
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
            ? "⚡ LIGADO: as contas fora da tela continuam DESENHANDO (gasta bem mais CPU/GPU).\nClique para desligar: elas param de desenhar, mas o jogo continua rodando."
            : "⚡ desligado (recomendado): contas fora da tela não desenham, mas o jogo continua rodando.\nClique para fazê-las continuar desenhando (gasta bem mais CPU/GPU).");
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
        m.Items.Add(BuildFpsMenu("FPS da conta ativa", new[] { 0, 60, 30, 20 },
            () => state.ActiveFps, v => state.ActiveFps = v));
        m.Items.Add(BuildFpsMenu("FPS das outras contas", new[] { 30, 15, 10, 5, 2 },
            () => state.OtherFps, v => state.OtherFps = v));
        var maxEco = new ToolStripMenuItem("Economia máxima (contas escondidas mais lentas)")
        {
            Checked = state.MaxEconomy,
            ToolTipText = "Deixa o motor frear as contas escondidas como o Edge faz com abas em 2º plano\n" +
                          "(timers ~1x por segundo). Gasta bem menos CPU, mas se o jogo depender do\n" +
                          "navegador para progredir, as contas escondidas podem progredir mais devagar.",
        };
        maxEco.Click += (_, _) =>
        {
            state.MaxEconomy = !state.MaxEconomy;
            maxEco.Checked = state.MaxEconomy;
            SaveNow();
            MessageBox.Show(this, "Feche e abra o app para aplicar.", "PokeIdle Multi",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        m.Items.Add(maxEco);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Abrir pasta de dados", null, (_, _) =>
        {
            Directory.CreateDirectory(AppState.DataDir);
            Process.Start("explorer.exe", AppState.DataDir);
        });
        return m;
    }

    ToolStripMenuItem BuildFpsMenu(string title, int[] options, Func<int> get, Action<int> set)
    {
        var menu = new ToolStripMenuItem(title);
        foreach (var value in options)
        {
            var item = new ToolStripMenuItem(value == 0 ? "Sem limite" : $"{value} FPS") { Tag = value };
            item.Click += (_, _) =>
            {
                set(value);
                dirty = true;
                foreach (var s in slots) s.AppliedFps = -1; // força reaplicar
                ApplyFpsAll();
            };
            menu.DropDownItems.Add(item);
        }
        // Marca a opção atual sempre que o menu abre.
        menu.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem it in menu.DropDownItems) it.Checked = (int)it.Tag == get();
        };
        return menu;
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
