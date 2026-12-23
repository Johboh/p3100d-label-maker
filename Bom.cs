// Reads bills of materials from KiCad, JLCPCB, PCBWay, DigiKey and similar CSV files,
// and lets the user choose what goes on each line of the labels.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

class BomField
{
    public string Name;
    public Func<string[], string> Get;
    public override string ToString() { return Name; }
}

class Bom
{
    // Headings used for the same thing by different programs, in order of preference. Only letters, digits and # count.
    static readonly Dictionary<string, string[]> Headings = new Dictionary<string, string[]> {
        { "designator", new[] { "designator", "designators", "reference", "references", "ref", "refs", "refdes", "referencedesignator", "customerreference" } },
        { "value", new[] { "value", "val", "comment", "designation" } },
        { "footprint", new[] { "footprint", "package", "packagefootprint", "footprintpackage", "packagecase", "case" } },
        { "description", new[] { "description", "desc", "descriptionvalue" } },
        { "mpn",
            new[] { "mpn", "manufacturerpartnumber", "manufacturerpart#", "manufacturerpart", "mfgpart#", "mfgpartnumber", "mfrpart#", "mfrpartnumber",
                "mfrpart", "partnumber" } },
        { "supplier",
            new[] { "lcscpart#", "lcscpartnumber", "lcscpart", "lcsc#", "lcsc", "jlcpcbpart#", "jlcpcbpart", "jlcpart#", "supplierpart", "supplierandref",
                "digikeypart#", "mouserpart#" } },
        { "quantity", new[] { "quantity", "qty", "qnty", "quantityperpcb" } }, { "dnp", new[] { "dnp", "dni", "dnf", "donotpopulate" } },
        { "exclude", new[] { "excludefrombom" } }, { "type", new[] { "type", "mountingtype", "mounttype" } }
    };

    public string[] Columns;
    public List<string[]> Rows = new List<string[]>();
    public string Format = "Parts list";
    readonly Dictionary<string, int> role = new Dictionary<string, int>();

    public static Bom Load(string path) { return Parse(CsvLabels.ReadText(path)); }

    public static Bom Parse(string text)
    {
        // The right separator is the one that gives the most known headings. KiCad can write lines above the headings.
        List<string[]> best = null;
        int bestRow = -1, bestScore = 0;
        foreach (char d in new[] { ',', ';', '\t' })
        {
            List<string[]> rows;
            try
            {
                rows = CsvLabels.Split(text, d, new List<int>());
            }
            catch (Exception)
            {
                continue;
            }
            for (int i = 0; i < rows.Count && i < 25; i++)
            {
                int score = Roles(rows[i]).Count;
                if (score > bestScore)
                {
                    best = rows;
                    bestRow = i;
                    bestScore = score;
                }
            }
        }
        var b = new Bom();
        if (bestScore < 2)      // no headings, such as a list of part numbers and quantities
        {
            best = CsvLabels.Split(text, CsvLabels.Delimiter(text), new List<int>());
            bestRow = -1;
            int n = 0;
            foreach (var r in best) n = Math.Max(n, r.Length);
            b.Columns = new string[n];
            for (int i = 0; i < n; i++) b.Columns[i] = "Column " + (i + 1);
        }
        else
        {
            b.Columns = best[bestRow];
            foreach (var r in Roles(b.Columns)) b.role[r.Key] = r.Value;
            b.Format = b.FormatName();
        }
        for (int i = bestRow + 1; i < best.Count; i++)
        {
            var row = new string[b.Columns.Length];
            for (int c = 0; c < row.Length; c++) row[c] = c < best[i].Length ? best[i][c].Trim() : "";
            b.Rows.Add(row);
        }
        return b;
    }

    // True for files that belong in the BOM import, not in the label list import.
    public static bool LooksLikeBom(string text)
    {
        Bom b = Parse(text);
        return b.Has("designator") || (b.Has("quantity") && b.Has("mpn"));
    }

