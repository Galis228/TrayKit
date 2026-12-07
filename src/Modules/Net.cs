// Скорость сети: загрузка и отдача.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace TrayKit
{
    class NetModule : Module
    {
        public override string Id { get { return "Net"; } }
        public override string Title { get { return "Сеть"; } }
        public override string Description { get { return "Скорость загрузки и отдачи. Учитываются только подключения с выходом в сеть (с основным шлюзом), чтобы не считать трафик виртуальных адаптеров дважды."; } }

        readonly TrayIcon icon;
        List<NetworkInterface> nics = new List<NetworkInterface>();
        DateTime nicsAt, prevAt;
        long prevRx = -1, prevTx = -1;
        double lastDown, lastUp;
        static readonly Color DefDown = Color.FromArgb(0x4D, 0xD0, 0xE1), DefUp = Color.FromArgb(0xFF, 0xAB, 0x91);

        public NetModule() { icon = NewIcon("Сеть"); }

        protected override void Start() { prevRx = prevTx = -1; nicsAt = DateTime.MinValue; }

        public override void Tick(int sec)
        {
            int interval = I("IntervalSec", 1, 1, 30);
            if (sec % interval != 0) return;

            DateTime now = DateTime.Now;
            if ((now - nicsAt).TotalSeconds >= 30)
            {
                nicsAt = now;
                try
                {
                    nics = NetworkInterface.GetAllNetworkInterfaces().Where(n =>
                        n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Tunnel &&
                        n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
                }
                catch (Exception ex) { Log.Write("Net", ex); }
            }

            long rx = 0, tx = 0;
            foreach (var n in nics)
            {
                try { var st = n.GetIPStatistics(); rx += st.BytesReceived; tx += st.BytesSent; }
                catch { }
            }

            double secs = (now - prevAt).TotalSeconds;
            double down = 0, up = 0;
            if (prevRx >= 0 && secs > 0)
            {
                down = Math.Max(0, (rx - prevRx) / secs);
                up = Math.Max(0, (tx - prevTx) / secs);
            }
            prevRx = rx; prevTx = tx; prevAt = now;
            lastDown = down; lastUp = up;

            string tip = "Сеть ↓ " + Long(down) + "  ↑ " + Long(up);
            switch (S("Mode", "down"))
            {
                case "both": icon.Set2(Short(down), C("DownColor", DefDown), Short(up), C("UpColor", DefUp), tip); break;
                case "up": icon.Set(Short(up), C("UpColor", DefUp), tip); break;
                default: icon.Set(Short(down), C("DownColor", DefDown), tip); break;
            }
        }

        // Компактно для иконки: 0, 85K, 1.2M, 12M, 1.2G
        static string Short(double b)
        {
            double kb = b / 1024;
            if (kb < 1) return "0";
            if (kb < 1000) return Math.Round(kb) + "K";
            double mb = kb / 1024;
            if (mb < 9.95) return mb.ToString("0.0", CultureInfo.InvariantCulture) + "M";
            if (mb < 1000) return Math.Round(mb) + "M";
            return (mb / 1024).ToString("0.0", CultureInfo.InvariantCulture) + "G";
        }

        static string Long(double b)
        {
            double kb = b / 1024;
            if (kb < 1000) return kb.ToString("0", CultureInfo.InvariantCulture) + " КБ/с";
            return (kb / 1024).ToString("0.00", CultureInfo.InvariantCulture) + " МБ/с";
        }

        public override void Flyout(FPage p)
        {
            p.Stat("Сеть", "↓ " + Short(lastDown), C("DownColor", DefDown), "↑ " + Short(lastUp), () => System.Diagnostics.Process.Start("ms-settings:network-status"));
        }

        public override void Settings(Page p)
        {
            p.Choice(K("Mode"), "Показывать в иконке", new[] { "down", "up", "both" }, new[] { "Загрузку", "Отдачу", "Обе (в две строки)" }, "down");
            p.Color(K("DownColor"), "Цвет загрузки", DefDown);
            p.Color(K("UpColor"), "Цвет отдачи", DefUp);
            p.Int(K("IntervalSec"), "Обновление, сек", 1, 30, 1);
        }
    }
}
