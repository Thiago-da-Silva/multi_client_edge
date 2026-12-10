namespace PokeIdleMulti;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Só uma instância: duas cópias brigariam pelo mesmo state.json e pelos mesmos perfis.
        using var mutex = new Mutex(true, "PokeIdleMulti_SingleInstance", out bool created);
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