    static string Key(string s) { return Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9#]", ""); }

    static Dictionary<string, int> Roles(string[] row)
    {
        var found = new Dictionary<string, int>();
        string[] keys = Array.ConvertAll(row, Key);
        foreach (var h in Headings)
            foreach (string name in h.Value)
            {
                int i = Array.IndexOf(keys, name);
                if (i >= 0)
                {
                    found[h.Key] = i;
                    break;
                }
            }
        return found;
    }

    string FormatName()
    {
        string[] k = Array.ConvertAll(Columns, Key);
        Func<string, bool> has = x => Array.IndexOf(k, x) >= 0;
        if (has("customerreference")) return "DigiKey BOM";
        if (has("comment") && has("designator")) return "JLCPCB BOM";
        if (has("designation") || has("reference") || has("ref") || has("refs") || has("references")) return "KiCad BOM";
        if (has("line#") || has("mfgpart#")) return "PCBWay BOM";
        return "BOM";
    }

    public bool Has(string name) { return role.ContainsKey(name); }
    string Cell(string[] row, string name)
    {
        int i;
        return role.TryGetValue(name, out i) ? row[i] : "";
    }
    public string Designators(string[] row) { return Cell(row, "designator"); }

    // "C1,C16" -> "C"
    string Prefix(string[] row) { return Regex.Match(Designators(row), "^[A-Za-z]*").Value.ToUpperInvariant(); }

    // ---- what can go on a line ----

    public List<BomField> Fields()
    {
        var l = new List<BomField> { new BomField { Name = "(empty)", Get = r => "" } };
        if (role.Count > 0)
        {
            l.Add(new BomField { Name = "Value or part number", Get = Value });
            l.Add(new BomField { Name = "Rating or description", Get = Rating });
            l.Add(new BomField { Name = "Package", Get = r => ShortPackage(Cell(r, "footprint")) });
        }
        for (int i = 0; i < Columns.Length; i++)
        {
            int c = i;
            if (Columns[i].Trim() != "") l.Add(new BomField { Name = "Column: " + Columns[i].Trim(), Get = r => r[c] });
        }
        return l;
    }

    // Suggested field (index into Fields) for line 0, 1 and 2.
    public int Suggested(int line)
    {
        if (role.Count > 0) return line + 1;
        return line == 0 && Columns.Length > 0 ? 1 : 0;
    }

    string Value(string[] r)
    {
        string v = Cell(r, "value");
        if (v == "" && Regex.IsMatch(Prefix(r), "^(R|C|L|X|Y|FB|)$")) v = ValueFrom(Cell(r, "description"));
        if (v == "") v = Cell(r, "mpn");
        if (v == "") v = Cell(r, "supplier");
        return v != "" ? v : Cell(r, "description");
    }

    // "RES 4.7K OHM 1%" -> "4.7k", "10uF 10V X5R" -> "10µF"
    public static string ValueFrom(string description)
    {
        Match m = Regex.Match(description, @"(?<![\w.])(\d+(?:\.\d+)?)\s*([pnuµμmk]?)\s*(ohms?|Ω|F|H|Hz)(?!\w)", RegexOptions.IgnoreCase);
        if (!m.Success) return "";
        string number = m.Groups[1].Value, prefix = m.Groups[2].Value, unit = m.Groups[3].Value.ToUpperInvariant();
        if (unit == "HZ") return number + prefix + "Hz";
        if (unit == "F" || unit == "H") return number + prefix.ToLowerInvariant().Replace('u', '\u00B5').Replace('\u03BC', '\u00B5') + unit;
        return number + (prefix == "" ? "R" : prefix == "K" ? "k" : prefix);
    }

    string Rating(string[] r)
    {
        string d = Cell(r, "description"), kind = Prefix(r), value = Value(r);
        if (kind == "" && value.EndsWith("F")) kind = "C";
        if (kind == "" && Regex.IsMatch(d, @"^RES\b|\bohm", RegexOptions.IgnoreCase)) kind = "R";
        if (kind == "C")
        {
            string volt = Regex.Match(d, @"(?<![\w.])\d+(\.\d+)?\s?k?V(?!\w)").Value.Replace(" ", "");
            string type = Regex.Match(d, @"\b(C0G|NP0|X[5-8][RSTP]|Y5V|Z5U)\b", RegexOptions.IgnoreCase).Value.ToUpperInvariant();
            if (volt + type != "") return (volt + " " + type).Trim();
        }
        if (kind == "R")
        {
            string watt = Regex.Match(d, @"(?<![\w.])(\d+/\d+|\d+(\.\d+)?)\s?m?W(?!\w)").Value.Replace(" ", "");
            if (watt == "") watt = Regex.Match(d, @"\d+(\.\d+)?\s?%").Value;
            if (watt != "") return watt;
        }
        // "2.2uH Shielded Inductor" already has its value on another line.
        string rest = Regex.Replace(d, @"^\d+(\.\d+)?\s*[pnuµμmkM]?(ohms?|Ω|F|H|Hz)\b[\s,;]*", "", RegexOptions.IgnoreCase);
        if (rest != "") d = rest;
        if (d != "" && d != value) return Shorten(d);
        foreach (string other in new[] { Cell(r, "mpn"), Cell(r, "supplier") })
            if (other != "" && other != value) return other;
        return "";
    }

    // Whole words, up to about what fits on a small box.
    static string Shorten(string s)
    {
        const int max = 16;
        if (s.Length <= max) return s;
        string t = "";
        foreach (string w in s.Split(' '))
        {
            if (t != "" && t.Length + 1 + w.Length > max) break;
            t = (t + " " + w).Trim();
        }
        return t.TrimEnd(',', ';', ':', '&', ' ');
    }

    // "Capacitor_SMD:C_0603_1608Metric" -> "0603", "WSON-10-1EP_2.5x2.5mm_P0.5mm" -> "WSON-10"
    public static string ShortPackage(string f)
    {
        f = f.Substring(f.IndexOf(':') + 1).Trim();
        Match m = Regex.Match(f, @"^(?:[A-Za-z]+_)*(\d{4,5})(?:_\d{4,5}Metric.*)?$");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(f, @"^Crystal_SMD_(\d{4})-");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(f, @"^[A-Z]*(SOT|SOP|SOIC|SO|SON|SOD|QFN|DFN|QFP|MLF|BGA|CSP|LGA|DPAK|TO|SC|DIP)-?\d+(-\d+(?![\dA-Z]))?");
        if (m.Success) return m.Value;
        return f.IndexOf('_') > 0 && Regex.IsMatch(f.Substring(0, f.IndexOf('_')), @"\d") ? f.Substring(0, f.IndexOf('_')) : f.Replace('_', ' ');
    }

    // Why a row is left out unless the user ticks it, or "".
    public string SkipReason(string[] r)
    {
        const string no = "^(0|no|n|false|-|)$";
        if (!Regex.IsMatch(Cell(r, "dnp"), no, RegexOptions.IgnoreCase)) return "not fitted";
        if (!Regex.IsMatch(Cell(r, "exclude"), no, RegexOptions.IgnoreCase)) return "excluded from BOM";
        string all = Cell(r, "footprint") + " " + Cell(r, "type");
        if (Regex.IsMatch(Prefix(r), "^(TP|FID|H|MH|LOGO)$") || Regex.IsMatch(all, "TestPoint|MountingHole|Fiducial", RegexOptions.IgnoreCase))
            return "not a part";
        if (Regex.IsMatch(all, @"PinHeader|PinSocket|THT|through.?hole", RegexOptions.IgnoreCase)) return "through-hole";
        return "";
    }
}

class BomForm : Form
{
    readonly Bom bom;
    readonly HashSet<string> existing;      // texts of labels already in the list
    readonly ComboBox[] lines = new ComboBox[3];
    readonly CheckBox merge = new CheckBox { Text = "One label for identical parts, also when it is already in the list", AutoSize = true, Checked = true };
    readonly DataGridView grid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false, BackgroundColor = SystemColors.Window,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize };
    readonly Button ok = new Button { AutoSize = true, Height = 32, DialogResult = DialogResult.OK };
    bool loading;

