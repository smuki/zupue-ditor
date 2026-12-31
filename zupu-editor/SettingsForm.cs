using System.Drawing;
using System.Windows.Forms;

namespace ZupuEditor;

/// <summary>配置：世系树字号、行距，以及导出 PDF 的正文字体 / 姓名标题字体。</summary>
public sealed class SettingsForm : Form
{
    private readonly ComboBox _cboFont, _cboSpace, _cboPdfBody, _cboPdfName;
    private readonly Button _btnSave, _btnCancel, _btnReset;

    public int FontSize { get; private set; }
    public int LineSpacing { get; private set; }
    public string PdfBodyFont { get; private set; } = "default";
    public string PdfNameFont { get; private set; } = "default";

    public SettingsForm(int fontSize, int lineSpacing, string pdfBodyFont = "default", string pdfNameFont = "default")
    {
        FontSize = Math.Clamp(fontSize, 8, 24);
        LineSpacing = Math.Clamp(lineSpacing, 1, 5);
        PdfBodyFont = PdfFontOptions.Normalize(pdfBodyFont);
        PdfNameFont = PdfFontOptions.Normalize(pdfNameFont);

        Theme.StyleForm(this, Theme.FormBack);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(470, 404);
        Text = Loc.T("settings.title");

        var l1 = Theme.Label(Loc.T("settings.font"), 24, 26, 126, 26, align: ContentAlignment.MiddleRight);
        Controls.Add(l1);
        _cboFont = Theme.Combo(160, 26, 210, editable: false);
        _cboFont.Items.AddRange(new object[] { 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24 });
        // 兼容旧配置/手工改出的非预设字号（如 13）：不要显示为空白，加入列表并选中当前值。
        if (!_cboFont.Items.Contains(FontSize)) _cboFont.Items.Add(FontSize);
        _cboFont.SelectedItem = FontSize;
        Controls.Add(_cboFont);

        var l2 = Theme.Label(Loc.T("settings.space"), 24, 68, 126, 26, align: ContentAlignment.MiddleRight);
        Controls.Add(l2);
        _cboSpace = Theme.Combo(160, 68, 210, editable: false);
        _cboSpace.Items.AddRange(new object[] { 1, 2, 3, 4, 5 });
        _cboSpace.SelectedItem = LineSpacing;
        Controls.Add(_cboSpace);

        // ── 导出 PDF 字体 ────────────────────────────────────────────────
        var pdfTitle = Theme.Label(Loc.T("settings.pdfGroup"), 24, 112, 422, 26);
        pdfTitle.Font = Theme.Ui(10.5f);
        Controls.Add(pdfTitle);

        var l3 = Theme.Label(Loc.T("settings.pdfBody"), 24, 148, 146, 26, align: ContentAlignment.MiddleRight);
        Controls.Add(l3);
        _cboPdfBody = Theme.Combo(180, 148, 266, editable: false);
        FillFontCombo(_cboPdfBody, PdfBodyFont);
        Controls.Add(_cboPdfBody);

        var l4 = Theme.Label(Loc.T("settings.pdfName"), 24, 188, 146, 26, align: ContentAlignment.MiddleRight);
        Controls.Add(l4);
        _cboPdfName = Theme.Combo(180, 188, 266, editable: false);
        FillFontCombo(_cboPdfName, PdfNameFont);
        Controls.Add(_cboPdfName);

        var hint = new Label
        {
            Text = Loc.T("settings.hint"), Location = new Point(24, 230), Size = new Size(422, 74),
            Font = Theme.Ui(9f), ForeColor = Theme.MutedText, BackColor = Color.Transparent, AutoSize = false
        };
        Controls.Add(hint);

        _btnReset = Theme.DialogButton(Loc.T("settings.reset"), 24, 342, 100, 34, (s, e) =>
        {
            _cboFont.SelectedItem = 12;
            _cboSpace.SelectedItem = 2;
            _cboPdfBody.SelectedIndex = 0;
            _cboPdfName.SelectedIndex = 0;
        });
        Controls.Add(_btnReset);

        _btnSave = Theme.DialogButton(Loc.T("save"), 252, 342, 96, 34, (s, e) => AcceptSettings(), primary: true);
        Controls.Add(_btnSave);
        _btnCancel = Theme.DialogButton(Loc.T("cancel"), 354, 342, 96, 34, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        Controls.Add(_btnCancel);
        AcceptButton = _btnSave;
        CancelButton = _btnCancel;
    }

    private static void FillFontCombo(ComboBox cbo, string selectedKey)
    {
        cbo.Items.Clear();
        foreach (var choice in PdfFontOptions.Choices) cbo.Items.Add(choice.Label);
        int index = 0;
        for (int i = 0; i < PdfFontOptions.Choices.Length; i++)
            if (PdfFontOptions.Choices[i].Key == selectedKey) { index = i; break; }
        cbo.SelectedIndex = index;
    }

    private static string SelectedFontKey(ComboBox cbo)
    {
        int index = cbo.SelectedIndex;
        if (index < 0 || index >= PdfFontOptions.Choices.Length) return "default";
        return PdfFontOptions.Choices[index].Key;
    }

    private void AcceptSettings()
    {
        if (_cboFont.SelectedItem is int f) FontSize = f;
        if (_cboSpace.SelectedItem is int s) LineSpacing = s;
        PdfBodyFont = SelectedFontKey(_cboPdfBody);
        PdfNameFont = SelectedFontKey(_cboPdfName);
        DialogResult = DialogResult.OK;
        Close();
    }
}
