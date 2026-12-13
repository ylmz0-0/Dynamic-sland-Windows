using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TepeAda;

public partial class MainWindow
{
    static readonly HttpClient weatherClient = new() { Timeout = TimeSpan.FromSeconds(4) };
    DateTime lastWeatherUpdate = DateTime.MinValue;
    ulong lastIdle, lastKernel, lastUser;

    sealed class WeatherSettings
    {
        public string City { get; set; } = "Weather";
        public double Latitude { get; set; }
        public double Longitude { get; set; }
    }

    void SetupExtras()
    {
        Island.AllowDrop = true;
        Island.DragEnter += (_, _) => { Expand(true); ShowPage(true); };
        Island.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                foreach (var file in files) AddToTray(file);
        };
    }

    void ShowPage(bool tray)
    {
        Full.Visibility = tray ? Visibility.Collapsed : Visibility.Visible;
        TrayPage.Visibility = tray ? Visibility.Visible : Visibility.Collapsed;
    }

    void HomeTab(object s, RoutedEventArgs e) => ShowPage(false);
    void TrayTab(object s, RoutedEventArgs e) => ShowPage(true);
    void ClearTray(object s, RoutedEventArgs e) => Files.Children.Clear();

    void AddToTray(string path)
    {
        var item = new Button { Content = Path.GetFileName(path), Margin = new Thickness(3), Tag = path };
        Point start = default;
        item.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(item);
        item.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(item) - start).Length < 6) return;
            var data = new DataObject();
            data.SetFileDropList(new StringCollection { path });
            DragDrop.DoDragDrop(item, data, DragDropEffects.Copy);
        };
        Files.Children.Add(item);
    }

    void Settings(object s, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(AppContext.BaseDirectory) { UseShellExecute = true });

    // Veriler yalnızca ada açıldığında okunur; arka planda sürekli izleme yapılmaz.
    void UpdateLiveCards()
    {
        UpdateSystemUsage();
        if (DateTime.UtcNow - lastWeatherUpdate > TimeSpan.FromMinutes(15)) UpdateWeather();
    }

    void UpdateSystemUsage()
    {
        GetSystemTimes(out var idle, out var kernel, out var user);
        ulong idleNow = ToUInt64(idle), kernelNow = ToUInt64(kernel), userNow = ToUInt64(user);
        if (lastKernel != 0)
        {
            var total = (kernelNow - lastKernel) + (userNow - lastUser);
            var used = total == 0 ? 0 : 100 * (total - (idleNow - lastIdle)) / total;
            Cpu.Text = $"CPU: %{Math.Clamp((int)used, 0, 100)}";
        }
        lastIdle = idleNow;
        lastKernel = kernelNow;
        lastUser = userNow;

        var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref memory)) Ram.Text = $"RAM: %{memory.dwMemoryLoad}";

        var state = 0;
        Thermal.Text = CallNtPowerInformation(15, IntPtr.Zero, 0, ref state, sizeof(int)) == 0
            ? $"Isı: {ThermalStateName(state)}"
            : "Isı: bilinmiyor";
    }

    async void UpdateWeather()
    {
        lastWeatherUpdate = DateTime.UtcNow;
        var settings = LoadWeatherSettings();
        if (settings == null)
        {
            WeatherTitle.Text = "Weather";
            Weather.Text = "Not configured";
            return;
        }

        WeatherTitle.Text = settings.City;
        try
        {
            var latitude = settings.Latitude.ToString(CultureInfo.InvariantCulture);
            var longitude = settings.Longitude.ToString(CultureInfo.InvariantCulture);
            var url = $"https://api.open-meteo.com/v1/forecast?latitude={latitude}&longitude={longitude}&current=temperature_2m,weather_code&timezone=auto";
            using var response = await weatherClient.GetAsync(url);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var current = doc.RootElement.GetProperty("current");
            var temp = current.GetProperty("temperature_2m").GetDecimal();
            var code = current.GetProperty("weather_code").GetInt32();
            Weather.Text = $"{WeatherName(code)} · {temp:0}°C";
        }
        catch { Weather.Text = "Hava bilgisi alınamadı"; }
    }

    static WeatherSettings? LoadWeatherSettings()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "weather.local.json");
            if (!File.Exists(path)) return null;
            var settings = JsonSerializer.Deserialize<WeatherSettings>(File.ReadAllText(path));
            return settings is { Latitude: >= -90 and <= 90, Longitude: >= -180 and <= 180 } ? settings : null;
        }
        catch { return null; }
    }

    static string WeatherName(int code) => code switch
    {
        0 => "Açık", 1 or 2 => "Az bulutlu", 3 => "Bulutlu", 45 or 48 => "Sisli",
        51 or 53 or 55 or 56 or 57 => "Çisenti", 61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => "Yağmurlu",
        71 or 73 or 75 or 77 or 85 or 86 => "Karlı", 95 or 96 or 99 => "Fırtınalı", _ => "Hava durumu"
    };

    static string ThermalStateName(int state) => state switch
    {
        1 => "serin", 2 => "ılık", 3 => "sıcak", 4 => "kritik", _ => "bilinmiyor"
    };

    [StructLayout(LayoutKind.Sequential)]
    struct FILETIME { public uint LowDateTime, HighDateTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    static ulong ToUInt64(FILETIME value) => ((ulong)value.HighDateTime << 32) | value.LowDateTime;
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
    [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level, IntPtr input, int inputLength, ref int output, int outputLength);
}