    public BomForm(Bom bom, IEnumerable<LabelOptions> now)
    {
        this.bom = bom;
        existing = new HashSet<string>();
        foreach (var o in now) existing.Add(o.Text);

        Text = "Import BOM";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 540);
        MinimumSize = new Size(700, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowIcon = ShowInTaskbar = MinimizeBox = MaximizeBox = false;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(10) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++) layout.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(new Label { AutoSize = true, Margin = new Padding(3, 3, 3, 8),
            Text = bom.Format + ", " + bom.Rows.Count + " rows. Choose what to print on each line. You can still edit every label afterwards." });
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        for (int i = 0; i < 3; i++)
        {
            lines[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, Anchor = AnchorStyles.Left };
            foreach (var f in bom.Fields()) lines[i].Items.Add(f);
            lines[i].SelectedIndex = bom.Suggested(i);
            lines[i].SelectedIndexChanged += delegate { ShowLines(); };
            row.Controls.Add(new Label { Text = "Line " + (i + 1), AutoSize = true, Anchor = AnchorStyles.Left });
            row.Controls.Add(lines[i]);
        }
        layout.Controls.Add(row);
        layout.Controls.Add(merge);
        layout.Controls.Add(grid);
        var cancel = new Button { Text = "Cancel", AutoSize = true, Height = 32, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;

        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Import", FillWeight = 32 });
        foreach (string h in new[] { "Parts", "Line 1", "Line 2", "Line 3", "Left out because" })
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, ReadOnly = true, FillWeight = h == "Left out because" ? 60 : 80 });
        foreach (DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
        loading = true;
        foreach (var r in bom.Rows)
        {
            string why = bom.SkipReason(r);
            grid.Rows.Add(why == "", bom.Designators(r), "", "", "", why);
        }
        loading = false;
        grid.CurrentCellDirtyStateChanged += delegate
        {
            if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.CellValueChanged += delegate { ShowCount(); };
        merge.CheckedChanged += delegate { ShowCount(); };
        ShowLines();
    }

    public void Choose(int line, string field)
    {
        for (int i = 0; i < lines[line].Items.Count; i++)
            if (lines[line].Items[i].ToString() == field)
            {
                lines[line].SelectedIndex = i;
                return;
            }
        throw new ArgumentException(field);
    }

    void ShowLines()
    {
        loading = true;
        for (int r = 0; r < bom.Rows.Count; r++)
            for (int i = 0; i < 3; i++)
                grid.Rows[r].Cells[2 + i].Value = ((BomField)lines[i].SelectedItem).Get(bom.Rows[r]).Replace("\r", "").Replace('\n', ' ');
        loading = false;
        ShowCount();
    }

    void ShowCount()
    {
        if (loading) return;
        int n = Labels().Count;
        ok.Text = "Import " + n + (n == 1 ? " label" : " labels");
        ok.Enabled = n > 0;
    }

    public List<LabelOptions> Labels()
    {
        var result = new List<LabelOptions>();
        var seen = new HashSet<string>(existing);
        foreach (DataGridViewRow r in grid.Rows)
        {
            if (!(bool)r.Cells[0].Value) continue;
            var o = new LabelOptions();
            o.SetLines(Convert.ToString(r.Cells[2].Value), Convert.ToString(r.Cells[3].Value), Convert.ToString(r.Cells[4].Value));
            if (o.IsEmpty || (merge.Checked && !seen.Add(o.Text))) continue;
            result.Add(o);
        }
        return result;
    }
}
