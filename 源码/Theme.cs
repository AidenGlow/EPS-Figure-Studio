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
            Pair("CanvasTone", "#F3F5F8", "#101721");
            Pair("Paper", "#FFFFFF", "#1B2533");
            Pair("WorkspaceTone", "#E7EBF1", "#101925");
            Pair("Ink", "#172B44", "#EDF4FF");
            Pair("Muted", "#556981", "#B3C4DA");
            Pair("Hairline", "#211D405E", "#22B3C4DA");
            Pair("Edge", "#431D405E", "#52B3C4DA");
            Pair("Field", "#FBFCFE", "#202D3E");
            Pair("Hover", "#ECF1F8", "#293A50");
            Pair("Press", "#DAE5F1", "#324863");
            Pair("Accent", "#165BD4", "#86BCFF");
            Pair("AccentHover", "#104EBB", "#A0CAFF");
            Pair("AccentDown", "#104498", "#68A7F5");
            Pair("OnAccent", "#FFFFFF", "#0A2242");
            Pair("AccentTint", "#E9F2FF", "#233E61");
            Pair("SelectedHover", "#D9E9FF", "#2B4D77");
            Pair("Disabled", "#738297", "#92A2B6");
            Pair("Error", "#AE2018", "#FFAAA2");
            Pair("Success", "#087561", "#64D8BF");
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
