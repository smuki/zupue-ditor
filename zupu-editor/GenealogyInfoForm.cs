using System.Drawing;
using System.Windows.Forms;
using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>族谱信息：编辑 tb_zongpu_info（谱名、姓氏、版本、字辈排行、简介、堂号等）。</summary>
public sealed class GenealogyInfoForm : Form
{
    private readonly ZupuStore _store;
    private readonly TextBox _txtXing, _txtName, _txtBangBen, _txtCjRq, _txtXgRq, _txtCjr, _txtZibei, _txtTxt1, _txtTxt2, _txtTxt3, _txtJianJie;
    private readonly Label _lblZibeiHint;
    private readonly Button _btnSave, _btnCancel;

    public GenealogyInfoForm(ZupuStore store)
    {
        _store = store;
        Theme.StyleForm(this, Theme.FormBack);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        // 适当收窄窗口：标签列 104 + 输入框 406，右侧留 28。
        // 模板头字段（地名/堂号/堂号2）用两排：地名一行，堂号与堂号2 并排一行。
        ClientSize = new Size(560, 628);
        Text = Loc.T("info.title");

        var info = store.Info ?? new ZupuInfo { ZpID = "1" };

        // 统一网格：标签右对齐到 x=118（宽 104），所有输入框从 x=126 开始、宽 406。
        // 修改日期放到最下方（族谱简介之后）；创建日期单独一行，避免与标签重叠。
        const int LabelX = 14, LabelW = 104, BoxX = 126, BoxW = 406;
        int y = 18;
        _txtXing = AddRow("info.xing", ref y, LabelX, LabelW, BoxX, BoxW);
        _txtName = AddRow("info.name", ref y, LabelX, LabelW, BoxX, BoxW);
        _txtBangBen = AddRow("info.bangben", ref y, LabelX, LabelW, BoxX, BoxW);
        _txtCjRq = AddRow("info.cjrq", ref y, LabelX, LabelW, BoxX, BoxW);
        _txtCjr = AddRow("info.cjr", ref y, LabelX, LabelW, BoxX, BoxW);

        // 字辈排行（多行）
        var l = Theme.Label(Loc.T("info.zibei"), LabelX, y + 4, LabelW, 26, align: ContentAlignment.MiddleRight);
        Controls.Add(l);
        _txtZibei = Theme.TextBox(BoxX, y, BoxW, 60, multiline: true);
        Controls.Add(_txtZibei);
        y += 64;
        _lblZibeiHint = new Label
        {
            Text = Loc.T("info.zibeiHint"), Location = new Point(BoxX, y), Size = new Size(BoxW, 20),
            Font = Theme.Ui(8.5f), ForeColor = Theme.MutedText, BackColor = Color.Transparent, AutoSize = false
        };
        Controls.Add(_lblZibeiHint);
        y += 26;

        // 模板头字段两排：地名独占一行；堂号、堂号2 并排一行（原为三行）。
        _txtTxt1 = AddRow("info.txt1", ref y, LabelX, LabelW, BoxX, BoxW);
        {
            const int leftBoxW = 190, rightLabelX = 322, rightLabelW = 64, rightBoxX = 390, rightBoxW = 142;
            var l2 = Theme.Label(Loc.T("info.txt2"), LabelX, y, LabelW, 26, align: ContentAlignment.MiddleRight);
            Controls.Add(l2);
            _txtTxt2 = Theme.TextBox(BoxX, y, leftBoxW, 26);
            Controls.Add(_txtTxt2);
            var l3 = Theme.Label(Loc.T("info.txt3"), rightLabelX, y, rightLabelW, 26, align: ContentAlignment.MiddleRight);
            Controls.Add(l3);
            _txtTxt3 = Theme.TextBox(rightBoxX, y, rightBoxW, 26);
            Controls.Add(_txtTxt3);
            y += 32;
        }

        // 族谱简介（多行）
        var lb = Theme.Label(Loc.T("info.jianjie"), LabelX, y + 4, LabelW, 26, align: ContentAlignment.MiddleRight);
        Controls.Add(lb);
        _txtJianJie = Theme.TextBox(BoxX, y, BoxW, 190, multiline: true);
        Controls.Add(_txtJianJie);
        y += 196;

        // 修改日期放在最下方（简介之后、按钮上方）
        _txtXgRq = AddRow("info.xgrq", ref y, LabelX, LabelW, BoxX, BoxW);

        _btnSave = Theme.DialogButton(Loc.T("save"), BoxX + BoxW - 198, ClientSize.Height - 48, 96, 34, (s, e) => DoSave(), primary: true);
        _btnSave.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _btnCancel = Theme.DialogButton(Loc.T("cancel"), BoxX + BoxW - 96, ClientSize.Height - 48, 96, 34, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        _btnCancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        Controls.Add(_btnSave);
        Controls.Add(_btnCancel);
        AcceptButton = _btnSave;
        CancelButton = _btnCancel;

        _txtXing.Text = info.Xing ?? "";
        _txtName.Text = info.ZpMc ?? "";
        _txtBangBen.Text = info.BangBen ?? "";
        _txtCjRq.Text = info.CjRq ?? "";
        _txtXgRq.Text = info.XgRq ?? "";
        _txtCjr.Text = info.CjR ?? "";
        _txtZibei.Text = info.ZiBeiPaiHang ?? "";
        _txtTxt1.Text = info.Txt1 ?? "";
        _txtTxt2.Text = info.Txt2 ?? "";
        _txtTxt3.Text = info.Txt3 ?? "";
        _txtJianJie.Text = info.ZpJianJie ?? "";
        Shown += (s, e) => _txtName.Focus();
    }

    private TextBox AddRow(string key, ref int y, int labelX, int labelW, int boxX, int boxW)
    {
        var l = Theme.Label(Loc.T(key), labelX, y, labelW, 26, align: ContentAlignment.MiddleRight);
        Controls.Add(l);
        var t = Theme.TextBox(boxX, y, boxW, 26);
        Controls.Add(t);
        y += 32;
        return t;
    }

    private void DoSave()
    {
        if (string.IsNullOrWhiteSpace(_txtName.Text))
        {
            MessageBox.Show(this, Loc.T("info.nameRequired"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtName.Focus();
            return;
        }
        try
        {
            var info = _store.Info ?? new ZupuInfo { ZpID = "1" };
            info.Xing = _txtXing.Text.Trim();
            info.ZpMc = _txtName.Text.Trim();
            info.BangBen = _txtBangBen.Text.Trim();
            info.CjRq = _txtCjRq.Text.Trim();
            info.XgRq = _txtXgRq.Text.Trim();
            info.CjR = _txtCjr.Text.Trim();
            info.ZiBeiPaiHang = _txtZibei.Text.Trim();
            info.Txt1 = _txtTxt1.Text.Trim();
            info.Txt2 = _txtTxt2.Text.Trim();
            info.Txt3 = _txtTxt3.Text.Trim();
            info.ZpJianJie = _txtJianJie.Text;
            _store.Repo.SaveInfo(info);
            _store.Reload();
            MessageBox.Show(this, Loc.T("info.saved"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
