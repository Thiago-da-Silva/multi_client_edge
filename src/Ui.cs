using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PokeIdleMulti;

/// <summary>Cores, fontes e ícones do app. Tudo aqui só é desenhado quando algo muda (sem animações).</summary>
static class Theme
{
    public static readonly Color Bar = Color.FromArgb(17, 20, 26);
    public static readonly Color Content = Color.FromArgb(13, 15, 19);
    public static readonly Color Surface = Color.FromArgb(26, 30, 38);
    public static readonly Color Hover = Color.FromArgb(37, 43, 54);
    public static readonly Color Pressed = Color.FromArgb(46, 53, 66);
    public static readonly Color Border = Color.FromArgb(38, 44, 55);
    public static readonly Color Text = Color.FromArgb(230, 232, 236);
    public static readonly Color TextDim = Color.FromArgb(141, 148, 158);
    public static readonly Color Accent = Color.FromArgb(245, 184, 61);
    /// <summary>Fundo e borda dos grupos de botões da barra.</summary>
    public static readonly Color Group = Color.FromArgb(22, 26, 33);
    public static readonly Color GroupBorder = Color.FromArgb(35, 40, 51);
    /// <summary>Aba ativa (pílula).</summary>
    public static readonly Color TabActive = Color.FromArgb(30, 35, 45);
    /// <summary>Fundo dos menus.</summary>
    public static readonly Color Menu = Color.FromArgb(24, 28, 36);
    public static readonly Color Badge = Color.FromArgb(229, 57, 53);

    public static readonly Color StatusOk = Color.FromArgb(34, 197, 94);
    public static readonly Color StatusLoading = Color.FromArgb(148, 163, 184);
    public static readonly Color StatusError = Color.FromArgb(239, 68, 68);
    public static readonly Color StatusWarn = Color.FromArgb(245, 158, 11);

    public static readonly Font UiFont = new("Segoe UI", 9f);
    public static readonly Font UiFontBold = new("Segoe UI Semibold", 9f);
    public static readonly Font SmallFont = new("Segoe UI", 8f);
    public static readonly Font BadgeFont = new("Segoe UI", 7.5f, FontStyle.Bold);
    public static readonly Font IconFont = new("Segoe MDL2 Assets", 10.5f);
    public static readonly Font IconFontSmall = new("Segoe MDL2 Assets", 8.5f);

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static Color ParseColor(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); } catch { return Color.SteelBlue; }
    }

    /// <summary>Selo vermelho em forma de pílula com o número.</summary>
    public static void DrawBadge(Graphics g, int count, Point rightCenter)
    {
        if (count <= 0) return;
        string text = count > 99 ? "99+" : count.ToString();
        var size = TextRenderer.MeasureText(g, text, BadgeFont, Size.Empty, TextFormatFlags.NoPadding);
        int h = 16, w = Math.Max(h, size.Width + 8);
        var rect = new Rectangle(rightCenter.X - w, rightCenter.Y - h / 2, w, h);
        using (var path = RoundRect(rect, h / 2f))
        using (var brush = new SolidBrush(Badge))
            g.FillPath(brush, path);
        TextRenderer.DrawText(g, text, BadgeFont, rect, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>Ícones da fonte Segoe MDL2 Assets (vem no Windows 10/11).</summary>
static class Glyph
{
    public const string Refresh = "";
    public const string RefreshAll = "";
    public const string Home = "";
    public const string Volume = "";
    public const string Mute = "";
    public const string ZoomOut = "";
    public const string ZoomIn = "";
    public const string Settings = "";
    public const string Grid = "";
    public const string Single = "";
    public const string Bolt = "";
    public const string Help = "";
    public const string Expand = "";
    public const string Add = "\uE710";
    public const string Puzzle = "\uEA86";
    public const string Video = "\uE714";
    public const string Delete = "\uE74D";
    public const string Shop = "\uE719";
    public const string Search = "\uE721";
}

/// <summary>Chamadas do Windows: barra de título escura e piscar o ícone na barra de tarefas.</summary>
static class Native
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Barra de título escura (Windows 10 1809+ e Windows 11). Silencioso se não suportado.</summary>
    public static void UseDarkTitleBar(IntPtr hwnd)
    {
        int on = 1;
        if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)  // Win10 2004+ / Win11
            DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));        // Win10 1809–1909
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    static extern bool FlashWindowEx(ref FLASHWINFO info);

    const uint FLASHW_TRAY = 2, FLASHW_TIMERNOFG = 12, FLASHW_STOP = 0;

    /// <summary>Pisca o ícone na barra de tarefas até a janela voltar ao primeiro plano.</summary>
    public static void FlashTaskbar(IntPtr hwnd)
    {
        var fi = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = hwnd, dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG };
        FlashWindowEx(ref fi);
    }

    public static void StopFlash(IntPtr hwnd)
    {
        var fi = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = hwnd, dwFlags = FLASHW_STOP };
        FlashWindowEx(ref fi);
    }
}

