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
        var catalog = Path.Combine(Path.GetFullPath(root),"artifacts","ui-thread-catalog.json");
        if (File.Exists(catalog)) File.Delete(catalog);
        using var form = (Form)Activator.CreateInstance(type,root,file,artwork,500,860,740,catalog)!;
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
                while ((bool)type.GetField("busy",flags)!.GetValue(form)!) await Task.Delay(25);
                await (Task)type.GetMethod("ShowRegionsPreview",flags)!.Invoke(form,[false])!;
                await Task.Delay(600);
                var grid = (DataGridView)type.GetField("trajectoryGrid",flags)!.GetValue(form)!;
                var row = grid.Rows.Cast<DataGridViewRow>().First(r => r.Tag is EmbroideryTrajectory p && !p.Fill && p.Points.Count > 2);
                var pathId = ((EmbroideryTrajectory)row.Tag!).Id;
                ((TabControl)type.GetField("parameterTabs",flags)!.GetValue(form)!).SelectedIndex = 3;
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
                if (!tabs.TabPages.Cast<TabPage>().Select(p => p.Text).SequenceEqual(new[] {"Рисунок","Заливка","Нити","Траектории"})) throw new Exception("Tab workflow order incorrect");
                if (Descendants(form).OfType<Label>().Any(l => l.Text == "Режим вышивки")) throw new Exception("Obsolete mode selector remains");
                tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().First(p => p.Text == "Траектории");
                using (var bitmap = new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height)); bitmap.Save(Path.Combine(root,"artifacts","trajectories-042.png")); }
                var setColor = type.GetMethod("SetThreadColor",flags)!;
                tabs.SelectedIndex = 2;
                Descendants(form).OfType<Button>().First(b => b.Text == "Добавить нить").PerformClick();
                await Task.Delay(700);
                var paletteArtwork = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                var newThread = paletteArtwork.Threads!.Last();
                if (newThread.Rgb != 0x808080) throw new Exception("New spool not added");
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
                closeDialog.Stop();
                // Exercise the canvas event path, not just the selection helper.
                tabs.SelectedIndex = 2;
                var canvasType = canvas.GetType();
                var regionArtwork = (VectorArtwork)canvasType.GetProperty("RegionArtwork")!.GetValue(canvas)!;
                var selectedRegion = regionArtwork.Regions!.First(r => r.Id == 2);
                var factory = new NetTopologySuite.Geometries.GeometryFactory();
                var polygon = factory.CreatePolygon(selectedRegion.Rings[0].Points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X,p.Y)).ToArray());
                var inside = polygon.InteriorPoint;
                var screen = (PointF)canvasType.GetMethod("ScreenPoint",flags)!.Invoke(canvas,[new PointMm(inside.X,inside.Y)])!;
                var click = new MouseEventArgs(MouseButtons.Left,1,(int)screen.X,(int)screen.Y,0);
                foreach (var name in new[] {"OnMouseDown","OnMouseUp","OnMouseClick"}) canvasType.GetMethod(name,flags)!.Invoke(canvas,[click]);
                if (tabs.SelectedIndex != 3 || grid.CurrentRow?.Tag is not EmbroideryTrajectory picked || picked.RegionId != 2)
                    throw new Exception("Canvas click did not select area in table");
                var fillPicker = (ComboBox)type.GetField("regionFillThread",flags)!.GetValue(form)!;
                fillPicker.SelectedItem = fillPicker.Items.Cast<EmbroideryThread>().Last();
                typeof(ComboBox).GetMethod("OnSelectionChangeCommitted",flags)!.Invoke(fillPicker,[EventArgs.Empty]);
                var inlineArtwork = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                if (inlineArtwork.Regions!.First(r => r.Id == 2).Style.FillThread != newThread.Number) throw new Exception("Inline thread assignment failed");
                await Task.Delay(800);
                using (var bitmap = new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height)); bitmap.Save(Path.Combine(root,"artifacts","trajectories-044.png")); }
                tabs.SelectedIndex = 1;
                if ((int)canvasType.GetProperty("SelectedRegion")!.GetValue(canvas)! != -1) throw new Exception("Selection highlight leaked outside Trajectories tab");
                using (var bitmap = new Bitmap(form.Width,form.Height)) { form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height)); bitmap.Save(Path.Combine(root,"artifacts","fill-044.png")); }
                tabs.SelectedIndex = 2;
                var threadsGrid = (DataGridView)type.GetField("threadGrid",flags)!.GetValue(form)!;
                var delete = Descendants(form).OfType<Button>().First(b => b.Text == "Удалить");
                while (threadsGrid.Rows.Count > 0) delete.PerformClick();
                await Task.Delay(800);
                var empty = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                if (empty.Threads!.Count != 0 || threadsGrid.Rows.Count != 0) throw new Exception("Deleted spools reappeared");
                Descendants(form).OfType<Button>().First(b => b.Text == "Добавить нить").PerformClick();
                await Task.Delay(800);
                var restored = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                if (restored.Threads!.Count != 1 || restored.Regions!.Any(r => r.Style.FillThread != 1 || r.Style.OutlineThread != 1)) throw new Exception("First spool after empty stock did not reassign paths");
                var units = (ComboBox)type.GetField("units",flags)!.GetValue(form)!;
                units.SelectedIndex = 1;
                while ((bool)type.GetField("busy",flags)!.GetValue(form)!) await Task.Delay(25);
                var afterUnits = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                if (afterUnits.Threads!.Count != 1) throw new Exception("Unit reload recreated source colors as spools");
                using var second = (Form)Activator.CreateInstance(type,root,file,artwork,500,860,740,catalog)!;
                await (Task)type.GetMethod("PrepareSelection",flags)!.Invoke(second,[])!;
                var reopened = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(second)!;
                if (reopened.Threads!.Count != 1 || reopened.Threads[0].Number != 1) throw new Exception("Stock not reused for next import");
                Console.WriteLine("Tab order, click selection, inline assignment, Add/Delete all, empty catalog and stock reuse passed");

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
