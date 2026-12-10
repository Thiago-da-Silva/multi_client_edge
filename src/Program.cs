namespace PokeIdleMulti;

static class Program
{
    /// <summary>Aberto com --diagnostico: liga a porta de depuração local (127.0.0.1:9222) para medir as contas.</summary>
    public static bool Diagnostic { get; private set; }

    [STAThread]
    static void Main(string[] args)
    {
        Diagnostic = args.Any(a => a.Equals("--diagnostico", StringComparison.OrdinalIgnoreCase));

        // Só uma instância POR PASTA DE DADOS: duas cópias usando a mesma pasta brigariam pelo
        // mesmo state.json e pelos mesmos perfis. Cópias em pastas diferentes podem rodar juntas.
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(AppState.DataDir.ToLowerInvariant())))[..16];
        using var mutex = new Mutex(true, "PokeIdleMulti_" + key, out bool created);
        if (!created)
        {
            MessageBox.Show("O PokeIdle Multi já está aberto.", "PokeIdle Multi",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
