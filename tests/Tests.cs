// Offline tests. They never open a connection to a printer.
// Usage: Tests.exe <repository folder> [screenshots]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

static class Tests
{
    static int failures;

    static void Check(string name, bool ok)
    {
        if (!ok) failures++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    }

    static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static byte[] Part(byte[] a, int from, int count)
    {
        var r = new byte[count];
        Array.Copy(a, from, r, 0, count);
        return r;
    }

    static List<LabelOptions> Parse(string csv) { return CsvLabels.Parse(csv, new List<string>()); }

    static string Error(Action a)
    {
        try { a(); return ""; } catch (Exception e) { return e.Message; }
    }

    static T Find<T>(Control parent, Predicate<T> match) where T : Control
    {
        foreach (Control c in parent.Controls)
        {
            if (c is T && match((T)c)) return (T)c;
            var r = Find(c, match);
            if (r != null) return r;
        }
        return null;
    }

    // The most important tests: what we send must equal what the phone app was recorded sending.
    static void PrintData(string root)
    {
        const int before = 25, after = 12;      // commands around the image
        foreach (string file in Directory.GetFiles(Path.Combine(root, "tests", "recordings"), "*.bin"))
        {
            byte[] recorded = File.ReadAllBytes(file);
            byte[] image = Part(recorded, before, recorded.Length - before - after);
            Check("print data equals " + Path.GetFileName(file), Same(Printer.BuildJob(image), recorded));
        }

        var hello = new List<byte>();
        foreach (byte[] c in Printer.Hello(new DateTime(2026, 12, 23, 9, 18, 25))) hello.AddRange(c);
        Check("connection commands equal the recording", BitConverter.ToString(hello.ToArray()) ==
            "1F-11-38-1F-11-07-1F-11-09-1F-11-08-1F-11-0E-1F-11-63-1F-11-5E-1F-11-56-" +
            "1F-11-51-1B-4E-1C-02-1A-0C-17-09-12-19-1F-11-12-1F-11-11");

        byte[] job = Printer.BuildJob(new byte[8 * 300]);
        Check("row count over 255", job[23] == 300 % 256 && job[24] == 300 / 256);
        Check("refuses an empty job", Error(() => Printer.BuildJob(new byte[0])) != "");
        Check("refuses a job that is too short", Error(() => Printer.CheckJob(Part(job, 0, job.Length - 8))) != "");
        foreach (int i in new[] { 12, 21, 23, job.Length - 1 })     // tape type, width, row count, feed
        {
            var bad = (byte[])job.Clone();
            bad[i]++;
            Check("refuses a job with byte " + i + " changed", Error(() => Printer.CheckJob(bad)) != "");
        }
    }

    static void Rendering()
    {
        var one = new LabelOptions { Text = "Ab1\nsecond" };
        var two = new LabelOptions { Text = "x", Bold = false, SizePercent = 60 };
        var labels = new List<Bitmap> { LabelRenderer.Render(one), LabelRenderer.Render(two) };
        int gap = LabelRenderer.Dots(10), width = labels[0].Width;
        byte[] strip = Strip.Build(labels, 10, false);

        bool blank = true;
        for (int i = width * 8; i < (width + gap) * 8; i++) if (strip[i] != 0) blank = false;
        Check("blank tape between labels", blank);

        int wrong = 0;
        using (var turned = (Bitmap)labels[0].Clone())
        {
            turned.RotateFlip(RotateFlipType.Rotate90FlipNone);
            for (int y = 0; y < turned.Height; y++)
                for (int x = 0; x < 64; x++)
                    if ((turned.GetPixel(x, y).R < 128) != ((strip[y * 8 + x / 8] >> (7 - x % 8) & 1) == 1)) wrong++;
        }
        Check("image is turned the right way", wrong == 0);
        Check("cutting line in the middle of the gap", Strip.Build(labels, 10, true)[(width + gap - gap / 2) * 8] == 0xF0);
        Check("fixed length", LabelRenderer.Render(new LabelOptions { Text = "A", LengthMm = 50 }).Width == LabelRenderer.Dots(50));
        Check("refuses more than 7.9 m", Error(() => Strip.Build(new List<Bitmap> { new Bitmap(Strip.MaxRows, 64) }, 0, false)) != "");
    }

    static void Csv(string root)
    {
        var l = Parse("line1;line2;line3;size;bold\r\n0,1 ohm;0603;R1;80%;no\r\n\r\n;;;;\r\n10k;;x\r\n");
        Check("semicolons, blank rows and defaults", l.Count == 2 && l[0].Text == "0,1 ohm\n0603\nR1" && l[0].SizePercent == 80 && !l[0].Bold
            && l[1].Text == "10k\n\nx" && l[1].Bold && l[1].SizePercent == 100);
        l = Parse("a,\"b, \"\"q\"\"\",c\na2");
        Check("no heading row, quotes", l.Count == 2 && l[0].Text == "a\nb, \"q\"\nc" && l[1].Text == "a2");
        l = Parse("Bold\tLine 2\tLine 1\nfalse\tB\tA");
        Check("tabs, columns in another order", l.Count == 1 && l[0].Text == "A\nB" && !l[0].Bold);
        var ignored = new List<string>();
        CsvLabels.Parse("line1,supplier\nA,X", ignored);
        Check("reports unknown columns", ignored.Count == 1 && ignored[0] == "supplier");
        Check("names the line with a bad size", Error(() => Parse("line1,size\nA,big")).StartsWith("CSV line 2: size"));
        Check("unknown font", Error(() => Parse("line1,font\nA,No Such Font")).Contains("not installed"));
        Check("too many columns", Error(() => Parse("line1,line2\nA,4,7k")).Contains("too many"));
        Check("unclosed quote", Error(() => Parse("line1\n\"abc")).Contains("never closed"));
        Check("bad yes/no", Error(() => Parse("line1,bold\nA,maybe")).Contains("yes or no"));

        l = CsvLabels.Load(Path.Combine(root, "examples", "components.csv"), new List<string>());
        Check("example file", l.Count == 24 && l[13].Lines()[0] == "10\u00B5F");
        var again = Parse(CsvLabels.Write(l));
        bool same = again.Count == l.Count;
        for (int i = 0; same && i < l.Count; i++) same = again[i].Key() == l[i].Key();
        Check("save and load again", same);
    }

