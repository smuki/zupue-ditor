using System.Drawing;
using System.Windows.Forms;

namespace ZupuEditor;

/// <summary>关于与使用说明（合并界面）。</summary>
public sealed class HelpForm : Form
{
    public HelpForm()
    {
        Theme.StyleForm(this, Theme.FormBack);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 700);
        MinimumSize = new Size(640, 480);
        Text = Loc.T("help.title");

        var txt = Theme.TextBox(14, 14, ClientSize.Width - 28, ClientSize.Height - 76, readOnly: true, multiline: true);
        txt.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        txt.ScrollBars = ScrollBars.Both;
        txt.WordWrap = true;
        txt.Font = Theme.Ui(10f);
        txt.BackColor = Color.White;
        txt.Text = Loc.T("tools.aboutText") + "\r\n\r\n" + new string('─', 46) + "\r\n\r\n" + Loc.T("help.body");
        txt.Select(0, 0);
        Controls.Add(txt);

        var btn = Theme.DialogButton(Loc.T("help.close"), ClientSize.Width - 114, ClientSize.Height - 48, 100, 34, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        btn.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        Controls.Add(btn);
        CancelButton = btn;
        AcceptButton = btn;
    }
}
