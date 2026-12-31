using System.Drawing;
using System.Text;
using System.Windows.Forms;
using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>个人名片：展示当前族员的资料，可复制为纯文本。</summary>
public sealed class CardForm : Form
{
    private readonly Person _p;
    private readonly List<string> _copyLines = new();

    public CardForm(Person p)
    {
        _p = p;
        Theme.StyleForm(this, Color.FromArgb(245, 243, 238));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(680, 690);
        Text = Loc.T("card.title");

        var name = string.IsNullOrWhiteSpace(p.Ming) ? Loc.T("tree.noname") : p.Ming;
        var marker = p.IsSpouse ? Loc.T("tree.marker.spouse") : (p.UpGx == 2 ? Loc.T("tree.marker.female") : Loc.T("tree.marker.male"));

        // 顶部色带
        var head = new Panel { Location = new Point(0, 0), Size = new Size(680, 84), BackColor = Theme.BrandColor };
        Controls.Add(head);
        var lblName = new Label
        {
            Text = marker + "  " + name, Location = new Point(30, 16), AutoSize = true,
            Font = Theme.Ui(20f, FontStyle.Bold), ForeColor = Color.White, BackColor = Color.Transparent
        };
        head.Controls.Add(lblName);
        var lblSub = new Label
        {
            Text = Loc.T("app.brand") + "  ·  " + Loc.T("card.title"), Location = new Point(32, 54), AutoSize = true,
            Font = Theme.Ui(9f), ForeColor = Color.FromArgb(238, 224, 208), BackColor = Color.Transparent
        };
        head.Controls.Add(lblSub);

        // 照片位
        var photo = new Panel { Location = new Point(538, 100), Size = new Size(112, 140), BackColor = Color.FromArgb(228, 226, 220), BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(photo);
        var lblPhoto = new Label
        {
            Text = Loc.T("card.noPhoto"), Location = new Point(0, 0), Size = new Size(110, 138),
            TextAlign = ContentAlignment.MiddleCenter, Font = Theme.Ui(8.5f), ForeColor = Theme.MutedText, BackColor = Color.Transparent
        };
        photo.Controls.Add(lblPhoto);

        var rel = p.UpGx == 0 ? Loc.T("rel.spouse") : (p.UpGx == 2 ? Loc.T("rel.female") : Loc.T("rel.male"));
        int y = 104;
        AddField("f.zihao", p.ZiHao, ref y);
        AddField("card.generation", p.DaiShu.ToString(), ref y);
        AddField("card.rank", p.PaiHang.ToString(), ref y);
        AddField("card.relation", rel, ref y);
        AddField("card.birth", JoinDate(p.ShengRiA, p.ShengRiB), ref y);
        AddField("card.death", JoinDeath(p), ref y);
        AddField("card.residence", p.JuDi, ref y);
        AddField("card.job", p.ZhiYe, ref y);
        AddField("card.burial", p.ZangDi, ref y);

        // 多行文本区
        int my = 356;
        AddMulti("card.personal", p.GrXX, ref my, 44);
        AddMulti("card.bio", p.JianJie, ref my, 96);
        AddMulti("card.note", p.XiaoZhu, ref my, 44);

        var btnCopy = Theme.DialogButton(Loc.T("card.copy"), 30, ClientSize.Height - 50, 130, 34, (s, e) => CopyCard());
        btnCopy.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        Controls.Add(btnCopy);
        var btnClose = Theme.DialogButton(Loc.T("card.close"), 558, ClientSize.Height - 50, 92, 34, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        Controls.Add(btnClose);
        AcceptButton = btnClose;
        CancelButton = btnClose;
    }

    private static string JoinDate(double year, string lunar)
    {
        var parts = new List<string>();
        var d = ZupuStore.FormatDate(year);
        var t = ZupuStore.FormatTime(year);
        if (d.Length > 0) parts.Add(d + (t.Length > 0 ? " " + t : ""));
        else if (t.Length > 0) parts.Add(t);
        if (!string.IsNullOrWhiteSpace(lunar)) parts.Add(lunar.Trim());
        return parts.Count == 0 ? "" : string.Join("  ·  ", parts);
    }

    private static string JoinDeath(Person p)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(p.MoTxt)) parts.Add(p.MoTxt.Trim());
        var d = ZupuStore.FormatDate(p.MoRiA);
        var t = ZupuStore.FormatTime(p.MoRiA);
        if (d.Length > 0) parts.Add(d + (t.Length > 0 ? " " + t : ""));
        else if (t.Length > 0) parts.Add(t);
        if (!string.IsNullOrWhiteSpace(p.MoRiB)) parts.Add(p.MoRiB.Trim());
        return parts.Count == 0 ? "" : string.Join("  ·  ", parts);
    }

    private void AddField(string key, string value, ref int y)
    {
        var lbl = Theme.Label(Loc.T(key), 30, y, 96, 26, Theme.Ui(9f, FontStyle.Bold), Theme.MutedText);
        Controls.Add(lbl);
        var val = Theme.Label(string.IsNullOrWhiteSpace(value) ? Loc.T("card.empty") : value, 132, y, 390, 26);
        val.AutoSize = false;
        val.AutoEllipsis = true;
        Controls.Add(val);
        _copyLines.Add(Loc.T(key).TrimEnd(':', '：') + "：" + (string.IsNullOrWhiteSpace(value) ? Loc.T("card.empty") : value));
        y += 28;
    }

    private void AddMulti(string key, string value, ref int y, int h)
    {
        var lbl = Theme.Label(Loc.T(key), 30, y, 200, 24, Theme.Ui(9f, FontStyle.Bold), Theme.MutedText);
        Controls.Add(lbl);
        y += 26;
        var box = Theme.TextBox(30, y, 620, h, readOnly: true, multiline: true);
        box.Text = string.IsNullOrWhiteSpace(value) ? "" : value;
        box.TabStop = false;
        Controls.Add(box);
        _copyLines.Add(Loc.T(key).TrimEnd(':', '：') + "：" + (string.IsNullOrWhiteSpace(value) ? Loc.T("card.empty") : value.Replace("\r\n", " / ").Replace("\n", " / ")));
        y += h + 10;
    }

    private void CopyCard()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine(_copyLines[0]);
            for (int i = 1; i < _copyLines.Count; i++) sb.AppendLine(_copyLines[i]);
            sb.AppendLine();
            sb.AppendLine(Loc.T("card.footer"));
            Clipboard.SetText(sb.ToString());
            MessageBox.Show(this, Loc.T("card.copied"), Loc.T("notice"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Loc.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
