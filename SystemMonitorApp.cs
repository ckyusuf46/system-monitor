using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using LibreHardwareMonitor.Hardware;

internal static class SystemMonitorApp
{
    private const string SettingsKey = @"Software\Yusuf\CanliSistemKullanimi";
    private const string PawnIoSha256 = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    private static Form form;
    private static MenuStrip menu;
    private static Label status;
    private static Label[] usageLabels = new Label[3];
    private static Label[] valueLabels = new Label[3];
    private static Label cpuCoresTitle, cpuCoresUsage, cpuCoresValues;
    private static Label vramTitle, vramUsage, vramValues;
    private static bool showCores, showVram, showFan, showFpsOverlay = true;
    private static bool showCpuClock = true, showGpuLoad = true, showRam = true, showSensorStatus = true;
    private static int themeMode;
    private static System.Windows.Forms.Timer timer;
    private static Computer computer;
    private static OverlayForm overlay;
    private static DashboardPanel dashboard;
    private static readonly GameFrameCounter gameFrameCounter = new GameFrameCounter();
    private static DiagnosticLogForm diagnosticLogForm;
    private static NotifyIcon trayIcon;
    private static ContextMenuStrip trayMenu;
    private static ToolStripMenuItem themeMenu, hotkeyMenuItem, startupMenuItem, trayMenuItem;
    private static Color overlayTextColor = Color.White;
    private static int hotkeyModifiers = 4; // MOD_SHIFT
    private static int hotkeyKey = 0x7A; // VK_F11
    private static bool hotkeyRegistered, trayEnabled, startupEnabled, exitRequested;
    private static bool fpsWasUnavailable;
    private static bool changingStartupCheck;
    private const int HotkeyId = 0x5A31;
    private const int WmHotkey = 0x0312;
    private const int ModControl = 0x0002, ModShift = 0x0004, ModAlt = 0x0001, ModWin = 0x0008, ModNoRepeat = 0x4000;
    private static string startupStatus = "Sensör motoru başlatılıyor…";
    private static bool computerOpen;
    private static int refreshInProgress;
    private static string currentVramUsage = "Veri yok";
    private static string currentVramValues = "Sensör sunulmuyor";
    private static string currentCpuCoresUsage = "—";

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MemoryStatus
    {
        public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus status);

    [STAThread]
    private static void Main()
    {
        startMinimized = Environment.GetCommandLineArgs().Any(a => String.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
        LoadSettings();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true
        };
        Application.Run(CreateWindow());
    }

    private static bool startMinimized;

