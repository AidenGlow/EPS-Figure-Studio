using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace EpsReader
{
    internal static class Theme
    {
        // Build the two palettes only once. The switch swaps a single dictionary.
        static readonly ResourceDictionary light = new ResourceDictionary();
        static readonly ResourceDictionary dark = new ResourceDictionary();
        static bool night;
        static int paletteIndex;
        public static int Mode { get; private set; }
        static Button quick;

        static bool SystemDark()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key != null && object.Equals(key.GetValue("AppsUseLightTheme"), 0);
            }
            catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.IO.IOException) { return false; }
        }

        public static void SetMode(int mode)
        {
            bool changed = Mode != mode;
            Mode = mode;
            bool dim = mode == 2 ? SystemDark() : mode == 1;
            if (night != dim)
            {
                night = dim;
                Application.Current.Resources.MergedDictionaries[paletteIndex] = night ? dark : light;
                foreach (Window window in Application.Current.Windows) TitleBar(window);
            }
            UpdateButton(quick);
            if (changed) DpiOptions.Remember("DarkMode", mode);
        }

        static IntPtr OnSystemMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (Mode == 2 && (msg == 0x001A || msg == 0x031A))
                quick.Dispatcher.BeginInvoke(new Action(delegate { if (Mode == 2) SetMode(2); }));
            return IntPtr.Zero;
        }

        static Theme()
        {
            Pair("CanvasTone", "#F3F3F3", "#202020");
            Pair("Paper", "#FFFFFF", "#2B2B2B");
            Pair("WorkspaceTone", "#E9EDF2", "#191C20");
            Pair("Ink", "#1A1A1A", "#F5F5F5");
            Pair("Muted", "#555B63", "#BEC5CE");
            Pair("Hairline", "#18000000", "#22FFFFFF");
            Pair("Edge", "#33000000", "#45FFFFFF");
            Pair("Field", "#FCFCFC", "#343434");
            Pair("Hover", "#EBEFF3", "#404449");
            Pair("Press", "#DCE2E9", "#4A5057");
            Pair("Accent", "#005FB8", "#60CDFF");
            Pair("AccentHover", "#07569F", "#83D8FF");
            Pair("AccentDown", "#0A4786", "#49B5E6");
            Pair("OnAccent", "#FFFFFF", "#002232");
            Pair("AccentTint", "#E4F0FC", "#163E53");
            Pair("SelectedHover", "#D3E8FC", "#204E65");
            Pair("Disabled", "#81868C", "#94989D");
            Pair("Error", "#AE2018", "#FFAAA2");
            Pair("Success", "#10713E", "#7CD9A0");
        }

        static SolidColorBrush Brush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        static void Pair(string key, string normal, string dim)
        {
            light.Add(key, Brush(normal));
            dark.Add(key, Brush(dim));
        }

        public static void Init()
        {
            Mode = Math.Max(0, Math.Min(2, DpiOptions.ReadTheme()));
            night = Mode == 2 ? SystemDark() : Mode == 1;
            var resources = Application.Current.Resources.MergedDictionaries;
            paletteIndex = resources.Count;
            resources.Add(night ? dark : light);
        }

        public static void Attach(Window shell)
        {
            shell.SourceInitialized += delegate { TitleBar(shell); };
            shell.Loaded += delegate { Language.Apply(shell); };
            var button = shell.FindName("SwitchTheme") as Button;
            if (button == null) return;
            quick = button;
            UpdateButton(button);
            button.Click += delegate { SetMode(night ? 0 : 1); };
            shell.SourceInitialized += delegate {
                var source = (HwndSource)PresentationSource.FromVisual(shell);
                source.AddHook(OnSystemMessage);
            };
        }

        static void UpdateButton(Button button)
        {
            button.ToolTip = (Mode == 2 ? Language.T("正在跟随系统，点击改为","System theme. Switch to ") : Language.T("切换到","Switch to ")) + (night ? Language.T("浅色主题","light theme") : Language.T("深色主题","dark theme"));
            System.Windows.Automation.AutomationProperties.SetName(button, (string)button.ToolTip);
            button.Content = night ? "\uE706" : "\uE708";
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        static void TitleBar(Window window)
        {
            // Unsupported Windows builds keep their system caption.
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int enabled = night ? 1 : 0;
            DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
        }
    }
}
