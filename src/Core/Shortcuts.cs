using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace ImageDesigner
{
    public enum HotkeyAction
    {
        Wand, RectSelect, Picker, Pencil, Bucket,
        WandGlobal, AutoCrop, MultiPoint,
        FitWindow, ZoomIn, ZoomOut,
        CopySelCoords, SelectAll, ScreenCapture, InvertSelection
    }

    /// <summary>
    /// 功能快捷键：默认表 + 用户自定义（AppSettings 持久化）+ 总开关。
    /// Ctrl+S/Ctrl+Z 等系统组合固定不走此表；文本框输入时不响应功能键。
    /// </summary>
    public static class Shortcuts
    {
        public static bool Enabled = true;

        private static readonly Dictionary<HotkeyAction, Keys> Map = new Dictionary<HotkeyAction, Keys>();

        public static HotkeyAction[] AllActions()
        {
            return new HotkeyAction[]
            {
                HotkeyAction.Wand, HotkeyAction.RectSelect, HotkeyAction.Picker,
                HotkeyAction.Pencil, HotkeyAction.Bucket,
                HotkeyAction.WandGlobal, HotkeyAction.AutoCrop, HotkeyAction.MultiPoint,
                HotkeyAction.FitWindow, HotkeyAction.ZoomIn, HotkeyAction.ZoomOut,
                HotkeyAction.CopySelCoords, HotkeyAction.SelectAll, HotkeyAction.ScreenCapture,
                HotkeyAction.InvertSelection
            };
        }

        public static string ActionName(HotkeyAction a)
        {
            switch (a)
            {
                case HotkeyAction.Wand: return "魔棒工具";
                case HotkeyAction.RectSelect: return "矩形选择";
                case HotkeyAction.Picker: return "取色器";
                case HotkeyAction.Pencil: return "铅笔";
                case HotkeyAction.Bucket: return "油漆桶";
                case HotkeyAction.WandGlobal: return "魔棒全图模式切换";
                case HotkeyAction.AutoCrop: return "自动裁剪";
                case HotkeyAction.MultiPoint: return "多点找色";
                case HotkeyAction.FitWindow: return "适应窗口";
                case HotkeyAction.ZoomIn: return "放大";
                case HotkeyAction.ZoomOut: return "缩小";
                case HotkeyAction.CopySelCoords: return "复制选区坐标";
                case HotkeyAction.SelectAll: return "全选";
                case HotkeyAction.ScreenCapture: return "屏幕截图";
                case HotkeyAction.InvertSelection: return "选区反选";
                default: return a.ToString();
            }
        }

        public static Dictionary<HotkeyAction, Keys> Defaults()
        {
            Dictionary<HotkeyAction, Keys> d = new Dictionary<HotkeyAction, Keys>();
            d[HotkeyAction.Wand] = Keys.D1;
            d[HotkeyAction.RectSelect] = Keys.D2;
            d[HotkeyAction.Picker] = Keys.D3;
            d[HotkeyAction.Pencil] = Keys.D4;
            d[HotkeyAction.Bucket] = Keys.D5;
            d[HotkeyAction.WandGlobal] = Keys.M;
            d[HotkeyAction.AutoCrop] = Keys.F8;
            d[HotkeyAction.MultiPoint] = Keys.F9;
            d[HotkeyAction.FitWindow] = Keys.F2;
            d[HotkeyAction.ZoomIn] = Keys.Oemplus;
            d[HotkeyAction.ZoomOut] = Keys.OemMinus;
            d[HotkeyAction.CopySelCoords] = Keys.C;
            d[HotkeyAction.SelectAll] = Keys.A;
            d[HotkeyAction.ScreenCapture] = Keys.None; // 默认未绑定，可在快捷键设置中自行分配
            return d;
        }

        public static Keys Get(HotkeyAction a)
        {
            Keys k;
            return Map.TryGetValue(a, out k) ? k : Keys.None;
        }

        /// <summary>设置快捷键。返回冲突的动作名（其它动作已绑定相同按键），无冲突返回 null。</summary>
        public static string Set(HotkeyAction a, Keys keys)
        {
            string conflict = null;
            if (keys != Keys.None)
            {
                foreach (KeyValuePair<HotkeyAction, Keys> kv in Map)
                {
                    if (kv.Key != a && kv.Value == keys)
                    {
                        conflict = ActionName(kv.Key);
                        break;
                    }
                }
            }
            Map[a] = keys;
            return conflict;
        }

        public static void Reset()
        {
            Map.Clear();
            foreach (KeyValuePair<HotkeyAction, Keys> kv in Defaults()) Map[kv.Key] = kv.Value;
        }

        /// <summary>按当前按键匹配动作（精确匹配含修饰键）。</summary>
        public static bool TryFind(Keys data, out HotkeyAction act)
        {
            foreach (KeyValuePair<HotkeyAction, Keys> kv in Map)
            {
                if (kv.Value != Keys.None && kv.Value == data) { act = kv.Key; return true; }
            }
            act = HotkeyAction.Wand;
            return false;
        }

        public static string Display(HotkeyAction a)
        {
            Keys k = Get(a);
            return k == Keys.None ? "未设置" : new KeysConverter().ConvertToString(k);
        }

        public static void Load()
        {
            Enabled = AppSettings.GetBool("hk.enabled", true);
            Reset();
            foreach (HotkeyAction a in AllActions())
            {
                int v = AppSettings.GetInt("hk." + (int)a, int.MinValue);
                if (v != int.MinValue) Map[a] = (Keys)v;
            }
        }

        public static void Save()
        {
            AppSettings.SetBool("hk.enabled", Enabled);
            foreach (HotkeyAction a in AllActions())
                AppSettings.SetInt("hk." + (int)a, (int)Get(a));
        }
    }
}
