using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using WpfColor = System.Windows.Media.Color;

namespace CodexPillApp
{
    public enum AgentPhase
    {
        Idle,
        Thinking,
        Coding,
        Running,
        Reading,
        Subagent,
        Waiting,
        Done,
        Error
    }

    public class PillSettings
    {
        public string theme = "light";       // "light" | "dark"
        public double scale = 1.0;           // 0.85 .. 1.35
        public string acrylicLevel = "standard"; // "clear" (高透) | "standard" (标准亚克力) | "frosted" (柔雾)
        public string language = "en";       // "en" | "zh"
        public double left = -99999;
        public double top = -99999;
        public bool visible = true;
        public string command = "";
        public long commandSeq = 0;
    }

    // =======================================================================
    // Fluent Acrylic for Windows 11
    // - WS_POPUP without WS_CAPTION / WS_SYSMENU + SetWindowThemeAttribute => ZERO red [x] button!
    // - DWMWCP_DONOTROUND => skip the heavy native Win11 shadow. Corners are clipped in glass.
    // - Win11: transparent WPF client + host backdrop glass window for live blur
    // - Older Windows: SetWindowCompositionAttribute acrylic fallback
    // =======================================================================
    public static class FluentNative
    {
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int X, int Y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] internal static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS m);
        [DllImport("uxtheme.dll")] internal static extern int SetWindowThemeAttribute(IntPtr hWnd, int wtype, ref WTA_OPTIONS attributes, uint size);

        [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int L, R, T, B; }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
        [StructLayout(LayoutKind.Sequential)] internal struct WTA_OPTIONS { public uint Flags; public uint Mask; }
        [StructLayout(LayoutKind.Sequential)] internal struct AccentPolicy { public int AccentState; public int AccentFlags; public uint GradientColor; public int AnimationId; }
        [StructLayout(LayoutKind.Sequential)] internal struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public IntPtr SizeOfData; }

        const int GWL_STYLE = -16;
        const int GWL_EXSTYLE = -20;
        const int WS_CAPTION = 0x00C00000;
        const int WS_THICKFRAME = 0x00040000;
        const int WS_BORDER = 0x00800000;
        const int WS_DLGFRAME = 0x00400000;
        const int WS_SYSMENU = 0x00080000;
        const int WS_MINIMIZEBOX = 0x00020000;
        const int WS_MAXIMIZEBOX = 0x00010000;
        const int WS_POPUP = unchecked((int)0x80000000);

        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_NOACTIVATE = 0x08000000;

        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_NOACTIVATE = 0x0010;
        const uint SWP_FRAMECHANGED = 0x0020;
        const uint SWP_NOCOPYBITS = 0x0100;

        const int WM_GETMINMAXINFO = 0x0024;
        const int WM_NCCALCSIZE = 0x0083;
        const int WM_NCLBUTTONDOWN = 0x00A1;
        const int HTCAPTION = 2;

        const int DWMWA_NCRENDERING_POLICY = 2;
        const int DWMNCRP_DISABLED = 1;
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        const int DWMWA_BORDER_COLOR = 34;
        const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);
        const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
        const int DWMWCP_DONOTROUND = 1;
        const int DWMWCP_ROUND = 2;
        const int DWMSBT_NONE = 1;
        const int DWMSBT_TRANSIENTWINDOW = 3;

        const int WCA_ACCENT_POLICY = 19;
        const int ACCENT_DISABLED = 0;
        const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

        public static void PrepareWindow(Window w)
        {
            w.WindowStyle = WindowStyle.None;
            w.ResizeMode = ResizeMode.NoResize;
            w.AllowsTransparency = false;
            w.Background = Brushes.Transparent;
            w.ShowInTaskbar = false;
            w.Topmost = true;
            w.UseLayoutRounding = true;
        }

        public static void Attach(Window win, bool dark, string acrylicLevel, bool noActivate)
        {
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return;

            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src != null)
            {
                if (src.CompositionTarget != null)
                    src.CompositionTarget.BackgroundColor = Colors.Transparent;
                src.AddHook(WndProc);
            }

            // 1. Suppress ALL non-client caption / close button drawing in uxtheme & Win32 style
            try
            {
                WTA_OPTIONS wta = new WTA_OPTIONS { Flags = 0x0Fu, Mask = 0x0Fu };
                SetWindowThemeAttribute(hwnd, 1 /* WTA_NONCLIENT */, ref wta, (uint)Marshal.SizeOf(wta));
            }
            catch { }

            int style = GetWindowLong(hwnd, GWL_STYLE);
            style = (style & ~(WS_CAPTION | WS_THICKFRAME | WS_BORDER | WS_DLGFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX)) | WS_POPUP;
            SetWindowLong(hwnd, GWL_STYLE, style);

            int ex = GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW;
            if (noActivate) ex |= WS_EX_NOACTIVATE;
            SetWindowLong(hwnd, GWL_EXSTYLE, ex);

            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);

            // 2. Skip native Win11 rounded corners. Those corners also paint the heavy DWM shadow.
            int corner = DWMWCP_DONOTROUND;
            try { DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, 4); } catch { }
            HideSystemBorder(hwnd);
            DisableShadow(hwnd);

            // 3. Apply Fluent Acrylic. Win11 needs the glass frame extended into the client area.
            ApplyAcrylicMaterial(win, dark, acrylicLevel);
        }

        public static void HideSystemBorder(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            int none = DWMWA_COLOR_NONE;
            try { DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref none, 4); } catch { }
        }

        public static void DisableShadow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            int disabled = DWMNCRP_DISABLED;
            try { DwmSetWindowAttribute(hwnd, DWMWA_NCRENDERING_POLICY, ref disabled, 4); } catch { }
        }

        public static void ApplyAcrylicMaterial(Window win, bool dark, string acrylicLevel)
        {
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return;

            int darkFlag = dark ? 1 : 0;
            try { DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkFlag, 4); } catch { }
            HideSystemBorder(hwnd);
            DisableShadow(hwnd);

            // Win11 Desktop Acrylic via DWMWA_SYSTEMBACKDROP_TYPE falls back to a solid sheet
            // on these popup WPF windows. Keep the client transparent so the host-backdrop
            // glass window behind it can show live blur.
            if (TryMakeClientTransparent(hwnd)) return;
            ApplyLegacyAcrylic(hwnd, dark, acrylicLevel);
        }

        private static bool TryMakeClientTransparent(IntPtr hwnd)
        {
            try
            {
                MARGINS glass = new MARGINS { L = -1, R = -1, T = -1, B = -1 };
                DwmExtendFrameIntoClientArea(hwnd, ref glass);
                SetAccentPolicy(hwnd, ACCENT_DISABLED, 0, 0);

                int none = DWMSBT_NONE;
                int hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref none, 4);
                return hr == 0;
            }
            catch
            {
                return false;
            }
        }

        private static void ApplyLegacyAcrylic(IntPtr hwnd, bool dark, string acrylicLevel)
        {
            try
            {
                int none = DWMSBT_NONE;
                try { DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref none, 4); } catch { }

                // Legacy accent acrylic only works when the glass frame is not extended.
                MARGINS noneMargins = new MARGINS { L = 0, R = 0, T = 0, B = 0 };
                DwmExtendFrameIntoClientArea(hwnd, ref noneMargins);

                string lvl = (acrylicLevel ?? "standard").Trim().ToLowerInvariant();
                uint alpha;
                if (lvl == "clear")
                    alpha = dark ? 0x48u : 0x3Cu;
                else if (lvl == "frosted")
                    alpha = dark ? 0x92u : 0x88u;
                else
                    alpha = dark ? 0x6Cu : 0x5Eu;

                uint bgr = dark ? 0x00241D1Au : 0x00FCFAF9u;
                uint grad = (alpha << 24) | bgr;
                SetAccentPolicy(hwnd, ACCENT_ENABLE_ACRYLICBLURBEHIND, 2, grad);
            }
            catch { }
        }

        private static void SetAccentPolicy(IntPtr hwnd, int accentState, int accentFlags, uint gradientColor)
        {
            AccentPolicy accent = new AccentPolicy
            {
                AccentState = accentState,
                AccentFlags = accentFlags,
                GradientColor = gradientColor,
                AnimationId = 0
            };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                WindowCompositionAttributeData data = new WindowCompositionAttributeData
                {
                    Attribute = WCA_ACCENT_POLICY,
                    SizeOfData = new IntPtr(size),
                    Data = ptr
                };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        public static void NativeDragMove(Window win)
        {
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return;
            ReleaseCapture();
            SendMessage(hwnd, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
        }

        public static void MoveFlyout(Window win, double left, double top)
        {
            if (win == null) return;
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero)
            {
                win.Left = left;
                win.Top = top;
                return;
            }

            double sx = 1.0, sy = 1.0;
            PresentationSource src = PresentationSource.FromVisual(win);
            if (src != null && src.CompositionTarget != null)
            {
                sx = src.CompositionTarget.TransformToDevice.M11;
                sy = src.CompositionTarget.TransformToDevice.M22;
            }

            int x = (int)Math.Round(left * sx);
            int y = (int)Math.Round(top * sy);
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOCOPYBITS);
            RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100 | 0x0400);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_NCCALCSIZE)
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == WM_GETMINMAXINFO)
            {
                try
                {
                    MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                    mmi.ptMinTrackSize.x = 1;
                    mmi.ptMinTrackSize.y = 1;
                    Marshal.StructureToPtr(mmi, lParam, true);
                    handled = true;
                }
                catch { }
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        public static bool FocusAntigravityWindow()
        {
            try
            {
                IntPtr best = IntPtr.Zero;
                int self = Process.GetCurrentProcess().Id;
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id == self || p.MainWindowHandle == IntPtr.Zero) continue;
                        string pn = (p.ProcessName ?? "").ToLowerInvariant();
                        string title = p.MainWindowTitle ?? "";
                        if (pn.Contains("antigravity") || title.IndexOf("Antigravity", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            best = p.MainWindowHandle;
                            if (pn.Contains("antigravity")) break;
                        }
                    }
                    catch { }
                }
                if (best != IntPtr.Zero)
                {
                    if (IsIconic(best)) ShowWindow(best, 9);
                    SetForegroundWindow(best);
                    return true;
                }
            }
            catch { }
            return false;
        }
    }

    public static class Palette
    {
        public static Color Fg(bool dark) { return dark ? WpfColor.FromRgb(244, 245, 248) : WpfColor.FromRgb(24, 25, 29); }
        public static Color Muted(bool dark) { return Fg(dark); }
        public static Color Accent(bool dark) { return dark ? WpfColor.FromRgb(139, 148, 255) : WpfColor.FromRgb(79, 70, 229); }
        public static Color Divider(bool dark) { return dark ? WpfColor.FromArgb(44, 255, 255, 255) : WpfColor.FromArgb(28, 0, 0, 0); }
        public static Color Hover(bool dark) { return dark ? WpfColor.FromArgb(28, 255, 255, 255) : WpfColor.FromArgb(18, 0, 0, 0); }
        public static Color Rim(bool dark) { return dark ? WpfColor.FromArgb(48, 255, 255, 255) : WpfColor.FromArgb(30, 0, 0, 0); }
    }

    public class Program
    {
        private static Mutex _mutex;

        [STAThread]
        public static void Main(string[] args)
        {
            try { FluentNative.SetProcessDPIAware(); } catch { }

            string dataDir = GetDataDir();
            Directory.CreateDirectory(dataDir);
            string settingsPath = System.IO.Path.Combine(dataDir, "settings.json");
            string cliCmd = ParseCliArgs(args, settingsPath);

            bool createdNew;
            _mutex = new Mutex(true, @"Local\AntigravityAgyPillSingleton_v5", out createdNew);
            if (!createdNew)
            {
                if (string.IsNullOrEmpty(cliCmd)) WriteCommand(settingsPath, "show", null, 0, null);
                return;
            }
            if (cliCmd == "quit") return;

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            PillWindow win = new PillWindow(dataDir, settingsPath);
            win.Show();
            if (!win.CurrentSettings.visible) win.HideAll();
            app.Run();
            GC.KeepAlive(_mutex);
        }

        public static string GetDataDir()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string root = System.IO.Path.Combine(home, ".gemini", "antigravity", "sidecar_data");
            string dir = System.IO.Path.Combine(root, "agy-pill");
            string legacy = System.IO.Path.Combine(root, "codex-pill");
            try
            {
                Directory.CreateDirectory(dir);
                string nextSettings = System.IO.Path.Combine(dir, "settings.json");
                string legacySettings = System.IO.Path.Combine(legacy, "settings.json");
                if (!File.Exists(nextSettings) && File.Exists(legacySettings))
                {
                    foreach (string name in new[] { "settings.json", "bridge.json", "bridge-state.json" })
                    {
                        string src = System.IO.Path.Combine(legacy, name);
                        if (File.Exists(src)) File.Copy(src, System.IO.Path.Combine(dir, name), false);
                    }
                }
            }
            catch { }
            return dir;
        }

        public static string NormalizeTheme(string raw)
        {
            string t = (raw ?? "").Trim().ToLowerInvariant();
            return (t == "dark" || t == "obsidian") ? "dark" : "light";
        }

        public static string NormalizeAcrylicLevel(string raw)
        {
            string l = (raw ?? "").Trim().ToLowerInvariant();
            if (l == "clear" || l == "frosted") return l;
            return "standard";
        }

        public static string NormalizeLanguage(string raw)
        {
            string v = (raw ?? "").Trim().ToLowerInvariant();
            if (v == "zh" || v == "zh-cn" || v == "zh-hans" || v == "cn") return "zh";
            return "en";
        }

        private static string ParseCliArgs(string[] args, string settingsPath)
        {
            if (args == null || args.Length == 0) return "";
            string cmd = "", theme = null, level = null;
            double scale = 0;
            for (int i = 0; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim().ToLowerInvariant();
                if (a == "--reset") cmd = "reset";
                else if (a == "--hide") cmd = "hide";
                else if (a == "--show") cmd = "show";
                else if (a == "--quit") cmd = "quit";
                else if (a == "--demo" && i + 1 < args.Length) cmd = "demo:" + args[++i].Trim().ToLowerInvariant();
                else if (a == "--theme" && i + 1 < args.Length) { theme = NormalizeTheme(args[++i]); cmd = "apply"; }
                else if (a == "--acrylic" && i + 1 < args.Length) { level = NormalizeAcrylicLevel(args[++i]); cmd = "apply"; }
                else if (a == "--scale" && i + 1 < args.Length)
                {
                    double s;
                    if (double.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out s)) { scale = s; cmd = "apply"; }
                }
            }
            if (!string.IsNullOrEmpty(cmd)) WriteCommand(settingsPath, cmd, theme, scale, level);
            return cmd;
        }

        public static void WriteCommand(string settingsPath, string cmd, string theme, double scale, string level)
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                PillSettings s = LoadSettingsStatic(settingsPath, js);
                if (!string.IsNullOrEmpty(theme)) s.theme = NormalizeTheme(theme);
                if (!string.IsNullOrEmpty(level)) s.acrylicLevel = NormalizeAcrylicLevel(level);
                if (scale >= 0.75 && scale <= 1.5) s.scale = scale;
                if (cmd == "show" || cmd == "reset") s.visible = true;
                if (cmd == "hide") s.visible = false;
                s.command = cmd;
                s.commandSeq = DateTime.UtcNow.Ticks;
                File.WriteAllText(settingsPath, js.Serialize(s), Encoding.UTF8);
            }
            catch { }
        }

        public static PillSettings LoadSettingsStatic(string path, JavaScriptSerializer js)
        {
            try
            {
                if (File.Exists(path))
                {
                    PillSettings parsed = js.Deserialize<PillSettings>(File.ReadAllText(path, Encoding.UTF8));
                    if (parsed != null)
                    {
                        parsed.theme = NormalizeTheme(parsed.theme);
                        parsed.acrylicLevel = NormalizeAcrylicLevel(parsed.acrylicLevel);
                        parsed.language = NormalizeLanguage(parsed.language);
                        return parsed;
                    }
                }
            }
            catch { }
            return new PillSettings();
        }
    }

    // =======================================================================
    // 1. FLUENT TASK STATUS FLYOUT WINDOW
    //    Strictly ONLY: 任务标题 / 正在进行的 task（如有）/ 正在进行的工具调用
    // =======================================================================
    public class TaskStatusWindow : Window
    {
        private readonly Border _rimBorder;
        private readonly StackPanel _stack;
        private readonly TextBlock _titleBlock, _taskBlock, _toolBlock;
        public bool Dark;
        public string AcrylicLevel = "standard";
        public double ScaleFactor = 1.0;
        private bool _attached;

        public TaskStatusWindow()
        {
            FluentNative.PrepareWindow(this);
            this.Title = "AGY Pill Task";
            this.ShowActivated = false;
            this.Width = 276;
            this.Height = 64;

            _stack = new StackPanel { Margin = new Thickness(13, 10, 13, 11) };
            _titleBlock = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI"),
                FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
            };
            _taskBlock = new TextBlock
            {
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),
                FontSize = 13.5, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                Visibility = Visibility.Collapsed
            };
            _toolBlock = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Code, Consolas, Segoe UI, Microsoft YaHei UI"),
                FontSize = 13, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
            };
            _stack.Children.Add(_titleBlock);
            _stack.Children.Add(_taskBlock);
            _stack.Children.Add(_toolBlock);

            _rimBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                Child = _stack
            };

            this.Content = _rimBorder;
            this.Cursor = Cursors.Hand;
            this.MouseLeftButtonUp += delegate { FluentNative.FocusAntigravityWindow(); };
            this.SourceInitialized += delegate
            {
                _attached = true;
                FluentNative.Attach(this, Dark, AcrylicLevel, true);
                ApplyVisuals(Dark, AcrylicLevel, ScaleFactor);
            };
        }

        public void SetChromeOpacity(double opacity)
        {
            _rimBorder.Opacity = Math.Max(0, Math.Min(1, opacity));
        }

        public void ApplyVisuals(bool dark, string acrylicLevel, double scale)
        {
            Dark = dark;
            AcrylicLevel = acrylicLevel;
            ScaleFactor = scale;
            _stack.LayoutTransform = new ScaleTransform(scale, scale);
            _rimBorder.BorderThickness = new Thickness(1);
            _rimBorder.BorderBrush = new SolidColorBrush(Palette.Rim(dark));
            _titleBlock.Foreground = new SolidColorBrush(Palette.Fg(dark));
            _taskBlock.Foreground = new SolidColorBrush(Palette.Muted(dark));
            _toolBlock.Foreground = new SolidColorBrush(Palette.Accent(dark));
            if (_attached) FluentNative.ApplyAcrylicMaterial(this, dark, acrylicLevel);
            RecalcSize();
        }

        public void UpdateData(string title, string ongoingTask, string ongoingTool)
        {
            _titleBlock.Text = string.IsNullOrEmpty(title) ? "Antigravity" : title;
            if (string.IsNullOrEmpty(ongoingTask)) { _taskBlock.Text = ""; _taskBlock.Visibility = Visibility.Collapsed; }
            else { _taskBlock.Text = ongoingTask; _taskBlock.Visibility = Visibility.Visible; }
            _toolBlock.Text = string.IsNullOrEmpty(ongoingTool) ? "Idle" : ongoingTool;
            RecalcSize();
        }

        private void ResetCompactSpacing()
        {
            _stack.Margin = new Thickness(13, 10, 13, 11);
            _taskBlock.Margin = new Thickness(0, 3, 0, 0);
            _toolBlock.Margin = new Thickness(0, 3, 0, 0);
        }

        private void RecalcSize()
        {
            ResetCompactSpacing();
            Transform scaled = _stack.LayoutTransform;
            _stack.LayoutTransform = Transform.Identity;
            double logicalW = 276;
            _stack.Measure(new Size(logicalW - 28, double.PositiveInfinity));
            double logicalH = Math.Ceiling(_stack.DesiredSize.Height + 23);
            double w = Math.Round(logicalW * ScaleFactor);
            double h = Math.Round(logicalH * ScaleFactor);
            if (Math.Abs(this.Width - w) > 0.5) this.Width = w;
            if (Math.Abs(this.Height - h) > 0.5) this.Height = h;
            ApplyCenteredLineSpacing(logicalH);
            _stack.LayoutTransform = scaled ?? new ScaleTransform(ScaleFactor, ScaleFactor);
        }

        private void ApplyCenteredLineSpacing(double logicalH)
        {
            _stack.Measure(new Size(276 - 28, double.PositiveInfinity));
            // Keep a few pixels under the last line so "空闲" is not clipped by the rounded bottom edge.
            double extra = logicalH - _stack.DesiredSize.Height - 6;
            if (extra <= 0.5) return;

            int gaps = 1;
            if (_taskBlock.Visibility == Visibility.Visible) gaps++;
            double add = extra / gaps;

            if (_taskBlock.Visibility == Visibility.Visible)
            {
                _taskBlock.Margin = new Thickness(0, 3 + add, 0, 0);
                _toolBlock.Margin = new Thickness(0, 3 + add, 0, 0);
            }
            else
            {
                _toolBlock.Margin = new Thickness(0, 3 + add, 0, 0);
            }
        }
    }

    // =======================================================================
    // 2. FLUENT QUICK SEND FLYOUT WINDOW
    //    Placeholder: "发送新消息" + Right side ONLY single Accent Enter icon (↵)
    // =======================================================================
    public class QuickComposerWindow : Window
    {
        private readonly Border _rimBorder;
        private readonly Grid _row;
        private readonly TextBox _inputBox;
        private readonly TextBlock _placeholder;
        private readonly Border _sendBtn;
        private readonly System.Windows.Shapes.Path _enterPath;
        public bool Dark;
        public string AcrylicLevel = "standard";
        public double ScaleFactor = 1.0;
        private bool _attached;
        public Action<string> OnSubmitPrompt;

        public QuickComposerWindow()
        {
            FluentNative.PrepareWindow(this);
            this.Title = "New message";
            this.Width = 286;
            this.Height = 42;

            _row = new Grid { Margin = new Thickness(12, 4, 5, 4), Background = Brushes.Transparent };
            Grid row = _row;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid inputWrap = new Grid();
            _placeholder = new TextBlock
            {
                Text = "New message",
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),
                FontSize = 12.8, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Opacity = 1.0
            };
            _inputBox = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"),
                FontSize = 12.8, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 2, 6, 2)
            };
            _inputBox.TextChanged += delegate { _placeholder.Visibility = string.IsNullOrEmpty(_inputBox.Text) ? Visibility.Visible : Visibility.Collapsed; };
            _inputBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { RequestAnimatedClose(); e.Handled = true; }
                else if (e.Key == Key.Enter) { FireSubmit(); e.Handled = true; }
            };
            inputWrap.Children.Add(_placeholder);
            inputWrap.Children.Add(_inputBox);
            Grid.SetColumn(inputWrap, 0);

            _sendBtn = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(5),
                Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center
            };
            Canvas c = new Canvas { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _enterPath = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 13.2,3.5 L 13.2,8.8 C 13.2,10.2 12.1,11.3 10.7,11.3 L 3.3,11.3 M 6.4,8.3 L 3.1,11.3 L 6.4,14.3"),
                StrokeThickness = 1.75, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            c.Children.Add(_enterPath);
            _sendBtn.Child = c;
            _sendBtn.MouseEnter += delegate { _sendBtn.Background = new SolidColorBrush(Palette.Hover(Dark)); };
            _sendBtn.MouseLeave += delegate { _sendBtn.Background = Brushes.Transparent; };
            _sendBtn.MouseLeftButtonUp += delegate { FireSubmit(); };
            Grid.SetColumn(_sendBtn, 1);

            row.Children.Add(inputWrap);
            row.Children.Add(_sendBtn);

            _rimBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                Child = row
            };
            this.Content = _rimBorder;

            this.Deactivated += delegate { if (this.IsVisible) RequestAnimatedClose(); };
            this.SourceInitialized += delegate
            {
                _attached = true;
                FluentNative.Attach(this, Dark, AcrylicLevel, false);
                ApplyVisuals(Dark, AcrylicLevel, ScaleFactor);
            };
        }

        public void ApplyVisuals(bool dark, string acrylicLevel, double scale)
        {
            Dark = dark;
            AcrylicLevel = acrylicLevel;
            ScaleFactor = scale;
            _row.LayoutTransform = new ScaleTransform(scale, scale);
            _rimBorder.BorderThickness = new Thickness(1);
            this.Width = Math.Round(286 * scale);
            this.Height = Math.Round(42 * scale);

            _rimBorder.BorderBrush = new SolidColorBrush(Palette.Rim(dark));
            SolidColorBrush fg = new SolidColorBrush(Palette.Fg(dark));
            SolidColorBrush accent = new SolidColorBrush(Palette.Accent(dark));
            _inputBox.Foreground = fg;
            _inputBox.CaretBrush = accent;
            _placeholder.Foreground = fg;
            _enterPath.Stroke = accent;
            if (_attached) FluentNative.ApplyAcrylicMaterial(this, dark, acrylicLevel);
        }

        public void ApplyLanguage(bool zh)
        {
            string ph = zh ? "发送新消息" : "New message";
            this.Title = ph;
            _placeholder.Text = ph;
        }

        public Action RequestClose;

        public void SetChromeOpacity(double opacity)
        {
            _rimBorder.Opacity = Math.Max(0, Math.Min(1, opacity));
        }

        public void OpenAndFocus()
        {
            this.Show();
            this.Activate();
            _inputBox.Focus();
            _inputBox.SelectAll();
        }

        private void RequestAnimatedClose()
        {
            if (RequestClose != null) RequestClose();
            else this.Hide();
        }

        private void FireSubmit()
        {
            string text = (_inputBox.Text ?? "").Trim();
            _inputBox.Text = "";
            RequestAnimatedClose();
            if (OnSubmitPrompt != null) OnSubmitPrompt(text);
        }
    }

    // =======================================================================
    // Live host-backdrop glass behind each transparent WPF window
    // =======================================================================
    internal sealed class GlassBackdrop : IDisposable
    {
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const int DWMWA_USE_HOSTBACKDROPBRUSH = 17;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_DONOTROUND = 1;
        private const int DWMWCP_ROUND = 2;

        private static IntPtr _dispatcherQueue;

        private readonly HwndSource _source;
        private readonly Compositor _compositor;
        private readonly DesktopWindowTarget _target;
        private readonly Windows.UI.Composition.ContainerVisual _root;
        private readonly SpriteVisual _blurVisual;
        private readonly SpriteVisual _tintVisual;
        private readonly SpriteVisual _washVisual;
        private bool _disposed;

        public IntPtr Handle { get { return _source.Handle; } }

        [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICompositorDesktopInterop
        {
            void CreateDesktopWindowTarget(IntPtr hwndTarget, bool isTopmost, [MarshalAs(UnmanagedType.Interface)] out DesktopWindowTarget target);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DispatcherQueueOptions
        {
            public int dwSize;
            public int threadType;
            public int apartmentType;
        }

        [DllImport("CoreMessaging.dll")]
        private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int cmd);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        public static GlassBackdrop TryCreate()
        {
            try { return new GlassBackdrop(); }
            catch { return null; }
        }

        private GlassBackdrop()
        {
            EnsureDispatcherQueue();

            _source = new HwndSource(new HwndSourceParameters("CodexPillGlass")
            {
                WindowStyle = WS_POPUP,
                ExtendedWindowStyle = WS_EX_NOREDIRECTIONBITMAP | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TRANSPARENT,
                PositionX = 0,
                PositionY = 0,
                Width = 1,
                Height = 1
            });

            int on = 1;
            DwmSetWindowAttribute(_source.Handle, DWMWA_USE_HOSTBACKDROPBRUSH, ref on, 4);
            int corner = DWMWCP_DONOTROUND;
            DwmSetWindowAttribute(_source.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, 4);
            FluentNative.HideSystemBorder(_source.Handle);
            FluentNative.DisableShadow(_source.Handle);

            _compositor = new Compositor();
            ICompositorDesktopInterop interop = (ICompositorDesktopInterop)(object)_compositor;
            DesktopWindowTarget target;
            interop.CreateDesktopWindowTarget(_source.Handle, true, out target);
            _target = target;

            _root = _compositor.CreateContainerVisual();
            _blurVisual = _compositor.CreateSpriteVisual();
            _blurVisual.Brush = _compositor.CreateHostBackdropBrush();
            _tintVisual = _compositor.CreateSpriteVisual();
            _tintVisual.Brush = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0x55, 249, 250, 252));
            _washVisual = _compositor.CreateSpriteVisual();
            _washVisual.Brush = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0x1C, 255, 255, 255));
            _root.Children.InsertAtTop(_blurVisual);
            _root.Children.InsertAtTop(_tintVisual);
            _root.Children.InsertAtTop(_washVisual);
            _target.Root = _root;
        }

        public void SetOpacity(double opacity)
        {
            if (_disposed) return;
            _root.Opacity = (float)Math.Max(0, Math.Min(1, opacity));
        }

        public void ApplyTint(bool dark, string acrylicLevel)
        {
            if (_disposed) return;
            string lvl = Program.NormalizeAcrylicLevel(acrylicLevel);
            byte alpha;
            if (lvl == "clear") alpha = dark ? (byte)0x3A : (byte)0x2E;
            else if (lvl == "frosted") alpha = dark ? (byte)0x8A : (byte)0x7A;
            else alpha = dark ? (byte)0x62 : (byte)0x52;

            Windows.UI.Color tint = dark
                ? Windows.UI.Color.FromArgb(alpha, 26, 29, 36)
                : Windows.UI.Color.FromArgb(alpha, 249, 250, 252);
            _tintVisual.Brush = _compositor.CreateColorBrush(tint);
            // Light theme gets a thin white wash so text stays readable on busy wallpaper.
            byte wash = dark ? (byte)0x00 : (byte)0x1C;
            _washVisual.Brush = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb(wash, 255, 255, 255));
        }

        public void SyncBehind(Window owner)
        {
            if (_disposed || owner == null) return;
            if (!owner.IsVisible)
            {
                Hide();
                return;
            }

            IntPtr hwnd = new WindowInteropHelper(owner).Handle;
            if (hwnd == IntPtr.Zero) return;

            FluentNative.RECT rect;
            if (!FluentNative.GetWindowRect(hwnd, out rect)) return;
            int width = Math.Max(1, rect.Right - rect.Left);
            int height = Math.Max(1, rect.Bottom - rect.Top);
            Vector2 size = new Vector2(width, height);
            _root.Size = size;
            _blurVisual.Size = size;
            _tintVisual.Size = size;
            _washVisual.Size = size;
            ApplyRoundClip(width, height);
            SetWindowPos(_source.Handle, hwnd, rect.Left, rect.Top, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW | 0x0100);
        }

        private void ApplyRoundClip(int width, int height)
        {
            float dpi = 1f;
            try
            {
                uint raw = GetDpiForWindow(_source.Handle);
                if (raw > 0) dpi = raw / 96f;
            }
            catch { }
            float radius = Math.Max(1f, 8f * dpi);
            var blurGeo = _compositor.CreateRoundedRectangleGeometry();
            blurGeo.Size = new Vector2(width, height);
            blurGeo.CornerRadius = new Vector2(radius, radius);
            _blurVisual.Clip = _compositor.CreateGeometricClip(blurGeo);

            var tintGeo = _compositor.CreateRoundedRectangleGeometry();
            tintGeo.Size = new Vector2(width, height);
            tintGeo.CornerRadius = new Vector2(radius, radius);
            _tintVisual.Clip = _compositor.CreateGeometricClip(tintGeo);

            var washGeo = _compositor.CreateRoundedRectangleGeometry();
            washGeo.Size = new Vector2(width, height);
            washGeo.CornerRadius = new Vector2(radius, radius);
            _washVisual.Clip = _compositor.CreateGeometricClip(washGeo);
        }

        public void Hide()
        {
            if (_disposed) return;
            try { ShowWindow(_source.Handle, 0); } catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { Hide(); } catch { }
            try { _source.Dispose(); } catch { }
        }

        private static void EnsureDispatcherQueue()
        {
            if (_dispatcherQueue != IntPtr.Zero) return;
            DispatcherQueueOptions options = new DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf(typeof(DispatcherQueueOptions)),
                threadType = 2,
                apartmentType = 2
            };
            int hr = CreateDispatcherQueueController(options, out _dispatcherQueue);
            if (hr != 0 && _dispatcherQueue == IntPtr.Zero)
                throw new InvalidOperationException("DispatcherQueue unavailable");
        }
    }

    // Soft replacement for the heavy native Win11 window shadow.
    internal sealed class SoftShadow : IDisposable
    {
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const int ULW_ALPHA = 0x00000002;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        private readonly HwndSource _source;
        private double _opacity = 1;
        private int _drawnW, _drawnH, _drawnX, _drawnY, _drawnAlpha = -1;
        private bool _disposed;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int cmd);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        public static SoftShadow TryCreate()
        {
            try { return new SoftShadow(); }
            catch { return null; }
        }

        private SoftShadow()
        {
            HwndSourceParameters hp = new HwndSourceParameters("CodexPillShadow")
            {
                WindowStyle = WS_POPUP,
                ExtendedWindowStyle = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST,
                PositionX = 0,
                PositionY = 0,
                Width = 1,
                Height = 1
            };
            hp.UsesPerPixelOpacity = true;
            _source = new HwndSource(hp);
        }

        public void SetOpacity(double opacity)
        {
            _opacity = Math.Max(0, Math.Min(1, opacity));
            _drawnAlpha = -1;
        }

        public void SyncBehind(Window owner, IntPtr insertAfter)
        {
            if (_disposed || owner == null) return;
            if (!owner.IsVisible)
            {
                Hide();
                return;
            }

            IntPtr hwnd = new WindowInteropHelper(owner).Handle;
            if (hwnd == IntPtr.Zero) return;

            FluentNative.RECT rect;
            if (!FluentNative.GetWindowRect(hwnd, out rect)) return;
            int width = Math.Max(1, rect.Right - rect.Left);
            int height = Math.Max(1, rect.Bottom - rect.Top);
            float dpi = Dpi();
            int pad = Math.Max(10, (int)Math.Round(14f * dpi));
            int bmpW = width + pad * 2;
            int bmpH = height + pad * 2;
            int alphaKey = (int)Math.Round(_opacity * 1000);
            int destX = rect.Left - pad;
            int destY = rect.Top - pad;
            if (bmpW != _drawnW || bmpH != _drawnH || destX != _drawnX || destY != _drawnY || alphaKey != _drawnAlpha)
            {
                Draw(bmpW, bmpH, width, height, pad, dpi, destX, destY);
                _drawnW = bmpW;
                _drawnH = bmpH;
                _drawnX = destX;
                _drawnY = destY;
                _drawnAlpha = alphaKey;
            }

            IntPtr after = insertAfter != IntPtr.Zero ? insertAfter : hwnd;
            SetWindowPos(_source.Handle, after, destX, destY, bmpW, bmpH, SWP_NOACTIVATE | SWP_SHOWWINDOW | 0x0100);
        }

        public void Hide()
        {
            if (_disposed) return;
            try { ShowWindow(_source.Handle, 0); } catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { Hide(); } catch { }
            try { _source.Dispose(); } catch { }
        }

        private float Dpi()
        {
            try
            {
                uint raw = GetDpiForWindow(_source.Handle);
                if (raw > 0) return raw / 96f;
            }
            catch { }
            return 1f;
        }

        private void Draw(int bmpW, int bmpH, int width, int height, int pad, float dpi, int destX, int destY)
        {
            int radius = Math.Max(2, (int)Math.Round(8f * dpi));
            int blur = Math.Max(3, (int)Math.Round(5f * dpi));
            int offsetY = Math.Max(1, (int)Math.Round(2f * dpi));
            int peak = (int)Math.Round(38 * _opacity);
            if (peak < 0) peak = 0;

            byte[] mask = new byte[bmpW * bmpH];
            int left = pad;
            int top = pad + offsetY;
            int right = left + width;
            int bottom = top + height;
            for (int y = 0; y < bmpH; y++)
            {
                for (int x = 0; x < bmpW; x++)
                {
                    if (InsideRoundRect(x, y, left, top, right, bottom, radius))
                        mask[y * bmpW + x] = 255;
                }
            }

            byte[] tmp = new byte[bmpW * bmpH];
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlur(mask, tmp, bmpW, bmpH, blur, true);
                BoxBlur(tmp, mask, bmpW, bmpH, blur, false);
            }

            // The acrylic is translucent, so any shadow left under the window
            // shows through and makes the glass look gray. Keep only the outer halo.
            int winLeft = pad;
            int winTop = pad;
            int winRight = pad + width;
            int winBottom = pad + height;
            for (int y = 0; y < bmpH; y++)
            {
                for (int x = 0; x < bmpW; x++)
                {
                    if (InsideRoundRect(x, y, winLeft, winTop, winRight, winBottom, radius))
                        mask[y * bmpW + x] = 0;
                }
            }

            BITMAPINFOHEADER header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                biWidth = bmpW,
                biHeight = -bmpH,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };

            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr bits;
            IntPtr dib = CreateDIBSection(memDc, ref header, 0, out bits, IntPtr.Zero, 0);
            IntPtr old = SelectObject(memDc, dib);
            try
            {
                int stride = bmpW * 4;
                byte[] pixels = new byte[stride * bmpH];
                for (int i = 0; i < mask.Length; i++)
                {
                    int a = mask[i] * peak / 255;
                    int o = i * 4;
                    pixels[o] = 0;
                    pixels[o + 1] = 0;
                    pixels[o + 2] = 0;
                    pixels[o + 3] = (byte)a;
                }
                Marshal.Copy(pixels, 0, bits, pixels.Length);

                POINT dst = new POINT { x = destX, y = destY };
                SIZE size = new SIZE { cx = bmpW, cy = bmpH };
                POINT src = new POINT { x = 0, y = 0 };
                BLENDFUNCTION blend = new BLENDFUNCTION
                {
                    BlendOp = AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = AC_SRC_ALPHA
                };
                UpdateLayeredWindow(_source.Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
            }
            finally
            {
                SelectObject(memDc, old);
                DeleteObject(dib);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static bool InsideRoundRect(int x, int y, int left, int top, int right, int bottom, int radius)
        {
            if (x < left || y < top || x >= right || y >= bottom) return false;
            int dx = 0, dy = 0;
            if (x < left + radius) dx = left + radius - x;
            else if (x >= right - radius) dx = x - (right - radius - 1);
            if (y < top + radius) dy = top + radius - y;
            else if (y >= bottom - radius) dy = y - (bottom - radius - 1);
            return dx * dx + dy * dy <= radius * radius;
        }

        private static void BoxBlur(byte[] src, byte[] dst, int w, int h, int radius, bool horizontal)
        {
            int span = radius * 2 + 1;
            if (horizontal)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    int sum = 0;
                    for (int x = -radius; x <= radius; x++)
                        sum += src[row + Clamp(x, 0, w - 1)];
                    for (int x = 0; x < w; x++)
                    {
                        dst[row + x] = (byte)(sum / span);
                        int leave = Clamp(x - radius, 0, w - 1);
                        int enter = Clamp(x + radius + 1, 0, w - 1);
                        sum += src[row + enter] - src[row + leave];
                    }
                }
            }
            else
            {
                for (int x = 0; x < w; x++)
                {
                    int sum = 0;
                    for (int y = -radius; y <= radius; y++)
                        sum += src[Clamp(y, 0, h - 1) * w + x];
                    for (int y = 0; y < h; y++)
                    {
                        dst[y * w + x] = (byte)(sum / span);
                        int leave = Clamp(y - radius, 0, h - 1);
                        int enter = Clamp(y + radius + 1, 0, h - 1);
                        sum += src[enter * w + x] - src[leave * w + x];
                    }
                }
            }
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    // =======================================================================
    // 3. MAIN FLUENT ACRYLIC PILL ([ ✦ | ✎ | ||||| ])
    // =======================================================================
    public class PillWindow : Window
    {
        private static readonly double[] IdleHeights = { 5.5, 15.5, 9.5, 12.5, 4.8 };

        private readonly string _dataDir, _settingsPath, _bridgePath, _brainRoot;
        private readonly JavaScriptSerializer _js = new JavaScriptSerializer();

        public PillSettings CurrentSettings;
        private long _lastHandledCmdSeq;
        private DateTime _lastSettingsMtime = DateTime.MinValue;

        private Border _rimBorder;
        private Grid _bar;
        private Border _starZone, _composeZone, _waveZone;
        private Rectangle _div1, _div2;
        private System.Windows.Shapes.Path _starPath, _composeBoxPath, _composePenPath;
        private readonly Rectangle[] _bars = new Rectangle[5];
        private readonly double[] _barHeights = { 5.5, 15.5, 9.5, 12.5, 4.8 };
        private bool _attached;

        private TaskStatusWindow _taskWin;
        private QuickComposerWindow _composerWin;
        private GlassBackdrop _pillGlass, _taskGlass, _composerGlass;
        private SoftShadow _pillShadow, _taskShadow, _composerShadow;
        private bool _taskFlyoutClosing, _composerFlyoutClosing;
        private int _taskFlyoutAnimGen, _composerFlyoutAnimGen;
        private DispatcherTimer _taskFlyoutAnimTimer, _composerFlyoutAnimTimer;
        private bool? _manualTaskPopupOverride = null;
        private Forms.NotifyIcon _trayIcon;

        private bool _mouseDown, _dragHandled;
        private string _downZone = "";
        private Point _downScreenPt;

        private DispatcherTimer _animTimer, _pollTimer;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private AgentPhase _phase = AgentPhase.Idle;
        private string _activeConvTitle = "Antigravity";
        private string _ongoingTaskText = "";
        private string _ongoingToolText = "";
        private DateTime _transientUntilUtc = DateTime.MinValue;
        private AgentPhase _demoPhase = AgentPhase.Idle;
        private DateTime _demoUntilUtc = DateTime.MinValue;

        private string _trackedTranscriptPath = "";
        private DateTime _trackedTranscriptMtime = DateTime.MinValue;
        private long _trackedTranscriptSize = -1;
        private AgentPhase _cachedFilePhase = AgentPhase.Idle;
        private string _cachedTranscriptTitle = "", _cachedTaskText = "", _cachedToolText = "";
        private DateTime _lastBrainDirScanUtc = DateTime.MinValue;
        private AgentPhase _lastDetectedPhase = AgentPhase.Idle;
        private bool _hadActiveBefore;

        public PillWindow(string dataDir, string settingsPath)
        {
            _dataDir = dataDir;
            _settingsPath = settingsPath;
            _bridgePath = System.IO.Path.Combine(dataDir, "bridge.json");
            _brainRoot = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "brain");

            CurrentSettings = Program.LoadSettingsStatic(_settingsPath, _js);
            _lastHandledCmdSeq = CurrentSettings.commandSeq;
            if (File.Exists(_settingsPath)) _lastSettingsMtime = File.GetLastWriteTimeUtc(_settingsPath);

            FluentNative.PrepareWindow(this);
            this.Title = "AGY Pill";
            this.ShowActivated = false;
            this.Width = 140;
            this.Height = 40;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

            BuildVisualTree();
            BuildFlyoutWindows();
            BuildContextMenu();
            BuildSystemTray();
            if (_composerWin != null) _composerWin.ApplyLanguage(IsZh());

            this.SourceInitialized += delegate
            {
                _attached = true;
                FluentNative.Attach(this, IsDark(), CurrentSettings.acrylicLevel, false);
                ApplyThemeAndScale();
                RestoreOrResetPosition(CurrentSettings.left < -10000 || CurrentSettings.top < -10000);
            };
            this.LocationChanged += delegate { RepositionFlyouts(); SyncGlass(); };
            this.SizeChanged += delegate { SyncGlass(); };
            this.Closed += delegate { CleanupAll(); };

            _animTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(250) };
            _animTimer.Tick += OnAnimTick;
            _animTimer.Start();

            _pollTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _pollTimer.Tick += delegate { CheckExternalSettingsCommands(); PollStateOnce(); };
            _pollTimer.Start();
        }

        private bool IsDark() { return Program.NormalizeTheme(CurrentSettings.theme) == "dark"; }
        private bool IsZh() { return Program.NormalizeLanguage(CurrentSettings.language) == "zh"; }
        private string T(string en, string zh) { return IsZh() ? zh : en; }

        private string LocStatus(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw == "Idle" || raw == "空闲") return T("Idle", "空闲");
            if (raw == "Thinking…" || raw == "推理中…") return T("Thinking…", "推理中…");
            if (raw == "Done" || raw == "已完成") return T("Done", "已完成");
            if (raw == "Error" || raw == "执行异常") return T("Error", "执行异常");
            if (raw == "Creating conversation…" || raw == "正在创建新会话…") return T("Creating conversation…", "正在创建新会话…");
            return raw;
        }

        private void SetLanguage(string lang)
        {
            CurrentSettings.language = Program.NormalizeLanguage(lang);
            SaveSettings();
            ApplyLanguage();
        }

        private void ApplyLanguage()
        {
            BuildContextMenu();
            try { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); _trayIcon = null; } } catch { }
            BuildSystemTray();
            if (_composerWin != null) _composerWin.ApplyLanguage(IsZh());
            SyncTaskFlyoutVisibility();
        }

        private void BuildVisualTree()
        {
            _bar = new Grid { Background = Brushes.Transparent, Margin = new Thickness(3) };
            Grid bar = _bar;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: Enlarged ✦ button -> Focus Antigravity (NO text, NO tooltip!)
            _starZone = MakeZone(new Thickness(1, 1, 2, 1));
            Canvas starCanvas = new Canvas { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _starPath = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 8,0.5 C 8.55,5.15 10.85,7.45 15.5,8 C 10.85,8.55 8.55,10.85 8,15.5 C 7.45,10.85 5.15,8.55 0.5,8 C 5.15,7.45 7.45,5.15 8,0.5 Z") };
            starCanvas.Children.Add(_starPath);
            _starZone.Child = starCanvas;
            Grid.SetColumn(_starZone, 0);

            _div1 = new Rectangle { Width = 1, Height = 16, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            Grid.SetColumn(_div1, 1);

            // Middle: Compose (New Message)
            _composeZone = MakeZone(new Thickness(2, 1, 2, 1));
            Canvas composeCanvas = new Canvas { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _composeBoxPath = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 8.6,2.6 L 4.8,2.6 C 3.35,2.6 2.3,3.65 2.3,5.1 L 2.3,13.2 C 2.3,14.65 3.35,15.7 4.8,15.7 L 12.9,15.7 C 14.35,15.7 15.4,14.65 15.4,13.2 L 15.4,9.4"),
                StrokeThickness = 1.55, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            _composePenPath = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 13.35,2.15 C 13.9,1.6 14.8,1.6 15.35,2.15 L 15.85,2.65 C 16.4,3.2 16.4,4.1 15.85,4.65 L 9.5,11.0 L 6.8,11.55 L 7.35,8.85 Z"),
                StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            composeCanvas.Children.Add(_composeBoxPath);
            composeCanvas.Children.Add(_composePenPath);
            _composeZone.Child = composeCanvas;
            Grid.SetColumn(_composeZone, 2);

            _div2 = new Rectangle { Width = 1, Height = 16, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            Grid.SetColumn(_div2, 3);

            // Right: v1 5-bar waveform -> Toggle Task Flyout
            _waveZone = MakeZone(new Thickness(2, 1, 1, 1));
            StackPanel waveStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Height = 20, IsHitTestVisible = false };
            for (int i = 0; i < 5; i++)
            {
                _bars[i] = new Rectangle { Width = 2.0, Height = IdleHeights[i], RadiusX = 1, RadiusY = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(i == 0 ? 0 : 2.1, 0, 0, 0) };
                waveStack.Children.Add(_bars[i]);
            }
            _waveZone.Child = waveStack;
            Grid.SetColumn(_waveZone, 4);

            bar.Children.Add(_starZone);
            bar.Children.Add(_div1);
            bar.Children.Add(_composeZone);
            bar.Children.Add(_div2);
            bar.Children.Add(_waveZone);

            _rimBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                Child = bar
            };
            this.Content = _rimBorder;

            WireZone(_starZone, "star");
            WireZone(_composeZone, "compose");
            WireZone(_waveZone, "wave");
            this.MouseMove += OnPillMouseMove;
            this.MouseLeftButtonUp += OnPillMouseUp;
        }

        private Border MakeZone(Thickness margin)
        {
            return new Border { CornerRadius = new CornerRadius(5), Margin = margin, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        }

        private void WireZone(Border zone, string name)
        {
            zone.MouseEnter += delegate { zone.Background = new SolidColorBrush(Palette.Hover(IsDark())); };
            zone.MouseLeave += delegate { zone.Background = Brushes.Transparent; };
            zone.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                _mouseDown = true;
                _dragHandled = false;
                _downZone = name;
                _downScreenPt = PointToScreen(e.GetPosition(this));
                e.Handled = true;
            };
        }

        private void BuildFlyoutWindows()
        {
            _pillGlass = GlassBackdrop.TryCreate();
            _taskGlass = GlassBackdrop.TryCreate();
            _composerGlass = GlassBackdrop.TryCreate();
            _pillShadow = SoftShadow.TryCreate();
            _taskShadow = SoftShadow.TryCreate();
            _composerShadow = SoftShadow.TryCreate();

            _taskWin = new TaskStatusWindow { Dark = IsDark(), AcrylicLevel = CurrentSettings.acrylicLevel };
            _taskWin.SizeChanged += delegate { if (_taskWin.IsVisible) RepositionFlyouts(); SyncGlass(); };
            _taskWin.LocationChanged += delegate { SyncGlass(); };
            _taskWin.IsVisibleChanged += delegate { SyncGlass(); };
            _composerWin = new QuickComposerWindow { Dark = IsDark(), AcrylicLevel = CurrentSettings.acrylicLevel };
            _composerWin.OnSubmitPrompt = SubmitQuickPrompt;
            _composerWin.RequestClose = HideComposerFlyoutAnimated;
            _composerWin.SizeChanged += delegate { SyncGlass(); };
            _composerWin.LocationChanged += delegate { SyncGlass(); };
            _composerWin.IsVisibleChanged += delegate { SyncGlass(); };
        }

        private void BuildContextMenu()
        {
            ContextMenu menu = new ContextMenu();
            MenuItem compose = new MenuItem { Header = T("New message…", "发送新消息…") };
            compose.Click += delegate { ToggleComposerFlyout(); };
            menu.Items.Add(compose);
            MenuItem task = new MenuItem { Header = T("Show / hide task panel", "显示 / 隐藏任务面板") };
            task.Click += delegate { ToggleTaskFlyoutManual(); };
            menu.Items.Add(task);
            menu.Items.Add(new Separator());

            MenuItem langMenu = new MenuItem { Header = T("Language", "语言") };
            MenuItem langEn = new MenuItem { Header = "English", IsChecked = !IsZh() };
            langEn.Click += delegate { SetLanguage("en"); };
            MenuItem langZh = new MenuItem { Header = "中文", IsChecked = IsZh() };
            langZh.Click += delegate { SetLanguage("zh"); };
            langMenu.Items.Add(langEn);
            langMenu.Items.Add(langZh);
            menu.Items.Add(langMenu);

            MenuItem themeMenu = new MenuItem { Header = T("Acrylic theme", "亚克力配色") };
            MenuItem light = new MenuItem { Header = T("Light acrylic (Fluent Light)", "浅色亚克力 (Fluent Light)") };
            light.Click += delegate { CurrentSettings.theme = "light"; ApplyThemeAndScale(); SaveSettings(); };
            MenuItem dark = new MenuItem { Header = T("Dark acrylic (Fluent Dark)", "深色亚克力 (Fluent Dark)") };
            dark.Click += delegate { CurrentSettings.theme = "dark"; ApplyThemeAndScale(); SaveSettings(); };
            themeMenu.Items.Add(light);
            themeMenu.Items.Add(dark);
            menu.Items.Add(themeMenu);

            MenuItem levelMenu = new MenuItem { Header = T("Acrylic clarity", "亚克力透光度") };
            MenuItem clearItem = new MenuItem { Header = T("Clear glass (Clear)", "高透玻璃 (Clear)") };
            clearItem.Click += delegate { CurrentSettings.acrylicLevel = "clear"; ApplyThemeAndScale(); SaveSettings(); };
            MenuItem stdItem = new MenuItem { Header = T("Standard acrylic (Standard)", "标准亚克力 (Standard)") };
            stdItem.Click += delegate { CurrentSettings.acrylicLevel = "standard"; ApplyThemeAndScale(); SaveSettings(); };
            MenuItem frostItem = new MenuItem { Header = T("Frosted acrylic (Frosted)", "浓雾磨砂 (Frosted)") };
            frostItem.Click += delegate { CurrentSettings.acrylicLevel = "frosted"; ApplyThemeAndScale(); SaveSettings(); };
            levelMenu.Items.Add(clearItem);
            levelMenu.Items.Add(stdItem);
            levelMenu.Items.Add(frostItem);
            menu.Items.Add(levelMenu);

            MenuItem scaleMenu = new MenuItem { Header = T("Scale", "尺寸缩放") };
            foreach (double sv in new[] { 0.9, 1.0, 1.15, 1.3 })
            {
                double v = sv;
                MenuItem si = new MenuItem { Header = ((int)Math.Round(v * 100)) + "%" };
                si.Click += delegate { CurrentSettings.scale = v; ApplyThemeAndScale(); SaveSettings(); };
                scaleMenu.Items.Add(si);
            }
            menu.Items.Add(scaleMenu);

            MenuItem demoMenu = new MenuItem { Header = T("Preview task motion", "预览任务动效") };
            AddDemo(demoMenu, T("Thinking", "思考中"), AgentPhase.Thinking, T("Analyze the implementation", "分析实现方案"), T("Thinking…", "推理中…"));
            AddDemo(demoMenu, T("Writing code", "编写代码"), AgentPhase.Coding, T("Refine Fluent acrylic compositing", "优化 Fluent 亚克力合成"), "write_file · CodexPill.cs");
            AddDemo(demoMenu, T("Running command", "执行命令"), AgentPhase.Running, T("Compile and verify the component", "编译并验证组件"), "run_command · csc.exe");
            AddDemo(demoMenu, T("Done", "已完成"), AgentPhase.Done, "", T("Done", "已完成"));
            menu.Items.Add(demoMenu);

            MenuItem reset = new MenuItem { Header = T("Reset position to bottom-right", "重置位置到屏幕右下") };
            reset.Click += delegate { RestoreOrResetPosition(true); };
            menu.Items.Add(reset);
            menu.Items.Add(new Separator());
            MenuItem hide = new MenuItem { Header = T("Hide to system tray", "隐藏到系统托盘") };
            hide.Click += delegate { SetPillVisible(false); };
            menu.Items.Add(hide);
            MenuItem quit = new MenuItem { Header = T("Quit AGY Pill", "退出 AGY Pill") };
            quit.Click += delegate { CleanupAll(); Application.Current.Shutdown(); };
            menu.Items.Add(quit);
            this.ContextMenu = menu;
        }

        private void AddDemo(MenuItem parent, string label, AgentPhase phase, string taskText, string toolText)
        {
            MenuItem item = new MenuItem { Header = label };
            item.Click += delegate { _ongoingTaskText = taskText; _ongoingToolText = toolText; TriggerDemo(phase, 5.0); };
            parent.Items.Add(item);
        }

        private void BuildSystemTray()
        {
            try
            {
                _trayIcon = new Forms.NotifyIcon { Text = "AGY Pill · Antigravity", Icon = CreateTrayIcon(), Visible = true };
                Forms.ContextMenuStrip strip = new Forms.ContextMenuStrip();
                strip.Items.Add(T("Show pill", "显示胶囊"), null, delegate { Dispatcher.BeginInvoke(new Action(delegate { SetPillVisible(true); })); });
                strip.Items.Add(T("Switch light / dark acrylic", "切换浅色 / 深色亚克力"), null, delegate
                {
                    Dispatcher.BeginInvoke(new Action(delegate { CurrentSettings.theme = IsDark() ? "light" : "dark"; ApplyThemeAndScale(); SaveSettings(); }));
                });
                strip.Items.Add(T("Switch language", "切换语言"), null, delegate
                {
                    Dispatcher.BeginInvoke(new Action(delegate { SetLanguage(IsZh() ? "en" : "zh"); }));
                });
                strip.Items.Add(T("Reset to bottom-right", "重置到右下角"), null, delegate { Dispatcher.BeginInvoke(new Action(delegate { SetPillVisible(true); RestoreOrResetPosition(true); })); });
                strip.Items.Add(new Forms.ToolStripSeparator());
                strip.Items.Add(T("Quit AGY Pill", "退出 AGY Pill"), null, delegate { Dispatcher.BeginInvoke(new Action(delegate { CleanupAll(); Application.Current.Shutdown(); })); });
                _trayIcon.ContextMenuStrip = strip;
                _trayIcon.MouseClick += delegate(object s, Forms.MouseEventArgs e)
                {
                    if (e.Button == Forms.MouseButtons.Left) Dispatcher.BeginInvoke(new Action(delegate { SetPillVisible(!this.IsVisible); }));
                };
            }
            catch { }
        }

        private Drawing.Icon CreateTrayIcon()
        {
            using (Drawing.Bitmap bmp = new Drawing.Bitmap(32, 32))
            {
                using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Drawing.Color.Transparent);
                    using (Drawing.SolidBrush fill = new Drawing.SolidBrush(Drawing.Color.FromArgb(79, 70, 229)))
                    {
                        Drawing.PointF[] star =
                        {
                            new Drawing.PointF(16, 2), new Drawing.PointF(19.5f, 12.5f), new Drawing.PointF(30, 16), new Drawing.PointF(19.5f, 19.5f),
                            new Drawing.PointF(16, 30), new Drawing.PointF(12.5f, 19.5f), new Drawing.PointF(2, 16), new Drawing.PointF(12.5f, 12.5f)
                        };
                        g.FillPolygon(fill, star);
                    }
                }
                return Drawing.Icon.FromHandle(bmp.GetHicon());
            }
        }

        private void CleanupAll()
        {
            try { if (_taskWin != null) _taskWin.Close(); } catch { }
            try { if (_composerWin != null) _composerWin.Close(); } catch { }
            try { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); _trayIcon = null; } } catch { }
            try { if (_pillGlass != null) { _pillGlass.Dispose(); _pillGlass = null; } } catch { }
            try { if (_taskGlass != null) { _taskGlass.Dispose(); _taskGlass = null; } } catch { }
            try { if (_composerGlass != null) { _composerGlass.Dispose(); _composerGlass = null; } } catch { }
            try { if (_pillShadow != null) { _pillShadow.Dispose(); _pillShadow = null; } } catch { }
            try { if (_taskShadow != null) { _taskShadow.Dispose(); _taskShadow = null; } } catch { }
            try { if (_composerShadow != null) { _composerShadow.Dispose(); _composerShadow = null; } } catch { }
        }

        public void HideAll()
        {
            HideTaskFlyoutImmediate();
            HideComposerFlyoutImmediate();
            this.Hide();
            SyncGlass();
        }

        // ------------------------------------------------------------------
        // Theme / scale / layout
        // ------------------------------------------------------------------

        public void ApplyThemeAndScale()
        {
            bool dark = IsDark();
            string lvl = Program.NormalizeAcrylicLevel(CurrentSettings.acrylicLevel);
            double sc = Math.Max(0.8, Math.Min(1.45, CurrentSettings.scale));

            _bar.LayoutTransform = new ScaleTransform(sc, sc);
            _rimBorder.BorderThickness = new Thickness(1);
            this.Width = Math.Round(140 * sc);
            this.Height = Math.Round(40 * sc);

            _rimBorder.BorderBrush = new SolidColorBrush(Palette.Rim(dark));
            if (_attached) FluentNative.ApplyAcrylicMaterial(this, dark, lvl);

            SolidColorBrush fg = new SolidColorBrush(Palette.Fg(dark));
            _starPath.Fill = new SolidColorBrush(Palette.Accent(dark));
            _composeBoxPath.Stroke = fg;
            _composePenPath.Stroke = fg;
            _div1.Fill = new SolidColorBrush(Palette.Divider(dark));
            _div2.Fill = new SolidColorBrush(Palette.Divider(dark));
            RefreshWaveColors();

            _taskWin.ApplyVisuals(dark, lvl, sc);
            _composerWin.ApplyVisuals(dark, lvl, sc);
            ApplyGlassTint(dark, lvl);
            RepositionFlyouts();
            SyncGlass();
        }

        private void ApplyGlassTint(bool dark, string acrylicLevel)
        {
            try { if (_pillGlass != null) _pillGlass.ApplyTint(dark, acrylicLevel); } catch { }
            try { if (_taskGlass != null) _taskGlass.ApplyTint(dark, acrylicLevel); } catch { }
            try { if (_composerGlass != null) _composerGlass.ApplyTint(dark, acrylicLevel); } catch { }
        }

        private void SyncGlass()
        {
            try { if (_pillGlass != null) _pillGlass.SyncBehind(this); } catch { }
            try { if (_taskGlass != null && _taskWin != null) _taskGlass.SyncBehind(_taskWin); } catch { }
            try { if (_composerGlass != null && _composerWin != null) _composerGlass.SyncBehind(_composerWin); } catch { }
            try { if (_pillShadow != null) _pillShadow.SyncBehind(this, _pillGlass != null ? _pillGlass.Handle : IntPtr.Zero); } catch { }
            try { if (_taskShadow != null && _taskWin != null) _taskShadow.SyncBehind(_taskWin, _taskGlass != null ? _taskGlass.Handle : IntPtr.Zero); } catch { }
            try { if (_composerShadow != null && _composerWin != null) _composerShadow.SyncBehind(_composerWin, _composerGlass != null ? _composerGlass.Handle : IntPtr.Zero); } catch { }
        }

        private void RefreshWaveColors()
        {
            AgentPhase ep = GetEffectivePhase();
            Brush b;
            if (ep == AgentPhase.Done) b = new SolidColorBrush(Color.FromRgb(16, 163, 127));
            else if (ep == AgentPhase.Waiting) b = new SolidColorBrush(Color.FromRgb(217, 119, 6));
            else if (ep == AgentPhase.Error) b = new SolidColorBrush(Color.FromRgb(225, 29, 72));
            else b = new SolidColorBrush(Palette.Fg(IsDark()));
            for (int i = 0; i < 5; i++) _bars[i].Fill = b;
        }

        private void RepositionFlyouts()
        {
            if (_composerWin == null || _taskWin == null) return;
            bool below = this.Top < 130;
            const double gap = 8;
            double right = this.Left + this.Width;

            if (_composerWin.IsVisible)
            {
                _composerWin.Left = right - _composerWin.Width;
                if (_composerFlyoutAnimTimer == null)
                    _composerWin.Top = below ? this.Top + this.Height + gap : this.Top - _composerWin.Height - gap;
            }
            if (_taskWin.IsVisible)
            {
                _taskWin.Left = right - _taskWin.Width;
                if (_taskFlyoutAnimTimer == null)
                {
                    if (below)
                        _taskWin.Top = this.Top + this.Height + gap + (_composerWin.IsVisible ? _composerWin.Height + gap : 0);
                    else
                        _taskWin.Top = (_composerWin.IsVisible ? _composerWin.Top : this.Top) - _taskWin.Height - gap;
                }
            }
            SyncGlass();
        }

        private void SyncTaskFlyoutVisibility()
        {
            if (!this.IsVisible) { HideTaskFlyoutImmediate(); return; }

            AgentPhase ep = GetEffectivePhase();
            bool show = _manualTaskPopupOverride.HasValue ? _manualTaskPopupOverride.Value : ep != AgentPhase.Idle;
            _taskWin.UpdateData(_activeConvTitle, _ongoingTaskText, GetDisplayToolLine(ep));

            if (show) ShowTaskFlyoutAnimated();
            else HideTaskFlyoutAnimated();
        }

        private bool IsTaskFlyoutOpen()
        {
            return _taskWin != null && _taskWin.IsVisible && !_taskFlyoutClosing;
        }

        private bool IsComposerFlyoutOpen()
        {
            // Keep a closing composer "open" so the same pill click that deactivates it
            // does not immediately toggle it back on.
            return _composerWin != null && _composerWin.IsVisible;
        }

        private double FlyoutSlideOffset()
        {
            return this.Top < 130 ? -12 : 12;
        }

        private static double GetFlyoutTop(Window win)
        {
            if (win == null) return 0;
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            FluentNative.RECT rect;
            if (hwnd != IntPtr.Zero && FluentNative.GetWindowRect(hwnd, out rect))
            {
                double sy = 1.0;
                PresentationSource src = PresentationSource.FromVisual(win);
                if (src != null && src.CompositionTarget != null)
                    sy = src.CompositionTarget.TransformToDevice.M22;
                if (sy > 0.01) return rect.Top / sy;
            }
            return win.Top;
        }

        private void ShowTaskFlyoutAnimated()
        {
            if (_taskWin == null) return;
            if (_taskWin.IsVisible && !_taskFlyoutClosing) 
            {
                RepositionFlyouts();
                return;
            }

            _taskFlyoutClosing = false;
            StopFlyoutAnim(ref _taskFlyoutAnimTimer);
            _taskWin.SetChromeOpacity(0);
            if (_taskGlass != null) _taskGlass.SetOpacity(0);
            if (_taskShadow != null) _taskShadow.SetOpacity(0);
            if (!_taskWin.IsVisible) _taskWin.Show();
            RepositionFlyouts();
            double targetTop = _taskWin.Top;
            double startTop = targetTop + FlyoutSlideOffset();
            FluentNative.MoveFlyout(_taskWin, _taskWin.Left, startTop);
            SyncGlass();
            StartFlyoutAnim(ref _taskFlyoutAnimTimer, ref _taskFlyoutAnimGen, _taskWin, _taskWin.SetChromeOpacity, _taskGlass, _taskShadow, startTop, targetTop, 0, 1, 180, null);
        }

        private void HideTaskFlyoutAnimated()
        {
            if (_taskWin == null || !_taskWin.IsVisible || _taskFlyoutClosing) return;
            _taskFlyoutClosing = true;
            StopFlyoutAnim(ref _taskFlyoutAnimTimer);
            double startTop = GetFlyoutTop(_taskWin);
            double endTop = startTop + FlyoutSlideOffset();
            StartFlyoutAnim(ref _taskFlyoutAnimTimer, ref _taskFlyoutAnimGen, _taskWin, _taskWin.SetChromeOpacity, _taskGlass, _taskShadow, startTop, endTop, 1, 0, 140, delegate
            {
                HideTaskFlyoutImmediate();
            });
        }

        private void HideTaskFlyoutImmediate()
        {
            _taskFlyoutClosing = false;
            StopFlyoutAnim(ref _taskFlyoutAnimTimer);
            try { if (_taskWin != null) { _taskWin.SetChromeOpacity(1); _taskWin.Hide(); } } catch { }
            try { if (_taskGlass != null) { _taskGlass.SetOpacity(1); _taskGlass.Hide(); } } catch { }
            try { if (_taskShadow != null) { _taskShadow.SetOpacity(1); _taskShadow.Hide(); } } catch { }
        }

        private void ShowComposerFlyoutAnimated()
        {
            if (_composerWin == null) return;
            _composerFlyoutClosing = false;
            StopFlyoutAnim(ref _composerFlyoutAnimTimer);
            _composerWin.SetChromeOpacity(0);
            if (_composerGlass != null) _composerGlass.SetOpacity(0);
            if (_composerShadow != null) _composerShadow.SetOpacity(0);
            _composerWin.OpenAndFocus();
            RepositionFlyouts();
            double targetTop = _composerWin.Top;
            double startTop = targetTop + FlyoutSlideOffset();
            FluentNative.MoveFlyout(_composerWin, _composerWin.Left, startTop);
            SyncGlass();
            StartFlyoutAnim(ref _composerFlyoutAnimTimer, ref _composerFlyoutAnimGen, _composerWin, _composerWin.SetChromeOpacity, _composerGlass, _composerShadow, startTop, targetTop, 0, 1, 180, null);
        }

        private void HideComposerFlyoutAnimated()
        {
            if (_composerWin == null || !_composerWin.IsVisible || _composerFlyoutClosing) return;
            _composerFlyoutClosing = true;
            StopFlyoutAnim(ref _composerFlyoutAnimTimer);
            double startTop = GetFlyoutTop(_composerWin);
            double endTop = startTop + FlyoutSlideOffset();
            StartFlyoutAnim(ref _composerFlyoutAnimTimer, ref _composerFlyoutAnimGen, _composerWin, _composerWin.SetChromeOpacity, _composerGlass, _composerShadow, startTop, endTop, 1, 0, 140, delegate
            {
                HideComposerFlyoutImmediate();
                RepositionFlyouts();
            });
        }

        private void HideComposerFlyoutImmediate()
        {
            _composerFlyoutClosing = false;
            StopFlyoutAnim(ref _composerFlyoutAnimTimer);
            try { if (_composerWin != null) { _composerWin.SetChromeOpacity(1); _composerWin.Hide(); } } catch { }
            try { if (_composerGlass != null) { _composerGlass.SetOpacity(1); _composerGlass.Hide(); } } catch { }
            try { if (_composerShadow != null) { _composerShadow.SetOpacity(1); _composerShadow.Hide(); } } catch { }
        }

        private void StopFlyoutAnim(ref DispatcherTimer timer)
        {
            if (timer == null) return;
            try { timer.Stop(); } catch { }
            timer = null;
        }

        private void StartFlyoutAnim(ref DispatcherTimer timerSlot, ref int genSlot, Window win, Action<double> setChromeOpacity, GlassBackdrop glass, SoftShadow shadow, double fromTop, double toTop, double fromOpacity, double toOpacity, int durationMs, Action done)
        {
            StopFlyoutAnim(ref timerSlot);
            int gen = ++genSlot;
            Stopwatch clock = Stopwatch.StartNew();
            DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            timerSlot = timer;
            timer.Tick += delegate
            {
                bool isTask = win == _taskWin;
                if (gen != (isTask ? _taskFlyoutAnimGen : _composerFlyoutAnimGen))
                {
                    timer.Stop();
                    return;
                }

                double t = Math.Min(1.0, clock.Elapsed.TotalMilliseconds / Math.Max(1, durationMs));
                double eased = 1.0 - Math.Pow(1.0 - t, 3);
                try
                {
                    FluentNative.MoveFlyout(win, win.Left, fromTop + (toTop - fromTop) * eased);
                    double opacity = fromOpacity + (toOpacity - fromOpacity) * eased;
                    if (setChromeOpacity != null) setChromeOpacity(opacity);
                    if (glass != null) glass.SetOpacity(opacity);
                    if (shadow != null) shadow.SetOpacity(opacity);
                    SyncGlass();
                }
                catch { }

                if (t >= 1.0)
                {
                    timer.Stop();
                    if (_taskFlyoutAnimTimer == timer) _taskFlyoutAnimTimer = null;
                    if (_composerFlyoutAnimTimer == timer) _composerFlyoutAnimTimer = null;
                    try
                    {
                        win.Top = toTop;
                        FluentNative.MoveFlyout(win, win.Left, toTop);
                        if (setChromeOpacity != null) setChromeOpacity(toOpacity);
                        if (glass != null) glass.SetOpacity(toOpacity);
                        if (shadow != null) shadow.SetOpacity(toOpacity);
                    }
                    catch { }
                    if (done != null) done();
                    else SyncGlass();
                }
            };
            timer.Start();
        }

        private string GetDisplayToolLine(AgentPhase ep)
        {
            if (ep == AgentPhase.Done) return LocStatus("Done");
            if (ep == AgentPhase.Error) return LocStatus("Error");
            if (ep == AgentPhase.Idle) return LocStatus(string.IsNullOrEmpty(_ongoingToolText) ? "Idle" : _ongoingToolText);
            return LocStatus(string.IsNullOrEmpty(_ongoingToolText) ? "Thinking…" : _ongoingToolText);
        }

        private void RestoreOrResetPosition(bool forceReset)
        {
            Rect work = SystemParameters.WorkArea;
            double x = CurrentSettings.left, y = CurrentSettings.top;
            if (!forceReset)
            {
                double vL = SystemParameters.VirtualScreenLeft, vT = SystemParameters.VirtualScreenTop;
                double vR = vL + SystemParameters.VirtualScreenWidth, vB = vT + SystemParameters.VirtualScreenHeight;
                if (x < vL - 20 || x > vR - 60 || y < vT - 20 || y > vB - 30) forceReset = true;
            }
            if (forceReset)
            {
                x = work.Right - this.Width - 24;
                y = work.Bottom - this.Height - 24;
            }
            this.Left = x;
            this.Top = y;
            CurrentSettings.left = x;
            CurrentSettings.top = y;
            SaveSettings();
            RepositionFlyouts();
        }

        private void SetPillVisible(bool vis)
        {
            CurrentSettings.visible = vis;
            if (vis)
            {
                this.Show();
                this.Topmost = true;
                SyncTaskFlyoutVisibility();
            }
            else HideAll();
            SyncGlass();
            SaveSettings();
        }

        private void SaveSettings()
        {
            try
            {
                CurrentSettings.command = "";
                File.WriteAllText(_settingsPath, _js.Serialize(CurrentSettings), Encoding.UTF8);
                _lastSettingsMtime = File.GetLastWriteTimeUtc(_settingsPath);
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // Native Win32 drag (NEVER touches AccentPolicy => zero color shift!)
        // ------------------------------------------------------------------

        private void OnPillMouseMove(object sender, MouseEventArgs e)
        {
            if (!_mouseDown || _dragHandled || e.LeftButton != MouseButtonState.Pressed) return;
            Point cur = PointToScreen(e.GetPosition(this));
            if (Math.Abs(cur.X - _downScreenPt.X) <= 4 && Math.Abs(cur.Y - _downScreenPt.Y) <= 4) return;

            _dragHandled = true;
            _mouseDown = false;
            FluentNative.NativeDragMove(this);
            CurrentSettings.left = this.Left;
            CurrentSettings.top = this.Top;
            SaveSettings();
            RepositionFlyouts();
        }

        private void OnPillMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_mouseDown) return;
            _mouseDown = false;
            if (_dragHandled) return;

            if (_downZone == "star") FluentNative.FocusAntigravityWindow();
            else if (_downZone == "compose") ToggleComposerFlyout();
            else if (_downZone == "wave") ToggleTaskFlyoutManual();
        }

        private void ToggleComposerFlyout()
        {
            if (IsComposerFlyoutOpen()) { HideComposerFlyoutAnimated(); return; }
            ShowComposerFlyoutAnimated();
        }

        private void ToggleTaskFlyoutManual()
        {
            _manualTaskPopupOverride = !IsTaskFlyoutOpen();
            SyncTaskFlyoutVisibility();
        }

        private void SubmitQuickPrompt(string prompt)
        {
            RepositionFlyouts();
            if (string.IsNullOrEmpty(prompt)) { FluentNative.FocusAntigravityWindow(); return; }

            _activeConvTitle = CleanTitle(prompt);
            _ongoingTaskText = "";
            _ongoingToolText = "Creating conversation…";
            TriggerDemo(AgentPhase.Thinking, 3.5);

            ThreadPool.QueueUserWorkItem(delegate
            {
                if (!TryCreateConversationViaBridge(prompt))
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { Clipboard.SetText(prompt); } catch { }
                        FluentNative.FocusAntigravityWindow();
                    }));
                }
            });
        }

        private bool TryCreateConversationViaBridge(string prompt)
        {
            try
            {
                if (!File.Exists(_bridgePath)) return false;
                Dictionary<string, object> bridge = _js.Deserialize<Dictionary<string, object>>(File.ReadAllText(_bridgePath, Encoding.UTF8));
                if (bridge == null || !bridge.ContainsKey("port") || !bridge.ContainsKey("token")) return false;
                int port = Convert.ToInt32(bridge["port"]);
                if (port <= 0) return false;

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/create-conversation");
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Headers["x-pill-token"] = Convert.ToString(bridge["token"]);
                req.Timeout = 4500;
                req.Proxy = null;
                byte[] bytes = Encoding.UTF8.GetBytes(_js.Serialize(new Dictionary<string, object> { { "prompt", prompt } }));
                req.ContentLength = bytes.Length;
                using (Stream st = req.GetRequestStream()) st.Write(bytes, 0, bytes.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    return (int)resp.StatusCode >= 200 && (int)resp.StatusCode < 300;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------
        // v1 waveform animation
        // ------------------------------------------------------------------

        private AgentPhase GetEffectivePhase()
        {
            if (DateTime.UtcNow < _demoUntilUtc) return _demoPhase;
            if (DateTime.UtcNow < _transientUntilUtc) return _phase;
            if (_phase == AgentPhase.Done || _phase == AgentPhase.Error) return AgentPhase.Idle;
            return _phase;
        }

        public void TriggerDemo(AgentPhase phase, double seconds)
        {
            _demoPhase = phase;
            _demoUntilUtc = DateTime.UtcNow.AddSeconds(seconds);
            _manualTaskPopupOverride = null;
            if (_animTimer.Interval.TotalMilliseconds > 20) _animTimer.Interval = TimeSpan.FromMilliseconds(16);
            RefreshWaveColors();
            SyncTaskFlyoutVisibility();
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            AgentPhase p = GetEffectivePhase();
            double t = _clock.Elapsed.TotalSeconds;
            double[] tg = new double[5];

            if (p == AgentPhase.Idle)
            {
                bool settled = true;
                for (int i = 0; i < 5; i++) { tg[i] = IdleHeights[i]; if (Math.Abs(_barHeights[i] - tg[i]) > 0.12) settled = false; }
                if (settled && _animTimer.Interval.TotalMilliseconds < 200)
                {
                    _animTimer.Interval = TimeSpan.FromMilliseconds(350);
                    RefreshWaveColors();
                    SyncTaskFlyoutVisibility();
                }
            }
            else
            {
                if (_animTimer.Interval.TotalMilliseconds > 20) _animTimer.Interval = TimeSpan.FromMilliseconds(16);
                for (int i = 0; i < 5; i++)
                {
                    switch (p)
                    {
                        case AgentPhase.Thinking:
                            tg[i] = 4.5 + (0.5 + 0.5 * Math.Sin(t * 4.4 - i * 0.85)) * 11.5; break;
                        case AgentPhase.Coding:
                            {
                                double n = 0.5 + 0.5 * (Math.Sin(t * 9.2 + i * 1.45) * 0.58 + Math.Sin(t * 14.6 - i * 2.15) * 0.42);
                                tg[i] = Math.Min(18.0, 4.0 + n * 13.5 * ((i >= 1 && i <= 3) ? 1.15 : 0.82)); break;
                            }
                        case AgentPhase.Running:
                            {
                                double d = Math.Abs(i - 2.0);
                                tg[i] = 4.2 + (0.5 + 0.5 * Math.Sin(t * 7.2 - d * 1.1)) * 14.0 * (1.0 - d * 0.22); break;
                            }
                        case AgentPhase.Reading:
                        case AgentPhase.Subagent:
                            tg[i] = 4.5 + (0.5 + 0.5 * Math.Sin(t * 6.4 - i * 1.15)) * 10.5; break;
                        case AgentPhase.Waiting:
                            tg[i] = IdleHeights[i] * (0.72 + 0.42 * (0.5 + 0.5 * Math.Sin(t * 3.0))); break;
                        case AgentPhase.Done:
                            tg[i] = IdleHeights[i] + (0.5 + 0.5 * Math.Sin(t * 4.8)) * 2.5; break;
                        default:
                            tg[i] = 5.0 + (0.5 + 0.5 * Math.Sin(t * 18.0 + i * 2.4)) * 9.0; break;
                    }
                }
            }

            double lerp = p == AgentPhase.Idle ? 0.22 : 0.34;
            for (int i = 0; i < 5; i++)
            {
                _barHeights[i] += (tg[i] - _barHeights[i]) * lerp;
                _bars[i].Height = Math.Max(3.5, _barHeights[i]);
            }
        }

        // ------------------------------------------------------------------
        // State engine
        // ------------------------------------------------------------------

        private void CheckExternalSettingsCommands()
        {
            try
            {
                if (!File.Exists(_settingsPath)) return;
                DateTime mt = File.GetLastWriteTimeUtc(_settingsPath);
                if (mt <= _lastSettingsMtime) return;
                _lastSettingsMtime = mt;

                PillSettings inc = Program.LoadSettingsStatic(_settingsPath, _js);
                bool changed = inc.theme != CurrentSettings.theme
                    || inc.acrylicLevel != CurrentSettings.acrylicLevel
                    || Math.Abs(inc.scale - CurrentSettings.scale) > 0.005;
                bool langChanged = Program.NormalizeLanguage(inc.language) != Program.NormalizeLanguage(CurrentSettings.language);
                CurrentSettings.theme = inc.theme;
                CurrentSettings.acrylicLevel = inc.acrylicLevel;
                CurrentSettings.scale = inc.scale;
                CurrentSettings.language = Program.NormalizeLanguage(inc.language);
                if (changed) ApplyThemeAndScale();
                if (langChanged) ApplyLanguage();

                if (inc.commandSeq != _lastHandledCmdSeq && !string.IsNullOrEmpty(inc.command))
                {
                    _lastHandledCmdSeq = inc.commandSeq;
                    string c = inc.command.ToLowerInvariant();
                    if (c == "quit") { CleanupAll(); Application.Current.Shutdown(); return; }
                    if (c == "hide") SetPillVisible(false);
                    else if (c == "show") SetPillVisible(true);
                    else if (c == "reset") { SetPillVisible(true); RestoreOrResetPosition(true); }
                    else if (c == "toggle-task") ToggleTaskFlyoutManual();
                    else if (c.StartsWith("demo:"))
                    {
                        string k = c.Substring(5);
                        if (k == "coding") { _ongoingTaskText = T("Refine Fluent acrylic compositing", "优化 Fluent 亚克力合成"); _ongoingToolText = "write_file · CodexPill.cs"; TriggerDemo(AgentPhase.Coding, 5); }
                        else if (k == "thinking") { _ongoingTaskText = T("Analyze the implementation", "分析实现方案"); _ongoingToolText = "Thinking…"; TriggerDemo(AgentPhase.Thinking, 5); }
                        else if (k == "running") { _ongoingTaskText = T("Compile and verify the component", "编译并验证组件"); _ongoingToolText = "run_command · csc.exe"; TriggerDemo(AgentPhase.Running, 5); }
                        else if (k == "waiting") { _ongoingTaskText = ""; _ongoingToolText = "ask_question"; TriggerDemo(AgentPhase.Waiting, 5); }
                        else if (k == "done") { _ongoingTaskText = ""; _ongoingToolText = "Done"; TriggerDemo(AgentPhase.Done, 4); }
                    }
                }
                else if (inc.visible != this.IsVisible) SetPillVisible(inc.visible);
            }
            catch { }
        }

        private void PollStateOnce()
        {
            if (DateTime.UtcNow < _demoUntilUtc) { SyncTaskFlyoutVisibility(); return; }

            bool bridgePresent = false, bridgeRunning = false;
            string bridgeTitle = "";
            try
            {
                string bsPath = System.IO.Path.Combine(_dataDir, "bridge-state.json");
                if (File.Exists(bsPath) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(bsPath)).TotalSeconds < 12)
                {
                    Dictionary<string, object> bs = _js.Deserialize<Dictionary<string, object>>(File.ReadAllText(bsPath, Encoding.UTF8));
                    if (bs != null)
                    {
                        bridgePresent = true;
                        if (bs.ContainsKey("runningCount")) bridgeRunning = Convert.ToInt32(bs["runningCount"]) > 0;
                        if (bs.ContainsKey("activeTitle")) bridgeTitle = CleanTitle(Convert.ToString(bs["activeTitle"]) ?? "");
                    }
                }
            }
            catch { }

            AgentPhase detected = InspectLatestTranscript(bridgePresent, bridgeRunning);
            if (!string.IsNullOrEmpty(bridgeTitle)) _activeConvTitle = bridgeTitle;
            else if (!string.IsNullOrEmpty(_cachedTranscriptTitle)) _activeConvTitle = _cachedTranscriptTitle;
            _ongoingTaskText = _cachedTaskText;
            _ongoingToolText = _cachedToolText;

            AgentPhase prev = _lastDetectedPhase;
            _lastDetectedPhase = detected;
            bool active = detected != AgentPhase.Idle && detected != AgentPhase.Done && detected != AgentPhase.Error;

            if (active)
            {
                if (!_hadActiveBefore) _manualTaskPopupOverride = null;
                _hadActiveBefore = true;
                _phase = detected;
                _transientUntilUtc = DateTime.MinValue;
            }
            else if (detected == AgentPhase.Error)
            {
                _hadActiveBefore = false;
                _phase = AgentPhase.Error;
                _transientUntilUtc = DateTime.UtcNow.AddSeconds(3.2);
            }
            else if (_hadActiveBefore && prev != AgentPhase.Idle)
            {
                _hadActiveBefore = false;
                _phase = AgentPhase.Done;
                _transientUntilUtc = DateTime.UtcNow.AddSeconds(3.0);
            }
            else if (DateTime.UtcNow >= _transientUntilUtc)
            {
                _phase = AgentPhase.Idle;
            }

            RefreshWaveColors();
            SyncTaskFlyoutVisibility();
        }

        private AgentPhase InspectLatestTranscript(bool bridgePresent, bool bridgeRunning)
        {
            try
            {
                if (!Directory.Exists(_brainRoot)) return AgentPhase.Idle;
                if (string.IsNullOrEmpty(_trackedTranscriptPath) || (DateTime.UtcNow - _lastBrainDirScanUtc).TotalSeconds > 2.0)
                {
                    _lastBrainDirScanUtc = DateTime.UtcNow;
                    string newest = "";
                    DateTime newestTime = DateTime.MinValue;
                    foreach (string dir in Directory.GetDirectories(_brainRoot))
                    {
                        string tf = System.IO.Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                        if (!File.Exists(tf)) continue;
                        DateTime mt = File.GetLastWriteTimeUtc(tf);
                        if (mt > newestTime) { newestTime = mt; newest = tf; }
                    }
                    if (!string.IsNullOrEmpty(newest) && newest != _trackedTranscriptPath)
                    {
                        _trackedTranscriptPath = newest;
                        _trackedTranscriptSize = -1;
                        _trackedTranscriptMtime = DateTime.MinValue;
                    }
                }

                if (string.IsNullOrEmpty(_trackedTranscriptPath) || !File.Exists(_trackedTranscriptPath))
                    return bridgeRunning ? AgentPhase.Thinking : AgentPhase.Idle;

                FileInfo fi = new FileInfo(_trackedTranscriptPath);
                double age = (DateTime.UtcNow - fi.LastWriteTimeUtc).TotalSeconds;
                if (fi.Length != _trackedTranscriptSize || fi.LastWriteTimeUtc != _trackedTranscriptMtime)
                {
                    _trackedTranscriptSize = fi.Length;
                    _trackedTranscriptMtime = fi.LastWriteTimeUtc;
                    ParseTranscriptTurnWindow(_trackedTranscriptPath, fi.Length);
                }

                if (_cachedFilePhase == AgentPhase.Idle)
                {
                    if (bridgePresent && bridgeRunning && age < 15) { _cachedToolText = "Thinking…"; return AgentPhase.Thinking; }
                    return AgentPhase.Idle;
                }
                if (age > 90 && !(bridgePresent && bridgeRunning)) return AgentPhase.Idle;
                return _cachedFilePhase;
            }
            catch { return AgentPhase.Idle; }
        }

        private void ParseTranscriptTurnWindow(string path, long fileLen)
        {
            if (fileLen <= 0) { _cachedFilePhase = AgentPhase.Idle; _cachedTaskText = ""; _cachedToolText = "Idle"; return; }

            int window = (int)Math.Min(131072L, fileLen);
            byte[] buf = new byte[window];
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                fs.Seek(fileLen - window, SeekOrigin.Begin);
                int read = 0;
                while (read < window) { int n = fs.Read(buf, read, window - read); if (n <= 0) break; read += n; }
            }

            List<Dictionary<string, object>> steps = new List<Dictionary<string, object>>();
            foreach (string raw in Encoding.UTF8.GetString(buf).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string ln = raw.Trim();
                if (!ln.StartsWith("{") || !ln.EndsWith("}")) continue;
                try { Dictionary<string, object> o = _js.Deserialize<Dictionary<string, object>>(ln); if (o != null) steps.Add(o); } catch { }
            }
            if (steps.Count == 0) { _cachedFilePhase = AgentPhase.Idle; return; }

            int turnStart = 0;
            for (int i = steps.Count - 1; i >= 0; i--)
            {
                if (TypeOf(steps[i]) == "USER_INPUT")
                {
                    turnStart = i;
                    if (steps[i].ContainsKey("content"))
                    {
                        string title = ExtractUserRequestTitle(Convert.ToString(steps[i]["content"]) ?? "");
                        if (!string.IsNullOrEmpty(title)) _cachedTranscriptTitle = title;
                    }
                    break;
                }
            }

            string stepTask = "", focusTask = "";
            for (int i = turnStart; i < steps.Count; i++)
            {
                ArrayList calls = steps[i].ContainsKey("tool_calls") ? steps[i]["tool_calls"] as ArrayList : null;
                if (calls == null) continue;
                foreach (object item in calls)
                {
                    Dictionary<string, object> tc = item as Dictionary<string, object>;
                    if (tc == null || !tc.ContainsKey("name")) continue;
                    Dictionary<string, object> args = tc.ContainsKey("args") ? tc["args"] as Dictionary<string, object> : null;
                    if (args == null) continue;
                    string name = Convert.ToString(tc["name"]) ?? "";
                    if (name == "update_steps" && args.ContainsKey("steps")) stepTask = ParseInProgressStepTitle(args["steps"]);
                    else if (name == "update_focus" && args.ContainsKey("focus")) focusTask = Unquote(args["focus"]);
                }
            }
            _cachedTaskText = !string.IsNullOrEmpty(stepTask) ? stepTask : focusTask;

            Dictionary<string, object> last = steps[steps.Count - 1];
            string lastType = TypeOf(last);
            ArrayList lastCalls = last.ContainsKey("tool_calls") ? last["tool_calls"] as ArrayList : null;
            bool hasTools = lastCalls != null && lastCalls.Count > 0;

            if (lastType == "PLANNER_RESPONSE" && !hasTools) { _cachedFilePhase = AgentPhase.Idle; _cachedToolText = "Idle"; return; }
            if (lastType == "PLANNER_RESPONSE") { ClassifyOngoingToolCall(lastCalls, out _cachedFilePhase, out _cachedToolText); return; }
            _cachedFilePhase = AgentPhase.Thinking;
            _cachedToolText = "Thinking…";
        }

        private static string TypeOf(Dictionary<string, object> s)
        {
            return s.ContainsKey("type") ? (Convert.ToString(s["type"]) ?? "") : "";
        }

        private string ParseInProgressStepTitle(object raw)
        {
            try
            {
                ArrayList list = raw as ArrayList ?? _js.Deserialize<ArrayList>(Convert.ToString(raw) ?? "");
                if (list == null) return "";
                foreach (object e in list)
                {
                    Dictionary<string, object> d = e as Dictionary<string, object>;
                    if (d != null && Convert.ToString(d.ContainsKey("status") ? d["status"] : "") == "in_progress" && d.ContainsKey("title"))
                        return (Convert.ToString(d["title"]) ?? "").Trim();
                }
            }
            catch { }
            return "";
        }

        private string Unquote(object val)
        {
            string s = (Convert.ToString(val) ?? "").Trim();
            if (s.Length >= 2 && s.StartsWith("\"") && s.EndsWith("\""))
            {
                try { string p = _js.Deserialize<string>(s); if (p != null) return p.Trim(); } catch { }
                return s.Substring(1, s.Length - 2).Trim();
            }
            return s;
        }

        private void ClassifyOngoingToolCall(ArrayList calls, out AgentPhase phase, out string display)
        {
            phase = AgentPhase.Thinking;
            display = "Thinking…";
            int best = -1;
            foreach (object item in calls)
            {
                Dictionary<string, object> tc = item as Dictionary<string, object>;
                if (tc == null || !tc.ContainsKey("name")) continue;
                string rawName = Convert.ToString(tc["name"]) ?? "";
                string lower = rawName.ToLowerInvariant();
                Dictionary<string, object> args = tc.ContainsKey("args") ? tc["args"] as Dictionary<string, object> : null;

                if (lower == "update_focus" || lower == "update_steps")
                {
                    if (best < 0) { best = 0; display = rawName; }
                    continue;
                }
                string hint = ToolHint(args);
                string fmt = string.IsNullOrEmpty(hint) ? ShortToolName(rawName) : ShortToolName(rawName) + " · " + hint;

                if (lower.Contains("ask_question")) { phase = AgentPhase.Waiting; display = fmt; return; }
                if (lower.Contains("edit_file") || lower.Contains("write_file") || lower.Contains("apply_edits")) { phase = AgentPhase.Coding; best = 5; display = fmt; }
                else if (best < 4 && (lower.Contains("run_command") || lower.Contains("run_checks"))) { phase = AgentPhase.Running; best = 4; display = fmt; }
                else if (best < 3 && (lower.Contains("invoke_subagent") || lower.Contains("swarm") || lower.Contains("run_workflow"))) { phase = AgentPhase.Subagent; best = 3; display = fmt; }
                else if (best < 2 && (lower.Contains("read_file") || lower.Contains("search") || lower.Contains("outline") || lower.Contains("read_slices"))) { phase = AgentPhase.Reading; best = 2; display = fmt; }
                else if (best < 1) { best = 1; display = fmt; }
            }
        }

        private string ToolHint(Dictionary<string, object> args)
        {
            if (args == null) return "";
            if (args.ContainsKey("Path"))
            {
                string p = Unquote(args["Path"]);
                if (!string.IsNullOrEmpty(p)) { try { return System.IO.Path.GetFileName(p); } catch { } }
            }
            foreach (string k in new[] { "toolSummary", "query", "Role" })
                if (args.ContainsKey(k)) return Unquote(args[k]);
            return "";
        }

        private static string ShortToolName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            int idx = raw.LastIndexOf("_fast_");
            if (idx >= 0) return raw.Substring(idx + 6);
            return raw.StartsWith("mcp_") ? raw.Substring(4) : raw;
        }

        private static string ExtractUserRequestTitle(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            Match m = Regex.Match(raw, @"<USER_REQUEST>\s*(.*?)\s*</USER_REQUEST>", RegexOptions.Singleline);
            return CleanTitle(m.Success ? m.Groups[1].Value : raw);
        }

        private static string CleanTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string c = Regex.Replace(Regex.Replace(s, @"^/[a-zA-Z0-9_-]+\s+", "").Trim(), @"\s+", " ");
            return c.Length > 24 ? c.Substring(0, 24) + "…" : c;
        }
    }
}