    static void Printers()
    {
        var p = new PrinterId { Name = "P3100D", Address = 0x0123456789ABUL };
        Check("printer name shows the end of the address", p.ToString() == "P3100D (89:AB)");
        PrinterId q = PrinterId.Load(p.Save());
        Check("printer is saved and loaded", q != null && q.Name == p.Name && q.Address == p.Address);
        Check("damaged settings are ignored", PrinterId.Load("") == null && PrinterId.Load("zz") == null && PrinterId.Load("0123456789AB Headphones") == null);
        Check("other devices are not offered", !PrinterId.Supported("Keyboard K380") && !PrinterId.Supported("P12") && !PrinterId.Supported(null));

        int cm20 = LabelRenderer.Dots(200), cm26 = LabelRenderer.Dots(260);
        Check("no question for a short strip", MainForm.PrintQuestion(5, cm20, p) == null);
        Check("asks before a long strip", MainForm.PrintQuestion(20, cm26, p).Contains("about 31 cm"));
        Check("asks before using an untested model", MainForm.PrintQuestion(1, 100, new PrinterId { Name = "P3100", Address = 1 }).Contains("only been tested"));
    }

    static void Window(string root, bool screenshots)
    {
        var demo = new PrinterId { Name = "P3100D", Address = 0x12345678UL };
        using (var f = new MainForm())
        {
            f.Show();
            var grid = Find<DataGridView>(f, x => true);
            f.ImportFile(Path.Combine(root, "examples", "components.csv"));
            Application.DoEvents();
            Check("import fills the list", grid.Rows.Count == 25);
            Check("Print button is on", Find<Button>(f, x => x.Text == "Print").Enabled);
            Check("shows the label count", Find<Label>(f, x => x.Text.Contains("24 labels, ")) != null);
            Check("starts without a printer", !Find<Button>(f, x => x.Text == "Connect").Enabled);
            f.StartPrint();
            Check("does not print without a printer", f.LastResult.StartsWith("Click Scan"));
            f.ShowPrinters(new List<PrinterId> { demo, new PrinterId { Name = "P3100D", Address = 2 } });
            Check("two printers: you have to pick", Find<ComboBox>(f, x => true).SelectedItem == null && !Find<Button>(f, x => x.Text == "Connect").Enabled);
            f.ShowPrinters(new List<PrinterId> { demo });
            Check("one printer is picked", Find<ComboBox>(f, x => true).SelectedItem == demo && Find<Button>(f, x => x.Text == "Connect").Enabled);
            string asked = null;
            f.Confirm = delegate(string q) { asked = q; return false; };
            f.StartPrint();
            Check("a long strip is not printed after No", asked != null && f.LastResult == "Not printed");
        }
        using (var f = new MainForm())
        {
            Check("remembers the printer", Find<ComboBox>(f, x => true).SelectedItem.ToString() == demo.ToString());
            if (!screenshots) return;
            AppInfo.Version = "1.0.0";
            f.Text = AppInfo.Name + " " + AppInfo.Version;
            f.Show();
            var grid = Find<DataGridView>(f, x => true);
            f.ImportFile(Path.Combine(root, "examples", "components.csv"));

            Find<NumericUpDown>(f, x => true).Value = 2;
            Find<CheckBox>(f, x => true).Checked = true;
            f.Height = 680;
            Save(f, Path.Combine(root, "docs", "screenshot-components.png"));
            grid.Rows.Clear();
            Find<NumericUpDown>(f, x => true).Value = 5;
            Find<CheckBox>(f, x => true).Checked = false;
            f.ImportFile(Path.Combine(root, "examples", "styles.csv"));
            f.Height = 560;
            Save(f, Path.Combine(root, "docs", "screenshot-styles.png"));
        }
    }

    static void Save(Form f, string path)
    {
        Application.DoEvents();
        using (var b = new Bitmap(f.Width, f.Height))
        {
            f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height));
            b.Save(path);
        }
        Console.WriteLine("Saved " + path);
    }

    [STAThread]
    static int Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]);
        Application.EnableVisualStyles();
        Settings.Folder = Path.Combine(Path.GetTempPath(), "P3100DLabelMakerTests-" + Guid.NewGuid().ToString("N"));
        PrintData(root);
        Rendering();
        Csv(root);
        Printers();
        Window(root, args.Length > 1 && args[1] == "screenshots");
        if (Directory.Exists(Settings.Folder)) Directory.Delete(Settings.Folder, true);
        Console.WriteLine(failures == 0 ? "All tests passed" : failures + " tests FAILED");
        return failures == 0 ? 0 : 1;
    }
}
