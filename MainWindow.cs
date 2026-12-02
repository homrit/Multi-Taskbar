using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;
using Rectangle = System.Drawing.Rectangle;

namespace Win7AeroTaskbar
{
    public class MainWindow : Window
    {
        private readonly StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock clock = new TextBlock { Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly ContextMenu menu = new ContextMenu();
        private bool showAll = true;
        private Screen target;
        private IntPtr handle;
        private const int BAR_HEIGHT = 40;

        public MainWindow()
        {
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            AllowsTransparency = false; Background = Brushes.Transparent;
            BuildUi();
            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;
            timer.Interval = TimeSpan.FromMilliseconds(900);
            timer.Tick += delegate { RefreshWindows(); UpdateClock(); CheckDisplay(); };
        }

        private void BuildUi()
        {
            DockPanel root = new DockPanel();
            root.LastChildFill = true;
            Border surface = new Border { Background = new SolidColorBrush(Color.FromArgb(25, 20, 25, 35)), BorderBrush = new SolidColorBrush(Color.FromArgb(90, 220, 230, 245)), BorderThickness = new Thickness(0, 1, 0, 0) };
            DockPanel.SetDock(clock, Dock.Right);
            root.Children.Add(clock);
            root.Children.Add(new ScrollViewer { Content = buttons, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
            surface.Child = root; Content = surface;
            MenuItem modeAll = new MenuItem { Header = "Показывать все окна", IsCheckable = true, IsChecked = true };
            MenuItem modeLocal = new MenuItem { Header = "Только окна этого монитора", IsCheckable = true };
            modeAll.Click += delegate { showAll = true; modeAll.IsChecked = true; modeLocal.IsChecked = false; RefreshWindows(); };
            modeLocal.Click += delegate { showAll = false; modeAll.IsChecked = false; modeLocal.IsChecked = true; RefreshWindows(); };
            MenuItem refresh = new MenuItem { Header = "Обновить" }; refresh.Click += delegate { PlaceOnScreen(); RefreshWindows(); };
            MenuItem exit = new MenuItem { Header = "Выход" }; exit.Click += delegate { Close(); };
            menu.Items.Add(modeAll); menu.Items.Add(modeLocal); menu.Items.Add(new Separator()); menu.Items.Add(refresh); menu.Items.Add(exit);
            ContextMenu = menu;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            PlaceOnScreen(); RefreshWindows(); UpdateClock(); timer.Start();
        }
        private void OnSourceInitialized(object sender, EventArgs e)
        {
            handle = new WindowInteropHelper(this).Handle;
            bool composition = false;
            if (Native.DwmIsCompositionEnabled(out composition) == 0 && composition)
            {
                Native.MARGINS m = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(handle, ref m);
                Native.DWM_BLURBEHIND blur = new Native.DWM_BLURBEHIND { dwFlags = 1, fEnable = true, hRgnBlur = IntPtr.Zero, fTransitionOnMaximized = false };
                Native.DwmEnableBlurBehindWindow(handle, ref blur);
            }
        }
        private void PlaceOnScreen()
        {
            Screen[] screens = Screen.AllScreens;
            Screen primary = Screen.PrimaryScreen;
            target = screens.FirstOrDefault(s => !s.Primary) ?? primary;
            if (target == null) return;
            Rectangle area = target.WorkingArea;
            Left = area.Left; Top = area.Bottom - BAR_HEIGHT; Width = area.Width; Height = BAR_HEIGHT;
            if (handle != IntPtr.Zero) Native.SetWindowPos(handle, Native.HWND_TOPMOST, area.Left, area.Bottom - BAR_HEIGHT, area.Width, BAR_HEIGHT, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }
        private void CheckDisplay()
        {
            Screen next = Screen.AllScreens.FirstOrDefault(s => !s.Primary) ?? Screen.PrimaryScreen;
            if (next != null && target != null && next.DeviceName != target.DeviceName) PlaceOnScreen();
        }
        private void UpdateClock() { clock.Text = DateTime.Now.ToString("HH:mm  dd.MM.yyyy"); }

        private void RefreshWindows()
        {
            if (target == null) return;
            List<WindowInfo> found = new List<WindowInfo>();
            Native.EnumWindows(delegate(IntPtr hwnd, IntPtr lparam)
            {
                if (hwnd == handle || !Native.IsWindowVisible(hwnd)) return true;
                int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero && (ex & Native.WS_EX_APPWINDOW) == 0) return true;
                int len = Native.GetWindowTextLength(hwnd); if (len <= 0) return true;
                StringBuilder title = new StringBuilder(len + 1); Native.GetWindowText(hwnd, title, title.Capacity);
                string caption = title.ToString().Trim(); if (caption.Length == 0) return true;
                Native.RECT r; if (!Native.GetWindowRect(hwnd, out r)) return true;
                int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
                bool onThis = target.Bounds.Contains(cx, cy);
                if (showAll || onThis) found.Add(new WindowInfo { Handle = hwnd, Title = caption, Minimized = Native.IsIconic(hwnd) });
                return true;
            }, IntPtr.Zero);
            found = found.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            buttons.Children.Clear();
            foreach (WindowInfo w in found)
            {
                Button b = new Button { Content = w.Title, Tag = w.Handle, ToolTip = w.Title, Height = 32, MinWidth = 75, MaxWidth = 190, Margin = new Thickness(2, 2, 1, 2), Padding = new Thickness(9, 0, 9, 0), Foreground = Brushes.White, Background = new SolidColorBrush(w.Minimized ? Color.FromArgb(55, 10, 15, 25) : Color.FromArgb(105, 75, 95, 120)), BorderBrush = new SolidColorBrush(Color.FromArgb(95, 220, 230, 245)), BorderThickness = new Thickness(1), FontSize = 12 };
                b.Click += delegate { IntPtr h = (IntPtr)((Button)b).Tag; if (Native.IsIconic(h)) Native.ShowWindowAsync(h, Native.SW_RESTORE); Native.SetForegroundWindow(h); };
                buttons.Children.Add(b);
            }
        }
        private class WindowInfo { public IntPtr Handle; public string Title; public bool Minimized; }
    }
}
