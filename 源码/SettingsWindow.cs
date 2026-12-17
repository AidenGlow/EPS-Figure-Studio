using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;

namespace EpsReader
{
    internal static class SettingsWindow
    {
        const string App = "EPS Figure Studio";
        static readonly string Exe = Assembly.GetExecutingAssembly().Location;
        static readonly Version Current = PortableUpdate.Current;

        public static void Show(Window owner, string[] missing, string source)
        {
            Window dialog;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Settings.xaml"))
                dialog = (Window)XamlReader.Load(stream);
            dialog.Owner = owner;
            Theme.Attach(dialog);
            var clear = (Button)dialog.FindName("ClearFonts");
            var choose = (Button)dialog.FindName("ChooseFonts");
            var hint = (TextBlock)dialog.FindName("FontHint");
            var alternatives = (Button)dialog.FindName("Alternatives");
            var suggestion = (TextBlock)dialog.FindName("AlternativeHint");
            var candidates = missing.Where(n => EpsFonts.Alternative(n) != null).ToArray();
            Action showFonts = delegate {
                bool active = EpsFonts.Current.Alternatives(source).Length > 0;
                clear.IsEnabled = EpsFonts.Current.Count > 0 || EpsFonts.Current.HasAlternatives;
                alternatives.Visibility = suggestion.Visibility = active || candidates.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                alternatives.Content = active ? Language.T("撤销近似替代","Undo fallback") : Language.T("对此文件使用建议字体","Use suggested fonts for this file");
                suggestion.Text = Language.T("近似替代可能改变字宽，请优先匹配原字体。","Approximate widths. Try matching originals first. ") +
                    string.Join(" · ", (active ? EpsFonts.Current.Alternatives(source) : candidates).Select(n => n+" → "+EpsFonts.Alternative(n)));
                ((TextBlock)dialog.FindName("FontCount")).Text = Language.T("EPS 补充字体 · ", "EPS fonts · ") + EpsFonts.Current.Count;
                hint.Text = Language.T("仅本次运行有效，按字体内部名称匹配。请选择允许嵌入的可信字体，最多 12 个，共 16 MiB。",
                    "This session only. Matched by internal name. Choose trusted fonts licensed for embedding, up to 12 files and 16 MiB total.");
            };
            showFonts();
            alternatives.Click += delegate {
                var fonts = EpsFonts.Current;
                EpsFonts.Current = fonts.WithAlternatives(source, fonts.Alternatives(source).Length > 0 ? new string[0] : candidates);
                showFonts();
            };
            var mode = (ComboBox)dialog.FindName("EpsMode");
            mode.SelectedIndex = EpsFonts.Current.Mode;
            mode.SelectionChanged += delegate { EpsFonts.Current = EpsFonts.Current.WithMode(mode.SelectedIndex); };
            ((TextBlock)dialog.FindName("ModeHint")).Text = Language.T(
                "本次运行对所有 EPS 生效。转曲前请先核对替换字体，转曲后文字无法编辑。兼容修复按实际内容重算边界，会改变留白。",
                "All EPS files this session. Check substitutions before outlining. Outlined text is not editable. Recovery recomputes ink bounds and changes margins.");
            var economy = (CheckBox)dialog.FindName("Economy");
            economy.Content = Language.T("节省预览内存（减少整图和分块缓存）","Save memory with smaller previews and tile caches");
            economy.IsChecked = PreviewCache.Economy;
            economy.Click += delegate {
                PreviewCache.Economy = economy.IsChecked == true;
                DpiOptions.Remember("SaveMemory", PreviewCache.Economy ? 1 : 0);
            };
            var match = (Button)dialog.FindName("MatchFonts");
            match.IsEnabled = missing.Length > 0;
            match.ToolTip = missing.Length > 0 ? string.Join(", ", missing) : Language.T("请先打开图片体检，检测到字体替换后可用。","Open inspection first. Requires a reported font substitution.");
            match.Click += async delegate {
                var before = EpsFonts.Current;
                match.IsEnabled = false;
                try
                {
                    var after = await System.Threading.Tasks.Task.Run(() => before.Match(missing));
                    if (!dialog.IsVisible || EpsFonts.Current != before) return;
                    EpsFonts.Current = after; showFonts();
                    if (after.Count > before.Count) alternatives.Visibility = suggestion.Visibility = Visibility.Collapsed;
                    hint.Text = Language.T("已新增匹配字体 ","Matched fonts added: ") + (after.Count-before.Count) + " / " + missing.Length + " · " + hint.Text;
                }
                catch (Exception ex) { hint.Text = ex.Message; }
                finally { match.IsEnabled = true; }
            };
            clear.Click += delegate { EpsFonts.Current = new EpsFonts(new string[0]).WithMode(mode.SelectedIndex); showFonts(); };
            choose.Click += delegate {
                var picker = new OpenFileDialog { Multiselect = true, Filter = "TrueType (*.ttf)|*.ttf" };
                if (picker.ShowDialog(dialog) != true) return;
                try { EpsFonts.Current = new EpsFonts(picker.FileNames).WithMode(mode.SelectedIndex); showFonts(); }
                catch (Exception ex) { hint.Text = ex.Message; }
            };
            var theme = (ComboBox)dialog.FindName("ThemeMode");
            theme.SelectedIndex = Theme.Mode;
            theme.SelectionChanged += delegate { Theme.SetMode(theme.SelectedIndex); };
            ((TextBlock)dialog.FindName("VersionTitle")).Text = "EPS Figure Studio"+"  v" + Current.ToString(3);
            ((TextBlock)dialog.FindName("Extensions")).Text = string.Join("   ", FigureFiles.All);

            var update = (TextBlock)dialog.FindName("UpdateInfo");
            ((TextBlock)dialog.FindName("LegalSummary")).Text = "© 2026 AidenGlow · " +
                Language.T("可按 AGPLv3 修改和再分发，不提供担保。", "You may modify and redistribute under AGPLv3. No warranty.");
            ((Button)dialog.FindName("LicenseInfo")).Click += delegate {
                try { ShowLicenses(dialog); }
                catch (Exception ex) { update.Text = ex.Message; }
            };
            ((Button)dialog.FindName("OpenSource")).Click += delegate {
                try { Launch("https://github.com/AidenGlow/EPS-Figure-Studio/tree/v" + Current.ToString(3)); }
                catch (Exception ex) { update.Text = ex.Message; }
            };
            ((Button)dialog.FindName("RuntimeLink")).Click += delegate {
                try { Launch("https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist"); }
                catch (Exception ex) { update.Text = ex.Message; }
            };
            PortableUpdate.Bind(dialog);
            var info = (TextBlock)dialog.FindName("RegistrationInfo");
            ((Button)dialog.FindName("Register")).Click += delegate {
                try
                {
                    Register(Exe, (path, name, value) => {
                        using (var key = Registry.CurrentUser.CreateSubKey(path))
                            key.SetValue(name, value, RegistryValueKind.String);
                    });
                    // Retire only our previous alias when the user registers this copy.
                    using (var apps = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
                        if (apps != null && string.Equals(apps.GetValue("科研图阅") as string,
                            @"Software\AidenGlow\SciView\Capabilities", StringComparison.OrdinalIgnoreCase))
                            apps.DeleteValue("科研图阅", false);
                    SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                    info.Text = Language.T("已注册，请在 Windows 中选择 EPS Figure Studio。","Registered. Choose EPS Figure Studio in Windows settings.");
                    Launch("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(App));
                }
                catch (Exception ex) { info.Text = Language.T("操作失败 · ","Action failed · ") + ex.Message; }
            };
            ((Button)dialog.FindName("Defaults")).Click += delegate {
                try { Launch("ms-settings:defaultapps"); }
                catch (Exception ex) { info.Text = ex.Message; }
            };
            dialog.ShowDialog();
        }

        static void ShowLicenses(Window owner)
        {
            Window dialog;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Licenses.xaml"))
                dialog = (Window)XamlReader.Load(stream);
            dialog.Owner = owner;
            Theme.Attach(dialog);
            var list = (ComboBox)dialog.FindName("Documents");
            var body = (TextBox)dialog.FindName("DocumentText");
            var files = new Dictionary<string,string> {
                { Language.T("授权范围", "License scope"), "LICENSING.md" },
                { "GNU AGPL v3", "LICENSE" },
                { Language.T("第三方组件与源码", "Third-party notices and source"), "THIRD_PARTY_NOTICES.md" },
                { "Ghostscript", "licenses/Ghostscript-components.txt" },
                { "MuPDF", "licenses/MuPDF-components.txt" },
                { "Python", "licenses/Python-3.10.9.txt" },
                { "PyInstaller", "licenses/PyInstaller-6.17.0.txt" },
                { "WebP · Copyright", "COPYING.txt" },
                { "WebP · Patents", "PATENTS.txt" }
            };
            list.ItemsSource = files.Keys;
            list.SelectionChanged += delegate {
                if (list.SelectedItem == null) return;
                try { body.Text = System.IO.File.ReadAllText(Bundle.FilePath(files[(string)list.SelectedItem])); }
                catch (System.IO.IOException ex) { body.Text = ex.Message; }
                body.ScrollToHome();
            };
            list.SelectedIndex = 0;
            dialog.ShowDialog();
        }

        static void Launch(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int id, uint flags, IntPtr first, IntPtr second);

        // Register capabilities and Open With entries only. UserChoice belongs to Windows.
        static void Register(string exe, Action<string,string,string> put)
        {
            const string caps = @"Software\AidenGlow\SciView\Capabilities";
            const string classes = @"Software\Classes\";
            string icon = "\"" + exe + "\",0";
            put(caps, "ApplicationName", App);
            put(caps, "ApplicationDescription", "科研图片浏览、体检、标注和格式转换");
            put(caps, "ApplicationIcon", icon);
            foreach (string ext in FigureFiles.All)
            {
                string id = "AidenGlow.SciView" + ext;
                put(classes + id, "", App + " " + ext.Substring(1).ToUpperInvariant() + " 图片");
                put(classes + id + @"\DefaultIcon", "", icon);
                put(classes + id + @"\shell\open\command", "", "\"" + exe + "\" \"%1\"");
                put(classes + ext + @"\OpenWithProgids", id, "");
                put(caps + @"\FileAssociations", ext, id);
            }
            put(@"Software\RegisteredApplications", App, caps);
        }
    }
}
