using System.Text;

namespace UltimateLogViewer;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ApplicationConfiguration.Initialize();

        // A file path can be passed on the command line, for example from the
        // Explorer "Open with" dialog or a shortcut.
        string? initialFile = null;
        if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
        {
            try
            {
                string candidate = Path.GetFullPath(args[0].Trim().Trim('"'));
                if (File.Exists(candidate))
                {
                    initialFile = candidate;
                }
            }
            catch
            {
                // An invalid argument is ignored and the normal window opens.
            }
        }

        Application.Run(new MainForm(initialFile));
    }
}
