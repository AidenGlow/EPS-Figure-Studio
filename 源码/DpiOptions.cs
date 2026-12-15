using System;
using System.Configuration;
using System.Windows.Controls;

namespace EpsReader
{
    internal sealed class DpiOptions : ApplicationSettingsBase
    {
        static readonly DpiOptions Stored = new DpiOptions();
        static readonly int[] Presets = {72, 96, 150, 300, 600, 1200};
        [UserScopedSetting, DefaultSettingValue("0")] public int SaveMemory { get { return (int)this["SaveMemory"]; } set { this["SaveMemory"] = value; } }
        [UserScopedSetting, DefaultSettingValue("0")] public int AutoUpdate { get { return (int)this["AutoUpdate"]; } set { this["AutoUpdate"] = value; } }
        [UserScopedSetting, DefaultSettingValue("0")] public int UpdateDay { get { return (int)this["UpdateDay"]; } set { this["UpdateDay"] = value; } }
        internal static int UpdateValue(string key)
        {
            try { return (int)Stored[key]; } catch (ConfigurationErrorsException) { return 0; }
        }
        public static bool ReadMemory()
        {
            try { return Stored.SaveMemory == 1; } catch (ConfigurationErrorsException) { return false; }
        }
        [UserScopedSetting, DefaultSettingValue("0")] public int DarkMode { get { return (int)this["DarkMode"]; } set { this["DarkMode"] = value; } }
        [UserScopedSetting, DefaultSettingValue("0")] public int English { get { return (int)this["English"]; } set { this["English"] = value; } }
        public static bool ReadLanguage()
        {
            try { return Stored.English == 1; } catch (ConfigurationErrorsException) { return false; }
        }
        public static int ReadTheme()
        {
            try { return Stored.DarkMode; }
            catch (ConfigurationErrorsException) { return 0; }
        }
        [UserScopedSetting, DefaultSettingValue("0")] public int RasterDpi { get { return (int)this["RasterDpi"]; } set { this["RasterDpi"] = value; } }
        [UserScopedSetting, DefaultSettingValue("300")] public int CopyDpi { get { return (int)this["CopyDpi"]; } set { this["CopyDpi"] = value; } }
        [UserScopedSetting, DefaultSettingValue("0")] public int PreviewDpi { get { return (int)this["PreviewDpi"]; } set { this["PreviewDpi"] = value; } }
        [UserScopedSetting, DefaultSettingValue("300")] public int ExportDpi { get { return (int)this["ExportDpi"]; } set { this["ExportDpi"] = value; } }
        [UserScopedSetting, DefaultSettingValue("0")] public int ImportDpi { get { return (int)this["ImportDpi"]; } set { this["ImportDpi"] = value; } }

        public static void Populate(ComboBox box, string key, string autoLabel)
        {
            int selected = autoLabel == null ? 300 : 0;
            try { selected = (int)Stored[key]; } catch (ConfigurationErrorsException) { }
            box.Items.Clear();
            if (autoLabel != null) box.Items.Add(new ComboBoxItem { Content = autoLabel, Tag = 0 });
            foreach (int dpi in Presets) box.Items.Add(new ComboBoxItem { Content = dpi.ToString(), Tag = dpi });
            box.SelectedIndex = autoLabel == null ? 3 : 0;
            foreach (ComboBoxItem item in box.Items)
                if ((int)item.Tag == selected) { box.SelectedItem = item; break; }
        }

        public static int Value(ComboBox box) { return (int)((ComboBoxItem)box.SelectedItem).Tag; }

        public static void Remember(string key, int value)
        {
            try { Stored[key] = value; Stored.Save(); }
            catch (ConfigurationErrorsException) { }
            catch (System.IO.IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
