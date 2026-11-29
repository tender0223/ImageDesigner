using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ImageDesigner
{
    /// <summary>
    /// 轻量设置持久化：%APPDATA%\ImageDesigner\settings.txt，key=value 每行一条。
    /// 记住批量/重命名对话框的目录与参数，方便脚本作者重复操作。
    /// </summary>
    public static class AppSettings
    {
        private static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.Ordinal);
        private static bool _skipFile; // 测试模式：只走内存，不读写用户真实设置文件

        /// <summary>
        /// 进入测试模式：清空内存配置（取各默认值），并跳过对用户设置文件的读写，
        /// 使自动化测试拥有确定性基线，且不会污染用户真实配置。
        /// </summary>
        public static void EnterTestMode()
        {
            _skipFile = true;
            Map.Clear();
        }

        public static void Load()
        {
            if (_skipFile) return;
            try
            {
                string p = FilePath();
                if (!File.Exists(p)) return;
                string[] lines = File.ReadAllLines(p);
                foreach (string ln in lines)
                {
                    int i = ln.IndexOf('=');
                    if (i <= 0) continue;
                    Map[ln.Substring(0, i)] = ln.Substring(i + 1);
                }
            }
            catch { /* 设置文件损坏则忽略，用默认值 */ }
        }

        public static void Save()
        {
            if (_skipFile) return;
            try
            {
                string p = FilePath();
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, string> kv in Map)
                    sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
                File.WriteAllText(p, sb.ToString());
            }
            catch { /* 保存失败不影响运行 */ }
        }

        public static string FilePath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ImageDesigner", "settings.txt");
        }

        public static string Get(string key, string def)
        {
            string v;
            return Map.TryGetValue(key, out v) ? v : def;
        }

        public static int GetInt(string key, int def)
        {
            int v;
            return int.TryParse(Get(key, ""), out v) ? v : def;
        }

        public static bool GetBool(string key, bool def)
        {
            return Get(key, def ? "1" : "0") == "1";
        }

        public static void Set(string key, string value) { Map[key] = value; }
        public static void SetInt(string key, int value) { Map[key] = value.ToString(); }
        public static void SetBool(string key, bool value) { Map[key] = value ? "1" : "0"; }
    }
}
