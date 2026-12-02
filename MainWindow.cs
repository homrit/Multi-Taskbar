using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using Screen = System.Windows.Forms.Screen;
using Rectangle = System.Drawing.Rectangle;

namespace Win7AeroTaskbar
{
    public class MainWindow : Window
    {
        private readonly StackPanel buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        private readonly TextBlock clock = new TextBlock
        {
            Foreground = Brushes.White,
            FontSize = 13,
            Margin = new Thickness(12, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly ContextMenu menu = new ContextMenu();
        private readonly Dictionary<string, ImageSource> iconCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<IntPtr, Button> buttonMap = new Dictionary<IntPtr, Button>();
        private readonly List<IntPtr> currentOrder = new List<IntPtr>();
        private bool showAll = true;
        private Screen target;
        private IntPtr handle;
        private bool appBarRegistered;
        private bool positioning;
        private const int BAR_HEIGHT = 40;
        private const int APPBAR_CALLBACK = 0x8000 + 0x31;

        public MainWindow()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = false;
            Background = Brushes.Transparent;
            target = GetTargetScreen();
            BuildUi();
            Loaded += OnLoaded;
            SourceInitialized += OnSourceInitialized;
            timer.Interval = TimeSpan.FromMilliseconds(900);
            timer.Tick += delegate { RefreshWindows(); UpdateClock(); CheckDisplay(); };
            Closing += delegate { timer.Stop(); RemoveAppBar(); };
        }

        private static Screen GetTargetScreen()
        {
            Screen[] screens = Screen.AllScreens;
            return screens.FirstOrDefault(s => !s.Primary) ?? Screen.PrimaryScreen;
        }

        private void BuildUi()
        {
            DockPanel root = new DockPanel { LastChildFill = true, ClipToBounds = true };
            Border surface = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(25, 20, 25, 35)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 220, 230, 245)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                ClipToBounds = true
            };
            DockPanel.SetDock(clock, Dock.Right);
            root.Children.Add(clock);
            // No visible ScrollViewer: icons remain compact and no scrollbar covers the bar.
            root.Children.Add(buttons);
            surface.Child = root;
            Content = surface;

            MenuItem modeAll = new MenuItem { Header = "Показывать все окна", IsCheckable = true, IsChecked = true };
            MenuItem modeLocal = new MenuItem { Header = "Только окна этого монитора", IsCheckable = true };
            modeAll.Click += delegate { showAll = true; modeAll.IsChecked = true; modeLocal.IsChecked = false; RefreshWindows(); };
            modeLocal.Click += delegate { showAll = false; modeAll.IsChecked = false; modeLocal.IsChecked = true; RefreshWindows(); };
            MenuItem refresh = new MenuItem { Header = "Обновить" };
            refresh.Click += delegate { target = GetTargetScreen(); PositionAppBar(); RefreshWindows(); };
            MenuItem exit = new MenuItem { Header = "Выход" };
            exit.Click += delegate { Close(); };
            menu.Items.Add(modeAll);
            menu.Items.Add(modeLocal);
            menu.Items.Add(new Separator());
            menu.Items.Add(refresh);
            menu.Items.Add(exit);
            ContextMenu = menu;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!appBarRegistered) RegisterAppBar();
            PositionAppBar();
            RefreshWindows();
            UpdateClock();
            timer.Start();
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            handle = new WindowInteropHelper(this).Handle;
            HwndSource source = HwndSource.FromHwnd(handle);
            if (source != null) source.AddHook(WindowProc);

