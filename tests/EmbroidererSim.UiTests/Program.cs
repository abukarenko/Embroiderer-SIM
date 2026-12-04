using System.Reflection;
using EmbroidererSim.Core;

internal static class Program
{
    private static void RunPerformanceChecks(string root)
    {
        var assembly = Assembly.Load("EmbroidererSim");
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var mainType = assembly.GetType("EmbroidererSim.MainForm",true)!;
        using var main = (Form)Activator.CreateInstance(mainType,root,Array.Empty<string>())!;
        var source = "G21G90\n"+string.Join("\n",Enumerable.Range(0,30000).Select(i => FormattableString.Invariant($"G1X{(i%200)*.4:0.0}Y{(i/200)*.4:0.0}")))+"\nM30";
        var parseWatch = System.Diagnostics.Stopwatch.StartNew();
        mainType.GetMethod("SetDocument",flags)!.Invoke(main,[source]); parseWatch.Stop();
        var editor = (RichTextBox)mainType.GetField("code",flags)!.GetValue(main)!;
        _ = editor.Handle;
        if (editor.Lines.Length != 500) throw new Exception("Large G-code display not bounded to 500 lines");
        mainType.GetMethod("ChangeCodePage",flags)!.Invoke(main,[500]);
        if ((int)editor.GetType().GetProperty("FirstLineNumber")!.GetValue(editor)! != 501) throw new Exception("Gutter numbering restarted on second page");
        var previewCanvas = mainType.GetField("canvas",flags)!.GetValue(main)!;
        var positionProperty = previewCanvas.GetType().GetProperty("Position")!;
        var positionBefore = positionProperty.GetValue(previewCanvas);
        editor.Select(editor.GetFirstCharIndexFromLine(3),0);
        typeof(Control).GetMethod("OnMouseUp",flags)!.Invoke(editor,[new MouseEventArgs(MouseButtons.Left,1,10,10,0)]);
        var inspected = (StitchSegment?)previewCanvas.GetType().GetProperty("InspectionSegment")!.GetValue(previewCanvas);
        if (inspected?.Line != 503 || !Equals(positionBefore,positionProperty.GetValue(previewCanvas))) throw new Exception("Page selection does not map to global movement or changes machine position");
        if ((bool)mainType.GetField("codeDirty",flags)!.GetValue(main)!) throw new Exception("Browsing marks source dirty");
        var full = (string)mainType.GetMethod("SourceFromEditor",flags)!.Invoke(main,[])!;
        if (full != source) throw new Exception("Paging truncated full program");
        var page = editor.Text.Replace("\r", "").Split('\n'); page[0] = "G1X7Y8"; editor.Text = string.Join("\n",page);
        var edited = (string)mainType.GetMethod("SourceFromEditor",flags)!.Invoke(main,[])!;
        var lines = edited.Replace("\r", "").Split('\n');
        if (lines.Length != 30002 || lines[500] != "G1X7Y8" || lines[^1] != "M30" || lines[1000] != source.Split('\n')[1000]) throw new Exception($"Editing a page lost surrounding G-code: lines={lines.Length} edited500={lines[500]} last={lines[^1]} start={mainType.GetField("codeWindowStart",flags)!.GetValue(main)} dirty={mainType.GetField("codeDirty",flags)!.GetValue(main)} pageLength={page.Length}");
        using var editorHost = new Form { Size = new Size(450,250), Opacity = 0, ShowInTaskbar = false };
        editor.Parent!.Controls.Remove(editor); editorHost.Controls.Add(editor); editorHost.Show();
        mainType.GetMethod("SetDocument",flags)!.Invoke(main,[source]);
        editor.Size = new Size(400,200);
        editor.Select(editor.GetFirstCharIndexFromLine(480),0);
        editor.GetType().GetMethod("SetScrollPosition")!.Invoke(editor,[new Point(0,460*(editor.GetPositionFromCharIndex(editor.GetFirstCharIndexFromLine(1)).Y-editor.GetPositionFromCharIndex(0).Y))]);
        int topBefore = editor.GetLineFromCharIndex(editor.GetCharIndexFromPosition(Point.Empty));
        int yBefore = editor.GetPositionFromCharIndex(editor.GetFirstCharIndexFromLine(topBefore)).Y;
        mainType.GetMethod("SlideCodeWindow",flags)!.Invoke(main,[]);
        int windowStart = (int)mainType.GetField("codeWindowStart",flags)!.GetValue(main)!;
        int topAfter = editor.GetLineFromCharIndex(editor.GetCharIndexFromPosition(Point.Empty));
        if (windowStart <= 0 || editor.Lines.Length!=500 || windowStart+topAfter!=topBefore || editor.GetPositionFromCharIndex(editor.GetFirstCharIndexFromLine(topAfter)).Y!=yBefore)
            throw new Exception($"Sliding window moved viewport: {topBefore} -> {windowStart}+{topAfter}, y {yBefore}");
        int editedGlobal = windowStart+10;
        editor.Select(editor.GetFirstCharIndexFromLine(10),0); editor.SelectedText = "(cached edit)\n";
        editor.GetType().GetMethod("SetScrollPosition")!.Invoke(editor,[Point.Empty]);
        mainType.GetMethod("SlideCodeWindow",flags)!.Invoke(main,[]);
        var cachedSource = (string)mainType.GetMethod("SourceFromEditor",flags)!.Invoke(main,[])!;
        var expectedLines = source.Split('\n').ToList(); expectedLines.Insert(editedGlobal,"(cached edit)");
        if (cachedSource != string.Join("\n",expectedLines)) throw new Exception($"Sliding lost edited rows outside current window: actual={cachedSource.Split('\n').Length}, expected={expectedLines.Count}, inserted={Array.FindIndex(cachedSource.Split('\n'),l=>l.Contains("cached edit"))}, desired={editedGlobal}, dirty={mainType.GetField("codeDirty",flags)!.GetValue(main)}");
        Console.WriteLine("Automatic 500-line sliding: viewport pixel position, reverse scroll, inserted line and full cached source passed");
        var log = mainType.GetMethod("Log",flags)!;
        for (int i=0;i<20000;i++) log.Invoke(main,[$"serial {i}"]);
        mainType.GetMethod("FlushJournal",flags)!.Invoke(main,[true]);
        var journal = (RichTextBox)mainType.GetField("journal",flags)!.GetValue(main)!;
        if (journal.Lines.Length > 1500 || !journal.Text.EndsWith("serial 19999")) throw new Exception("Native journal is not bounded");
        var canvasType = assembly.GetType("EmbroidererSim.StitchCanvas",true)!;
        using var canvas = (Control)Activator.CreateInstance(canvasType)!; canvas.Size = new(1000,700);
        var doc = DesignDocument.Parse(source);
        canvasType.GetMethod("SetDocument")!.Invoke(canvas,[doc,true]);
        var executed = (List<StitchSegment>)canvasType.GetProperty("Executed")!.GetValue(canvas)!; executed.AddRange(doc.Segments);
        using var bitmap = new Bitmap(canvas.Width,canvas.Height);
        var drawWatch = System.Diagnostics.Stopwatch.StartNew(); canvas.DrawToBitmap(bitmap,new Rectangle(Point.Empty,canvas.Size)); drawWatch.Stop();
        long cold = drawWatch.ElapsedMilliseconds; drawWatch.Restart();
        for (int i=0;i<10;i++)
        {
            canvasType.GetProperty("ActiveLine")!.SetValue(canvas,i+1);
            canvas.DrawToBitmap(bitmap,new Rectangle(Point.Empty,canvas.Size));
            if ((int)canvasType.GetProperty("RenderedPlanSegments",flags)!.GetValue(canvas)! != 0 || (int)canvasType.GetProperty("RenderedExecutionSegments",flags)!.GetValue(canvas)! != 0) throw new Exception("Cached frame redraws old stitches");
        }
        drawWatch.Stop(); long warm = drawWatch.ElapsedMilliseconds;
        executed.Add(new(new(10,10),new(11,11),false,0,0)); canvas.DrawToBitmap(bitmap,new Rectangle(Point.Empty,canvas.Size));
        if ((int)canvasType.GetProperty("RenderedExecutionSegments",flags)!.GetValue(canvas)! != 1) throw new Exception("Append did not draw only the new stitch");
        canvasType.GetMethod("ClearExecution")!.Invoke(canvas,[]); canvas.DrawToBitmap(bitmap,new Rectangle(Point.Empty,canvas.Size));
        if ((int)canvasType.GetProperty("RenderedExecutionSegments",flags)!.GetValue(canvas)! != 0) throw new Exception("Reset retained executed stitches");
        canvasType.GetProperty("ShowPlan")!.SetValue(canvas,false);
        canvasType.GetProperty("ShowPreview")!.SetValue(canvas,true);
        canvas.DrawToBitmap(bitmap,new Rectangle(Point.Empty,canvas.Size));
        if((int)canvasType.GetProperty("RenderedPlanSegments",flags)!.GetValue(canvas)! == 0) throw new Exception("Full-color preview not rendered with plan disabled");
        canvas.DrawToBitmap(bitmap,new Rectangle(Point.Empty,canvas.Size));
        if((int)canvasType.GetProperty("RenderedPlanSegments",flags)!.GetValue(canvas)! != 0) throw new Exception("Full-color preview bypasses cache");
        var result = $"30,000 G-code lines: parse/display {parseWatch.ElapsedMilliseconds} ms; cold raster {cold} ms; 10 cached frames {warm} ms; 0 old segments redrawn, 1 segment on append. Window editing and 1,500-line journal passed.";
        File.WriteAllText(Path.Combine(root,"artifacts","performance-046.txt"),result); Console.WriteLine(result);
    }

