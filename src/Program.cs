using System.Threading;
using System.Windows.Forms;

namespace StockBar;

static class Program
{
    [STAThread]
    static void Main()
    {
        // 중복 실행 방지 (이미 떠 있으면 그냥 종료)
        using var mutex = new Mutex(true, "StockBar.Tray.SingleInstance", out bool isNew);
        if (!isNew) return;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
