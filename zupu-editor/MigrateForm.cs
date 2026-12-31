using System.Drawing;
using System.Windows.Forms;
using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>迁移支系：把选中的族员（连同配偶与后代）移动到另一位族员名下，或成为新的根祖。</summary>
public sealed class MigrateForm : Form
{
    private readonly ComboBox _cboTarget;
    private readonly List<string> _targets = new();
    private readonly ZupuStore _store;

    /// <summary>null 表示迁为根祖。</summary>
    public string TargetMeid { get; private set; }

    public MigrateForm(ZupuStore store, Person source)
    {
        _store = store;
        Theme.StyleForm(this, Theme.FormBack);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(580, 320);
        Text = Loc.T("migrate.title");

        var lblSource = Theme.Label(Loc.T("migrate.source"), 22, 24, 120, 26);
        Controls.Add(lblSource);
        var txtSource = Theme.TextBox(146, 24, 408, 28, readOnly: true);
        txtSource.Text = (string.IsNullOrWhiteSpace(source.Ming) ? Loc.T("tree.noname") : source.Ming)
                         + "  ·  " + Loc.T("f.generation") + " " + source.DaiShu + "  ·  ID " + source.Id
                         + (source.IsSpouse ? "  ·  " + Loc.T("rel.spouse") : "");
        Controls.Add(txtSource);

        var lblTarget = Theme.Label(Loc.T("migrate.target"), 22, 72, 120, 26);
        Controls.Add(lblTarget);
        _cboTarget = Theme.Combo(146, 72, 408, editable: false);
        _cboTarget.Items.Add(Loc.T("combo.root"));
        _targets.Add(null);
        var sub = store.Subtree(source.Meid);
        foreach (var p in store.People.OrderBy(p => p.Id))
        {
            if (sub.Contains(p.Meid)) continue;
            _cboTarget.Items.Add((string.IsNullOrWhiteSpace(p.Ming) ? Loc.T("tree.noname") : p.Ming)
                                 + "  ·  " + Loc.T("f.generation") + " " + p.DaiShu + "  ·  ID " + p.Id);
            _targets.Add(p.Meid);
        }
        // 不预选“成为族根”：避免用户只是打开看看就按迁移，把所选支系意外摘成族根。必须明确选一个目标。
        _cboTarget.SelectedIndex = -1;
        Controls.Add(_cboTarget);

        var hint = Theme.Label(Loc.T("migrate.hint"), 22, 120, 536, 46, Theme.Ui(8.5f), Theme.MutedText);
        hint.AutoSize = false;
        Controls.Add(hint);

        var btnOk = Theme.DialogButton(Loc.T("migrate.ok"), 358, 258, 100, 34, (s, e) => Accept(), primary: true);
        var btnCancel = Theme.DialogButton(Loc.T("migrate.cancel"), 468, 258, 90, 34, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        Controls.Add(btnOk);
        Controls.Add(btnCancel);
        AcceptButton = btnOk;
        CancelButton = btnCancel;
        Shown += (s, e) => _cboTarget.Focus();
    }

    private void Accept()
    {
        int i = _cboTarget.SelectedIndex;
        if (i < 0)
        {
            MessageBox.Show(this, Loc.T("migrate.pick"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        TargetMeid = i < _targets.Count ? _targets[i] : null;
        DialogResult = DialogResult.OK;
        Close();
    }
}
