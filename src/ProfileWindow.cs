using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PokeIdleMulti;

/// <summary>
/// Janela avulsa com o MESMO perfil (login, cookies) de uma conta: páginas de extensão (ex.: o Cockpit da
/// Rotom Sniper, que num navegador abriria pelo ícone na barra), entrar na Twitch/Kick daquela conta e
/// abrir um canal para resgatar os pontos.
/// </summary>
sealed class ProfileWindow : Form
{
    readonly WebView2 view;
    bool errorShown;

    public ProfileWindow(string title, Icon icon)
    {
        Text = title;
        Icon = icon;
        BackColor = Theme.Content;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1180, 800);
        MinimumSize = new Size(480, 360);
        view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Content };
        Controls.Add(view);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.UseDarkTitleBar(Handle);
    }

    public async Task LoadAsync(CoreWebView2Environment env, string profile, string url)
    {
        try
        {
            var co = env.CreateCoreWebView2ControllerOptions();
            co.ProfileName = profile;
            await view.EnsureCoreWebView2Async(env, co);
            if (IsDisposed) return;
            view.CoreWebView2.Settings.IsStatusBarEnabled = false;
            view.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess || errorShown || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                errorShown = true;
                MessageBox.Show(this, $"A página não abriu ({e.WebErrorStatus}).\n{url}",
                    "PokeIdle Multi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            view.CoreWebView2.Navigate(url);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show(this, "Não foi possível abrir a página:\n" + ex.Message,
                    "PokeIdle Multi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
