namespace PokeIdleMulti;

/// <summary>Caixinha simples de "digite um texto", no tema escuro.</summary>
static class InputDialog
{
    sealed class Dialog : DarkDialog
    {
        public readonly TextBox Box;

        public Dialog(string title, string label, string value)
        {
            Text = title;
            ClientSize = new Size(460, 124);
            var lbl = new Label { Text = label, Location = new Point(16, 14), Size = new Size(428, 20) };
            Box = new TextBox
            {
                Text = value ?? "",
                Location = new Point(16, 38),
                Width = 428,
                BackColor = Theme.Surface,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
            };
            var ok = DialogButton("OK", DialogResult.OK, primary: true);
            ok.Location = new Point(244, 80);
            var cancel = DialogButton("Cancelar", DialogResult.Cancel);
            cancel.Location = new Point(348, 80);
            Controls.AddRange(new Control[] { lbl, Box, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += (_, _) => Box.SelectAll();
        }
    }

    public static string Show(IWin32Window owner, string title, string label, string value)
    {
        using var d = new Dialog(title, label, value);
        return d.ShowDialog(owner) == DialogResult.OK ? d.Box.Text.Trim() : null;
    }
}
