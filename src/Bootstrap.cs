using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace Sonora
{
    internal static class Bootstrap
    {
        [STAThread]
        public static void Main()
        {
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
            {
                if (new AssemblyName(args.Name).Name != "NAudio") return null;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Sonora.NAudio.dll"))
                {
                    if (stream == null) return null;
                    var bytes = new byte[stream.Length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = stream.Read(bytes, offset, bytes.Length - offset);
                        if (read == 0) throw new EndOfStreamException();
                        offset += read;
                    }
                    return Assembly.Load(bytes);
                }
            };
            try { Run(); }
            catch (Exception e)
            {
                MessageBox.Show("Não foi possível abrir o SONORA.\n\n" + e.Message,
                    "SONORA", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Keep the NAudio-dependent UI out of the bootstrap JIT boundary.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Run() { Program.Main(); }
    }
}
