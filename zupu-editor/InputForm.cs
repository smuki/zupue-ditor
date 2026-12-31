using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace ZupuEditor;

/// <summary>通用输入对话框：文本 / 整数 / 键入 OK 确认。用于新增族员、重算世代、删除确认等。</summary>
public sealed class InputForm : Form
{
    private readonly TextBox _txt;
    private readonly Label _lblPrompt;
    private readonly Func<string, string> _validate;
    private readonly Button _btnOk, _btnCancel;

    private InputForm(string title, string prompt, string defaultValue, bool multiline, Func<string, string> validate, bool numeric, bool okInline = false)
    {
        Theme.StyleForm(this, Theme.FormBack);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 176 + (multiline ? 70 : 0));
        Text = title;
        _validate = validate;

        bool tallLabel = multiline || okInline;
        _lblPrompt = new Label
        {
            Text = prompt,
            Location = new Point(22, 16),
            Size = new Size(436, tallLabel ? 76 : 46),
            Font = Theme.Ui(9.5f),
            ForeColor = Theme.TextColor,
            BackColor = Color.Transparent,
            AutoSize = false
        };
        Controls.Add(_lblPrompt);

        int ty = tallLabel ? 96 : 68;
        // 键入 OK 的确认框只需单行输入框；多行仅用于真正的多行文本输入。
        _txt = Theme.TextBox(22, ty, 436, multiline ? 70 : 28, multiline: multiline);
        _txt.Text = defaultValue ?? "";
        if (numeric) _txt.TextAlign = HorizontalAlignment.Left;
        Controls.Add(_txt);

        _btnOk = Theme.DialogButton(Loc.T("ok"), 272, ClientSize.Height - 48, 90, 32, (s, e) => TryAccept(), primary: true);
        _btnCancel = Theme.DialogButton(Loc.T("cancel"), 368, ClientSize.Height - 48, 90, 32, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        Controls.Add(_btnOk);
        Controls.Add(_btnCancel);
        AcceptButton = _btnOk;
        CancelButton = _btnCancel;
        Shown += (s, e) => { _txt.Focus(); _txt.SelectAll(); };
        _txt.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter && !multiline)
            {
                e.SuppressKeyPress = true;
                TryAccept();
            }
        };
        _txt.TextChanged += (s, e) => { if (numeric) _btnOk.Enabled = true; };
    }

    private void TryAccept()
    {
        var error = _validate?.Invoke(_txt.Text);
        if (!string.IsNullOrEmpty(error))
        {
            MessageBox.Show(this, error, Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txt.Focus();
            _txt.SelectAll();
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>询问一个字符串。用户取消返回 null；required=true 时空值会提示并要求重新输入。</summary>
    public static string Ask(Form owner, string title, string prompt, string defaultValue = "", bool required = false)
    {
        using var dlg = new InputForm(title, prompt, defaultValue, false,
            text => required && string.IsNullOrWhiteSpace(text) ? Loc.T("input.required") : null, false);
        return dlg.ShowDialog(owner) == DialogResult.OK ? dlg._txt.Text.Trim() : null;
    }

    /// <summary>询问一个整数（带范围校验）。取消返回 null。</summary>
    public static int? AskInt(Form owner, string title, string prompt, string defaultValue, int min, int max)
    {
        using var dlg = new InputForm(title, prompt, defaultValue, false, text =>
        {
            if (!int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                return Loc.T("input.invalidInt");
            if (v < min || v > max)
                return Loc.T("input.invalidInt");
            return null;
        }, true);
        if (dlg.ShowDialog(owner) != DialogResult.OK) return null;
        return int.TryParse(dlg._txt.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) ? val : null;
    }

    /// <summary>要求键入 OK（大写）确认。返回 true 表示已确认。</summary>
    public static bool AskOK(Form owner, string title, string prompt)
    {
        using var dlg = new InputForm(title, prompt, "", false, text =>
        {
            return string.Equals((text ?? "").Trim(), "OK", StringComparison.Ordinal) ? null : Loc.T("msg.inputOkWrong");
        }, false, okInline: true);
        return dlg.ShowDialog(owner) == DialogResult.OK;
    }
}