/// <summary>Botão da barra: ícone (e texto opcional) com fundo arredondado no hover. Desenho próprio, sem bordas.</summary>
class IconButton : Control
{
    bool hover, pressed;
    string glyph;
    bool toggled;
    Color toggledColor = Theme.Accent;

    public IconButton(string glyph, string label = null)
    {
        this.glyph = glyph;
        Text = label ?? "";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.Hand;
        Size = new Size(28, 28);
        FitWidth();
        Margin = new Padding(1, 0, 1, 0);
        BackColor = Theme.Bar;
        ForeColor = Theme.Text;
    }

    /// <summary>Com ícone e texto, a largura acompanha o texto (ex.: "4 lives").</summary>
    void FitWidth()
    {
        if (!string.IsNullOrEmpty(glyph) && !string.IsNullOrEmpty(Text))
            Width = 38 + TextRenderer.MeasureText(Text, Theme.UiFont).Width;
    }

    public string GlyphText { get => glyph; set { if (glyph != value) { glyph = value; Invalidate(); } } }
    public bool Toggled { get => toggled; set { if (toggled != value) { toggled = value; Invalidate(); } } }
    public Color ToggledColor { get => toggledColor; set { toggledColor = value; Invalidate(); } }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); FitWidth(); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Color? bg = pressed ? Theme.Pressed : hover ? Theme.Hover : toggled ? Theme.Mix(BackColor, toggledColor, 0.16) : null;
        if (bg != null)
            using (var path = Theme.RoundRect(r, 6))
            using (var b = new SolidBrush(bg.Value))
                g.FillPath(b, path);

        var fg = toggled ? toggledColor : Enabled ? ForeColor : Theme.TextDim;
        if (string.IsNullOrEmpty(glyph))
        {
            TextRenderer.DrawText(g, Text, Theme.UiFont, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else if (string.IsNullOrEmpty(Text))
        {
            TextRenderer.DrawText(g, glyph, Theme.IconFont, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else
        {
            var iconRect = new Rectangle(7, 0, 18, Height);
            TextRenderer.DrawText(g, glyph, Theme.IconFont, iconRect, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var textRect = new Rectangle(29, 0, Width - 32, Height);
            TextRenderer.DrawText(g, Text, Theme.UiFont, textRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

/// <summary>Grupo de botões da barra: fundo próprio com cantos arredondados e borda fina.</summary>
class ToolGroup : FlowLayoutPanel
{
    public ToolGroup(params Control[] items)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = false;
        Padding = new Padding(3);
        Margin = new Padding(8, 0, 0, 0);
        BackColor = Theme.Group;
        foreach (var c in items)
        {
            c.BackColor = Theme.Group;
            c.Margin = Padding.Empty;
            Controls.Add(c);
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bar);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8);
        using (var b = new SolidBrush(Theme.Group)) g.FillPath(b, path);
        using (var pen = new Pen(Theme.GroupBorder)) g.DrawPath(pen, path);
    }
}

/// <summary>
/// Barra de endereço em forma de pílula, com largura limitada e centralizada no espaço que sobra na barra.
/// A caixa de texto (sem borda) fica dentro.
/// </summary>
class AddressPill : Control
{
    public readonly TextBox Box;
    public const int MaxWidth = 520;

    public AddressPill()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 30;
        Cursor = Cursors.IBeam;
        Box = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Group,
            ForeColor = Theme.Text,
            Font = Theme.UiFont,
        };
        Controls.Add(Box);
        Box.GotFocus += (_, _) => Invalidate();
        PerformLayout();
        Box.LostFocus += (_, _) => Invalidate();
        MouseDown += (_, _) => Box.Focus();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (Box == null) return; // o layout roda já no construtor, antes da caixa existir
        Box.SetBounds(14, (Height - Box.PreferredHeight) / 2 + 1, Math.Max(10, Width - 28), Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bar);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), (Height - 1) / 2f);
        using (var b = new SolidBrush(Theme.Group)) g.FillPath(b, path);
        using (var pen = new Pen(Box.Focused ? Theme.Mix(Theme.GroupBorder, Theme.Accent, 0.5) : Theme.GroupBorder)) g.DrawPath(pen, path);
    }
}

/// <summary>Estado de uma conta, mostrado como bolinha na aba.</summary>
enum SlotStatus { Loading, Ok, Offline, Error, Crashed }

/// <summary>Aba de conta: barra colorida da conta, bolinha de status, nome, mudo e selo de alertas.</summary>
class TabButton : Control
{
    bool hover;
    bool active;
    Color accent = Color.SteelBlue;
    SlotStatus status = SlotStatus.Loading;
    int alerts;
    bool muted;

    public TabButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.StandardDoubleClick, true);
        SetStyle(ControlStyles.Selectable, false);
        Cursor = Cursors.Hand;
        Size = new Size(140, 34);
        Margin = new Padding(0, 0, 4, 0);
        BackColor = Theme.Bar;
    }

    public bool Active { get => active; set { if (active != value) { active = value; Invalidate(); } } }
    public Color Accent { get => accent; set { accent = value; Invalidate(); } }
    public SlotStatus Status { get => status; set { if (status != value) { status = value; Invalidate(); } } }
    public int Alerts { get => alerts; set { if (alerts != value) { alerts = value; Invalidate(); } } }
    public bool Muted { get => muted; set { if (muted != value) { muted = value; Invalidate(); } } }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    public static Color StatusColor(SlotStatus s) => s switch
    {
        SlotStatus.Ok => Theme.StatusOk,
        SlotStatus.Loading => Theme.StatusLoading,
        SlotStatus.Offline => Theme.StatusWarn,
        _ => Theme.StatusError,
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Pílula: a ativa tem fundo próprio com um toque da cor da conta e borda na cor dela; hover clareia.
        var body = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        if (active || hover)
        {
            Color bg = active ? Theme.Mix(Theme.TabActive, accent, 0.10) : Theme.Mix(Theme.Bar, Theme.Hover, 0.7);
            using var path = Theme.RoundRect(body, 9);
            using (var b = new SolidBrush(bg)) g.FillPath(b, path);
            if (active)
                using (var pen = new Pen(Theme.Mix(Theme.GroupBorder, accent, 0.45))) g.DrawPath(pen, path);
        }

        // Fiozinho na cor da conta embaixo das abas de fundo (para reconhecer cada conta).
        if (!active)
            using (var b = new SolidBrush(Theme.Mix(Theme.Bar, accent, 0.55)))
                g.FillRectangle(b, 14, Height - 2, Width - 28, 2);

        // Bolinha de status.
        int cy = Height / 2;
        using (var b = new SolidBrush(StatusColor(status)))
            g.FillEllipse(b, 12, cy - 4, 8, 8);

        // Selo de alertas (direita) e ícone de mudo.
        int right = Width - 8;
        if (alerts > 0)
        {
            Theme.DrawBadge(g, alerts, new Point(right, cy));
            right -= TextRenderer.MeasureText(alerts > 99 ? "99+" : alerts.ToString(), Theme.BadgeFont).Width + 14;
        }
        if (muted)
        {
            var mr = new Rectangle(right - 16, cy - 8, 16, 16);
            TextRenderer.DrawText(g, Glyph.Mute, Theme.IconFontSmall, mr, Theme.TextDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            right -= 20;
        }

        // Nome.
        var textRect = new Rectangle(27, 0, Math.Max(0, right - 27), Height);
        TextRenderer.DrawText(g, Text, active ? Theme.UiFontBold : Theme.UiFont, textRect,
            active ? Theme.Text : Theme.TextDim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

/// <summary>Cabeçalho de cada conta no modo grade: nome, status, selo e botão de expandir.</summary>
class GridHeader : Control
{
    bool hoverExpand;
    public bool Active;
    public Color Accent = Color.SteelBlue;
    public SlotStatus Status;
    public int Alerts;
    public bool Muted;
    public event EventHandler ExpandClicked;

    public GridHeader()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.StandardDoubleClick, true);
        SetStyle(ControlStyles.Selectable, false);
        Height = 24;
        Dock = DockStyle.Top;
        Cursor = Cursors.Hand;
    }

    Rectangle ExpandRect => new(Width - 26, 1, 24, Height - 2);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool h = ExpandRect.Contains(e.Location);
        if (h != hoverExpand) { hoverExpand = h; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { hoverExpand = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && ExpandRect.Contains(e.Location)) ExpandClicked?.Invoke(this, EventArgs.Empty);
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Active ? Theme.Mix(Theme.Surface, Accent, 0.25) : Theme.Bar);
        using (var b = new SolidBrush(Accent)) g.FillRectangle(b, 0, 0, 3, Height);
        using (var b = new SolidBrush(TabButton.StatusColor(Status))) g.FillEllipse(b, 10, Height / 2 - 4, 8, 8);

        int right = Width - 30;
        if (Alerts > 0)
        {
            Theme.DrawBadge(g, Alerts, new Point(right, Height / 2));
            right -= TextRenderer.MeasureText(Alerts > 99 ? "99+" : Alerts.ToString(), Theme.BadgeFont).Width + 14;
        }
        if (Muted)
        {
            TextRenderer.DrawText(g, Glyph.Mute, Theme.IconFontSmall, new Rectangle(right - 16, 0, 16, Height), Theme.TextDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            right -= 20;
        }
        TextRenderer.DrawText(g, Text, Active ? Theme.UiFontBold : Theme.UiFont, new Rectangle(24, 0, Math.Max(0, right - 24), Height),
            Active ? Theme.Text : Theme.TextDim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        if (hoverExpand)
            using (var path = Theme.RoundRect(ExpandRect, 4))
            using (var b = new SolidBrush(Theme.Hover))
                g.FillPath(b, path);
        TextRenderer.DrawText(g, Glyph.Expand, Theme.IconFontSmall, ExpandRect, Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>Menus de contexto e da bandeja no tema escuro: itens com mais respiro e destaque arredondado.</summary>
class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = false; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(Theme.Menu);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { } // sem faixa lateral

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Theme.GroupBorder);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundRect(new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 5);
        using var b = new SolidBrush(e.Item.Pressed ? Theme.Pressed : Theme.Hover);
        g.FillPath(b, path);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Text : Theme.TextDim;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.TextDim;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = new Rectangle(e.ImageRectangle.X - 2, e.ImageRectangle.Y - 2, e.ImageRectangle.Width + 4, e.ImageRectangle.Height + 4);
        TextRenderer.DrawText(e.Graphics, "\uE73E", Theme.IconFontSmall, r, Theme.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Menu;
        public override Color ImageMarginGradientBegin => Theme.Menu;
        public override Color ImageMarginGradientMiddle => Theme.Menu;
        public override Color ImageMarginGradientEnd => Theme.Menu;
        public override Color MenuBorder => Theme.GroupBorder;
        public override Color MenuItemBorder => Theme.Hover;
        public override Color MenuItemSelected => Theme.Hover;
        public override Color MenuItemSelectedGradientBegin => Theme.Hover;
        public override Color MenuItemSelectedGradientEnd => Theme.Hover;
        public override Color MenuItemPressedGradientBegin => Theme.Pressed;
        public override Color MenuItemPressedGradientEnd => Theme.Pressed;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Border;
        public override Color CheckBackground => Theme.Menu;
        public override Color CheckSelectedBackground => Theme.Hover;
        public override Color CheckPressedBackground => Theme.Hover;
    }

    public static ContextMenuStrip NewMenu()
    {
        var m = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            ShowCheckMargin = true,
            BackColor = Theme.Menu,
            ForeColor = Theme.Text,
            Font = Theme.UiFont,
            Padding = new Padding(0, 4, 0, 4),
        };
        Roomy(m);
        return m;
    }

    /// <summary>Itens mais altos (inclusive nos submenus, que pegam o mesmo visual).</summary>
    static void Roomy(ToolStrip strip)
    {
        void Style(ToolStripItem item)
        {
            if (item is ToolStripSeparator) return;
            item.Padding = new Padding(2, 4, 8, 4);
            if (item is not ToolStripMenuItem mi) return;
            mi.DropDown.Renderer = strip.Renderer;
            mi.DropDown.BackColor = Theme.Menu;
            mi.DropDown.ForeColor = Theme.Text;
            mi.DropDown.Padding = new Padding(0, 4, 0, 4);
            if (mi.DropDown is ToolStripDropDownMenu dd) { dd.ShowImageMargin = false; dd.ShowCheckMargin = true; }
            Roomy(mi.DropDown);
        }
        foreach (ToolStripItem item in strip.Items) Style(item);
        strip.ItemAdded += (_, e) => Style(e.Item);
    }
}

/// <summary>Dicas (tooltips) no tema escuro.</summary>
static class DarkTips
{
    public static ToolTip Create()
    {
        var t = new ToolTip { OwnerDraw = true, InitialDelay = 450, ReshowDelay = 100, AutoPopDelay = 12000 };
        t.Popup += (_, e) =>
        {
            var text = t.GetToolTip(e.AssociatedControl);
            var sz = TextRenderer.MeasureText(text, Theme.UiFont);
            e.ToolTipSize = new Size(sz.Width + 16, sz.Height + 10);
        };
        t.Draw += (_, e) =>
        {
            using (var b = new SolidBrush(Theme.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, Theme.UiFont, new Rectangle(8, 5, e.Bounds.Width - 16, e.Bounds.Height - 10),
                Theme.Text, TextFormatFlags.Left | TextFormatFlags.Top);
        };
        return t;
    }
}
