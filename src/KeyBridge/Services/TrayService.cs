using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyBridge.Services
{
    public class TrayService : IDisposable
    {
        private NotifyIcon _notifyIcon;
        private ToolStripMenuItem _toggleItem;
        private Icon _activeIcon;
        private Icon _pausedIcon;
        private bool _disposed;

        public event Action ShowRequested;
        public event Action ToggleGlobalRequested;
        public event Action CheckUpdateRequested;
        public event Action ExitRequested;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public void Initialize(bool initialActive, bool installed = true)
        {
            _activeIcon = CreateTrayIcon(isActive: true);
            _pausedIcon = CreateTrayIcon(isActive: false);

            var menu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("打开 KeyBridge 主界面");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += (s, e) => ShowRequested?.Invoke();

            _toggleItem = new ToolStripMenuItem();
            _toggleItem.Click += (s, e) => ToggleGlobalRequested?.Invoke();

            var updateItem = new ToolStripMenuItem("检查远程更新");
            updateItem.Click += (s, e) => CheckUpdateRequested?.Invoke();

            var exitItem = new ToolStripMenuItem("退出 KeyBridge");
            exitItem.Click += (s, e) => ExitRequested?.Invoke();

            menu.Items.Add(openItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_toggleItem);
            menu.Items.Add(updateItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _notifyIcon = new NotifyIcon
            {
                ContextMenuStrip = menu,
                Visible = true
            };
            _notifyIcon.DoubleClick += (s, e) => ShowRequested?.Invoke();

            UpdateState(initialActive, installed);
        }

        public void UpdateState(bool isActive, bool installed = true)
        {
            if (_notifyIcon == null) return;
            isActive &= installed;
            _notifyIcon.Icon = isActive ? _activeIcon : _pausedIcon;
            _notifyIcon.Text = !installed ? "KeyBridge - 键盘监听失败" : isActive
                ? "KeyBridge - 全局映射运行中"
                : "KeyBridge - 映射已暂停";

            if (_toggleItem != null)
            {
                _toggleItem.Text = !installed ? "重试键盘监听" : isActive ? "暂停全局映射" : "恢复全局映射";
                _toggleItem.Checked = isActive;
            }
        }

        public void ShowNotification(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
        {
            if (_notifyIcon == null) return;
            try
            {
                _notifyIcon.ShowBalloonTip(2500, title, message, icon);
            }
            catch { }
        }

        private static Icon CreateTrayIcon(bool isActive)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color c1 = isActive ? Color.FromArgb(59, 130, 246) : Color.FromArgb(100, 116, 139);
                Color c2 = isActive ? Color.FromArgb(79, 70, 229) : Color.FromArgb(71, 85, 105);

                using (var path = CreateRoundedRect(2, 2, 28, 28, 7))
                using (var brush = new LinearGradientBrush(new Rectangle(2, 2, 28, 28), c1, c2, 45f))
                {
                    g.FillPath(brush, path);
                }

                using (var p1 = CreateRoundedRect(6, 7, 10, 10, 2.5f))
                using (var p2 = CreateRoundedRect(16, 15, 10, 10, 2.5f))
                using (var white = new SolidBrush(Color.FromArgb(245, 255, 255, 255)))
                using (var soft = new SolidBrush(Color.FromArgb(220, 191, 219, 254)))
                {
                    g.FillPath(white, p1);
                    g.FillPath(soft, p2);
                }

                // Small status indicator dot at bottom-left
                Color dotColor = isActive ? Color.FromArgb(52, 211, 153) : Color.FromArgb(251, 191, 36);
                using (var dotBrush = new SolidBrush(dotColor))
                using (var dotBorder = new Pen(Color.FromArgb(220, 15, 23, 42), 1.2f))
                {
                    g.FillEllipse(dotBrush, 4, 21, 7, 7);
                    g.DrawEllipse(dotBorder, 4, 21, 7, 7);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            float d = r * 2f;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
            _activeIcon?.Dispose();
            _pausedIcon?.Dispose();
        }
    }
}
