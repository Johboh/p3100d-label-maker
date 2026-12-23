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
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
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
        try
        {
            a();
            return "";
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }

    static T Find<T>(Control parent, Predicate<T> match)
        where T : Control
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
        Check("connection commands equal the recording",
            BitConverter.ToString(hello.ToArray()) ==
                "1F-11-38-1F-11-07-1F-11-09-1F-11-08-1F-11-0E-1F-11-63-1F-11-5E-1F-11-56-" + "1F-11-51-1B-4E-1C-02-1A-0C-17-09-12-19-1F-11-12-1F-11-11");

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
        byte[] strip = Strip.Build(labels, 10, CutLines.None);

        bool blank = true;
        for (int i = width * 8; i < (width + gap) * 8; i++)
            if (strip[i] != 0) blank = false;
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
        Check("cutting line in the middle of the gap", Strip.Build(labels, 10, CutLines.Between)[(width + gap - gap / 2) * 8] == 0xF0);
        List<int> cuts = Strip.CutRows(labels, 10, CutLines.Everywhere);
        int total;
        int[] at = Strip.Offsets(labels, 10, CutLines.Everywhere, out total);
        byte[] all = Strip.Build(labels, 10, CutLines.Everywhere);
        Check("cutting lines everywhere: three for two labels", cuts.Count == 3 && cuts[0] == 0 && cuts[2] == total - 1);
        Check(
            "same distance to all cutting lines", at[0] - cuts[0] == at[1] - cuts[1] && cuts[1] - at[0] == cuts[2] - at[1] - labels[1].Width + labels[0].Width);
        Check("end lines are printed", all[cuts[0] * 8] == 0xF0 && all[cuts[2] * 8 + 7] == 0xF0 && all.Length == (total + 6) * 8);
        Check("one label, lines on both sides",
            Strip.CutRows(new[] { labels[0] }, 2, CutLines.Everywhere).Count == 2 && Strip.CutRows(new[] { labels[0] }, 2, CutLines.Between).Count == 0);
        Check("no labels, no lines", Strip.CutRows(new Bitmap[0], 2, CutLines.Everywhere).Count == 0);
        Check("fixed length", LabelRenderer.Render(new LabelOptions { Text = "A", LengthMm = 50 }).Width == LabelRenderer.Dots(50));
        Check("refuses more than 7.9 m", Error(() => Strip.Build(new List<Bitmap> { new Bitmap(Strip.MaxRows, 64) }, 0, CutLines.None)) != "");
    }

    static void Csv(string root)
    {
        var l = Parse("line1;line2;line3;size;bold\r\n0,1 ohm;0603;R1;80%;no\r\n\r\n;;;;\r\n10k;;x\r\n");
        Check("semicolons, blank rows and defaults",
            l.Count == 2 && l[0].Text == "0,1 ohm\n0603\nR1" && l[0].SizePercent == 80 && !l[0].Bold && l[1].Text == "10k\n\nx" && l[1].Bold &&
                l[1].SizePercent == 100);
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
        Check(
            "asks before using an untested model", MainForm.PrintQuestion(1, 100, new PrinterId { Name = "P3100", Address = 1 }).Contains("only been tested"));
    }

    // Text of all suggested labels, "line1|line2|line3", in one string.
    static string Suggested(Bom b)
    { using (var f = new BomForm(b, new LabelOptions[0])) return string.Join(" ; ", f.Labels().ConvertAll(o => string.Join("|", o.Lines())).ToArray()); }

    static void Boms(string root)
    {
        Bom b = Bom.Load(Path.Combine(root, "examples", "bom-kicad.csv"));
        Check("KiCad BOM",
            b.Format == "KiCad BOM" &&
                Suggested(b) ==
                    "10uF|10V X5R|0603 ; 100nF|50V X7R|0603 ; Red|Red LED|0603 ; 10k|1/10W|0603 ; 330R|1/10W|0603 ; AMS1117-3.3|3.3V 1A LDO|SOT-223-3 ; TMP1075|Temp sensor I2C|VSSOP-8");
        b = Bom.Load(Path.Combine(root, "examples", "bom-jlcpcb.csv"));
        Check("JLCPCB BOM",
            b.Format == "JLCPCB BOM" && Suggested(b).StartsWith("10uF|C19702|0603 ; 100nF|C14663|0603 ; ") &&
                Suggested(b).EndsWith("2.2uH|C279871|1008 ; TMP1075|C2864807|VSSOP-8"));
        b = Bom.Parse("Line#,Designator,Qty,Manufacturer,Mfg Part #,Description / Value,Package/Footprint,Type\n" +
            "1,C1,1,X,ABC,10uF 10V X5R MLCC,0603,SMD\n2,R1,1,Y,DEF,100kOhm 1% 1/10W Resistor,0603,SMD\n3,U1,1,Z,TPS63900DSKR,75nA Buck-Boost,WSON-10 2.5x2.5mm,SMD\n4,J1,1,W,HDR,Header,1x6,Through-Hole");
        Check("PCBWay BOM", b.Format == "PCBWay BOM" && Suggested(b) == "10\u00B5F|10V X5R|0603 ; 100k|1/10W|0603 ; TPS63900DSKR|75nA Buck-Boost|WSON-10");
        b = Bom.Parse(
            "\"Source:\",\"x.kicad_sch\"\n\"Date:\",\"today\"\n\"Tool:\",\"Eeschema\"\n\"Component Count:\",\"3\"\nRef,Qnty,Value,Cmp name,Footprint,Description,Vendor\n\"R1, R2\",2,4k7,R,Resistor_SMD:R_0402_1005Metric,,");
        Check("KiCad BOM with lines above the headings", b.Rows.Count == 1 && Suggested(b) == "4k7||0402");
        b = Bom.Parse("\"Id\";\"Designator\";\"Footprint\";\"Quantity\";\"Designation\";\"Supplier and ref\";\n1;\"C3,C4\";\"C_0805_2012Metric\";2;\"1uF\";;;");
        Check("KiCad board BOM with semicolons", b.Format == "KiCad BOM" && Suggested(b) == "1uF||0805");
        b = Bom.Parse("Manufacturer Part Number,Quantity,Customer Reference\nTMP1075DGKR,1,U3");
        Check("DigiKey BOM", b.Format == "DigiKey BOM" && Suggested(b) == "TMP1075DGKR||");
        b = Bom.Parse("603-RC0603FR-0710KL,5\n595-TMP1075DGKR,1");
        Check("list without headings", b.Rows.Count == 2 && Suggested(b) == "603-RC0603FR-0710KL|| ; 595-TMP1075DGKR||");

        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        File.WriteAllText(file, "Comment\tDesignator\tFootprint\n10k\tR1\tR0603", Encoding.Unicode);
        Check("UTF-16 file with tabs", Suggested(Bom.Load(file)) == "10k||R0603");
        File.WriteAllBytes(file, new byte[] { 0x50, 0x4B, 3, 4 });
        Check("Excel file gives a clear message", Error(() => Bom.Load(file)).Contains("Excel"));
        File.Delete(file);

        Check("values from descriptions",
            Bom.ValueFrom("RES 4.7K OHM 1% 1/10W 0603") == "4.7k" && Bom.ValueFrom("CAP CER 0.1UF 50V X7R 0603") == "0.1\u00B5F" &&
                Bom.ValueFrom("RES 1M OHM 1%") == "1M" && Bom.ValueFrom("RES 100 OHM 1%") == "100R" && Bom.ValueFrom("32.768kHz crystal") == "32.768kHz" &&
                Bom.ValueFrom("Load switch 2A") == "");
        b = Bom.Parse("Designator,Description,Package,Mfg Part #\nL1,\"2.2uH Shielded Inductor, 2A\",1008,ABC");
        Check("value is not repeated on line 2", Suggested(b) == "2.2\u00B5H|Shielded|1008");
        string packages = "";
        foreach (string p in new[] { "LED_SMD:LED_0603_1608Metric", "L_1008_2520Metric", "SOT-23", "SOT-23-6", "WSON-10-1EP_2.5x2.5mm_P0.5mm_EP1.2x2mm",
                     "ESP32-H2-MINI-1", "Crystal_SMD_3215-2Pin_3.2x1.5mm", "0603", "" })
            packages += Bom.ShortPackage(p) + ",";
        Check("short package names", packages == "0603,1008,SOT-23,SOT-23-6,WSON-10,ESP32-H2-MINI-1,3215,0603,,");

        b = Bom.Parse("Comment,Designator,Footprint\n10k,R1,R_0603_1608Metric\n10k,R9,R_0603_1608Metric\n22k,R2,R_0603_1608Metric");
        Check("identical parts share a label", Suggested(b) == "10k||0603 ; 22k||0603");
        using (var f = new BomForm(b, new[] { new LabelOptions { Text = "22k\n\n0603" } }))
            Check("parts already in the list are left out", f.Labels().Count == 1);
        using (var f = new BomForm(b, new LabelOptions[0]))
        {
            f.Choose(1, "Column: Designator");
            Check("another column on line 2", f.Labels().Count == 3 && f.Labels()[1].Text == "10k\nR9\n0603");
        }
        Check("tells BOMs from label lists",
            Bom.LooksLikeBom(File.ReadAllText(Path.Combine(root, "examples", "bom-jlcpcb.csv"))) &&
                !Bom.LooksLikeBom(File.ReadAllText(Path.Combine(root, "examples", "components.csv"))) && !Bom.LooksLikeBom("line1,line2\na,b"));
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
            f.Confirm = delegate(string q)
            {
                asked = q;
                return false;
            };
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

            Find<ComboBox>(f, x => x.Items.Count == 3).SelectedIndex = (int)CutLines.Everywhere;
            f.Height = 640;
            Save(f, Path.Combine(root, "docs", "screenshot-labels.png"));
        }
        using (var f = new BomForm(Bom.Load(Path.Combine(root, "examples", "bom-kicad.csv")), new LabelOptions[0]))
        {
            f.Show();
            f.Height = 440;
            Save(f, Path.Combine(root, "docs", "screenshot-bom.png"));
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
        Boms(root);
        Window(root, args.Length > 1 && args[1] == "screenshots");
        if (Directory.Exists(Settings.Folder)) Directory.Delete(Settings.Folder, true);
        Console.WriteLine(failures == 0 ? "All tests passed" : failures + " tests FAILED");
        return failures == 0 ? 0 : 1;
    }
}