    private static void LoadSettings()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsKey))
            {
                themeMode = Convert.ToInt32(key.GetValue("Theme", 0));
                showCores = Convert.ToInt32(key.GetValue("ShowCores", 0)) != 0;
                showVram = Convert.ToInt32(key.GetValue("ShowVram", 0)) != 0;
                showFan = Convert.ToInt32(key.GetValue("ShowFan", 0)) != 0;
                showCpuClock = Convert.ToInt32(key.GetValue("ShowCpuClock", 1)) != 0;
                showGpuLoad = Convert.ToInt32(key.GetValue("ShowGpuLoad", 1)) != 0;
                showRam = Convert.ToInt32(key.GetValue("ShowRam", 1)) != 0;
                showSensorStatus = Convert.ToInt32(key.GetValue("ShowSensorStatus", 1)) != 0;
                showFpsOverlay = Convert.ToInt32(key.GetValue("ShowFpsOverlay", 1)) != 0;
                hotkeyModifiers = Convert.ToInt32(key.GetValue("HotkeyModifiers", ModShift));
                hotkeyKey = Convert.ToInt32(key.GetValue("HotkeyKey", 0x7A));
                int color = Convert.ToInt32(key.GetValue("OverlayTextColor", Color.White.ToArgb()));
                overlayTextColor = Color.FromArgb(color);
                trayEnabled = Convert.ToInt32(key.GetValue("TrayEnabled", 0)) != 0;
            }
            using (RegistryKey run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                startupEnabled = run != null && run.GetValue("CanliSistemKullanimi") != null;
        }
        catch { }
        if (themeMode < 0 || themeMode > 2) themeMode = 0;
    }

    private static void SaveSettings()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsKey))
            {
                key.SetValue("Theme", themeMode);
                key.SetValue("ShowCores", showCores ? 1 : 0);
                key.SetValue("ShowVram", showVram ? 1 : 0);
                key.SetValue("ShowFan", showFan ? 1 : 0);
                key.SetValue("ShowCpuClock", showCpuClock ? 1 : 0);
                key.SetValue("ShowGpuLoad", showGpuLoad ? 1 : 0);
                key.SetValue("ShowRam", showRam ? 1 : 0);
                key.SetValue("ShowSensorStatus", showSensorStatus ? 1 : 0);
                key.SetValue("ShowFpsOverlay", showFpsOverlay ? 1 : 0);
                key.SetValue("HotkeyModifiers", hotkeyModifiers);
                key.SetValue("HotkeyKey", hotkeyKey);
                key.SetValue("OverlayTextColor", overlayTextColor.ToArgb());
                key.SetValue("TrayEnabled", trayEnabled ? 1 : 0);
            }
        }
        catch { }
    }

    private static Form CreateWindow()
    {
        form = new MainMonitorForm
        {
            Text = "Canlı Sistem Kullanımı",
            StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(514, 285),
            Font = new Font("Segoe UI", 10F),
            FormBorderStyle = FormBorderStyle.FixedSingle,
            MaximizeBox = false
        };
        menu = new MenuStrip { Dock = DockStyle.Top };
        menu.Items.Add(BuildSettingsMenu());
        dashboard = new DashboardPanel { Dock = DockStyle.Fill };
        status = new Label { Text = startupStatus };
        for (int i = 0; i < 3; i++)
        {
            usageLabels[i] = new Label { Text = "—" };
            valueLabels[i] = new Label { Text = "—" };
        }
        vramTitle = new Label { Text = "GPU belleği" };
        vramUsage = new Label { Text = "—" };
        vramValues = new Label { Text = "—" };
        cpuCoresTitle = new Label { Text = "CPU çekirdekleri" };
        cpuCoresUsage = new Label { Text = "—" };
        cpuCoresValues = new Label { Text = "—" };
        form.Controls.Add(dashboard);
        form.Controls.Add(menu);

        RebuildOptionalRows();
        ApplyTheme();
        timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += delegate { ScheduleRefreshValues(); };
        form.Shown += delegate
        {
            SetCaptionMode();
            if (!startMinimized) BringMainWindowForward();
            InitializeSensors();
            ScheduleRefreshValues();
            timer.Start();
            RegisterGlobalHotkey();
            if (startMinimized) form.BeginInvoke(new Action(delegate { HideMainToTray(); }));
            else form.BeginInvoke(new Action(delegate { BringMainWindowForward(); }));
        };
        form.FormClosing += MainFormClosing;
        form.Resize += delegate
        {
            if (trayEnabled && form.WindowState == FormWindowState.Minimized) HideMainToTray();
        };
        form.FormClosed += delegate
        {
            UnregisterGlobalHotkey();
            timer.Stop();
            gameFrameCounter.Stop();
            if (overlay != null) { overlay.Close(); overlay.Dispose(); overlay = null; }
            if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); trayIcon = null; }
            if (computerOpen) try { computer.Close(); } catch { }
        };
        return form;
    }

    private static ToolStripMenuItem BuildSettingsMenu()
    {
        ToolStripMenuItem settings = new ToolStripMenuItem("Ayarlar");
        ToolStripMenuItem sensor = new ToolStripMenuItem("Sensör motoru: uygulama içindeki LHM") { Enabled = false };
        ToolStripMenuItem driver = new ToolStripMenuItem("PawnIO sürücüsünü yükle / güncelle");
        driver.Click += delegate { InstallPawnIo(true); };
        ToolStripMenuItem themes = new ToolStripMenuItem("Tema");
        themeMenu = themes;
        string[] themeNames = { "Koyu", "Açık", "Mavi" };
        for (int i = 0; i < themeNames.Length; i++)
        {
            int selected = i;
            ToolStripMenuItem item = new ToolStripMenuItem(themeNames[i]) { Checked = themeMode == i };
            item.Click += delegate { themeMode = selected; SaveSettings(); ApplyTheme(); RefreshMenuChecks(); };
            themes.DropDownItems.Add(item);
        }
        ToolStripMenuItem metrics = new ToolStripMenuItem("Ana ekran göstergeleri");
        metrics.DropDown.Closing += delegate(object sender, ToolStripDropDownClosingEventArgs e)
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
        };
        ToolStripMenuItem cpuClock = new ToolStripMenuItem("CPU frekansı") { CheckOnClick = true, Checked = showCpuClock };
        cpuClock.CheckedChanged += delegate { showCpuClock = cpuClock.Checked; SaveSettings(); RebuildOptionalRows(); };
        ToolStripMenuItem gpuLoad = new ToolStripMenuItem("GPU yükü") { CheckOnClick = true, Checked = showGpuLoad };
        gpuLoad.CheckedChanged += delegate { showGpuLoad = gpuLoad.Checked; SaveSettings(); RebuildOptionalRows(); };
        ToolStripMenuItem ram = new ToolStripMenuItem("RAM belleği") { CheckOnClick = true, Checked = showRam };
        ram.CheckedChanged += delegate { showRam = ram.Checked; SaveSettings(); RebuildOptionalRows(); };
        ToolStripMenuItem cores = new ToolStripMenuItem("CPU çekirdek kullanımı ve sıcaklıkları") { CheckOnClick = true, Checked = showCores };
        cores.CheckedChanged += delegate { showCores = cores.Checked; SaveSettings(); RebuildOptionalRows(); };
        ToolStripMenuItem vram = new ToolStripMenuItem("GPU belleği (VRAM)") { CheckOnClick = true, Checked = showVram };
        vram.CheckedChanged += delegate { showVram = vram.Checked; SaveSettings(); RebuildOptionalRows(); };
        ToolStripMenuItem fan = new ToolStripMenuItem("Fan hızı (sensör varsa)") { CheckOnClick = true, Checked = showFan };
        fan.CheckedChanged += delegate { showFan = fan.Checked; SaveSettings(); RebuildOptionalRows(); };
        ToolStripMenuItem sensorStatus = new ToolStripMenuItem("Sensör durumu") { CheckOnClick = true, Checked = showSensorStatus };
        sensorStatus.CheckedChanged += delegate { showSensorStatus = sensorStatus.Checked; SaveSettings(); RebuildOptionalRows(); };
        ToolStripMenuItem fps = new ToolStripMenuItem("FPS (yalnızca OSD)") { CheckOnClick = true, Checked = showFpsOverlay };
        fps.CheckedChanged += delegate
        {
            showFpsOverlay = fps.Checked;
            SaveSettings();
            if (overlay != null && overlay.Visible)
            {
                if (showFpsOverlay) gameFrameCounter.Start();
                else gameFrameCounter.Stop();
                UpdateOverlayText();
            }
        };
        metrics.DropDownItems.Add(cpuClock); metrics.DropDownItems.Add(fan); metrics.DropDownItems.Add(gpuLoad);
        metrics.DropDownItems.Add(ram); metrics.DropDownItems.Add(vram); metrics.DropDownItems.Add(cores);
        metrics.DropDownItems.Add(sensorStatus); metrics.DropDownItems.Add(new ToolStripSeparator()); metrics.DropDownItems.Add(fps);
        ToolStripMenuItem licenses = new ToolStripMenuItem("Açık kaynak bileşenleri");
        licenses.Click += delegate { ShowThirdPartyNotices(); };
        ToolStripMenuItem diagnostics = new ToolStripMenuItem("Tanılama günlüğünü aç");
        diagnostics.Click += delegate { ShowDiagnosticLog(); };
        ToolStripMenuItem color = new ToolStripMenuItem("Yazı rengi seç...");
        color.Click += delegate
        {
            using (ColorDialog dialog = new ColorDialog { Color = overlayTextColor, FullOpen = true, AnyColor = true })
                if (dialog.ShowDialog(form) == DialogResult.OK)
                {
                    overlayTextColor = dialog.Color;
                    SaveSettings();
                    if (overlay != null) overlay.ApplyOverlayColor();
                }
        };
        hotkeyMenuItem = new ToolStripMenuItem("Kısayol tuşunu değiştir... (" + HotkeyText() + ")");
        hotkeyMenuItem.Click += delegate { ChangeHotkey(); };
        ToolStripMenuItem overlayToggle = new ToolStripMenuItem("Overlay'i aç / kapat");
        overlayToggle.Click += delegate { ToggleOverlay(); };
        startupMenuItem = new ToolStripMenuItem("Windows ile birlikte başlat") { CheckOnClick = true, Checked = startupEnabled };
        startupMenuItem.CheckedChanged += StartupMenuCheckedChanged;
        trayMenuItem = new ToolStripMenuItem("Sistem tepsisine küçült (Tray)") { CheckOnClick = true, Checked = trayEnabled };
        trayMenuItem.CheckedChanged += delegate { trayEnabled = trayMenuItem.Checked; SaveSettings(); };
        settings.DropDownItems.Add(sensor);
        settings.DropDownItems.Add(driver);
        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(themes);
        settings.DropDownItems.Add(metrics);
        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(color);
        settings.DropDownItems.Add(hotkeyMenuItem);
        settings.DropDownItems.Add(overlayToggle);
        settings.DropDownItems.Add(startupMenuItem);
        settings.DropDownItems.Add(trayMenuItem);
        settings.DropDownItems.Add(new ToolStripSeparator());
        settings.DropDownItems.Add(diagnostics);
        settings.DropDownItems.Add(licenses);
        return settings;
    }

    private static void BringMainWindowForward()
    {
        if (form == null || form.IsDisposed || !form.IsHandleCreated) return;
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Show();
        form.BringToFront();
        form.Activate();
        SetForegroundWindow(form.Handle);
    }

    private static void RefreshMenuChecks()
    {
        for (int i = 0; i < 3; i++) ((ToolStripMenuItem)themeMenu.DropDownItems[i]).Checked = themeMode == i;
    }

    private static void MainFormClosing(object sender, FormClosingEventArgs e)
    {
        if (exitRequested) return;
        if (trayEnabled || (overlay != null && overlay.Visible))
        {
            e.Cancel = true;
            HideMainToTray();
        }
    }

    private static void HideMainToTray()
    {
        EnsureTrayIcon();
        form.WindowState = FormWindowState.Normal;
        form.Hide();
    }

    private static void EnsureTrayIcon()
    {
        if (trayIcon != null) { trayIcon.Visible = true; return; }
        trayMenu = new ContextMenuStrip();
        ToolStripMenuItem show = new ToolStripMenuItem("Göster");
        show.Click += delegate { ShowMainWindow(); };
        ToolStripMenuItem hide = new ToolStripMenuItem("Gizle");
        hide.Click += delegate { HideMainToTray(); };
        ToolStripMenuItem overlayItem = new ToolStripMenuItem("Overlay'i aç / kapat (" + HotkeyText() + ")");
        overlayItem.Click += delegate { ToggleOverlay(); };
        ToolStripMenuItem quit = new ToolStripMenuItem("Çıkış");
        quit.Click += delegate { ExitApplication(); };
        trayMenu.Items.Add(show); trayMenu.Items.Add(hide); trayMenu.Items.Add(overlayItem);
        trayMenu.Items.Add(new ToolStripSeparator()); trayMenu.Items.Add(quit);
        trayIcon = new NotifyIcon
        {
            Text = "Canlı Sistem Kullanımı",
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application,
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        trayIcon.MouseDoubleClick += delegate { ShowMainWindow(); };
    }

    private static void ShowMainWindow()
    {
        if (form == null || form.IsDisposed) return;
        form.Show();
        form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    private static void ExitApplication()
    {
        exitRequested = true;
        if (form != null && !form.IsDisposed) form.Close();
    }

    private static void SetStartupEnabled(bool enabled)
    {
        try
        {
            using (RegistryKey run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (enabled)
                    run.SetValue("CanliSistemKullanimi", "\"" + Application.ExecutablePath + "\" --minimized");
                else
                    run.DeleteValue("CanliSistemKullanimi", false);
            }
            startupEnabled = enabled;
            if (startupMenuItem != null) startupMenuItem.Checked = enabled;
            SaveSettings();
        }
        catch (Exception ex)
        {
            changingStartupCheck = true;
            startupMenuItem.Checked = startupEnabled;
            changingStartupCheck = false;
            MessageBox.Show(form, "Windows başlangıç ayarı kaydedilemedi: " + ex.Message, "Başlangıç ayarı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static void StartupMenuCheckedChanged(object sender, EventArgs e)
    {
        if (!changingStartupCheck && startupMenuItem != null) SetStartupEnabled(startupMenuItem.Checked);
    }

    private static void ChangeHotkey()
    {
        int oldModifiers = hotkeyModifiers, oldKey = hotkeyKey;
        UnregisterGlobalHotkey();
        using (HotkeyDialog dialog = new HotkeyDialog(hotkeyModifiers, hotkeyKey))
        {
            if (dialog.ShowDialog(form) != DialogResult.OK) { RegisterGlobalHotkey(); return; }
            hotkeyModifiers = dialog.Modifiers;
            hotkeyKey = dialog.VirtualKey;
            if (!RegisterGlobalHotkey())
            {
                hotkeyModifiers = oldModifiers; hotkeyKey = oldKey;
                RegisterGlobalHotkey();
                MessageBox.Show(form, "Bu kısayol başka bir uygulama tarafından kullanılıyor. Başka bir tuş kombinasyonu seç.", "Kısayol kullanılamıyor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            hotkeyMenuItem.Text = "Kısayol tuşunu değiştir... (" + HotkeyText() + ")";
            if (trayMenu != null)
                foreach (ToolStripItem item in trayMenu.Items)
                    if (item.Text.StartsWith("Overlay'i aç / kapat", StringComparison.Ordinal)) item.Text = "Overlay'i aç / kapat (" + HotkeyText() + ")";
            SaveSettings();
        }
    }

    private static string HotkeyText()
    {
        List<string> parts = new List<string>();
        if ((hotkeyModifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((hotkeyModifiers & ModAlt) != 0) parts.Add("Alt");
        if ((hotkeyModifiers & ModShift) != 0) parts.Add("Shift");
        if ((hotkeyModifiers & ModWin) != 0) parts.Add("Win");
        parts.Add(((Keys)hotkeyKey).ToString());
        return String.Join("+", parts.ToArray());
    }

    private static bool RegisterGlobalHotkey()
    {
        if (form == null || !form.IsHandleCreated) return false;
        hotkeyRegistered = RegisterHotKey(form.Handle, HotkeyId, hotkeyModifiers | ModNoRepeat, hotkeyKey);
        return hotkeyRegistered;
    }

    private static void UnregisterGlobalHotkey()
    {
        if (hotkeyRegistered && form != null && form.IsHandleCreated) UnregisterHotKey(form.Handle, HotkeyId);
        hotkeyRegistered = false;
    }

    private static void ToggleOverlay()
    {
        if (overlay == null || overlay.IsDisposed) overlay = new OverlayForm();
        if (overlay.Visible)
        {
            overlay.Hide();
            overlay.StopTicker();
            gameFrameCounter.Stop();
        }
        else
        {
            overlay.Show();
            overlay.TopMost = true;
            overlay.StartTicker();
            if (showFpsOverlay) gameFrameCounter.Start();
            UpdateOverlayText();
        }
    }

    private static void UpdateOverlayText()
    {
        if (overlay == null || overlay.IsDisposed) return;
        string cpu = usageLabels[0].Text + (valueLabels[0].Text == "—" ? "" : " " + valueLabels[0].Text);
        string gpu = usageLabels[1].Text + (valueLabels[1].Text == "—" ? "" : " " + valueLabels[1].Text);
        string ram = usageLabels[2].Text + (valueLabels[2].Text == "—" ? "" : " " + valueLabels[2].Text.Trim('(', ')'));
        string text = "CPU  " + cpu + "\r\nGPU  " + gpu + "\r\nRAM  " + ram;
        if (showFpsOverlay)
        {
            int processId = GetForegroundProcessId();
            int? measuredFps = gameFrameCounter.GetFps(processId);
            string fps = measuredFps.HasValue ? measuredFps.Value.ToString("0") : "Veri yok";
            if (measuredFps.HasValue)
            {
                DiagnosticLog.ClearThrottle("fps-no-data");
                if (fpsWasUnavailable) DiagnosticLog.Write("INFO", "FPS", "Ön plandaki süreçte kare verisi yeniden alınmaya başladı: " + measuredFps.Value.ToString() + " FPS.");
                fpsWasUnavailable = false;
            }
            else
            {
                fpsWasUnavailable = true;
                string processName = "bilinmiyor";
                try { using (Process process = Process.GetProcessById(processId)) processName = process.ProcessName; } catch { }
                DiagnosticLog.WriteThrottled("fps-no-data", "WARN", "FPS", "FPS alınamadı. Ön plandaki süreç: " + processName + " (PID " + processId.ToString() + "). " + gameFrameCounter.GetDiagnosticSummary(processId), 15);
            }
            text += "\r\nFPS  " + fps;
        }
        overlay.SetOverlayText(text);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, int modifiers, int virtualKey);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private static int GetForegroundProcessId()
    {
        uint pid;
        GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        return (int)pid;
    }

    private static Label MakeLabel(string text, int x, int y, int w, int h, float size, bool bold)
    {
        Label label = new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        return label;
    }

    private static void RebuildOptionalRows()
    {
        if (dashboard != null)
        {
            dashboard.SetDisplayOptions(showCpuClock, showFan, showGpuLoad, showRam, showVram, showCores, showSensorStatus);
            int visibleRows = (showCpuClock ? 1 : 0) + (showFan ? 1 : 0) + (showGpuLoad ? 1 : 0) + (showRam ? 1 : 0) + (showVram ? 1 : 0);
            int footerHeight = showCores ? (showSensorStatus ? 63 : 45) : (showSensorStatus ? 48 : 0);
            int compactDashboardHeight = 65 + 164 + 15 + (visibleRows > 0 ? visibleRows * 20 + (visibleRows - 1) * 4 : 0) + (footerHeight > 0 ? footerHeight + 8 : 0) + 17;
            // Keep the two main gauges at their fixed size; expand the window only
            // for optional rows that the user has enabled.
            form.ClientSize = new Size(514, compactDashboardHeight + Math.Max(menu.Height, 24));
        }
    }

    private static void ApplyTheme()
    {
        Color back, fore, muted, accent, menuBack;
        if (themeMode == 1) { back = Color.FromArgb(245, 247, 250); fore = Color.FromArgb(35, 40, 48); muted = Color.FromArgb(90, 100, 115); accent = Color.FromArgb(24, 112, 205); menuBack = Color.FromArgb(232, 237, 243); }
        else if (themeMode == 2) { back = Color.FromArgb(20, 31, 48); fore = Color.FromArgb(235, 241, 250); muted = Color.FromArgb(169, 190, 215); accent = Color.FromArgb(96, 188, 255); menuBack = Color.FromArgb(25, 42, 64); }
        else { back = Color.Black; fore = Color.FromArgb(235, 239, 245); muted = Color.FromArgb(185, 190, 200); accent = Color.FromArgb(113, 184, 255); menuBack = Color.Black; }
        form.BackColor = back; form.ForeColor = fore;
        foreach (Control control in form.Controls)
        {
            control.BackColor = back;
            if (control == status) control.ForeColor = muted;
            else if (control.Font.Bold || control.Text == "Bileşen" || control.Text == "Kullanım" || control.Text == "Değerler") control.ForeColor = accent;
            else control.ForeColor = fore;
        }
        menu.BackColor = menuBack;
        Color menuText = themeMode == 1 ? Color.Black : Color.White;
        MenuColors colors = new MenuColors(back, menuBack, accent);
        ApplyMenuColors(menu.Items, menuBack, menuText, colors);
        menu.Renderer = new ToolStripProfessionalRenderer(colors);
        if (dashboard != null) dashboard.SetTheme(themeMode);
        SetCaptionMode();
    }

    private static void ApplyMenuColors(ToolStripItemCollection items, Color back, Color fore, MenuColors colors)
    {
        foreach (ToolStripItem item in items)
        {
            item.BackColor = back;
            item.ForeColor = fore;
            ToolStripDropDownItem drop = item as ToolStripDropDownItem;
            if (drop != null)
            {
                drop.DropDown.BackColor = back;
                drop.DropDown.ForeColor = fore;
                drop.DropDown.Renderer = new ToolStripProfessionalRenderer(colors);
                ApplyMenuColors(drop.DropDownItems, back, fore, colors);
            }
        }
    }

    private static void SetCaptionMode()
    {
        if (form == null || !form.IsHandleCreated) return;
        int dark = themeMode == 1 ? 0 : 1;
        try { DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)); } catch { }
    }

    private static void InitializeSensors()
    {
        DiagnosticLog.Write("INFO", "Sensör", "Sensör başlatma işlemi başladı.");
        if (!IsPawnIoInstalled())
        {
            DiagnosticLog.WriteOnce("pawnio-missing", "WARN", "Sensör", "PawnIO kurulu değil; CPU/anakart sıcaklık sensörleri kullanılamayabilir.");
            DialogResult result = MessageBox.Show(form,
                "CPU ve anakart sıcaklık sensörleri için uygulamaya gömülü PawnIO sürücüsü kurulmalı. Kurulum Windows yönetici onayı ister ve sürücüyü Windows'a kaydeder. Kurulsun mu?",
                "Donanım sensörü sürücüsü", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (result == DialogResult.Yes) InstallPawnIo(false);
        }
        try
        {
            computer.Open();
            computerOpen = true;
            DiagnosticLog.Write("INFO", "Sensör", "LibreHardwareMonitor açıldı. Donanım aygıtı sayısı: " + computer.Hardware.Count.ToString() + ". PawnIO: " + (IsPawnIoInstalled() ? "kurulu" : "kurulu değil") + ".");
            startupStatus = IsPawnIoInstalled()
                ? "Sensörler bu uygulamanın içindeki LibreHardwareMonitor motorundan okunuyor."
                : "Yerleşik sensör motoru açık; PawnIO olmadan bazı sıcaklıklar okunamayabilir.";
        }
        catch (Exception ex)
        {
            startupStatus = "Yerleşik sensör motoru açılamadı: " + ex.Message;
            DiagnosticLog.Write("ERROR", "Sensör", "LibreHardwareMonitor başlatılamadı: " + ex);
        }
    }

    private static bool IsPawnIoInstalled()
    {
        try
        {
            using (RegistryKey key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                return key != null;
        }
        catch { return false; }
    }

    private static void InstallPawnIo(bool userInitiated)
    {
        string directory = Path.Combine(Path.GetTempPath(), "SystemMonitor-PawnIO-" + Guid.NewGuid().ToString("N"));
        string installer = Path.Combine(directory, "PawnIO_setup.exe");
        try
        {
            Directory.CreateDirectory(directory);
            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("SystemMonitor.Resources.PawnIO_setup.exe"))
            {
                if (resource == null) throw new InvalidOperationException("Gömülü PawnIO kurulum dosyası bulunamadı.");
                using (FileStream output = File.Create(installer)) resource.CopyTo(output);
            }
            string hash;
            using (SHA256 sha = SHA256.Create())
            using (FileStream input = File.OpenRead(installer)) hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
            if (!String.Equals(hash, PawnIoSha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Gömülü sürücü dosyasının doğrulaması başarısız.");

            ProcessStartInfo start = new ProcessStartInfo
            {
                FileName = installer,
                Arguments = "-install",
                WorkingDirectory = directory,
                UseShellExecute = true,
                Verb = "runas"
            };
            using (Process process = Process.Start(start))
            {
                if (process == null) throw new InvalidOperationException("Sürücü kurulum aracı başlatılamadı.");
                process.WaitForExit();
                if (process.ExitCode == 0 || process.ExitCode == 3010)
                {
                    startupStatus = "PawnIO kuruldu. Sensörleri açmak için uygulamayı kapatıp yeniden başlatın.";
                    DiagnosticLog.Write("INFO", "PawnIO", "Sürücü kurulum aracı başarı koduyla tamamlandı: " + process.ExitCode.ToString() + ". Uygulamanın yeniden başlatılması gerekiyor.");
                }
                else
                {
                    startupStatus = "PawnIO kurulumu tamamlanmadı (kod " + process.ExitCode + ").";
                    DiagnosticLog.Write("WARN", "PawnIO", "Sürücü kurulum aracı şu kodla kapandı: " + process.ExitCode.ToString() + ".");
                }
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            startupStatus = ex.NativeErrorCode == 1223 ? "PawnIO kurulumu kullanıcı tarafından iptal edildi." : "PawnIO başlatılamadı: " + ex.Message;
            DiagnosticLog.Write("WARN", "PawnIO", "Kurulum başlatılamadı veya kullanıcı iptal etti: " + ex);
            if (userInitiated) MessageBox.Show(form, startupStatus, "PawnIO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            startupStatus = "PawnIO kurulumu başarısız: " + ex.Message;
            DiagnosticLog.Write("ERROR", "PawnIO", "Kurulum hatası: " + ex);
            if (userInitiated) MessageBox.Show(form, startupStatus, "PawnIO", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            try { if (File.Exists(installer)) File.Delete(installer); } catch { }
            try { if (Directory.Exists(directory)) Directory.Delete(directory); } catch { }
        }
        if (userInitiated) { status.Text = startupStatus; RefreshValues(); }
    }

    private static void RefreshValues()
    {
        List<IHardware> hardware = GetHardware();
        IHardware cpu = hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        List<IHardware> gpus = hardware.Where(h => h.HardwareType == HardwareType.GpuAmd || h.HardwareType == HardwareType.GpuNvidia || h.HardwareType == HardwareType.GpuIntel).ToList();
        IHardware memory = hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Memory);

        ISensor cpuLoad = cpu == null ? null : FindSensor(cpu, SensorType.Load, "CPU Total");
        float? cpuPct = cpuLoad == null ? null : cpuLoad.Value;
        if (!cpuPct.HasValue && cpu != null)
        {
            List<float> loads = cpu.Sensors.Where(s => s.SensorType == SensorType.Load && s.Value.HasValue && s.Name.IndexOf("CPU Core #", StringComparison.OrdinalIgnoreCase) >= 0).Select(s => s.Value.Value).ToList();
            if (loads.Count > 0) cpuPct = loads.Average();
        }
        SetControlText(usageLabels[0], cpuPct.HasValue ? Clamp(cpuPct.Value).ToString("0") + "%" : "Veri yok");
        if (cpu == null) DiagnosticLog.WriteOnce("cpu-hardware-missing", "WARN", "CPU", "LibreHardwareMonitor CPU aygıtı bulamadı.");
        else if (!cpuPct.HasValue) DiagnosticLog.WriteOnce("cpu-load-missing", "WARN", "CPU", "CPU aygıtı bulundu ancak toplam/çekirdek kullanım sensöründe değer yok.");
        else DiagnosticLog.ClearThrottle("cpu-load-missing");

        float? windowsGpu3d = ReadWindowsGpuUsage();
        List<float> gpu3dLoads = gpus.SelectMany(h => h.Sensors).Where(s => s.SensorType == SensorType.Load && s.Value.HasValue && (s.Name.IndexOf("GPU 3D", StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.IndexOf("D3D 3D", StringComparison.OrdinalIgnoreCase) >= 0)).Select(s => s.Value.Value).ToList();
        List<float> gpuCoreLoads = gpus.SelectMany(h => h.Sensors).Where(s => s.SensorType == SensorType.Load && s.Value.HasValue && s.Name.IndexOf("GPU Core", StringComparison.OrdinalIgnoreCase) >= 0).Select(s => s.Value.Value).ToList();
        // Prefer the Windows 3D engine counter, which is comparable to Task Manager's GPU 3D figure.
        // LHM's GPU Core sensor is a different measurement, so use it only as a last resort.
        float? rawGpuPct = windowsGpu3d.HasValue ? windowsGpu3d :
            gpu3dLoads.Count > 0 ? (float?)Clamp(gpu3dLoads.Max()) :
            gpuCoreLoads.Count > 0 ? (float?)Clamp(gpuCoreLoads.Max()) : null;
        if (windowsGpu3d.HasValue && gpuCoreLoads.Count > 0 && Math.Abs(windowsGpu3d.Value - gpuCoreLoads.Max()) >= 15f)
            DiagnosticLog.WriteThrottled("gpu-counter-difference", "INFO", "GPU", "Windows 3D motor sayacı " + windowsGpu3d.Value.ToString("0") + "%, LHM GPU Core sensörü " + gpuCoreLoads.Max().ToString("0") + "%; ekranda Windows 3D sayacı kullanılıyor.", 60);
        // Show the newest one-second counter sample directly for an immediate reading.
        float? gpuPct = rawGpuPct.HasValue ? (float?)Clamp(rawGpuPct.Value) : null;
        SetControlText(usageLabels[1], gpuPct.HasValue ? gpuPct.Value.ToString("0") + "%" : "Veri yok");
        if (gpus.Count == 0) DiagnosticLog.WriteOnce("gpu-hardware-missing", "WARN", "GPU", "LibreHardwareMonitor desteklenen bir GPU aygıtı bulamadı; Windows GPU performans sayacına geçiliyor.");
        if (!gpuPct.HasValue) DiagnosticLog.WriteThrottled("gpu-usage-missing", "WARN", "GPU", "GPU kullanım sensörü LHM'de ve Windows GPU performans sayacında veri vermedi.", 60);
        else DiagnosticLog.ClearThrottle("gpu-usage-missing");

        double ramUsed = 0, ramTotal = 0;
        if (memory != null)
        {
            ISensor usedSensor = FindSensor(memory, SensorType.Data, "Physical Memory Used");
            ISensor totalSensor = FindSensor(memory, SensorType.Data, "Physical Memory Total");
            if (usedSensor != null && usedSensor.Value.HasValue) ramUsed = SensorDataToBytes(usedSensor);
            if (totalSensor != null && totalSensor.Value.HasValue) ramTotal = SensorDataToBytes(totalSensor);
        }
        if (ramTotal <= 0 || ramUsed <= 0)
        {
            MemoryStatus info = new MemoryStatus();
            if (GlobalMemoryStatusEx(info)) { ramTotal = info.TotalPhysical; ramUsed = info.TotalPhysical - info.AvailablePhysical; }
        }
        if (ramTotal > 0)
        {
            SetControlText(usageLabels[2], Math.Round(ramUsed * 100.0 / ramTotal).ToString("0") + "%");
            SetControlText(valueLabels[2], "(" + (ramUsed / 1073741824.0).ToString("0.0") + " / " + (ramTotal / 1073741824.0).ToString("0.0") + " GB)");
        }
        else { SetControlText(usageLabels[2], "Veri yok"); SetControlText(valueLabels[2], "—"); }
        if (ramTotal <= 0) DiagnosticLog.WriteThrottled("ram-missing", "ERROR", "RAM", "LHM ve GlobalMemoryStatusEx toplam fiziksel bellek değerini sağlayamadı.", 60);
        else DiagnosticLog.ClearThrottle("ram-missing");

        List<ISensor> cpuTemps = cpu == null ? new List<ISensor>() : cpu.Sensors.Where(IsPlausibleTemperature).ToList();
        ISensor cpuTemp = BestTemperature(cpuTemps);
        List<ISensor> gpuTemps = gpus.SelectMany(h => h.Sensors).Where(IsPlausibleTemperature).ToList();
        ISensor gpuTemp = gpuTemps.OrderByDescending(s => s.Name.IndexOf("GPU Core", StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0).FirstOrDefault();
        SetControlText(valueLabels[0], cpuTemp == null ? "—" : cpuTemp.Value.Value.ToString("0.0") + " °C");
        SetControlText(valueLabels[1], gpuTemp == null ? "—" : gpuTemp.Value.Value.ToString("0.0") + " °C");
        if (cpuTemp == null)
        {
            string sensors = cpu == null ? "CPU aygıtı yok" : String.Join(", ", cpu.Sensors.Where(s => s.SensorType == SensorType.Temperature).Select(s => s.Name + (s.Value.HasValue ? "=" + s.Value.Value.ToString("0.0") : " (değer yok)")).ToArray());
            DiagnosticLog.WriteThrottled("cpu-temperature-missing", "WARN", "CPU sıcaklığı", "Kullanılabilir sıcaklık değeri yok. PawnIO: " + (IsPawnIoInstalled() ? "kurulu" : "kurulu değil") + "; LHM sıcaklık sensörleri: " + (String.IsNullOrEmpty(sensors) ? "yok" : sensors) + ".", 60);
        }
        else DiagnosticLog.ClearThrottle("cpu-temperature-missing");
        if (gpuTemp == null)
        {
            string sensors = String.Join(", ", gpus.SelectMany(h => h.Sensors).Where(s => s.SensorType == SensorType.Temperature).Select(s => s.Hardware.Name + ":" + s.Name + (s.Value.HasValue ? "=" + s.Value.Value.ToString("0.0") : " (değer yok)")).ToArray());
            DiagnosticLog.WriteThrottled("gpu-temperature-missing", "WARN", "GPU sıcaklığı", "GPU sıcaklık sensörü bulunamadı veya değer sunmadı. " + (String.IsNullOrEmpty(sensors) ? "LHM sıcaklık sensörü listelemedi." : "LHM sensörleri: " + sensors + "."), 60);
        }
        else DiagnosticLog.ClearThrottle("gpu-temperature-missing");

        string currentStatus = startupStatus;
        if (computerOpen && cpuTemp == null)
            currentStatus = IsPawnIoInstalled()
                ? "CPU sıcaklık sensörü LHM tarafından sunulmuyor; kullanılabilir bir değer bulunamadı."
                : "CPU sıcaklığı için PawnIO sürücüsü gerekebilir; GPU, RAM ve VRAM verileri çalışmaya devam eder.";
        SetControlText(status, currentStatus);
        RefreshOptional(cpu, gpus, cpuTemps);
        ISensor cpuClock = cpu == null ? null : cpu.Sensors.Where(s => s.SensorType == SensorType.Clock && s.Value.HasValue && s.Name.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0).OrderByDescending(s => s.Value.Value).FirstOrDefault();
        List<Tuple<IHardware, ISensor>> fanSensors = hardware.SelectMany(h => h.Sensors.Where(s => s.SensorType == SensorType.Fan && s.Value.HasValue && s.Value.Value >= 0 && s.Value.Value <= 20000).Select(s => Tuple.Create(h, s))).ToList();
        Tuple<IHardware, ISensor> fanReading = fanSensors.FirstOrDefault(pair => pair.Item2.Name.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0)
            ?? fanSensors.FirstOrDefault();
        ISensor cpuFan = fanReading == null ? null : fanReading.Item2;
        if (fanReading == null)
            DiagnosticLog.WriteThrottled("fan-sensor-missing", "WARN", "Fan", "LibreHardwareMonitor hiçbir kullanılabilir Fan sensörü sunmadı. Fan sensörü anakart/denetleyici tarafından sunulmuyor olabilir.", 60);
        else
        {
            DiagnosticLog.ClearThrottle("fan-sensor-missing");
            DiagnosticLog.WriteThrottled("fan-sensor-found", "INFO", "Fan", "Fan sensörü bulundu: " + fanReading.Item1.Name + " / " + cpuFan.Name + " = " + cpuFan.Value.Value.ToString("0") + " RPM.", 60);
        }
        float? ramPct = ramTotal > 0 ? (float?)(ramUsed * 100.0 / ramTotal) : null;
        dashboard.SetTelemetry(
            cpuPct.HasValue ? (float?)Clamp(cpuPct.Value) : null,
            cpuTemp != null ? (float?)cpuTemp.Value.Value : null,
            gpuPct.HasValue ? (float?)Clamp(gpuPct.Value) : null,
            gpuTemp != null ? (float?)gpuTemp.Value.Value : null,
            ramPct.HasValue ? (float?)Clamp(ramPct.Value) : null,
            ramUsed, ramTotal,
            cpuClock == null ? (float?)null : cpuClock.Value.Value,
            showFan && cpuFan != null ? (float?)cpuFan.Value.Value : null,
            showVram ? currentVramUsage + "   " + currentVramValues : null,
            showVram ? ReadPercent(currentVramUsage) : (float?)null,
            showCores ? currentCpuCoresUsage : null,
            computerOpen, showFan);
        if (form != null && !form.IsDisposed && form.IsHandleCreated)
            try { form.BeginInvoke(new Action(delegate { if (overlay != null && overlay.Visible) UpdateOverlayText(); })); } catch { }
    }

    private static void ScheduleRefreshValues()
    {
        if (Interlocked.Exchange(ref refreshInProgress, 1) != 0) return;
        Task.Run(delegate
        {
            try { RefreshValues(); }
            catch (Exception ex) { DiagnosticLog.WriteThrottled("refresh-values", "ERROR", "Sensör", "Sensör verileri yenilenemedi: " + ex.Message, 30); }
            finally { Interlocked.Exchange(ref refreshInProgress, 0); }
        });
    }

    private static void SetControlText(Control control, string text)
    {
        if (control == null || control.IsDisposed) return;
        try
        {
            if (control.InvokeRequired)
            {
                if (control.IsHandleCreated) control.BeginInvoke(new Action(delegate { if (!control.IsDisposed && control.Text != text) control.Text = text; }));
            }
            else if (control.Text != text) control.Text = text;
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private static List<IHardware> GetHardware()
    {
        List<IHardware> all = new List<IHardware>();
        if (!computerOpen) return all;
        foreach (IHardware h in computer.Hardware) UpdateHardware(h, all);
        return all;
    }

    private static void UpdateHardware(IHardware hardware, List<IHardware> all)
    {
        try { hardware.Update(); DiagnosticLog.ClearThrottle("hardware-update:" + hardware.Identifier); }
        catch (Exception ex) { DiagnosticLog.WriteThrottled("hardware-update:" + hardware.Identifier, "WARN", "Sensör", hardware.Name + " güncellenemedi: " + ex.Message, 60); }
        all.Add(hardware);
        foreach (IHardware child in hardware.SubHardware) UpdateHardware(child, all);
    }

    private static ISensor FindSensor(IHardware hardware, SensorType type, string exactName)
    {
        return hardware.Sensors.FirstOrDefault(s => s.SensorType == type && String.Equals(s.Name, exactName, StringComparison.OrdinalIgnoreCase) && s.Value.HasValue);
    }

    private static ISensor BestTemperature(List<ISensor> sensors)
    {
        return sensors.OrderByDescending(s =>
            s.Name.IndexOf("Tctl", StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.IndexOf("Tdie", StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.IndexOf("CPU Package", StringComparison.OrdinalIgnoreCase) >= 0 ? 5 :
            s.Name.IndexOf("Core Max", StringComparison.OrdinalIgnoreCase) >= 0 ? 4 : s.Name.IndexOf("Core Average", StringComparison.OrdinalIgnoreCase) >= 0 ? 3 : 1).FirstOrDefault();
    }

    private static bool IsPlausibleTemperature(ISensor sensor)
    {
        if (sensor == null || sensor.SensorType != SensorType.Temperature || !sensor.Value.HasValue) return false;
        float value = sensor.Value.Value;
        return !Single.IsNaN(value) && !Single.IsInfinity(value) && value > 0 && value <= 120;
    }

    private static void RefreshOptional(IHardware cpu, List<IHardware> gpus, List<ISensor> cpuTemps)
    {
        if (showCores && cpu != null)
        {
            List<ISensor> loads = cpu.Sensors.Where(s => s.SensorType == SensorType.Load && s.Value.HasValue && GetCoreIndex(s.Name) >= 0).OrderBy(s => GetCoreIndex(s.Name)).ToList();
            List<string> usageText = loads.Select(s => GetCoreIndex(s.Name) + ": " + Clamp(s.Value.Value).ToString("0") + "%").ToList();
            List<ISensor> temps = cpuTemps.Where(s => GetCoreIndex(s.Name) >= 0).OrderBy(s => GetCoreIndex(s.Name)).ToList();
            List<string> tempText = temps.Select(s => GetCoreIndex(s.Name) + ": " + s.Value.Value.ToString("0.0") + " °C").ToList();
            currentCpuCoresUsage = usageText.Count == 0 ? "Çekirdek verisi yok" : PairLines(usageText);
            SetControlText(cpuCoresUsage, currentCpuCoresUsage);
            SetControlText(cpuCoresValues, tempText.Count == 0 ? String.Empty : PairLines(tempText));
        }
        if (showVram)
        {
            List<ISensor> sensors = gpus.SelectMany(h => h.Sensors).Where(s => s.Value.HasValue && (s.SensorType == SensorType.Data || s.SensorType == SensorType.SmallData) && s.Name.IndexOf("Memory", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            ISensor used = sensors.FirstOrDefault(s => s.Name.IndexOf("Used", StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.IndexOf("Usage", StringComparison.OrdinalIgnoreCase) >= 0);
            ISensor total = sensors.FirstOrDefault(s => s.Name.IndexOf("Total", StringComparison.OrdinalIgnoreCase) >= 0);
            double usedBytes = used == null ? 0 : SensorDataToBytes(used);
            double totalBytes = total == null ? 0 : SensorDataToBytes(total);
            if (totalBytes <= 0) totalBytes = ReadAdapterVramBytes();
            if (usedBytes > 0)
            {
                currentVramUsage = totalBytes > 0 ? Math.Round(usedBytes * 100 / totalBytes).ToString("0") + "%" : (usedBytes / 1073741824.0).ToString("0.0") + " GB";
                currentVramValues = totalBytes > 0 ? (usedBytes / 1073741824.0).ToString("0.0") + " / " + (totalBytes / 1073741824.0).ToString("0.0") + " GB" : "Kullanılan VRAM";
            }
            else { currentVramUsage = "Veri yok"; currentVramValues = "Sensör sunulmuyor"; }
            SetControlText(vramUsage, currentVramUsage);
            SetControlText(vramValues, currentVramValues);
        }
    }

    private static float? ReadWindowsGpuUsage()
    {
        try
        {
            double max = -1;
            using (ManagementObjectSearcher q = new ManagementObjectSearcher("SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine"))
            using (ManagementObjectCollection r = q.Get())
                foreach (ManagementObject o in r)
                {
                    string n = Convert.ToString(o["Name"]);
                    if (n != null && n.IndexOf("engtype_3D", StringComparison.OrdinalIgnoreCase) >= 0 && o["UtilizationPercentage"] != null) max = Math.Max(max, Convert.ToDouble(o["UtilizationPercentage"]));
                }
            return max < 0 ? (float?)null : Clamp((float)max);
        }
        catch (Exception ex) { DiagnosticLog.WriteThrottled("windows-gpu-counter", "WARN", "GPU", "Windows GPU performans sayacı okunamadı: " + ex.Message, 60); return null; }
    }

    private static double ReadAdapterVramBytes()
    {
        double total = 0;
        try
        {
            using (ManagementObjectSearcher q = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController WHERE Name LIKE '%Radeon%' OR Name LIKE '%NVIDIA%' OR Name LIKE '%GeForce%' OR Name LIKE '%AMD%'"))
            using (ManagementObjectCollection r = q.Get())
                foreach (ManagementObject o in r) if (o["AdapterRAM"] != null) total = Math.Max(total, Convert.ToDouble(o["AdapterRAM"]));
        }
        catch { }
        return total;
    }

    private static double SensorDataToBytes(ISensor sensor)
    {
        if (sensor == null || !sensor.Value.HasValue) return 0;
        double n = sensor.Value.Value;
        if (sensor.SensorType == SensorType.SmallData) return n * 1048576.0; // LHM SmallData is MB
        return n * 1073741824.0; // LHM Data is GB
    }

    private static int GetCoreIndex(string name)
    {
        if (String.IsNullOrEmpty(name)) return -1;
        Match match = Regex.Match(name, @"\bCore\s*#\s*(\d+)\b", RegexOptions.IgnoreCase);
        int value;
        return match.Success && Int32.TryParse(match.Groups[1].Value, out value) ? value : -1;
    }

    private static string PairLines(List<string> values)
    {
        List<string> lines = new List<string>();
        for (int i = 0; i < values.Count; i += 2) lines.Add(i + 1 < values.Count ? values[i] + "    " + values[i + 1] : values[i]);
        return String.Join("\r\n", lines.ToArray());
    }

    private static float Clamp(float value) { return Math.Max(0, Math.Min(100, value)); }

    private static float? ReadPercent(string text)
    {
        if (String.IsNullOrWhiteSpace(text)) return null;
        Match match = Regex.Match(text, @"(-?\d+(?:[\.,]\d+)?)\s*%");
        float value;
        if (!match.Success || !Single.TryParse(match.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)) return null;
        return Clamp(value);
    }

    private static void ShowThirdPartyNotices()
    {
        try
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SystemMonitor.Resources.ThirdPartyNotices.txt"))
            using (StreamReader reader = new StreamReader(stream)) MessageBox.Show(form, reader.ReadToEnd(), "Açık kaynak bileşenleri", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch { MessageBox.Show(form, "LibreHardwareMonitorLib 0.9.6 (MPL-2.0) ve PawnIO 2.2.0 (GPL-2.0, özel istisna). Kaynak bağlantıları ayarlara gömülüdür.", "Açık kaynak bileşenleri"); }
    }

    private static void ShowDiagnosticLog()
    {
        if (diagnosticLogForm == null || diagnosticLogForm.IsDisposed)
            diagnosticLogForm = new DiagnosticLogForm();
        diagnosticLogForm.ShowDialog(form);
    }

    private static class DiagnosticLog
    {
        private static readonly object gate = new object();
        private static readonly Dictionary<string, DateTime> throttle = new Dictionary<string, DateTime>();
        private static readonly List<string> recent = new List<string>();

        public static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yusuf", "CanliSistemKullanimi", "logs", "diagnostics.log"); }
        }

        public static void Write(string level, string source, string message)
        {
            string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz") + " [" + level + "] [" + source + "] " + message;
            lock (gate)
            {
                recent.Add(line);
                if (recent.Count > 2000) recent.RemoveRange(0, recent.Count - 2000);
                try
                {
                    string directory = Path.GetDirectoryName(FilePath);
                    if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
                    File.AppendAllText(FilePath, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        public static void WriteOnce(string key, string level, string source, string message)
        {
            lock (gate)
            {
                if (throttle.ContainsKey(key)) return;
                throttle[key] = DateTime.UtcNow;
            }
            Write(level, source, message);
        }

        public static void WriteThrottled(string key, string level, string source, string message, int seconds)
        {
            lock (gate)
            {
                DateTime previous;
                if (throttle.TryGetValue(key, out previous) && DateTime.UtcNow - previous < TimeSpan.FromSeconds(seconds)) return;
                throttle[key] = DateTime.UtcNow;
            }
            Write(level, source, message);
        }

        public static void ClearThrottle(string key)
        {
            lock (gate) throttle.Remove(key);
        }

        public static string ReadAll()
        {
            lock (gate)
            {
                try
                {
                    if (!File.Exists(FilePath)) return String.Join(Environment.NewLine, recent.ToArray());
                    string contents = File.ReadAllText(FilePath, Encoding.UTF8);
                    return contents.Length > 500000 ? contents.Substring(contents.Length - 500000) : contents;
                }
                catch { return String.Join(Environment.NewLine, recent.ToArray()); }
            }
        }

        public static void Clear()
        {
            lock (gate)
            {
                recent.Clear();
                throttle.Clear();
                try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
            }
        }
    }

    private sealed class DiagnosticLogForm : Form
    {
        private readonly TextBox output;
        private readonly System.Windows.Forms.Timer refreshTimer;

        public DiagnosticLogForm()
        {
            Text = "Sistem Tanılama Günlüğü";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(700, 400);
            Size = new Size(900, 540);
            ShowInTaskbar = false;
            BackColor = themeMode == 1 ? Color.FromArgb(245, 247, 250) : themeMode == 2 ? Color.FromArgb(20, 31, 48) : Color.Black;
            ForeColor = themeMode == 1 ? Color.FromArgb(35, 40, 48) : Color.FromArgb(235, 239, 245);

            output = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                BackColor = BackColor,
                ForeColor = ForeColor,
                Font = new Font("Consolas", 9F),
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(output);

            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            Button close = new Button { Text = "Kapat", AutoSize = true, DialogResult = DialogResult.Cancel };
            Button refresh = new Button { Text = "Yenile", AutoSize = true };
            Button copy = new Button { Text = "Kopyala", AutoSize = true };
            Button clear = new Button { Text = "Temizle", AutoSize = true };
            Button folder = new Button { Text = "Dosya konumunu aç", AutoSize = true };
            refresh.Click += delegate { RefreshOutput(); };
            copy.Click += delegate { try { Clipboard.SetText(output.Text); } catch { } };
            clear.Click += delegate
            {
                if (MessageBox.Show(this, "Tanılama günlüğü silinsin mi?", "Günlüğü temizle", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    DiagnosticLog.Clear();
                    RefreshOutput();
                }
            };
            folder.Click += delegate
            {
                try
                {
                    string directory = Path.GetDirectoryName(DiagnosticLog.FilePath);
                    Directory.CreateDirectory(directory);
                    Process.Start(new ProcessStartInfo { FileName = directory, UseShellExecute = true });
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Günlük klasörü açılamadı"); }
            };
            buttons.Controls.Add(close); buttons.Controls.Add(refresh); buttons.Controls.Add(copy); buttons.Controls.Add(clear); buttons.Controls.Add(folder);
            Controls.Add(buttons);
            CancelButton = close;

            refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            refreshTimer.Tick += delegate { RefreshOutput(); };
            Shown += delegate { RefreshOutput(); refreshTimer.Start(); };
            FormClosed += delegate { refreshTimer.Stop(); };
        }

        private void RefreshOutput()
        {
            string text = DiagnosticLog.ReadAll();
            if (output.Text == text) return;
            bool atBottom = output.SelectionStart >= output.TextLength - 2;
            output.Text = text;
            if (atBottom) { output.SelectionStart = output.TextLength; output.ScrollToCaret(); }
        }
    }

    private sealed class MainMonitorForm : Form
    {
        public MainMonitorForm()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && m.WParam.ToInt32() == HotkeyId)
            {
                ToggleOverlay();
                return;
            }
            base.WndProc(ref m);
        }
    }

    private sealed class DashboardPanel : Panel
    {
        private int theme;
        private float? cpuLoad, cpuTemp, gpuLoad, gpuTemp, ramLoad, cpuClock, cpuFan, vramLoad;
        private double ramUsed, ramTotal;
        private string vramText, coreText;
        private bool sensorReady, showCpuClockRow = true, showFanRow, showGpuLoadRow = true, showRamRow = true, showVramRow, showCoresRow, showSensorStatusRow = true;
        private readonly Color cyan = Color.FromArgb(0, 232, 255);
        private readonly Color mint = Color.FromArgb(25, 245, 202);
        private Color indicatorCpu, indicatorGpu, accentText;
        private Color background, foreground, muted, cardTop, cardBottom, track, border;

        public DashboardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetTheme(0);
        }

        public void SetTheme(int value)
        {
            theme = value;
            accentText = cyan;
            if (theme == 1)
            {
                background = Color.FromArgb(232, 240, 248); foreground = Color.FromArgb(24, 38, 56); muted = Color.FromArgb(91, 111, 135);
                cardTop = Color.FromArgb(250, 253, 255); cardBottom = Color.FromArgb(222, 233, 244); track = Color.FromArgb(207, 220, 234); border = Color.FromArgb(179, 201, 222);
                indicatorCpu = cyan; indicatorGpu = mint;
            }
            else
            {
                background = theme == 2 ? Color.FromArgb(6, 19, 37) : Color.Black;
                foreground = Color.FromArgb(235, 247, 255); muted = Color.FromArgb(127, 155, 183);
                cardTop = theme == 2 ? Color.FromArgb(13, 31, 53) : Color.Black;
                cardBottom = theme == 2 ? Color.FromArgb(8, 23, 42) : Color.Black;
                track = theme == 2 ? Color.FromArgb(35, 51, 73) : Color.FromArgb(40, 40, 45);
                border = theme == 2 ? Color.FromArgb(44, 73, 101) : Color.FromArgb(55, 55, 62);
                indicatorCpu = theme == 2 ? cyan : Color.FromArgb(255, 45, 60);
                indicatorGpu = theme == 2 ? mint : Color.FromArgb(255, 76, 88);
            }
            BackColor = background;
            Invalidate();
        }

        public void SetTelemetry(float? cpuUse, float? cpuTemperature, float? gpuUse, float? gpuTemperature,
            float? memoryUse, double usedBytes, double totalBytes, float? clockMHz, float? fanRpm,
            string vramInfo, float? vramPercent, string cores, bool ready, bool fanVisible)
        {
            if (InvokeRequired)
            {
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(delegate { SetTelemetry(cpuUse, cpuTemperature, gpuUse, gpuTemperature, memoryUse, usedBytes, totalBytes, clockMHz, fanRpm, vramInfo, vramPercent, cores, ready, fanVisible); }));
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                return;
            }
            cpuLoad = cpuUse; cpuTemp = cpuTemperature; gpuLoad = gpuUse; gpuTemp = gpuTemperature;
            ramLoad = memoryUse; ramUsed = usedBytes; ramTotal = totalBytes; cpuClock = clockMHz; cpuFan = fanRpm;
            vramText = vramInfo; vramLoad = vramPercent; coreText = cores; sensorReady = ready; showFanRow = fanVisible;
            Invalidate();
        }

        public void SetDisplayOptions(bool cpuClockVisible, bool fanVisible, bool gpuLoadVisible, bool ramVisible,
            bool vramVisible, bool coresVisible, bool sensorStatusVisible)
        {
            showCpuClockRow = cpuClockVisible; showFanRow = fanVisible; showGpuLoadRow = gpuLoadVisible;
            showRamRow = ramVisible; showVramRow = vramVisible; showCoresRow = coresVisible;
            showSensorStatusRow = sensorStatusVisible;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w < 100 || h < 100) return;
            if (theme == 0) g.Clear(Color.Black);
            else
                using (LinearGradientBrush bg = new LinearGradientBrush(ClientRectangle, background, Color.FromArgb(Math.Min(255, background.R + 7), Math.Min(255, background.G + 16), Math.Min(255, background.B + 24)), 90f)) g.FillRectangle(bg, ClientRectangle);
            DrawAmbientGrid(g, w, h);

            using (Font eyebrow = new Font("Segoe UI Semibold", 8.2F, FontStyle.Bold))
            using (Font title = new Font("Segoe UI Semibold", 18F, FontStyle.Bold))
            using (SolidBrush bright = new SolidBrush(foreground))
            using (SolidBrush soft = new SolidBrush(muted))
            using (SolidBrush accent = new SolidBrush(cyan))
            {
                g.DrawString("SYSTEM  /  LIVE TELEMETRY", eyebrow, accent, 25, 16);
                g.DrawString("Sistem durumu", title, bright, 23, 33);
                using (SolidBrush dot = new SolidBrush(sensorReady ? mint : Color.FromArgb(255, 177, 79)))
                {
                    g.FillEllipse(dot, w - 219, 20, 8, 8);
                    g.DrawString(sensorReady ? "CANLI" : "SENSÖR BEKLENİYOR", eyebrow, soft, w - 205, 16);
                }
            }

            int top = 65;
            int gap = 16;
            const int cardW = 220;
            const int cardH = 164;
            int cardsWidth = cardW * 2 + gap;
            int cardsLeft = Math.Max(22, (w - cardsWidth) / 2);
            DrawGaugeCard(g, new Rectangle(cardsLeft, top, cardW, cardH), "CPU", cpuTemp, cpuLoad, indicatorCpu, "İŞLEMCİ");
            DrawGaugeCard(g, new Rectangle(cardsLeft + cardW + gap, top, cardW, cardH), "GPU", gpuTemp, gpuLoad, indicatorGpu, "GRAFİK İŞLEMCİSİ");

            int rowsTop = top + cardH + 15;
            int footerHeight = showCoresRow ? (showSensorStatusRow ? 63 : 45) : (showSensorStatusRow ? 48 : 0);
            int rowCount = (showCpuClockRow ? 1 : 0) + (showFanRow ? 1 : 0) + (showGpuLoadRow ? 1 : 0) + (showRamRow ? 1 : 0) + (showVramRow ? 1 : 0);
            int rowGap = 4;
            int maxRowsHeight = h - rowsTop - footerHeight - 17;
            int rowHeight = rowCount == 0 ? 0 : Math.Max(20, Math.Min(48, (maxRowsHeight - rowGap * (rowCount - 1)) / rowCount));
            int rowIndex = 0;
            Action<string, string, float?, Color> row = delegate(string heading, string value, float? progress, Color accent)
            {
                DrawMetricRow(g, w, rowsTop + rowIndex * (rowHeight + rowGap), rowHeight, heading, value, progress, accent);
                rowIndex++;
            };
            if (showCpuClockRow) row("CPU FREKANSI", cpuClock.HasValue ? cpuClock.Value.ToString("0") + " MHz" : "VERİ YOK", cpuClock.HasValue ? Math.Min(100, cpuClock.Value / 55f) : (float?)null, indicatorCpu);
            if (showFanRow) row("FAN HIZI", cpuFan.HasValue ? cpuFan.Value.ToString("0") + " RPM" : "VERİ YOK", cpuFan.HasValue ? Math.Min(100, cpuFan.Value / 25f) : (float?)null, indicatorGpu);
            if (showGpuLoadRow) row("GPU YÜKÜ", gpuLoad.HasValue ? gpuLoad.Value.ToString("0") + "%" : "VERİ YOK", gpuLoad, indicatorCpu);
            string ramValue = ramTotal > 0 ? (ramUsed / 1073741824.0).ToString("0.0") + " / " + (ramTotal / 1073741824.0).ToString("0.0") + " GB" : "VERİ YOK";
            if (showRamRow) row("RAM BELLEĞİ", ramValue, ramLoad, indicatorGpu);
            if (showVramRow) row("GPU BELLEĞİ", vramText ?? "VERİ YOK", vramLoad, indicatorCpu);
            if (footerHeight > 0)
            {
                int footerY = rowsTop + (rowCount > 0 ? rowCount * (rowHeight + rowGap) - rowGap : 0) + 8;
                DrawFooter(g, w, footerY, footerHeight, coreText);
            }
        }

        private void DrawAmbientGrid(Graphics g, int w, int h)
        {
            using (Pen grid = new Pen(Color.FromArgb(theme == 1 ? 15 : 12, cyan), 1f))
            {
                for (int x = 14; x < w; x += 36) g.DrawLine(grid, x, 0, x, h);
                for (int y = 10; y < h; y += 36) g.DrawLine(grid, 0, y, w, y);
            }
            using (Pen edge = new Pen(Color.FromArgb(70, cyan), 1.2f))
            {
                g.DrawLine(edge, 0, h - 3, w * 0.48f, h - 3);
                g.DrawLine(edge, w * 0.86f, h - 3, w, h - 3);
            }
        }

        private void DrawGaugeCard(Graphics g, Rectangle bounds, string label, float? temperature, float? load, Color glow, string subtitle)
        {
            FillCard(g, bounds, 18);

            float cx = bounds.X + bounds.Width / 2f;
            float cy = bounds.Y + 73;
            const float radius = 44f;
            RectangleF arcRect = new RectangleF(cx - radius, cy - radius, radius * 2, radius * 2);
            for (int i = 0; i < 34; i++)
            {
                float angle = (135 + i * (270f / 33f)) * (float)Math.PI / 180f;
                float inner = radius + 15, outer = radius + (i % 4 == 0 ? 24 : 20);
                PointF a = new PointF(cx + (float)Math.Cos(angle) * inner, cy + (float)Math.Sin(angle) * inner);
                PointF b = new PointF(cx + (float)Math.Cos(angle) * outer, cy + (float)Math.Sin(angle) * outer);
                using (Pen tick = new Pen(Color.FromArgb(i % 4 == 0 ? 105 : 50, muted), i % 4 == 0 ? 1.8f : 1f)) g.DrawLine(tick, a, b);
            }
            using (Pen baseRing = new Pen(track, 13f))
            {
                baseRing.StartCap = baseRing.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.DrawArc(baseRing, arcRect, 135, 270);
            }
            if (temperature.HasValue)
            {
                float progress = Math.Max(0, Math.Min(1, temperature.Value / 100f));
                using (Pen glowWide = new Pen(Color.FromArgb(28, glow), 27f))
                using (Pen glowSoft = new Pen(Color.FromArgb(55, glow), 18f))
                using (Pen arc = new Pen(glow, 8f))
                {
                    glowWide.StartCap = glowWide.EndCap = arc.StartCap = arc.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    glowSoft.StartCap = glowSoft.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    float sweep = 270 * progress;
                    g.DrawArc(glowWide, arcRect, 135, sweep);
                    g.DrawArc(glowSoft, arcRect, 135, sweep);
                    g.DrawArc(arc, arcRect, 135, sweep);
                }
            }

            using (Font number = new Font("Segoe UI Semibold", 22f, FontStyle.Bold))
            using (Font unit = new Font("Segoe UI Semibold", 10F, FontStyle.Bold))
            using (Font name = new Font("Segoe UI Semibold", 11F, FontStyle.Bold))
            using (Font useFont = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold))
            using (SolidBrush white = new SolidBrush(foreground))
            using (SolidBrush cyanBrush = new SolidBrush(accentText))
            using (SolidBrush soft = new SolidBrush(muted))
            using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                string value = temperature.HasValue ? temperature.Value.ToString("0.0") : "—";
                g.DrawString(value, number, white, new RectangleF(cx - radius, cy - 29, radius * 2, 40), center);
                g.DrawString(temperature.HasValue ? "°C" : "SENSÖR YOK", temperature.HasValue ? unit : useFont, temperature.HasValue ? cyanBrush : soft, new RectangleF(cx - radius, cy + 10, radius * 2, 20), center);
                g.DrawString(label, name, white, new RectangleF(bounds.X + 10, bounds.Y + 112, bounds.Width - 20, 20), center);
                string loadText = load.HasValue ? "KULLANIM  " + load.Value.ToString("0") + "%" : "KULLANIM  VERİ YOK";
                SizeF chipSize = g.MeasureString(loadText, useFont);
                RectangleF chip = new RectangleF(cx - Math.Min(bounds.Width - 32, chipSize.Width + 28) / 2, bounds.Y + 136, Math.Min(bounds.Width - 32, chipSize.Width + 28), 21);
                FillRound(g, chip, Color.FromArgb(70, glow), Color.FromArgb(110, glow), 9);
                g.DrawString(loadText, useFont, cyanBrush, chip, center);
            }
        }

        private void DrawMetricRow(Graphics g, int width, int y, int height, string title, string value, float? percent, Color accent)
        {
            Rectangle rect = new Rectangle(22, y, width - 44, height);
            FillCard(g, rect, 10);
            int labelWidth = Math.Max(125, (int)(rect.Width * 0.27));
            int valueWidth = Math.Max(115, (int)(rect.Width * 0.23));
            int barX = rect.X + labelWidth;
            int barWidth = Math.Max(70, rect.Width - labelWidth - valueWidth - 42);
            using (Font labelFont = new Font("Segoe UI Semibold", 8.6F, FontStyle.Bold))
            using (Font valueFont = new Font("Segoe UI Semibold", 9.5F, FontStyle.Bold))
            using (SolidBrush low = new SolidBrush(muted))
            using (SolidBrush bright = new SolidBrush(foreground))
            using (StringFormat mid = new StringFormat { LineAlignment = StringAlignment.Center })
            {
                g.DrawString(title, labelFont, low, new RectangleF(rect.X + 16, rect.Y, labelWidth - 20, rect.Height), mid);
                RectangleF trackRect = new RectangleF(barX, rect.Y + rect.Height * 0.36f, barWidth, Math.Max(7, rect.Height * 0.28f));
                FillRound(g, trackRect, track, Color.Transparent, 8);
                if (percent.HasValue)
                {
                    float fill = Math.Max(0.015f, Math.Min(1f, percent.Value / 100f));
                    RectangleF fillRect = new RectangleF(trackRect.X, trackRect.Y, Math.Max(trackRect.Height, trackRect.Width * fill), trackRect.Height);
                    FillRound(g, fillRect, Color.FromArgb(75, accent), accent, 8);
                    using (Pen glow = new Pen(Color.FromArgb(42, accent), trackRect.Height + 10))
                    {
                        glow.StartCap = glow.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        g.DrawLine(glow, trackRect.X + 2, trackRect.Y + trackRect.Height / 2, fillRect.Right - 2, trackRect.Y + trackRect.Height / 2);
                    }
                }
                using (StringFormat right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    g.DrawString(value, valueFont, bright, new RectangleF(rect.Right - valueWidth - 14, rect.Y, valueWidth, rect.Height), right);
            }
        }

        private void DrawFooter(Graphics g, int width, int y, int footerHeight, string cores)
        {
            Rectangle rect = new Rectangle(22, y, width - 44, footerHeight);
            FillCard(g, rect, 13);
            using (Font badgeFont = new Font("Segoe UI Semibold", 8.5F, FontStyle.Bold))
            using (SolidBrush main = new SolidBrush(foreground))
            using (SolidBrush dot = new SolidBrush(sensorReady ? mint : Color.FromArgb(255, 177, 79)))
            {
                if (showSensorStatusRow)
                {
                    g.FillEllipse(dot, rect.X + 16, rect.Y + (showCoresRow ? 14 : 20), 9, 9);
                    g.DrawString(sensorReady ? "DURUM: SENSÖRLER AKTİF" : "DURUM: SENSÖR VERİSİ SINIRLI", badgeFont, main, rect.X + 33, rect.Y + (showCoresRow ? 9 : 15));
                }
                if (showCoresRow && cores != null)
                {
                    string compact = "CPU ÇEKİRDEKLERİ   " + cores.Replace("\r\n", "     ·     ");
                    using (Font noteFont = new Font("Segoe UI", 8F))
                    using (SolidBrush note = new SolidBrush(muted))
                        g.DrawString(compact, noteFont, note, new RectangleF(rect.X + 16, rect.Y + (showSensorStatusRow ? 39 : 11), rect.Width - 32, 29));
                }
            }
        }

        private void FillCard(Graphics g, Rectangle bounds, int radius)
        {
            using (LinearGradientBrush fill = new LinearGradientBrush(bounds, cardTop, cardBottom, 90f))
            using (GraphicsPath path = Rounded(bounds, radius))
            using (Pen outline = new Pen(Color.FromArgb(theme == 1 ? 170 : 125, border), 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(outline, path);
            }
            using (Pen glint = new Pen(Color.FromArgb(theme == 1 ? 90 : 50, cyan), 1f))
            {
                g.DrawLine(glint, bounds.X + radius, bounds.Y + 1, bounds.Right - radius, bounds.Y + 1);
            }
        }

        private static void FillRound(Graphics g, RectangleF bounds, Color fill, Color outline, int radius)
        {
            using (GraphicsPath path = Rounded(Rectangle.Round(bounds), radius))
            using (SolidBrush brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
                if (outline.A > 0) using (Pen pen = new Pen(outline, 1f)) g.DrawPath(pen, path);
            }
        }

        private static GraphicsPath Rounded(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private sealed class OverlayForm : Form
    {
        private readonly Label text;
        private readonly System.Windows.Forms.Timer renderTimer;
        private long paintedFrames;
        private long sampleStarted;
        private int measuredFps = 1;

        public OverlayForm()
        {
            Text = "Canlı Sistem Kullanımı Overlay";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AllowTransparency = true;
            BackColor = Color.Fuchsia;
            TransparencyKey = Color.Fuchsia;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(2);
            text = new Label
            {
                AutoSize = true,
                BackColor = Color.Fuchsia,
                ForeColor = overlayTextColor,
                Font = new Font("Segoe UI Semibold", 10F, FontStyle.Bold),
                Text = "CPU —   |   GPU —   |   RAM —   |   FPS Veri yok",
                Location = Point.Empty
            };
            Controls.Add(text);
            ApplyOverlayColor();
            renderTimer = new System.Windows.Forms.Timer { Interval = 16 };
            renderTimer.Tick += delegate
            {
                if (!Visible) return;
                Invalidate();
                long now = Stopwatch.GetTimestamp();
                long elapsedTicks = now - sampleStarted;
                if (elapsedTicks >= Stopwatch.Frequency / 2)
                {
                    long frames = Interlocked.Exchange(ref paintedFrames, 0);
                    double elapsed = (double)elapsedTicks / Stopwatch.Frequency;
                    measuredFps = Math.Max(1, (int)Math.Round(frames / elapsed));
                    sampleStarted = now;
                    UpdateOverlayText();
                }
            };
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(work.Left + 16, work.Top + 16);
        }

        public void StartTicker()
        {
            Interlocked.Exchange(ref paintedFrames, 0);
            sampleStarted = Stopwatch.GetTimestamp();
            renderTimer.Start();
        }

        public void StopTicker() { renderTimer.Stop(); }

        public int GetOverlayFps() { return measuredFps; }

        public void SetOverlayText(string value)
        {
            text.Text = value;
            PerformLayout();
        }

        public void ApplyOverlayColor() { text.ForeColor = overlayTextColor; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Interlocked.Increment(ref paintedFrames);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) renderTimer.Dispose();
            base.Dispose(disposing);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000020 | 0x00000080 | 0x08000000; // transparent, tool window, no activate
                return cp;
            }
        }
    }

    private sealed class HotkeyDialog : Form
    {
        private readonly TextBox capture;
        private readonly Label hint;
        public int Modifiers { get; private set; }
        public int VirtualKey { get; private set; }

        public HotkeyDialog(int modifiers, int key)
        {
            Text = "Overlay kısayolu";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(370, 142);
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Modifiers = modifiers; VirtualKey = key;
            Controls.Add(new Label { Text = "Yeni kısayol için tuş kombinasyonuna bas:", Location = new Point(14, 12), Size = new Size(340, 24) });
            capture = new TextBox { ReadOnly = true, Location = new Point(14, 40), Size = new Size(340, 25), Text = HotkeyText() };
            capture.KeyDown += CaptureKeyDown;
            Controls.Add(capture);
            hint = new Label { Text = "En az bir değiştirici tuş kullan (Ctrl, Alt, Shift veya Win).", Location = new Point(14, 72), Size = new Size(340, 20) };
            Controls.Add(hint);
            Button ok = new Button { Text = "Tamam", Location = new Point(188, 103), Size = new Size(78, 27) };
            ok.Click += delegate
            {
                if (VirtualKey == 0 || Modifiers == 0) { hint.Text = "Önce geçerli bir kısayol tuşu seç."; return; }
                DialogResult = DialogResult.OK; Close();
            };
            Button cancel = new Button { Text = "İptal", Location = new Point(276, 103), Size = new Size(78, 27), DialogResult = DialogResult.Cancel };
            Controls.Add(ok); Controls.Add(cancel); CancelButton = cancel;
        }

        private void CaptureKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin) return;
            int mods = 0;
            if (e.Control) mods |= ModControl;
            if (e.Alt) mods |= ModAlt;
            if (e.Shift) mods |= ModShift;
            if (e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin) mods |= ModWin;
            Modifiers = mods;
            VirtualKey = (int)e.KeyCode;
            capture.Text = HotkeyText();
            e.SuppressKeyPress = true;
        }

        private string HotkeyText()
        {
            List<string> parts = new List<string>();
            if ((Modifiers & ModControl) != 0) parts.Add("Ctrl");
            if ((Modifiers & ModAlt) != 0) parts.Add("Alt");
            if ((Modifiers & ModShift) != 0) parts.Add("Shift");
            if ((Modifiers & ModWin) != 0) parts.Add("Win");
            if (VirtualKey != 0) parts.Add(((Keys)VirtualKey).ToString());
            return parts.Count == 0 ? "Tuş bekleniyor..." : String.Join(" + ", parts.ToArray());
        }
    }

    private sealed class GameFrameCounter
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int StartEngineDelegate();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void StopEngineDelegate();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetFpsDelegate(uint processId);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void GetDiagnosticsDelegate(uint processId, out ulong totalPresentEvents, out ulong totalDisplayedFrames, out ulong processDisplayedFrames, out uint traceExitCode, out uint eventsLost, out uint buffersLost, out uint overflowedPresents);

        private readonly object gate = new object();
        private IntPtr module;
        private string extractedPath;
        private StartEngineDelegate startEngine;
        private StopEngineDelegate stopEngine;
        private GetFpsDelegate getFps;
        private GetDiagnosticsDelegate getDiagnostics;
        private bool running;
        private string startError;

        public void Start()
        {
            lock (gate) if (running) return;
            try
            {
                string resourceName = Assembly.GetExecutingAssembly().GetManifestResourceNames()
                    .FirstOrDefault(delegate(string name) { return name.EndsWith("PresentMonFpsBridge.dll", StringComparison.OrdinalIgnoreCase); });
                if (resourceName == null) throw new InvalidOperationException("Yerleşik PresentMon FPS motoru bulunamadı.");
                string fileName = Path.Combine(Path.GetTempPath(), "SystemMonitorFps_" + Process.GetCurrentProcess().Id + "_" + Guid.NewGuid().ToString("N") + ".dll");
                using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                using (FileStream output = new FileStream(fileName, FileMode.CreateNew, FileAccess.Write, FileShare.None)) input.CopyTo(output);
                extractedPath = fileName;
                module = NativeLibrary.Load(extractedPath);
                startEngine = Marshal.GetDelegateForFunctionPointer<StartEngineDelegate>(NativeLibrary.GetExport(module, "SystemMonitorFpsStart"));
                stopEngine = Marshal.GetDelegateForFunctionPointer<StopEngineDelegate>(NativeLibrary.GetExport(module, "SystemMonitorFpsStop"));
                getFps = Marshal.GetDelegateForFunctionPointer<GetFpsDelegate>(NativeLibrary.GetExport(module, "SystemMonitorFpsGet"));
                getDiagnostics = Marshal.GetDelegateForFunctionPointer<GetDiagnosticsDelegate>(NativeLibrary.GetExport(module, "SystemMonitorFpsGetDiagnostics"));
                int error = startEngine();
                if (error != 0) throw new InvalidOperationException("PresentMon ETW başlatılamadı. Windows hata kodu: " + error.ToString());
                running = true;
                startError = null;
                DiagnosticLog.Write("INFO", "FPS", "PresentMon ETW oturumu başladı; Microsoft-Windows-DxgKrnl, DXGI ve D3D9 sağlayıcılarının etkinleştirilmesi başarılı.");
            }
            catch (Exception ex)
            {
                startError = ex.ToString();
                DiagnosticLog.Write("ERROR", "FPS", "PresentMon FPS motoru başlatılamadı: " + ex);
                ReleaseEngine();
            }
        }

        public int? GetFps(int processId)
        {
            if (processId <= 0 || processId == Process.GetCurrentProcess().Id) return null;
            lock (gate)
            {
                if (!running || getFps == null) return null;
                int fps = getFps((uint)processId);
                return fps > 0 ? (int?)fps : null;
            }
        }

        public string GetDiagnosticSummary(int processId)
        {
            lock (gate)
            {
                if (!running || getDiagnostics == null)
                    return "ETW motoru çalışmıyor. " + (String.IsNullOrEmpty(startError) ? "Başlatma kaydı yok." : startError);

                ulong totalPresentEvents, totalDisplayedFrames, processDisplayedFrames;
                uint traceExitCode, eventsLost, buffersLost, overflowedPresents;
                getDiagnostics((uint)Math.Max(0, processId), out totalPresentEvents, out totalDisplayedFrames, out processDisplayedFrames, out traceExitCode, out eventsLost, out buffersLost, out overflowedPresents);

                string details = "ETW Present olayları=" + totalPresentEvents.ToString() + ", ekranlanan kareler=" + totalDisplayedFrames.ToString() + ", bu PID için kare örnekleri=" + processDisplayedFrames.ToString() + ", kayıp olay/buffer=" + eventsLost.ToString() + "/" + buffersLost.ToString() + ", PresentMon taşması=" + overflowedPresents.ToString() + ".";
                if (traceExitCode != 997 && traceExitCode != 0)
                    return "ETW tüketici iş parçacığı durdu; ProcessTrace hata kodu=" + traceExitCode.ToString() + ". " + details;
                if (processId <= 0) return "Ön plan penceresinin PID değeri alınamadı. " + details;
                if (totalPresentEvents == 0)
                    return "ETW oturumu açık ancak PresentData henüz hiçbir tamamlanmış Present olayı çözümlemedi. Aktif bir grafik uygulaması olmayabilir veya Windows/oyun ETW olaylarını sunmuyor olabilir. " + details;
                if (processDisplayedFrames == 0)
                    return "ETW olayları başka süreçlerden geliyor ancak ön plandaki PID için ekranlanan kare kaydı yok. Pencere masaüstü olabilir, ön plan PID'si oyun süreci olmayabilir ya da oyun/koruma yazılımı ETW verisini engelliyor olabilir. " + details;
                if (processDisplayedFrames < 3)
                    return "Bu süreçten yalnızca " + processDisplayedFrames.ToString() + " ekranlanan kare örneği geldi; FPS hesaplamak için en az 3 örnek gerekiyor. " + details;
                if (eventsLost > 0 || buffersLost > 0 || overflowedPresents > 0)
                    return "ETW veri kaybı veya PresentMon tampon taşması var; ölçüm henüz kararlı değil. " + details;
                return "Kare olayları geliyor fakat ölçüm aralığı FPS hesaplamak için yeterli değil. " + details;
            }
        }

        public void Stop()
        {
            lock (gate) ReleaseEngine();
        }

        private void ReleaseEngine()
        {
            if (running && stopEngine != null) try { stopEngine(); } catch { }
            running = false;
            getFps = null;
            getDiagnostics = null;
            stopEngine = null;
            startEngine = null;
            if (module != IntPtr.Zero) { try { NativeLibrary.Free(module); } catch { } module = IntPtr.Zero; }
            if (!String.IsNullOrEmpty(extractedPath)) { try { File.Delete(extractedPath); } catch { } extractedPath = null; }
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        private readonly Color background, menu, accent;
        public MenuColors(Color bg, Color menuBg, Color highlight) { background = bg; menu = menuBg; accent = highlight; }
        public override Color ToolStripDropDownBackground { get { return menu; } }
        public override Color MenuItemSelected { get { return Color.FromArgb(60, accent); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(60, accent); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(60, accent); } }
        public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(80, accent); } }
        public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(80, accent); } }
        public override Color MenuBorder { get { return accent; } }
        public override Color MenuItemBorder { get { return accent; } }
        public override Color ImageMarginGradientBegin { get { return menu; } }
        public override Color ImageMarginGradientMiddle { get { return menu; } }
        public override Color ImageMarginGradientEnd { get { return menu; } }
        public override Color ToolStripBorder { get { return background; } }
    }
}
