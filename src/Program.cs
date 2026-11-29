using System;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("ImageDesigner 图片设计器")]
[assembly: System.Reflection.AssemblyProduct("ImageDesigner")]
[assembly: System.Reflection.AssemblyDescription("面向脚本作图与找图场景的轻量图片编辑器")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace ImageDesigner
{
    internal static class Program
    {
        /// <summary>命令行传入的图片路径，主窗体显示后自动打开。</summary>
        internal static string StartupFile;

        [STAThread]
        private static int Main(string[] args)
        {
            bool selftest = false, uitest = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (a == "--selftest") selftest = true;
                    else if (a == "--uitest") uitest = true;
                    else if (!a.StartsWith("-") && StartupFile == null) StartupFile = a;
                }
            }

            // 自测模式：--selftest 验证核心算法（控制台构建下可直接看输出）
            if (selftest) return SelfTest.RunAll();
            // GUI 冒烟测试：--uitest 启动真实界面逐项驱动，截图存档到 uitest-shots\
            if (uitest) return UiTestRunner.Run();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show("发生未处理的异常:\r\n" + e.Exception.Message, "错误",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                if (ex != null)
                {
                    MessageBox.Show("发生致命异常:\r\n" + ex.Message, "错误",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            AppSettings.Load();
            Shortcuts.Load();
            Application.Run(new MainForm());
            Shortcuts.Save();
            AppSettings.Save();
            return 0;
        }
    }
}
