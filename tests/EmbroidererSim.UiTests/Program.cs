using System.Reflection;
using EmbroidererSim.Core;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Exception? failure = null;
        var type = Assembly.Load("EmbroidererSim").GetType("EmbroidererSim.DxfImportDialog", true)!;
        var root = args[0];
        var file = Path.Combine(root,"examples","colors1.dxf");
        var artwork = DxfReader.Read(root,file).GetAwaiter().GetResult();
        using var form = (Form)Activator.CreateInstance(type,root,file,artwork,500,860,740)!;
        form.Opacity = 0; form.ShowInTaskbar = false;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using var closeDialog = new System.Windows.Forms.Timer { Interval = 50 };
        var dialogs = 0;
        closeDialog.Tick += (_,_) =>
        {
            var modal = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f != form && f.Text.StartsWith("Область "));
            if (modal is not null)
            {
                modal.Opacity = 0; dialogs++;
                IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] {x}.Concat(All(x)));
                foreach (var box in All(modal).OfType<ComboBox>().Where(b => b.Items.Count > 0 && b.Items[0] is EmbroideryThread)) box.SelectedIndex = box.Items.Count-1;
                using (var bitmap = new Bitmap(modal.Width,modal.Height)) { modal.DrawToBitmap(bitmap,new Rectangle(0,0,modal.Width,modal.Height)); bitmap.Save(Path.Combine(root,"artifacts","thread-style-043.png")); }
                All(modal).OfType<Button>().First(b => b.Text == "Применить").PerformClick();
            }
        };
        form.Shown += async (_,_) =>
        {
            try
            {
                await (Task)type.GetMethod("ShowRegionsPreview",flags)!.Invoke(form,[true])!;
                await Task.Delay(600);
                var grid = (DataGridView)type.GetField("trajectoryGrid",flags)!.GetValue(form)!;
                var row = grid.Rows.Cast<DataGridViewRow>().First(r => r.Tag is EmbroideryTrajectory p && !p.Fill && p.Points.Count > 2);
                var pathId = ((EmbroideryTrajectory)row.Tag!).Id;
                grid.CurrentCell = row.Cells[2];
                row.Cells[0].Value = false;
                await Task.Delay(1200);
                var edited = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                if (edited.TrajectoryEnabled?[pathId] != false) throw new Exception("Checkbox did not exclude path");
                var canvas = type.GetField("preview",flags)!.GetValue(form)!;
                if (canvas.GetType().GetProperty("SelectedPathId")!.GetValue(canvas) as string != pathId)
                    throw new Exception("Path selection lost during preview refresh");
                if (canvas.GetType().GetProperty("SelectedBoundary")!.GetValue(canvas) is null)
                    throw new Exception("Disabled boundary not highlighted");
                IEnumerable<Control> Descendants(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(Descendants(x)));
                var tabs = Descendants(form).OfType<TabControl>().First(t => t.TabPages.Cast<TabPage>().Any(p => p.Text == "Траектории"));
                tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().First(p => p.Text == "Траектории");
                using (var bitmap = new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height)); bitmap.Save(Path.Combine(root,"artifacts","trajectories-042.png")); }
                var setColor = type.GetMethod("SetThreadColor",flags)!;
                setColor.Invoke(form,[null,0x123456]);
                await Task.Delay(700);
                var paletteArtwork = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                var newThread = paletteArtwork.Threads!.Last();
                if (newThread.Rgb != 0x123456) throw new Exception("New spool not added");
                setColor.Invoke(form,[newThread.Number,0x345678]);
                await Task.Delay(700);
                tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().First(p => p.Text == "Нити");
                using (var bitmap = new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height)); bitmap.Save(Path.Combine(root,"artifacts","threads-043.png")); }
                Console.WriteLine("Trajectory checkbox and disabled path highlight passed");
                var edit = type.GetMethod("EditRegion",flags)!;
                var menu = (ContextMenuStrip)type.GetField("regionMenu",flags)!.GetValue(form)!;
                closeDialog.Start();
                for (int i=0;i<3;i++)
                {
                    edit.Invoke(form,[1,new Point(50,50)]);
                    menu.Close();
                    if (menu.IsDisposed) throw new Exception("Closing the region menu disposed it");
                    edit.Invoke(form,[1,new Point(50,50)]);
                    menu.Items[1].PerformClick(); // Actual properties callback with a nested ShowDialog message loop.
                    if (menu.IsDisposed) throw new Exception("Properties dialog disposed its originating menu");
                    menu.Close();
                }
                var afterStyle = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                if (afterStyle.TrajectoryEnabled?[pathId] != false) throw new Exception("Applying region properties restored excluded boundary");
                if (afterStyle.Regions!.First(r => r.Id == 1).Style.FillThread != newThread.Number || afterStyle.Regions!.First(r => r.Id == 1).Style.OutlineThread != newThread.Number)
                    throw new Exception("Selected spool numbers not applied to region");
                if (TrajectoryPlanner.Build(afterStyle,new(Mode:EmbroideryMode.Tatami)).Where(p => p.RegionId == 1).Any(p => p.Rgb != 0x345678))
                    throw new Exception("Assigned spool color not used");
                if (dialogs!=3) throw new Exception($"Expected 3 property dialogs, got {dialogs}");
                Console.WriteLine("Region context menu: close/reopen and apply properties 3 times passed");
            }
            catch(Exception ex) { failure=ex; }
            finally { closeDialog.Stop(); form.Close(); }
        };
        try { Application.Run(form); }
        catch(Exception ex) { failure=ex; }
        if (failure is not null) { Console.Error.WriteLine(failure); return 1; }
        return 0;
    }
}
