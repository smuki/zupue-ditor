using System.Drawing;
using System.Text;
using System.Windows.Forms;
using ZupuEditor.Data;

namespace ZupuEditor;

/// <summary>消息：数据概况、当前记录时间信息与最近操作记录（tb_CaoZuoRj）。</summary>
public sealed class MessagesForm : Form
{
    private readonly ZupuStore _store;
    private readonly Person _current;
    private readonly TextBox _txt;

    public MessagesForm(ZupuStore store, Person current)
    {
        _store = store;
        _current = current;
        Theme.StyleForm(this, Theme.FormBack);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 560);
        MinimumSize = new Size(620, 380);
        Text = Loc.T("msgbox.title");

        _txt = Theme.TextBox(14, 14, ClientSize.Width - 28, ClientSize.Height - 76, readOnly: true, multiline: true);
        _txt.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _txt.ScrollBars = ScrollBars.Both;
        _txt.WordWrap = false;
        _txt.Font = Theme.Mono(9.5f);
        _txt.BackColor = Color.White;
        Controls.Add(_txt);

        var btnRefresh = Theme.DialogButton(Loc.T("msgbox.refresh"), 20, ClientSize.Height - 48, 100, 34, (s, e) => RefreshText());
        btnRefresh.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        Controls.Add(btnRefresh);
        var btnClose = Theme.DialogButton(Loc.T("msgbox.close"), ClientSize.Width - 114, ClientSize.Height - 48, 100, 34, (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
        btnClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        Controls.Add(btnClose);
        CancelButton = btnClose;
        AcceptButton = btnClose;

        RefreshText();
    }

    private void RefreshText()
    {
        RefreshTextCore();
        _txt.Select(0, 0);
    }

    private void RefreshTextCore()
    {
        var sb = new StringBuilder();
        try
        {
            var info = _store.Info;
            var roots = _store.Roots().Count();
            int maxGen = _store.People.Count == 0 ? 0 : _store.People.Max(p => p.DaiShu);
            sb.AppendLine(Loc.F("msgbox.info", _store.DatabasePath, _store.People.Count, roots, maxGen, info?.ZpMc ?? "", info?.Txt2 ?? ""));
            var cur = _current != null ? _store.Find(_current.Meid) : null;
            if (cur != null)
            {
                sb.AppendLine();
                sb.AppendLine((string.IsNullOrWhiteSpace(cur.Ming) ? Loc.T("tree.noname") : cur.Ming) + "  ·  ID " + cur.Id + "  ·  " + Loc.T("f.generation") + " " + cur.DaiShu);
                if (!string.IsNullOrWhiteSpace(cur.EDinfo)) sb.AppendLine(Loc.F("msgbox.editInfo", cur.EDinfo));
                sb.AppendLine(Loc.F("msgbox.createTime", ZupuStore.FormatStamp(cur.CJtime)));
                sb.AppendLine(Loc.F("msgbox.editTime", ZupuStore.FormatStamp(cur.EDtime)));
            }
            sb.AppendLine();
            sb.AppendLine("======== " + Loc.T("msgbox.log") + " ========");
            List<OperationLog> logs = null;
            try { logs = _store.Repo.GetOperationLog(200); } catch { }
            if (logs == null || logs.Count == 0)
            {
                sb.AppendLine(Loc.T("msgbox.nolog"));
            }
            else
            {
                foreach (var log in logs.OrderByDescending(l => l.ID))
                {
                    string date = log.Rq > 0 ? FormatRq(log.Rq) : "";
                    sb.AppendLine(Loc.F("msgbox.logItem", date, log.Miaosu ?? ""));
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine(ex.Message);
        }
        _txt.Text = sb.ToString();
    }

    private static string FormatRq(int rq)
    {
        var s = rq.ToString("00000000");
        if (s.Length != 8) return rq.ToString();
        return s.Substring(0, 4) + "-" + s.Substring(4, 2) + "-" + s.Substring(6, 2);
    }
}
