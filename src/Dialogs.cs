using System.Drawing;
using System.Windows.Forms;

namespace StockBar;

/// <summary>작은 대화상자 모음 (WinForms 기본 제공 InputBox가 없어 직접 구현).</summary>
static class Dialogs
{
    static Icon? _appIcon;
    public static Icon? AppIcon
    {
        get
        {
            if (_appIcon == null)
            {
                var p = Path.Combine(AppContext.BaseDirectory, "icon.png");
                try { if (File.Exists(p)) using (var bmp = new Bitmap(p)) _appIcon = Icon.FromHandle(bmp.GetHicon()); }
                catch { }
            }
            return _appIcon;
        }
    }

    /// <summary>한 줄 입력. 취소하면 null.</summary>
    public static string? Prompt(string title, string message, string initial = "")
    {
        using var form = BaseForm(title, 360, 170);
        var lbl = new Label { Left = 12, Top = 12, Width = 330, Height = 48, Text = message };
        var box = new TextBox { Left = 12, Top = 64, Width = 330, Text = initial };
        var ok = new Button { Text = "확인", Left = 174, Top = 96, Width = 80, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 262, Top = 96, Width = 80, DialogResult = DialogResult.Cancel };
        form.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        form.AcceptButton = ok; form.CancelButton = cancel;
        box.Select();
        return form.ShowDialog() == DialogResult.OK ? box.Text.Trim() : null;
    }

    /// <summary>안내 메시지.</summary>
    public static void Info(string title, string message)
        => MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    /// <summary>API 키 설정 창. 저장하면 (appkey, appsecret) 반환, 취소면 null.</summary>
    public static (string appkey, string appsecret)? Setup(string initKey = "", string initSecret = "")
    {
        using var form = BaseForm("LS증권 API 키 설정", 460, 250);
        var info = new Label
        {
            Left = 14, Top = 12, Width = 430, Height = 60,
            Text = "LS증권 OpenAPI 의 APP KEY / APP SECRET 을 입력하세요.\n" +
                   "(LS증권 홈페이지 > OpenAPI 에서 발급)\n" +
                   "저장 위치: " + Config.ConfigFile,
        };
        var l1 = new Label { Left = 14, Top = 80, Width = 90, Text = "APP KEY" };
        var t1 = new TextBox { Left = 110, Top = 78, Width = 330, Text = initKey };
        var l2 = new Label { Left = 14, Top = 116, Width = 90, Text = "APP SECRET" };
        var t2 = new TextBox { Left = 110, Top = 114, Width = 330, Text = initSecret };
        var ok = new Button { Text = "저장", Left = 270, Top = 160, Width = 80, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 358, Top = 160, Width = 80, DialogResult = DialogResult.Cancel };
        form.Controls.AddRange(new Control[] { info, l1, t1, l2, t2, ok, cancel });
        form.AcceptButton = ok; form.CancelButton = cancel;
        t1.Select();

        if (form.ShowDialog() != DialogResult.OK) return null;
        var k = t1.Text.Trim();
        var s = t2.Text.Trim();
        if (k.Length == 0 || s.Length == 0) return null;
        return (k, s);
    }

    /// <summary>긴 텍스트(진단 응답 등)를 스크롤+복사 가능한 창으로 표시.</summary>
    public static void TextViewer(string title, string text)
    {
        using var form = BaseForm(title, 560, 460);
        var box = new TextBox
        {
            Left = 8, Top = 8, Width = 536, Height = 408,
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new Font("Consolas", 9f), Text = text,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        form.Controls.Add(box);
        box.Select(0, 0);
        form.ShowDialog();
    }

    static Form BaseForm(string title, int w, int h)
    {
        var f = new Form
        {
            Text = title,
            Width = w,
            Height = h,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = true,
            TopMost = true,
            Font = new Font("Segoe UI", 9f),
        };
        if (AppIcon != null) f.Icon = AppIcon;
        return f;
    }
}
