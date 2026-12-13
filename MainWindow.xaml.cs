using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.System.Power;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace TepeAda;

public partial class MainWindow : Window
{
    Manager? manager;
    Session? session;
    bool dragging;
    bool compactWhenAppActive;
    // Sadece ada açıkken çalışır; kapalıyken sürgü için hiç işlem yapılmaz
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) };
    // Saat: dakikada iki kez
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly WinEventProc hook;

    public MainWindow()
    {
        InitializeComponent();
        hook = OnForeground;
        Loaded += async (_, _) =>
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 0;
            var h = new WindowInteropHelper(this).Handle;
            // Odak çalmasın, Alt+Tab'da görünmesin
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80);
            SetWinEventHook(3, 3, IntPtr.Zero, hook, 0, 0, 0);
            LoadApps();
            SetupExtras();
            UpdateClock();
            clock.Start();
            manager = await Manager.RequestAsync();
            manager.CurrentSessionChanged += (_, _) => Dispatcher.InvokeAsync(Attach);
            Attach();
        };
        clock.Tick += (_, _) => UpdateClock();
        tick.Tick += (_, _) =>
        {
            UpdateSeek();
            UpdateSystemUsage();
        };
        Island.MouseEnter += (_, _) => Expand(true);
        Island.MouseLeave += (_, _) => { if (!dragging) Expand(false); };
        Island.MouseWheel += (_, e) =>
        {
            byte key = e.Delta > 0 ? (byte)0xAF : (byte)0xAE; // ses aç / kıs
            keybd_event(key, 0, 0, 0);
            keybd_event(key, 0, 2, 0);
        };
        Island.MouseRightButtonUp += (_, _) => Application.Current.Shutdown();
        Seek.PreviewMouseLeftButtonDown += (_, _) => dragging = true;
        Seek.PreviewMouseLeftButtonUp += async (_, _) =>
        {
            dragging = false;
            if (session != null)
                await session.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(Seek.Value).Ticks);
        };
    }

    void Expand(bool open)
    {
        Animate(FrameworkElement.WidthProperty, open ? 650 : IdleWidth);
        Animate(FrameworkElement.HeightProperty, open ? 164 : IdleHeight);
        Tabs.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) ShowPage(false);
        else
        {
            Full.Visibility = TrayPage.Visibility = Visibility.Collapsed;
        }
        Mini.Visibility = open || compactWhenAppActive ? Visibility.Collapsed : Visibility.Visible;
        if (open)
        {
            var b = PowerManager.BatteryStatus == BatteryStatus.NotPresent
                ? "" : $"   Pil %{PowerManager.RemainingChargePercent}";
            Info.Text = DateTime.Now.ToString("d MMMM, HH:mm") + b;
            UpdateSeek();
            UpdateLiveCards();
            tick.Start();
        }
        else tick.Stop();
    }

    double IdleWidth => compactWhenAppActive ? 84 : 200;
    double IdleHeight => compactWhenAppActive ? 6 : 32;

    // MasaÃ¼stÃ¼nde normal ada kalÄ±r; baÅŸka uygulamalar Ã¶ndeyken ince bir tutamaÃ§ olur.
    void SetIdleMode(bool desktop)
    {
        compactWhenAppActive = !desktop;
        Island.CornerRadius = compactWhenAppActive ? new CornerRadius(0) : new CornerRadius(0, 0, 24, 24);
        LeftLip.Visibility = RightLip.Visibility = compactWhenAppActive ? Visibility.Collapsed : Visibility.Visible;
        if (!Island.IsMouseOver) Expand(false);
    }

    // Yaylı açılış (yalnızca açılıp kapanırken çalışır)
    void Animate(DependencyProperty property, double to) =>
        Island.BeginAnimation(property, new DoubleAnimation(to, TimeSpan.FromMilliseconds(320))
        { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } });

    void UpdateClock() => Mini.Text = DateTime.Now.ToString("HH:mm");

    void Attach()
    {
        if (session != null) session.MediaPropertiesChanged -= MediaChanged;
        session = manager?.GetCurrentSession();
        if (session != null) session.MediaPropertiesChanged += MediaChanged;
        ShowMedia();
    }

    void MediaChanged(Session s, MediaPropertiesChangedEventArgs e) => Dispatcher.InvokeAsync(ShowMedia);

    async void ShowMedia()
    {
        try
        {
            Art.Source = null;
            var p = session == null ? null : await session.TryGetMediaPropertiesAsync();
            Song.Text = p?.Title ?? "Bir şey çalmıyor";
            Artist.Text = p?.Artist ?? "";
            if (p?.Thumbnail == null) return;
            using var src = await p.Thumbnail.OpenReadAsync();
            var mem = new MemoryStream();
            await src.AsStreamForRead().CopyToAsync(mem);
            mem.Position = 0;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = 96;
            img.StreamSource = mem;
            img.EndInit();
            Art.Source = img;
        }
        catch { /* oynatıcı o anda kapanmış olabilir */ }
    }

    void UpdateSeek()
    {
        if (session == null || dragging) return;
        var t = session.GetTimelineProperties();
        var pos = t.Position;
        if (session.GetPlaybackInfo().PlaybackStatus ==
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            pos += DateTimeOffset.Now - t.LastUpdatedTime;
        Seek.Maximum = Math.Max(1, t.EndTime.TotalSeconds);
        Seek.Value = pos.TotalSeconds;
    }

    async void Prev(object s, RoutedEventArgs e) { if (session != null) await session.TrySkipPreviousAsync(); }
    async void Toggle(object s, RoutedEventArgs e) { if (session != null) await session.TryTogglePlayPauseAsync(); }
    async void Next(object s, RoutedEventArgs e) { if (session != null) await session.TrySkipNextAsync(); }

    void LoadApps()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "kisayollar.txt");
        if (!File.Exists(file))
            File.WriteAllLines(file, new[] { "Spotify|spotify:", "Google|https://google.com", "Dosyalar|explorer.exe" });
        foreach (var part in File.ReadAllLines(file).Select(l => l.Split('|')).Where(x => x.Length == 2).Take(3))
        {
            var button = new Button { Content = part[0] };
            button.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo(part[1]) { UseShellExecute = true }); }
                catch { MessageBox.Show("Açılamadı. kisayollar.txt içindeki yolu kontrol et: " + part[1]); }
            };
            Apps.Children.Add(button);
        }
    }

    // Tam ekran oyun/video öndeyse ada gizlenir
    void OnForeground(IntPtr h1, uint ev, IntPtr win, int a, int b, uint c, uint d)
    {
        var name = new StringBuilder(64);
        GetClassName(win, name, 64);
        bool desktop = name.ToString() is "Progman" or "WorkerW";
        GetWindowRect(win, out var r);
        bool full = !desktop && r.L <= 0 && r.T <= 0 &&
                    r.R >= GetSystemMetrics(0) && r.B >= GetSystemMetrics(1);
        if (full) { Expand(false); clock.Stop(); Hide(); }
        else
        {
            SetIdleMode(desktop);
            UpdateClock();
            clock.Start();
            Show();
        }
    }

    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
}
