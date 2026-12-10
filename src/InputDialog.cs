namespace PokeIdleMulti;

/// <summary>Caixinha simples de "digite um texto".</summary>
static class InputDialog
{
    public static string Show(IWin32Window owner, string title, string label, string value)
    {
        using var form = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(460, 110),
            Font = new Font("Segoe UI", 9f),
        };
        var lbl = new Label { Text = label, Left = 12, Top = 12, Width = 436 };
        var box = new TextBox { Text = value ?? "", Left = 12, Top = 36, Width = 436 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 282, Top = 72, Width = 80 };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Left = 368, Top = 72, Width = 80 };
        form.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        form.Shown += (_, _) => box.SelectAll();
        return form.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }
}