            bool composition = false;
            if (Native.DwmIsCompositionEnabled(out composition) == 0 && composition)
            {
                Native.MARGINS margins = new Native.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(handle, ref margins);
                Native.DWM_BLURBEHIND blur = new Native.DWM_BLURBEHIND
                {
                    dwFlags = 1,
                    fEnable = true,
                    hRgnBlur = IntPtr.Zero,
                    fTransitionOnMaximized = false
                };
                Native.DwmEnableBlurBehindWindow(handle, ref blur);
            }
            RegisterAppBar();
        }

        private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == APPBAR_CALLBACK && wParam.ToInt32() == Native.ABN_POSCHANGED)
            {
                PositionAppBar();
            }
            else if (msg == Native.WM_DISPLAYCHANGE)
            {
                CheckDisplay();
            }
            return IntPtr.Zero;
        }

        private Native.APPBARDATA CreateAppBarData()
        {
            Native.APPBARDATA data = new Native.APPBARDATA();
            data.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
            data.hWnd = handle;
            data.uCallbackMessage = APPBAR_CALLBACK;
            data.uEdge = Native.ABE_BOTTOM;
            return data;
        }

        private void RegisterAppBar()
        {
            if (handle == IntPtr.Zero || appBarRegistered) return;
            Native.APPBARDATA data = CreateAppBarData();
            appBarRegistered = Native.SHAppBarMessage(Native.ABM_NEW, ref data) != IntPtr.Zero;
            if (appBarRegistered) PositionAppBar();
        }

        private void RemoveAppBar()
        {
            if (!appBarRegistered || handle == IntPtr.Zero) return;
            Native.APPBARDATA data = CreateAppBarData();
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
            appBarRegistered = false;
        }

        private void PositionAppBar()
        {
            if (positioning || handle == IntPtr.Zero || target == null) return;
            positioning = true;
            try
            {
                if (!appBarRegistered) RegisterAppBar();
                Rectangle bounds = target.Bounds;
                int height = Math.Min(BAR_HEIGHT, bounds.Height);
                Native.APPBARDATA data = CreateAppBarData();
                data.rc.Left = bounds.Left;
                data.rc.Right = bounds.Right;
                data.rc.Top = bounds.Bottom - height;
                data.rc.Bottom = bounds.Bottom;

                Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref data);
                // Keep the requested thickness after the shell has selected the available bottom edge.
                data.rc.Top = data.rc.Bottom - height;
                Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);

                Native.SetWindowPos(handle, Native.HWND_TOPMOST,
                    data.rc.Left, data.rc.Top,
                    data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top,
                    Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
                Native.SHAppBarMessage(Native.ABM_WINDOWPOSCHANGED, ref data);
            }
            finally { positioning = false; }
        }

        private void CheckDisplay()
        {
            Screen next = GetTargetScreen();
            if (next == null) return;
            if (target == null || next.DeviceName != target.DeviceName || !next.Bounds.Equals(target.Bounds))
            {
                target = next;
                PositionAppBar();
                RefreshWindows();
            }
        }

        private void UpdateClock()
        {
            clock.Text = DateTime.Now.ToString("HH:mm  dd.MM.yyyy");
        }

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
                int len = Native.GetWindowTextLength(hwnd);
                if (len <= 0) return true;
                StringBuilder title = new StringBuilder(len + 1);
                Native.GetWindowText(hwnd, title, title.Capacity);
                string caption = title.ToString().Trim();
                if (caption.Length == 0) return true;
                Native.RECT rect;
                if (!Native.GetWindowRect(hwnd, out rect)) return true;
                int cx = (rect.Left + rect.Right) / 2;
                int cy = (rect.Top + rect.Bottom) / 2;
                bool onThis = target.Bounds.Contains(cx, cy);
                if (showAll || onThis)
                    found.Add(new WindowInfo { Handle = hwnd, Title = caption, Minimized = Native.IsIconic(hwnd) });
                return true;
            }, IntPtr.Zero);

            found = found.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            List<IntPtr> newOrder = found.Select(w => w.Handle).ToList();
            bool same = newOrder.Count == currentOrder.Count && !newOrder.Where((h, i) => h != currentOrder[i]).Any();
            if (same)
            {
                foreach (WindowInfo w in found)
                {
                    Button existing;
                    if (buttonMap.TryGetValue(w.Handle, out existing))
                        existing.Opacity = w.Minimized ? 0.62 : 1.0;
                }
                return;
            }

            buttons.Children.Clear();
            buttonMap.Clear();
            currentOrder.Clear();
            foreach (WindowInfo w in found)
            {
                Button b = new Button
                {
                    Content = new Image
                    {
                        Source = GetWindowIcon(w.Handle),
                        Width = 24,
                        Height = 24,
                        Stretch = Stretch.Uniform
                    },
                    Tag = w.Handle,
                    ToolTip = w.Title,
                    Height = 34,
                    Width = 36,
                    MinWidth = 36,
                    MaxWidth = 36,
                    Margin = new Thickness(1, 2, 1, 2),
                    Padding = new Thickness(0),
                    Foreground = Brushes.White,
                    Background = new SolidColorBrush(w.Minimized ? Color.FromArgb(45, 10, 15, 25) : Color.FromArgb(95, 75, 95, 120)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(75, 220, 230, 245)),
                    BorderThickness = new Thickness(1),
                    Opacity = w.Minimized ? 0.62 : 1.0,
                    Focusable = false
                };
                ToolTipService.SetInitialShowDelay(b, 350);
                ToolTipService.SetShowDuration(b, 10000);
                b.Click += delegate
                {
                    IntPtr window = (IntPtr)((Button)b).Tag;
                    if (Native.IsIconic(window)) Native.ShowWindowAsync(window, Native.SW_RESTORE);
                    Native.SetForegroundWindow(window);
                };
                buttons.Children.Add(b);
                buttonMap[w.Handle] = b;
                currentOrder.Add(w.Handle);
            }
        }

        private ImageSource GetWindowIcon(IntPtr hwnd)
        {
            string path = GetWindowExecutablePath(hwnd);
            if (!String.IsNullOrEmpty(path))
            {
                ImageSource cached;
                if (iconCache.TryGetValue(path, out cached)) return cached;
                Native.SHFILEINFO info = new Native.SHFILEINFO();
                IntPtr result = Native.SHGetFileInfo(path, 0, ref info,
                    (uint)Marshal.SizeOf(typeof(Native.SHFILEINFO)), Native.SHGFI_ICON | Native.SHGFI_SMALLICON);
                if (result != IntPtr.Zero && info.hIcon != IntPtr.Zero)
                {
                    ImageSource source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    source.Freeze();
                    Native.DestroyIcon(info.hIcon);
                    iconCache[path] = source;
                    return source;
                }
            }
            ImageSource fallback = Imaging.CreateBitmapSourceFromHIcon(System.Drawing.SystemIcons.Application.Handle,
                Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
            fallback.Freeze();
            return fallback;
        }

        private static string GetWindowExecutablePath(IntPtr hwnd)
        {
            uint processId;
            Native.GetWindowThreadProcessId(hwnd, out processId);
            if (processId == 0) return null;
            IntPtr process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (process == IntPtr.Zero) return null;
            try
            {
                StringBuilder path = new StringBuilder(1024);
                int size = path.Capacity;
                if (Native.QueryFullProcessImageName(process, 0, path, ref size)) return path.ToString();
            }
            finally { Native.CloseHandle(process); }
            return null;
        }

        private class WindowInfo
        {
            public IntPtr Handle;
            public string Title;
            public bool Minimized;
        }
    }
}
