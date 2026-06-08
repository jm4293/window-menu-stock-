using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace StockBar;

/// <summary>
/// 윈도우 트레이 아이콘은 작은 정사각형이라 긴 텍스트를 못 넣는다.
/// 대표 시세(첫 항목)의 화살표+등락%를 색으로 그려 아이콘을 만든다.
/// 전체 내용은 NotifyIcon.Text(툴팁)로 보여준다.
/// </summary>
static class TrayIconRenderer
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern bool DestroyIcon(IntPtr handle);

    /// <summary>line1(위), line2(아래) 두 줄을 각각의 색으로 그린다. line2가 null이면 한 줄을 크게.</summary>
    public static Icon Render(string line1, Color color1, string? line2 = null, Color? color2 = null)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap,
            };

            if (line2 == null)
            {
                DrawFitted(g, line1, color1, new RectangleF(0, 0, size, size), sf, 20);
            }
            else
            {
                DrawFitted(g, line1, color1, new RectangleF(0, 0, size, size / 2f), sf, 14);
                DrawFitted(g, line2, color2 ?? color1, new RectangleF(0, size / 2f, size, size / 2f), sf, 14);
            }
        }

        IntPtr hicon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hicon);
            return (Icon)tmp.Clone();
        }
        finally { DestroyIcon(hicon); }
    }

    /// <summary>rect 안에 들어가도록 폰트 크기를 줄여가며 가운데 정렬로 그린다.</summary>
    static void DrawFitted(Graphics g, string text, Color color, RectangleF rect, StringFormat sf, float maxPx)
    {
        if (string.IsNullOrEmpty(text)) return;
        for (float px = maxPx; px >= 7; px -= 1)
        {
            using var font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            var sz = g.MeasureString(text, font);
            if (sz.Width <= rect.Width && sz.Height <= rect.Height + 2 || px <= 7)
            {
                using var brush = new SolidBrush(color);
                g.DrawString(text, font, brush, rect, sf);
                return;
            }
        }
    }

    /// <summary>시세가 없을 때(로딩/에러)용 기본 점 아이콘.</summary>
    public static Icon Placeholder()
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Color.FromArgb(150, 150, 150));
            g.FillEllipse(brush, 8, 8, 16, 16);
        }
        IntPtr hicon = bmp.GetHicon();
        try { using var tmp = Icon.FromHandle(hicon); return (Icon)tmp.Clone(); }
        finally { DestroyIcon(hicon); }
    }
}