    private static async Task RunLiveChecks(string root, Form owner)
    {
        var qaRoot = Path.Combine(Path.GetFullPath(root),"artifacts","live-ui-root");
        foreach (var directory in new[] {"engine","engine/native","firmware/manual","examples"}) Directory.CreateDirectory(Path.Combine(qaRoot,directory));
        foreach (var file in Directory.GetFiles(Path.Combine(root,"engine"),"*.py")) File.Copy(file,Path.Combine(qaRoot,"engine",Path.GetFileName(file)),true);
        foreach (var file in Directory.GetFiles(Path.Combine(root,"engine","native"))) File.Copy(file,Path.Combine(qaRoot,"engine","native",Path.GetFileName(file)),true);
        File.Copy(Path.Combine(root,"firmware","manual","Embroiderer.elf"),Path.Combine(qaRoot,"firmware","manual","Embroiderer.elf"),true);
        File.Copy(Path.Combine(root,"examples","flower.ngc"),Path.Combine(qaRoot,"examples","flower.ngc"),true);
        File.WriteAllText(Path.Combine(qaRoot,"runtime.json"),System.Text.Json.JsonSerializer.Serialize(new {python=Path.GetFullPath(Path.Combine(root,".venv","Scripts","python.exe"))}));
        var type = Assembly.Load("EmbroidererSim").GetType("EmbroidererSim.MainForm",true)!;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        using var main = (Form)Activator.CreateInstance(type,qaRoot,Array.Empty<string>())!;
        main.Opacity = 0; main.ShowInTaskbar = false; main.Show(owner);
        async Task Until(Func<bool> predicate)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!predicate()) { if (watch.ElapsedMilliseconds > 30000) throw new Exception("Live desktop firmware timeout"); await Task.Delay(25); }
        }
        await Until(() => (bool)type.GetField("ready",flags)!.GetValue(main)!); await Task.Delay(300);
        type.GetMethod("SetDocument",flags)!.Invoke(main,["G21G90\nM100\n(NEEDLE 1)\n(THREAD #FF0000)\nG1X1F1000\nM6\n(NEEDLE 2)\n(THREAD #00BB00)\nG1X2\nM30"]);
        await (Task)type.GetMethod("Reset",flags)!.Invoke(main,[])!;
        await (Task)type.GetMethod("Run",flags)!.Invoke(main,[])!;
        System.Text.Json.JsonElement? State() => (System.Text.Json.JsonElement?)type.GetField("latest",flags)!.GetValue(main);
        await Until(() => State() is { } s && s.GetProperty("state").GetInt32() == 16);
        var run = (ToolStripButton)type.GetField("run",flags)!.GetValue(main)!;
        if (!run.Enabled || run.Text?.Contains("Продолжить") != true) throw new Exception("M6 hold not delivered to desktop controls");
        using (var image = new Bitmap(main.Width,main.Height)) { main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size)); image.Save(Path.Combine(root,"artifacts","live-ui-046.png")); }
        var liveEditor = (RichTextBox)type.GetField("code",flags)!.GetValue(main)!;
        var liveCanvas = type.GetField("canvas",flags)!.GetValue(main)!;
        var follow = (CheckBox)type.GetField("followCode",flags)!.GetValue(main)!;
        liveEditor.Select(liveEditor.GetFirstCharIndexFromLine(8),0);
        typeof(Control).GetMethod("OnMouseUp",flags)!.Invoke(liveEditor,[new MouseEventArgs(MouseButtons.Left,1,10,10,0)]);
        await Task.Delay(250);
        var chosen = (StitchSegment?)liveCanvas.GetType().GetProperty("InspectionSegment")!.GetValue(liveCanvas);
        if (chosen?.From != new PointMm(1,0) || chosen.Line != 8 || follow.Checked || State()!.Value.GetProperty("state").GetInt32()!=16) throw new Exception("Browse at M6 changed execution or lost selection");
        using (var image = new Bitmap(main.Width,main.Height)) { main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size)); image.Save(Path.Combine(root,"artifacts","code-browse-049.png")); }
        follow.Checked = true;
        if (liveCanvas.GetType().GetProperty("InspectionSegment")!.GetValue(liveCanvas) is not null || liveEditor.GetLineFromCharIndex(liveEditor.SelectionStart)!=5) throw new Exception("Follow execution did not restore current line");
        await (Task)type.GetMethod("Run",flags)!.Invoke(main,[])!;
        await Until(() => State() is { } s && s.GetProperty("finished").GetBoolean());
        var canvas = type.GetField("canvas",flags)!.GetValue(main)!;
        var executed = (List<StitchSegment>)canvas.GetType().GetProperty("Executed")!.GetValue(canvas)!;
        if (executed.Count != 2 || Math.Abs(State()!.Value.GetProperty("x").GetDouble()-2) > .01) throw new Exception("Desktop lost stitch events or final position");
        var autoOperator = (CheckBox)type.GetField("autoOperator",flags)!.GetValue(main)!;
        if (autoOperator.Checked) throw new Exception("Auto operator must default off");
        type.GetMethod("SetDocument",flags)!.Invoke(main,["G21G90\nM100\nM3S740\nG1X1F2000\nG1X2\nG1X3\nG1X4\nG1X5\nG1X6\nM6\nM3S740\nG1X7\nG1X8\nG1X9\nG1X10\nG1X11\nG1X12\nM30"]);
        await (Task)type.GetMethod("Reset",flags)!.Invoke(main,[])!;
        autoOperator.Checked=true;
        await (Task)type.GetMethod("Run",flags)!.Invoke(main,[])!;
        await Until(() => State() is { } s && s.GetProperty("stitches").GetInt32() >= 1);
        await (Task)type.GetMethod("Send",flags)!.Invoke(main,[new { op="pause" }])!;
        await Until(() => State() is { } s && s.GetProperty("state").GetInt32()==16);
        await Task.Delay(500);
        if (State()!.Value.GetProperty("state").GetInt32()!=16) throw new Exception("Auto operator released manual pause");
        await (Task)type.GetMethod("Run",flags)!.Invoke(main,[])!;
        await Until(() => State() is { } s && s.GetProperty("finished").GetBoolean());
        if (State()!.Value.GetProperty("stitches").GetInt32()!=12) throw new Exception("Auto operator lost stitches");
        using (var image = new Bitmap(main.Width,main.Height)) { main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size)); image.Save(Path.Combine(root,"artifacts","auto-operator-0414.png")); }
        var operatorLog = ((BoundedJournal)type.GetField("logBuffer",flags)!.GetValue(main)!).Text;
        if (!operatorLog.Contains("хвостик обрезан") || !operatorLog.Contains("нить заменена")) throw new Exception("Missing automatic tail or thread confirmation");
        var savedProject=EmbroideryProject.Load(Path.Combine(root,"artifacts","ui-roundtrip.embsim"));
        var mainProjectPath=Path.Combine(root,"artifacts","main-project.embsim");
        var preservedCode=EmbroideryGenerator.Generate(savedProject.Artwork,savedProject.Options).Gcode+"\n(saved manual edit)";
        (savedProject with { Gcode=preservedCode }).Save(mainProjectPath);
        bool openedInEditor=false;
        using(var closeEditor=new System.Windows.Forms.Timer { Interval=100 })
        {
            closeEditor.Tick+=(_,_) => {
                var edit=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f!=owner && f.GetType().Name=="DxfImportDialog");
                if(edit is null || (bool)edit.GetType().GetField("busy",flags)!.GetValue(edit)!) return;
                openedInEditor=true; closeEditor.Stop(); edit.Close();
            };
            closeEditor.Start();
            await (Task)type.GetMethod("OpenProject",flags)!.Invoke(main,[mainProjectPath])!;
        }
        if(!openedInEditor) throw new Exception("Project did not open directly in editor");
        if((string)type.GetMethod("SourceFromEditor",flags)!.Invoke(main,[])! != preservedCode) throw new Exception("Main project open discarded edited G-code");
        var workingDirectory=(string)type.GetProperty("WorkingDirectory",flags)!.GetValue(main)!;
        if(workingDirectory!=Path.GetDirectoryName(mainProjectPath)) throw new Exception("Save directory does not follow opened file");
        IEnumerable<Control> Children(Control c) => c.Controls.Cast<Control>().SelectMany(x=>Children(x).Prepend(x));
        var previewToggle=Children(main).OfType<CheckBox>().Single(c=>c.Text=="Превью");
        previewToggle.Checked=true;
        if(main.MainMenuStrip?.Items[0].Text!="Файл" || !Children(main).OfType<Button>().Any(b=>b.Text=="Сохранить G-code…")) throw new Exception("Missing File menu or G-code Save button");
        var saveCodeButton=Children(main).OfType<Button>().Single(b=>b.Text=="Сохранить G-code…");
        var applyCodeButton=Children(main).OfType<Button>().Single(b=>b.Text=="Применить текст и обновить план");
        if(!saveCodeButton.Visible || saveCodeButton.Bounds.IntersectsWith(applyCodeButton.Bounds)) throw new Exception("G-code Save button is obscured");
        using(var image=new Bitmap(main.Width,main.Height)) { main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size)); image.Save(Path.Combine(root,"artifacts","project-preview-0415.png")); }
        Console.WriteLine("Main project: saved edited code, default directory, File menu, Save button and preview passed");
        main.Close(); Console.WriteLine("Live desktop: manual M6, auto tail/thread changes, manual pause preserved, 12 stitches completed (isolated EEPROM)");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Exception? failure = null;
        var type = Assembly.Load("EmbroidererSim").GetType("EmbroidererSim.DxfImportDialog", true)!;
        var root = args[0];
        if (args.Contains("--performance-only")) { RunPerformanceChecks(root); return 0; }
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
                if (All(modal).OfType<ComboBox>().Any(b => b.Items.Count > 0 && b.Items[0] is EmbroideryThread) || All(modal).OfType<CheckBox>().Any())
                    throw new Exception("Fill parameters duplicate thread or enable controls");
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
                ((TabControl)type.GetField("parameterTabs",flags)!.GetValue(form)!).SelectedIndex = 3;
                await Task.Delay(50);
                var grid = (DataGridView)type.GetField("trajectoryGrid",flags)!.GetValue(form)!;
                var row = grid.Rows.Cast<DataGridViewRow>().First(r => r.Tag is EmbroideryTrajectory p && !p.Fill && p.Points.Count > 2);
                var pathId = ((EmbroideryTrajectory)row.Tag!).Id;
                ((TabControl)type.GetField("parameterTabs",flags)!.GetValue(form)!).SelectedIndex = 3;
                grid.CurrentCell = row.Cells[2];
                row.Cells[0].Value = false;
                await Task.Delay(1200);
                var edited = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
                if (edited.TrajectoryEnabled?[pathId] != false) throw new Exception("Checkbox did not exclude path");
                var disabledRow = grid.Rows.Cast<DataGridViewRow>().Single(r => ((EmbroideryTrajectory)r.Tag!).Id == pathId);
                if (!string.IsNullOrEmpty(Convert.ToString(disabledRow.Cells[3].Value)) || disabledRow.Cells[3].Style.BackColor != Color.White)
                    throw new Exception("Disabled operation still displays thread color");
                var singlePicker = (ComboBox)type.GetField("trajectoryThread",flags)!.GetValue(form)!;
                if (singlePicker.Enabled || singlePicker.SelectedItem is not null) throw new Exception("Disabled operation exposes active thread assignment");
                var canvas = type.GetField("preview",flags)!.GetValue(form)!;
                if (canvas.GetType().GetProperty("SelectedPathId")!.GetValue(canvas) as string != pathId)
                    throw new Exception($"Path selection lost during preview refresh: expected={pathId} actual={canvas.GetType().GetProperty("SelectedPathId")!.GetValue(canvas)} current={(grid.CurrentRow?.Tag as EmbroideryTrajectory)?.Id} tab={((TabControl)type.GetField("parameterTabs",flags)!.GetValue(form)!).SelectedIndex}");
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
                var beforeParameters = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(form)!;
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
                if (afterStyle.Regions!.First(r=>r.Id==1).Style != beforeParameters.Regions!.First(r=>r.Id==1).Style)
                    throw new Exception("Unchanged fill parameters changed threads or flags");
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
                var fillPicker = (ComboBox)type.GetField("trajectoryThread",flags)!.GetValue(form)!;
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
                var starFile = Path.Combine(root,"examples","dxf-star.dxf");
                var starSource = await DxfReader.Read(root,starFile);
                var starCatalog = Path.Combine(Path.GetFullPath(root),"artifacts","ui-star-threads.json");
                File.WriteAllText(starCatalog,"[{\"Number\":1,\"Rgb\":16763904},{\"Number\":2,\"Rgb\":7352480},{\"Number\":3,\"Rgb\":1214856}]");
                using var starForm = (Form)Activator.CreateInstance(type,root,starFile,starSource,500,860,740,starCatalog)!;
                starForm.Opacity = 0; starForm.ShowInTaskbar = false; starForm.Show(form);
                while ((bool)type.GetField("busy",flags)!.GetValue(starForm)!) await Task.Delay(25);
                await Task.Delay(600);
                var starCanvas = type.GetField("preview",flags)!.GetValue(starForm)!;
                var starWorld = (VectorArtwork)canvasType.GetProperty("RegionArtwork")!.GetValue(starCanvas)!;
                var disk = starWorld.Regions!.First(r => r.IsHole);
                var diskPoint = factory.CreatePolygon(disk.Rings[0].Points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.X,p.Y)).ToArray()).InteriorPoint;
                var diskScreen = (PointF)canvasType.GetMethod("ScreenPoint",flags)!.Invoke(starCanvas,[new PointMm(diskPoint.X,diskPoint.Y)])!;
                var diskClick = new MouseEventArgs(MouseButtons.Left,1,(int)diskScreen.X,(int)diskScreen.Y,0);
                foreach (var name in new[] {"OnMouseDown","OnMouseUp","OnMouseClick"}) canvasType.GetMethod(name,flags)!.Invoke(starCanvas,[diskClick]);
                var starGrid = (DataGridView)type.GetField("trajectoryGrid",flags)!.GetValue(starForm)!;
                if (starGrid.CurrentRow?.Tag is not EmbroideryTrajectory hit || hit.RegionId != disk.Id) throw new Exception("Nested circle not selectable by click");
                starGrid.CurrentRow.Cells[0].Value = true;
                void Choose(Form target,string field,int number)
                {
                    var targetGrid = (DataGridView)type.GetField("trajectoryGrid",flags)!.GetValue(target)!;
                    var original = (EmbroideryTrajectory)targetGrid.CurrentRow!.Tag!;
                    if (field == "regionOutlineThread" && original.Fill)
                        targetGrid.CurrentCell = targetGrid.Rows.Cast<DataGridViewRow>().First(r => r.Tag is EmbroideryTrajectory p && p.RegionId==original.RegionId && !p.Fill).Cells[2];
                    var picker = (ComboBox)type.GetField("trajectoryThread",flags)!.GetValue(target)!;
                    picker.SelectedItem = picker.Items.Cast<EmbroideryThread>().First(t => t.Number == number);
                    typeof(ComboBox).GetMethod("OnSelectionChangeCommitted",flags)!.Invoke(picker,[EventArgs.Empty]);
                    if (original.Fill) type.GetMethod("SelectRegion",flags)!.Invoke(target,[original.RegionId]);
                }
                Choose(starForm,"trajectoryThread",1); Choose(starForm,"regionOutlineThread",2);
                var starCurrent = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(starForm)!;
                var body = starCurrent.Regions!.First(r => !r.IsHole);
                type.GetMethod("SelectRegion",flags)!.Invoke(starForm,[body.Id]);
                Choose(starForm,"trajectoryThread",3); Choose(starForm,"regionOutlineThread",1);
                var external = starGrid.Rows.Cast<DataGridViewRow>().First(r => r.Tag is EmbroideryTrajectory p && p.RegionId == body.Id && !p.Fill && p.Enabled);
                starGrid.CurrentCell = external.Cells[2];
                var externalId = ((EmbroideryTrajectory)external.Tag!).Id;
                Choose(starForm,"regionOutlineThread",2);
                starCurrent = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(starForm)!;
                if (starCurrent.TrajectoryThreads?[externalId] != 2 || starCurrent.Regions!.First(r => r.Id == body.Id).Style.FillThread != 3) throw new Exception("Individual outline assignment changed area fill");
                Choose(starForm,"regionOutlineThread",1);
                await Task.Delay(900);
                starCurrent = (VectorArtwork)type.GetField("artwork",flags)!.GetValue(starForm)!;
                var starOptions = (ImportOptions)type.GetMethod("Options",flags)!.Invoke(starForm,[])!;
                var passes = TrajectoryPlanner.Build(starCurrent,starOptions).Where(p => p.Enabled).ToArray();
                if (passes.Length != 4 || passes.Single(p => p.RegionId == disk.Id && p.Fill).ThreadNumber != 1 || passes.Single(p => p.RegionId == disk.Id && !p.Fill).ThreadNumber != 2 || passes.Single(p => p.RegionId == body.Id && p.Fill).ThreadNumber != 3 || passes.Single(p => p.RegionId == body.Id && !p.Fill).ThreadNumber != 1)
                    throw new Exception("Requested circle 1/2, star 3/1 scheme not preserved: "+string.Join(",",passes.Select(p=>$"{p.Id}={p.ThreadNumber}")));
                // Every item must show its own spool color, even when another item is selected.
                foreach (var field in new[] { "trajectoryThread" })
                {
                    var picker = (ComboBox)type.GetField(field,flags)!.GetValue(starForm)!;
                    using var colors = new Bitmap(140, picker.Items.Count * 24);
                    using var graphics = Graphics.FromImage(colors);
                    for (int i = 0; i < picker.Items.Count; i++)
                    {
                        var draw = new DrawItemEventArgs(graphics,picker.Font,new Rectangle(0,i*24,140,24),i,DrawItemState.None,Color.Black,Color.White);
                        typeof(ComboBox).GetMethod("OnDrawItem",flags)!.Invoke(picker,[draw]);
                        if ((colors.GetPixel(10,i*24+10).ToArgb() & 0xffffff) != ((EmbroideryThread)picker.Items[i]!).Rgb)
                            throw new Exception("Thread list reuses selected color instead of item color");
                    }
                    colors.Save(Path.Combine(root,"artifacts",field+"-colors.png"));
                }
                Console.WriteLine("Fill/outline list items each display their own spool color");
                var generatedStar = EmbroideryGenerator.Generate(starCurrent,starOptions);
                File.WriteAllText(Path.Combine(root,"artifacts","star-three-threads-ui.ngc"),generatedStar.Gcode);
                type.GetMethod("SelectRegion",flags)!.Invoke(starForm,[disk.Id]);
                using (var bitmap = new Bitmap(starForm.Width,starForm.Height)) { starForm.DrawToBitmap(bitmap,new Rectangle(0,0,starForm.Width,starForm.Height)); bitmap.Save(Path.Combine(root,"artifacts","star-circle-045.png")); }
                starGrid.CurrentCell = starGrid.Rows.Cast<DataGridViewRow>().First(r=>r.Tag is EmbroideryTrajectory p && p.RegionId==disk.Id && !p.Fill).Cells[2];
                var outlineWidth = (NumericUpDown)type.GetField("lineWidth",flags)!.GetValue(starForm)!;
                if (!outlineWidth.Visible || !outlineWidth.Enabled) throw new Exception("Outline has no width control");
                string outlineId=((EmbroideryTrajectory)starGrid.CurrentRow!.Tag!).Id;
                outlineWidth.Value=2; await Task.Delay(700);
                var thickModel=(VectorArtwork)type.GetField("artwork",flags)!.GetValue(starForm)!;
                if (thickModel.TrajectoryWidths?[outlineId]!=2 || TrajectoryPlanner.Build(thickModel,starOptions).Any(p=>p.Id!=outlineId && p.LineWidth!=0)) throw new Exception("Outline width leaked into another operation");
                File.WriteAllText(Path.Combine(root,"artifacts","outline-width-2mm.ngc"),EmbroideryGenerator.Generate(thickModel,starOptions).Gcode);
                using (var bitmap=new Bitmap(starForm.Width,starForm.Height)) { starForm.DrawToBitmap(bitmap,new Rectangle(Point.Empty,starForm.Size)); bitmap.Save(Path.Combine(root,"artifacts","outline-width-0413.png")); }
                var densityControl=(NumericUpDown)type.GetField("zigzagDensity",flags)!.GetValue(starForm)!;
                if(!densityControl.Visible || !densityControl.Enabled) throw new Exception("Outline density unavailable");
                int sparseCount=EmbroideryGenerator.Generate(thickModel,starOptions).StitchCount;
                densityControl.Value=3; await Task.Delay(700);
                thickModel=(VectorArtwork)type.GetField("artwork",flags)!.GetValue(starForm)!;
                if(thickModel.TrajectoryDensities?[outlineId]!=3 || EmbroideryGenerator.Generate(thickModel,starOptions).StitchCount<=sparseCount) throw new Exception("Outline density does not increase stitches");
                using(var densityImage=new Bitmap(starForm.Width,starForm.Height)) { starForm.DrawToBitmap(densityImage,new Rectangle(Point.Empty,starForm.Size)); densityImage.Save(Path.Combine(root,"artifacts","zigzag-density-0416.png")); }
                var snapshot=(EmbroideryProject)type.GetProperty("Project")!.GetValue(starForm)!;
                var snapshotPath=Path.Combine(root,"artifacts","ui-roundtrip.embsim"); snapshot.Save(snapshotPath);
                var saved=EmbroideryProject.Load(snapshotPath) with { SourcePath=Path.Combine(root,"missing-original.dxf") };
                using(var reopenedDesign=(Form)Activator.CreateInstance(type,root,saved.SourcePath,saved.Artwork,0,1000,740,starCatalog)!)
                {
                    type.GetMethod("RestoreProject")!.Invoke(reopenedDesign,[saved]);
                    reopenedDesign.Opacity=0; reopenedDesign.ShowInTaskbar=false; reopenedDesign.Show(form);
                    while((bool)type.GetField("busy",flags)!.GetValue(reopenedDesign)!) await Task.Delay(25);
                    var restoredDesign=(EmbroideryProject)type.GetProperty("Project")!.GetValue(reopenedDesign)!;
                    if(EmbroideryGenerator.Generate(restoredDesign.Artwork,restoredDesign.Options).Gcode != EmbroideryGenerator.Generate(snapshot.Artwork,snapshot.Options).Gcode) throw new Exception("Project editor lost settings on reopen");
                    reopenedDesign.Close();
                }
                Console.WriteLine("Project UI: complete design reopened without original DXF and identical G-code passed");
                outlineWidth.Value=0;
                thickModel=(VectorArtwork)type.GetField("artwork",flags)!.GetValue(starForm)!;
                if (EmbroideryGenerator.Generate(thickModel,starOptions).Gcode!=generatedStar.Gcode) throw new Exception("Zero outline width did not restore original program");
                Console.WriteLine("Outline width UI: individual width and zero restores original G-code passed");
                var batch = (ContextMenuStrip)type.GetField("listActions",flags)!.GetValue(starForm)!;
                batch.Items[1].PerformClick();
                if (starGrid.Rows.Cast<DataGridViewRow>().Any(r => ((EmbroideryTrajectory)r.Tag!).Enabled || !string.IsNullOrEmpty(Convert.ToString(r.Cells[3].Value)))) throw new Exception("Disable all left enabled operations/colors");
                batch.Items[0].PerformClick();
                if (starGrid.Rows.Cast<DataGridViewRow>().Any(r => !((EmbroideryTrajectory)r.Tag!).Enabled)) throw new Exception("Enable all did not restore operations");
                batch.Items[3].PerformClick();
                if (starGrid.Rows.Cast<DataGridViewRow>().Any(r => ((EmbroideryTrajectory)r.Tag!).Enabled != ((EmbroideryTrajectory)r.Tag!).Fill)) throw new Exception("Disable outlines affected fills");
                Console.WriteLine("Single operation thread, disabled colors, fill-only parameters and explicit bulk actions passed");
                starForm.Close();
                var lineSource = new VectorArtwork([new VectorContour([new(0,0),new(20,0)],"line",false)],[],"mm",Regions:[]);
                using var lineForm = (Form)Activator.CreateInstance(type,root,starFile,lineSource,500,860,740,starCatalog)!;
                lineForm.Opacity=0; lineForm.ShowInTaskbar=false; lineForm.Show(form);
                while ((bool)type.GetField("busy",flags)!.GetValue(lineForm)!) await Task.Delay(25);
                ((TabControl)type.GetField("parameterTabs",flags)!.GetValue(lineForm)!).SelectedIndex=3;
                await Task.Delay(400);
                var widthControl=(NumericUpDown)type.GetField("lineWidth",flags)!.GetValue(lineForm)!;
                if (!widthControl.Visible || !widthControl.Enabled) throw new Exception("Line width control not available for open line");
                var lineDensity=(NumericUpDown)type.GetField("zigzagDensity",flags)!.GetValue(lineForm)!;
                if(lineDensity.Enabled) throw new Exception("Density enabled at zero width");
                widthControl.Value=2; await Task.Delay(600);
                if(!lineDensity.Enabled) throw new Exception("Density disabled on wide line");
                lineDensity.Value=2.5m; await Task.Delay(600);
                var lineModel=(VectorArtwork)type.GetField("artwork",flags)!.GetValue(lineForm)!;
                var lineOptions=(ImportOptions)type.GetMethod("Options",flags)!.Invoke(lineForm,[])!;
                if(lineModel.Contours[0].ZigzagDensity!=2.5) throw new Exception("Open line density did not persist");
                var wideCode=EmbroideryGenerator.Generate(lineModel,lineOptions).Gcode;
                if (Math.Abs(DesignDocument.Parse(wideCode).Height-2)>.002) throw new Exception($"Line width UI does not reach generated G-code: height={DesignDocument.Parse(wideCode).Height}, width={lineModel.Contours[0].LineWidth}, value={widthControl.Value}");
                File.WriteAllText(Path.Combine(root,"artifacts","zigzag-line-2mm.ngc"),wideCode);
                using (var bitmap=new Bitmap(lineForm.Width,lineForm.Height)) { lineForm.DrawToBitmap(bitmap,new Rectangle(Point.Empty,lineForm.Size)); bitmap.Save(Path.Combine(root,"artifacts","line-width-0412.png")); }
                widthControl.Value=0;
                lineModel=(VectorArtwork)type.GetField("artwork",flags)!.GetValue(lineForm)!;
                if (DesignDocument.Parse(EmbroideryGenerator.Generate(lineModel,lineOptions).Gcode).Height!=0) throw new Exception("Zero width failed to restore running stitch");
                lineForm.Close(); Console.WriteLine("Line width UI: 2 mm zigzag and return to 0 mm running stitch passed");
                RunPerformanceChecks(root);
                await RunLiveChecks(root,form);
                Console.WriteLine("Nested circle click, independent circle 1/2 and star 3/1 assignment, per-outline override and no duplicate circle passed");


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
