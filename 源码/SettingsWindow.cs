using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;

namespace EpsReader
{
    internal static class SettingsWindow
    {
        const string ReleasePage = "https://github.com/AidenGlow/EPS-Reader/releases/latest";
        const string Endpoint = "https://api.github.com/repos/AidenGlow/EPS-Reader/releases/latest";
        const string App = "科研图阅";
        static readonly string Exe = Assembly.GetExecutingAssembly().Location;
        static readonly Version Current = ParseVersion(FileVersionInfo.GetVersionInfo(Exe).FileVersion);

        static Version ParseVersion(string value)
        {
            Version v;
            if (value == null || !Version.TryParse(value.Trim().TrimStart('v','V'), out v))
                throw new FormatException("无法识别发布版本号，请查看发布页。");
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        static string DescribeRelease(string json, out string notes)
        {
            var response = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
            Version remote = ParseVersion(response["tag_name"] as string);
            string tag = "v" + remote.ToString(remote.Revision == 0 ? 3 : 4);
            object body;
            notes = remote > Current && response.TryGetValue("body", out body) ? (body as string ?? "").Trim() : "";
            if (remote > Current) return "发现新版 " + tag + "，请到 GitHub 发布页下载。";
            return remote == Current ? "已是最新版本 " + tag + "。" : "本地版本较新，GitHub 当前为 " + tag + "。";
        }

        public static void Show(Window owner)
        {
            Window dialog;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Settings.xaml"))
                dialog = (Window)XamlReader.Load(stream);
            dialog.Owner = owner;
            Theme.Attach(dialog);
            var theme = (ComboBox)dialog.FindName("ThemeMode");
            theme.SelectedIndex = Theme.Mode;
            theme.SelectionChanged += delegate { Theme.SetMode(theme.SelectedIndex); };
            ((TextBlock)dialog.FindName("VersionTitle")).Text = "科研图阅  v" + Current.ToString(3);
            ((TextBlock)dialog.FindName("Extensions")).Text = string.Join("   ", FigureFiles.All);

            var update = (TextBlock)dialog.FindName("UpdateInfo");
            ((TextBlock)dialog.FindName("LegalSummary")).Text = "© 2026 AidenGlow · " +
                Language.T("可按 AGPLv3 修改和再分发，不提供担保。", "You may modify and redistribute under AGPLv3. No warranty.");
            ((Button)dialog.FindName("LicenseInfo")).Click += delegate {
                try { ShowLicenses(dialog); }
                catch (Exception ex) { update.Text = ex.Message; }
            };
            ((Button)dialog.FindName("OpenSource")).Click += delegate {
                try { Launch("https://github.com/AidenGlow/EPS-Reader/tree/v" + Current.ToString(3)); }
                catch (Exception ex) { update.Text = ex.Message; }
            };
            ((Button)dialog.FindName("RuntimeLink")).Click += delegate {
                try { Launch("https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist"); }
                catch (Exception ex) { update.Text = ex.Message; }
            };
            var notes = (TextBox)dialog.FindName("Notes");
            var check = (Button)dialog.FindName("CheckUpdate");
            var releases = (Button)dialog.FindName("Releases");
            releases.Click += delegate {
                try { Launch(ReleasePage); }
                catch (Exception ex) { update.Text = "打开失败 · " + ex.Message; }
            };
            using (var stop = new CancellationTokenSource())
            {
                dialog.Closed += delegate { stop.Cancel(); };
                check.Click += async delegate {
                    check.IsEnabled = false;
                    update.Text = "正在查询 GitHub…";
                    notes.Visibility = Visibility.Collapsed;
                    try
                    {
                        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                        using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1048576 })
                        {
                            client.DefaultRequestHeaders.UserAgent.ParseAdd("AidenGlow-SciView/" + Current.ToString(3));
                            using (var reply = await client.GetAsync(Endpoint, stop.Token))
                            {
                                reply.EnsureSuccessStatusCode();
                                string text;
                                update.Text = DescribeRelease(await reply.Content.ReadAsStringAsync(), out text);
                                notes.Text = text;
                                notes.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!stop.IsCancellationRequested)
                            update.Text = "检查失败，请稍后重试或查看发布页。 " + ex.GetBaseException().Message;
                    }
                    finally { check.IsEnabled = true; }
                };
                var info = (TextBlock)dialog.FindName("RegistrationInfo");
                ((Button)dialog.FindName("Register")).Click += delegate {
                    try
                    {
                        Register(Exe, (path, name, value) => {
                            using (var key = Registry.CurrentUser.CreateSubKey(path))
                                key.SetValue(name, value, RegistryValueKind.String);
                        });
                        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                        info.Text = "已注册，请在 Windows 中选择科研图阅。";
                        Launch("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(App));
                    }
                    catch (Exception ex) { info.Text = "操作失败 · " + ex.Message; }
                };
                ((Button)dialog.FindName("Defaults")).Click += delegate {
                    try { Launch("ms-settings:defaultapps"); }
                    catch (Exception ex) { info.Text = ex.Message; }
                };
                dialog.ShowDialog();
            }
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
