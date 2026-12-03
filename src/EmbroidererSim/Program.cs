using System.Globalization;
using EmbroidererSim.Core;

namespace EmbroidererSim;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        var root = AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(root, "engine", "worker.py")))
        {
            for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "engine"))) { root = dir.FullName; break; }
        }
        var dxfIndex = Array.IndexOf(args, "--preview-dxf");
        var captureIndex = Array.IndexOf(args, "--capture");
        if (dxfIndex >= 0 && dxfIndex + 1 < args.Length && captureIndex >= 0 && captureIndex + 1 < args.Length)
        {
            var path = args[dxfIndex + 1];
            var artwork = DxfReader.Read(root, path).GetAwaiter().GetResult();
            using var dialog = new DxfImportDialog(root, path, artwork, 500, 860, 740);
            if (args.Contains("--tatami")) dialog.Shown += (_, _) => dialog.ShowTatamiPreview();
            using var timer = new System.Windows.Forms.Timer { Interval = 1200 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                using var bitmap = new Bitmap(dialog.Width, dialog.Height);
                dialog.DrawToBitmap(bitmap, new Rectangle(0, 0, dialog.Width, dialog.Height));
                bitmap.Save(args[captureIndex + 1]); dialog.Close();
            };
            dialog.Shown += (_, _) => timer.Start();
            Application.Run(dialog); return;
        }
        using var form = new MainForm(root, args);
        Application.Run(form);
    }
}
