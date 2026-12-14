using System;
using System.Windows.Forms;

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
            Application.Run(new StudioForm());
        }
    }
}
