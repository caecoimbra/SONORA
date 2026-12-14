using System;
using System.Windows.Forms;
using System.Threading;

namespace Sonora
{
    internal static class Program
    {
        [STAThread]
        internal static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show(e.Exception.Message, "SONORA • não foi possível concluir", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            // A second portable copy must not create a parallel monitor for the same microphone.
            bool first;
            using (var activation = new EventWaitHandle(false, EventResetMode.AutoReset,
                @"Local\SONORA.VoiceStudio.Activate", out first))
            {
                if (!first) { activation.Set(); return; }
                using (var window = new StudioForm())
                using (var activationTimer = new System.Windows.Forms.Timer { Interval = 200 })
                {
                    activationTimer.Tick += delegate
                    {
                        if (!activation.WaitOne(0)) return;
                        if (window.WindowState == FormWindowState.Minimized)
                            window.WindowState = FormWindowState.Normal;
                        window.Activate();
                    };
                    activationTimer.Start();
                    Application.Run(window);
                }
            }
        }
    }
}
