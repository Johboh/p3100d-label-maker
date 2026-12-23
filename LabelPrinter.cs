// Prints labels for component storage on 12 mm tape with the Phomemo P3100D, over Bluetooth Classic (RFCOMM).
// The print data follows a recording of the Phomemo phone app printing on a P3100D (2026-12-23).
// Build: run build.cmd (uses the C# compiler included with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

class LabelOptions
{
    public string Text = "";
    public string Font = "Segoe UI";
    public bool Bold = true;
    public int SizePercent = 100;   // 100 = fill the safe height
    public int LengthMm = 0;        // 0 = automatic
    public int Copies = 1;

    public const int MinSize = 20, MaxSize = 110, MaxLengthMm = 500, MaxCopies = 99;

    public bool IsEmpty
    {
        get {
            return Text.Trim().Length == 0;
        }
    }
    public void SetLines(string a, string b, string c) { Text = ((a ?? "") + "\n" + (b ?? "") + "\n" + (c ?? "")).TrimEnd('\n', ' '); }
    public string[] Lines()
    {
        var three = new[] { "", "", "" };
        string[] l = Text.Split('\n');
        for (int i = 0; i < 3 && i < l.Length; i++) three[i] = l[i];
        return three;
    }
    public string Key() { return Text + "\0" + Font + "\0" + Bold + "\0" + SizePercent + "\0" + LengthMm; }
}

static class LabelRenderer
{
    public const int Head = 64;         // dots across the tape: 9 mm in the middle of the 12 mm tape
    public const double DotsPerMm = 180 / 25.4;     // measured on a real print with a ruler
    public static int Dots(double mm) { return (int)Math.Round(mm * DotsPerMm); }
    const int SafeHeight = 56;          // 8 mm; the phone app uses about the same
    const int EndMargin = 8;            // 1 mm at each end in automatic length
    const int MaxLength = 8000;         // 1 m

    public static string FindFont(string name)      // exact installed name, or null
    {
        foreach (var f in FontFamily.Families)
            if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f.Name;
        return null;
    }

    // Black-on-white label, Head pixels high, reading left to right.
    public static Bitmap Render(LabelOptions o)
    {
        string[] lines = o.Text.Replace("\r", "").TrimEnd('\n').Split('\n');
        using (var ink = new GraphicsPath()) using (var frame = new GraphicsPath()) using (var family = new FontFamily(o.Font))
        {
            FontStyle style = o.Bold ? FontStyle.Bold : FontStyle.Regular;
            if (!family.IsStyleAvailable(style))
                style = family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular
                    : family.IsStyleAvailable(FontStyle.Bold)      ? FontStyle.Bold
                                                                   : FontStyle.Italic;
            const float em = 100f;
            float step = em * family.GetLineSpacing(style) / family.GetEmHeight(style);
            var fmt = StringFormat.GenericTypographic;
            for (int i = 0; i < lines.Length; i++)
            {
                var at = new PointF(0, i * step);
                if (lines[i].Length > 0) ink.AddString(lines[i], family, (int)style, em, at, fmt);
                // A reference capital keeps "ace" the same size as "Hello".
                frame.AddString("H", family, (int)style, em, at, fmt);
            }
            RectangleF b = ink.PointCount > 0 ? ink.GetBounds() : new RectangleF(0, 0, 0, 0);
            RectangleF f = frame.GetBounds();
            float top = ink.PointCount > 0 ? Math.Min(b.Top, f.Top) : f.Top;
            float bottom = ink.PointCount > 0 ? Math.Max(b.Bottom, f.Bottom) : f.Bottom;
            float scale = SafeHeight * o.SizePercent / 100f / (bottom - top);

            int width = o.LengthMm > 0 ? Dots(o.LengthMm) : (int)Math.Ceiling(b.Width * scale) + 2 * EndMargin;
            width = Math.Min(width, MaxLength);
            // With a fixed length, shrink the text if it would not fit.
            if (b.Width * scale > width - 8 && b.Width > 0) scale = (width - 8) / b.Width;

            var bmp = new Bitmap(width, Head, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp)) using (var m = new Matrix())
            {
                g.Clear(Color.White);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                m.Translate(width / 2f, Head / 2f);
                m.Scale(scale, scale);
                m.Translate(-(b.Left + b.Width / 2f), -(top + bottom) / 2f);
                ink.FillMode = FillMode.Winding;
                ink.Transform(m);
                g.FillPath(Brushes.Black, ink);
            }
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++) bmp.SetPixel(x, y, bmp.GetPixel(x, y).R < 128 ? Color.Black : Color.White);
            return bmp;
        }
    }

    // Rotated 90 degrees clockwise: one 8-byte row per dot of label length, MSB first, 1 = black.
    public static byte[] ToRaster(Bitmap bmp)
    {
        int stride = Head / 8;
        var data = new byte[bmp.Width * stride];
        for (int r = 0; r < bmp.Width; r++)
            for (int c = 0; c < Head; c++)
                if (bmp.GetPixel(r, Head - 1 - c).R < 128) data[r * stride + c / 8] |= (byte)(0x80 >> (c % 8));
        return data;
    }
}

class BtEndPoint : EndPoint
{
    readonly ulong addr;
    readonly int channel;
    public BtEndPoint(ulong addr, int channel)
    {
        this.addr = addr;
        this.channel = channel;
    }
    public override AddressFamily AddressFamily
    {
        get {
            return (AddressFamily)32;
        }
    }
    public override SocketAddress Serialize()   // SOCKADDR_BTH, packed, 30 bytes
    {
        var sa = new SocketAddress(AddressFamily, 30);
        for (int i = 0; i < 8; i++) sa[2 + i] = (byte)(addr >> (8 * i));
        for (int i = 0; i < 4; i++) sa[26 + i] = (byte)(channel >> (8 * i));
        return sa;
    }
    public override EndPoint Create(SocketAddress sa) { return new BtEndPoint(addr, channel); }
}

// A printer that was found by a scan, or the one used last time.
class PrinterId
{
    public string Name;
    public ulong Address;

    public static bool Supported(string name) { return name != null && name.StartsWith("P3100", StringComparison.OrdinalIgnoreCase); }
    public bool Tested
    {
        get {
            return string.Equals(Name, "P3100D", StringComparison.OrdinalIgnoreCase);
        }
    }

    // The end of the address tells two printers of the same model apart.
    public override string ToString() { return Name + " (" + ((Address >> 8) & 0xFF).ToString("X2") + ":" + (Address & 0xFF).ToString("X2") + ")"; }

    public string Save() { return Address.ToString("X12") + " " + Name; }
    public static PrinterId Load(string t)
    {
        ulong a;
        if (t == null || t.Length < 14 || !ulong.TryParse(t.Substring(0, 12), System.Globalization.NumberStyles.HexNumber, null, out a)) return null;
        string name = t.Substring(13).Trim();
        return Supported(name) ? new PrinterId { Name = name, Address = a } : null;
    }
}

// Kept per Windows user, outside the program's folder.
static class Settings
{
    public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "P3100DLabelMaker");
    static string FilePath
    {
        get {
            return Path.Combine(Folder, "settings.txt");
        }
    }

    public static Dictionary<string, string> Load()
    {
        var d = new Dictionary<string, string>();
        try
        {
            if (File.Exists(FilePath))
                foreach (string l in File.ReadAllLines(FilePath))
                {
                    int i = l.IndexOf('=');
                    if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1);
                }
        }
        catch (Exception)
        {
        }
        return d;
    }

    public static void Save(Dictionary<string, string> d)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var l = new List<string>();
            foreach (var k in d) l.Add(k.Key + "=" + k.Value);
            File.WriteAllLines(FilePath, l.ToArray());
        }
        catch (Exception)
        {
        }
    }
}

static class AppInfo
{
    public const string Name = "P3100D Label Maker";
    // build.cmd puts the release version into the program.
    public static string Version = ReadVersion();

    static string ReadVersion()
    {
        var a = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(AppInfo).Assembly, typeof(AssemblyInformationalVersionAttribute));
        return a == null ? "development build" : a.InformationalVersion;
    }
}

static class BtFinder
{
    [StructLayout(LayoutKind.Sequential)]
    struct SearchParams
    {
        public int Size, Authenticated, Remembered, Unknown, Connected, Inquiry;
        public byte Timeout;
        public IntPtr Radio;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DeviceInfo
    {
        public int Size;
        public ulong Address;
        public uint Class;
        public int Connected, Remembered, Authenticated;
        public long LastSeen1, LastSeen2, LastUsed1, LastUsed2;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string Name;
    }
    [DllImport("bthprops.cpl", CharSet = CharSet.Unicode)]
    static extern IntPtr BluetoothFindFirstDevice(ref SearchParams p, ref DeviceInfo d);
    [DllImport("bthprops.cpl", CharSet = CharSet.Unicode)]
    static extern bool BluetoothFindNextDevice(IntPtr h, ref DeviceInfo d);
    [DllImport("bthprops.cpl")]
    static extern bool BluetoothFindDeviceClose(IntPtr h);

    // Takes about 8 seconds.
    public static List<PrinterId> Scan()
    {
        var found = new List<PrinterId>();
        var p = new SearchParams { Authenticated = 1, Remembered = 1, Unknown = 1, Connected = 1, Inquiry = 1, Timeout = 6 };
        p.Size = Marshal.SizeOf(p);
        var d = new DeviceInfo();
        d.Size = Marshal.SizeOf(d);
        IntPtr h = BluetoothFindFirstDevice(ref p, ref d);
        if (h == IntPtr.Zero) return found;
        try
        {
            do
            {
                ulong address = d.Address;
                if (PrinterId.Supported(d.Name) && !found.Exists(x => x.Address == address)) found.Add(new PrinterId { Name = d.Name, Address = address });
            } while (BluetoothFindNextDevice(h, ref d));
        }
        finally
        {
            BluetoothFindDeviceClose(h);
        }
        return found;
    }
}

class Printer : IDisposable
{
    readonly Socket s;
    public readonly PrinterId Id;
    public int Battery { get; private set; }

    // Connects, sends what the phone app sends after connecting, and checks that the printer answers.
    public Printer(PrinterId id)
    {
        Id = id;
        s = OpenSocket(id.Address);
        try
        {
            s.SendTimeout = 30000;
            foreach (byte[] c in Hello(DateTime.Now))
            {
                Send(c);
                Thread.Sleep(100);
            }
            CheckStatus();
        }
        catch
        {
            s.Close();
            throw;
        }
    }

    // Right after a disconnect the printer refuses new connections for a moment, so a quick refusal is tried again.
    // A printer that is switched off takes about 5 seconds to fail, and is tried once.
    static Socket OpenSocket(ulong address)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var socket = new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3);
            try
            {
                socket.Connect(new BtEndPoint(address, 1));
                return socket;
            }
            catch (SocketException)
            {
                socket.Close();
                if (DateTime.UtcNow > giveUp) throw new Exception("The printer does not answer. Is it switched on, and not connected to a phone?");
            }
            Thread.Sleep(700);
        }
    }

    // False when the printer was switched off or went out of range. Sends nothing.
    public bool StillConnected()
    {
        try
        {
            if (!s.Poll(0, SelectMode.SelectRead)) return true;
            if (s.Available == 0) return false;
            Drain();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    // Forgets old messages, so that they are not taken for an answer to something newer.
    void Drain()
    {
        var buf = new byte[256];
        while (s.Available > 0 && s.Receive(buf) > 0) {}
    }

    int CheckStatus()
    {
        byte[] st = Read(2500, b => Reply(b, 0x06) >= 0 && Reply(b, 0x04) >= 0);
        int tape = Reply(st, 0x06), battery = Reply(st, 0x04);
        if (tape < 0 || battery < 0) throw new Exception("The printer does not answer as expected. Switch it off and on.");
        Battery = battery;
        return tape;
    }

    void Send(params byte[] b)
    {
        for (int n = 0; n < b.Length;) n += s.Send(b, n, Math.Min(1024, b.Length - n), SocketFlags.None);
    }

    // Reads until the reply satisfies done(), or the time runs out.
    byte[] Read(int ms, Func<List<byte>, bool> done)
    {
        var got = new List<byte>();
        var buf = new byte[256];
        DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!done(got))
        {
            int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0 || !s.Poll(left * 1000, SelectMode.SelectRead)) break;
            int n = s.Receive(buf);
            if (n == 0) throw new Exception("The printer closed the connection.");
            for (int i = 0; i < n; i++) got.Add(buf[i]);
        }
        return got.ToArray();
    }

    static int Reply(IList<byte> b, byte code)   // value after 1A <code>, or -1
    {
        for (int i = 0; i + 2 < b.Count; i++)
            if (b[i] == 0x1A && b[i + 1] == code) return b[i + 2];
        return -1;
    }

    int Query(byte cmd, byte code)
    {
        Send(0x1F, 0x11, cmd);
        return Reply(Read(1500, b => Reply(b, code) >= 0), code);
    }

    // SAFETY LOCK. On 2026-12-23 a guessed (P12) print command made the P3100D feed 77 cm of blank tape until its
    // batteries were pulled. The commands below printed correctly the same day. If they are ever changed, set
    // this to false until a short print with the new commands has been seen to work.
    public static readonly bool PrintingAllowed = true;
    public const string LockedText = "Printing is locked until the new print commands have been tested.";

    // Everything except the image and its row count is copied from the recording. Do not add or change
    // commands here without a recording that shows them working on a P3100D.
    static readonly byte[] JobStart = { 0x1B, 0x40,                 // start
        0x1F, 0x11, 0x02, 0x0D,     // darkness
        0x1F, 0x11, 0x37, 0x64,     // heat
        0x1F, 0x11, 0x0B,           // continuous tape
        0x1F, 0x11, 0x35, 0x00,     // image is not compressed
        0x1D, 0x76, 0x30, 0x00, 0x08, 0x00 };   // image, 8 bytes per row; the row count follows
    static readonly byte[] JobEnd = { 0x1B, 0x64, 0x02, 0x1B, 0x64, 0x02, 0x1B, 0x64, 0x02, 0x1B, 0x64, 0x02 };   // feed to the cutter

    public static byte[] BuildJob(byte[] strip)
    {
        int rows = strip.Length / 8;
        var job = new List<byte>(JobStart) { (byte)rows, (byte)(rows >> 8) };
        job.AddRange(strip);
        job.AddRange(JobEnd);
        byte[] b = job.ToArray();
        CheckJob(b);
        return b;
    }

    // Last check before anything is sent: a wrong size would leave the printer waiting or feeding.
    public static void CheckJob(byte[] b)
    {
        int n = JobStart.Length;
        bool ok = b.Length > n + 2 + JobEnd.Length;
        for (int i = 0; ok && i < n; i++) ok = b[i] == JobStart[i];
        if (ok)
        {
            int rows = b[n] | b[n + 1] << 8;
            ok = rows > 0 && rows <= Strip.MaxRows && b.Length == n + 2 + rows * 8 + JobEnd.Length;
        }
        for (int i = 0; ok && i < JobEnd.Length; i++) ok = b[b.Length - JobEnd.Length + i] == JobEnd[i];
        if (!ok) throw new Exception("Internal error: the print data is not valid, so nothing was sent.");
    }

    // The phone app sends these after connecting, 0.1 s apart.
    public static List<byte[]> Hello(DateTime t)
    {
        var l = new List<byte[]>();
        foreach (byte c in new byte[] { 0x38, 0x07, 0x09, 0x08, 0x0E, 0x63, 0x5E, 0x56 }) l.Add(new byte[] { 0x1F, 0x11, c });
        l.Add(new byte[] { 0x1F, 0x11, 0x51, 0x1B, 0x4E, 0x1C, 0x02, (byte)(t.Year - 2000), (byte)t.Month, (byte)t.Day, (byte)t.Hour, (byte)t.Minute,
            (byte)t.Second });
        l.Add(new byte[] { 0x1F, 0x11, 0x12 });
        l.Add(new byte[] { 0x1F, 0x11, 0x11 });
        return l;
    }

    // Returns only when the printer confirmed that it finished.
    public void Print(byte[] strip, Action<string> log)
    {
        if (!PrintingAllowed) throw new Exception(LockedText);
        byte[] job = BuildJob(strip);
        Drain();
        Send(0x1F, 0x11, 0x08);     // battery
        Send(0x1F, 0x11, 0x11);     // tape
        if (CheckStatus() == 0x88) throw new Exception("The printer reports that it has no tape.");
        Drain();
        log("Printing...");
        Send(job);
        // Measured: about 13 ms per row on longer strips, then a second confirmation after the feed.
        Func<List<byte>, bool> done = b => Reply(b, 0x0F) == 0x0C || Reply(b, 0x0B) == 0xB8;
        byte[] reply = Read(8000 + strip.Length / 8 * 20, done);
        if (Reply(reply, 0x0B) == 0xB8) throw new Exception("The printer cancelled the job. Check the tape and the cover.");
        if (Reply(reply, 0x0F) != 0x0C) throw new Exception("NO CONFIRMATION. If tape is still coming out, switch the printer off now!");
        Read(3000, done);
    }

    public void Dispose() { s.Close(); }
}

enum CutLines
{
    None,
    Between,
    Everywhere
}     // Everywhere: also before the first and after the last label

// All labels on one piece of tape, with blank tape between them.
static class Strip
{
    public const int MaxRows = 56000;   // 7.9 m; the print command cannot describe more than 65535 rows

    public static int[] Offsets(IList<Bitmap> labels, int gapMm, CutLines cut, out int total)
    {
        int gap = LabelRenderer.Dots(gapMm);
        bool ends = cut == CutLines.Everywhere && labels.Count > 0;
        var at = new int[labels.Count];
        total = ends ? gap / 2 : 0;
        for (int i = 0; i < labels.Count; i++)
        {
            if (i > 0) total += gap;
            at[i] = total;
            total += labels[i].Width;
        }
        if (ends) total += gap - gap / 2 + 1;
        return at;
    }

    // The rows with a cutting line. All labels get the same distance to the lines around them.
    public static List<int> CutRows(IList<Bitmap> labels, int gapMm, CutLines cut)
    {
        int total, half = LabelRenderer.Dots(gapMm) / 2;
        int[] at = Offsets(labels, gapMm, cut, out total);
        var rows = new List<int>();
        for (int i = 0; i < at.Length; i++)
            if (cut == CutLines.Everywhere || (cut == CutLines.Between && i > 0)) rows.Add(at[i] - half);
        if (cut == CutLines.Everywhere && at.Length > 0) rows.Add(total - 1);
        return rows;
    }

    const int Tail = 6;     // blank rows, so the end margin equals the phone app's

    public static byte[] Build(IList<Bitmap> labels, int gapMm, CutLines cut)
    {
        int total;
        int[] at = Offsets(labels, gapMm, cut, out total);
        if (total + Tail > MaxRows) throw new Exception("That is more than 7.9 m of tape. Print fewer labels at a time.");
        var data = new byte[(total + Tail) * 8];
        for (int i = 0; i < labels.Count; i++) LabelRenderer.ToRaster(labels[i]).CopyTo(data, at[i] * 8);
        foreach (int row in CutRows(labels, gapMm, cut))
            for (int c = 0; c < 8; c++) data[row * 8 + c] |= 0xF0;
        return data;
    }
}

// CSV columns: line1, line2, line3, size, bold, font, length, copies. Only line1 is needed.
static class CsvLabels
{
    static readonly string[] Columns = { "line1", "line2", "line3", "size", "bold", "font", "length", "copies" };

    public static List<LabelOptions> Load(string path, List<string> ignored) { return Parse(ReadText(path), ignored); }

    public static string ReadText(string path)
    {
        byte[] raw;
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))   // may be open in Excel
            using (var m = new MemoryStream())
        {
            f.CopyTo(m);
            raw = m.ToArray();
        }
        if (raw.Length > 1 && raw[0] == 'P' && raw[1] == 'K') throw new Exception("This is an Excel file. Save it as CSV first.");
        if (raw.Length > 1 && raw[0] == 0xFF && raw[1] == 0xFE) return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);     // EasyEDA
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(raw);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.Default.GetString(raw);
        }
        return text.TrimStart('\uFEFF');
    }

    public static List<LabelOptions> Parse(string text, List<string> ignored)
    {
        var lineNos = new List<int>();
        List<string[]> rows = Split(text, Delimiter(text), lineNos);
        var result = new List<LabelOptions>();
        if (rows.Count == 0) return result;

        // Without a heading row the columns are taken in the standard order.
        int[] map = new int[rows[0].Length];
        bool heading = false;
        for (int i = 0; i < map.Length; i++)
        {
            map[i] = Array.IndexOf(Columns, Key(rows[0][i]));
            if (map[i] >= 0) heading = true;
        }
        if (!heading) map = null;
        else
        {
            if (Array.IndexOf(map, 0) < 0 && Array.IndexOf(map, 1) < 0 && Array.IndexOf(map, 2) < 0)
                throw new Exception("The CSV has no line1, line2 or line3 column.");
            for (int i = 0; i < map.Length; i++)
                if (map[i] < 0 && rows[0][i].Trim() != "") ignored.Add(rows[0][i].Trim());
        }

        for (int r = heading ? 1 : 0; r < rows.Count; r++)
        {
            var v = new string[Columns.Length];
            for (int i = 0; i < rows[r].Length; i++)
            {
                int c = map == null ? i : (i < map.Length ? map[i] : -1);
                string cell = rows[r][i].Trim();
                if (c >= 0 && c < v.Length) v[c] = cell;
                else if (cell != "" && (map == null || i >= map.Length))
                    throw new Exception("CSV line " + lineNos[r] + " has too many columns. Put quotes around text that contains the separator.");
            }
            var o = new LabelOptions();
            o.SetLines(v[0], v[1], v[2]);
            if (o.IsEmpty) continue;
            string
                where = "CSV line " + lineNos[r] + ": ";
            o.SizePercent = Number(v[3], 100, LabelOptions.MinSize, LabelOptions.MaxSize, where + "size");
            o.Bold = Bool(v[4], where);
            if (!string.IsNullOrEmpty(v[5]))
            {
                o.Font = LabelRenderer.FindFont(v[5]);
                if (o.Font == null) throw new Exception(where + "the font \"" + v[5] + "\" is not installed.");
            }
            o.LengthMm = Number(v[6], 0, 0, LabelOptions.MaxLengthMm, where + "length");
            o.Copies = Number(v[7], 1, 1, LabelOptions.MaxCopies, where + "copies");
            result.Add(o);
        }
        return result;
    }

    public static string Write(IEnumerable<LabelOptions> labels)
    {
        var sb = new StringBuilder(string.Join(",", Columns) + "\r\n");
        foreach (var o in labels)
        {
            string[] l = o.Lines();
            var cells = new[] { l[0], l[1], l[2], o.SizePercent.ToString(), o.Bold ? "yes" : "no", o.Font, o.LengthMm.ToString(), o.Copies.ToString() };
            for (int i = 0; i < cells.Length; i++)
                if (cells[i].IndexOfAny(new[] { ',', ';', '\t', '"', '\r', '\n' }) >= 0) cells[i] = "\"" + cells[i].Replace("\"", "\"\"") + "\"";
            sb.Append(string.Join(",", cells)).Append("\r\n");
        }
        return sb.ToString();
    }

    static string Key(string s) { return s.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("%", "").Replace("(mm)", "").Replace("mm", ""); }

    static int Number(string s, int standard, int min, int max, string what)
    {
        if (string.IsNullOrEmpty(s)) return standard;
        int n;
        if (!int.TryParse(s.TrimEnd('%', ' '), out n) || n < min || n > max)
            throw new Exception(what + " must be a whole number from " + min + " to " + max + ", not \"" + s + "\".");
        return n;
    }

    static bool Bool(string s, string where)
    {
        switch ((s ?? "").ToLowerInvariant())
        {
        case "":
        case "1":
        case "yes":
        case "y":
        case "true":
        case "x":
        case "bold":
            return true;
        case "0":
        case "no":
        case "n":
        case "false":
            return false;
        }
        throw new Exception(where + "bold must be yes or no, not \"" + s + "\".");
    }

    // Comma, semicolon (Excel in many countries) or tab: whichever the first line uses most.
    public static char Delimiter(string text)
    {
        int comma = 0, semi = 0, tab = 0;
        bool quoted = false;
        foreach (char ch in text.TrimStart('\r', '\n'))
        {
            if (ch == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (ch == '\n') break;
            else if (ch == ',') comma++;
            else if (ch == ';') semi++;
            else if (ch == '\t') tab++;
        }
        if (tab > 0 && tab >= semi && tab >= comma) return '\t';
        return semi > 0 && semi >= comma ? ';' : ',';
    }

    public static List<string[]> Split(string text, char delimiter, List<int> lineNos)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        int line = 1, start = 1;
        for (int i = 0; i <= text.Length; i++)
        {
            char ch = i < text.Length ? text[i] : '\n';
            if (i == text.Length && quoted) throw new Exception("CSV line " + start + " has a quote that is never closed.");
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (ch == '"') quoted = false;
                else if (ch == '\n')
                {
                    cell.Append(' ');
                    line++;
                }
                else if (ch != '\r') cell.Append(ch);
            }
            else if (ch == '"' && cell.ToString().Trim() == "")
            {
                cell.Length = 0;
                quoted = true;
            }
            else if (ch == delimiter)
            {
                row.Add(cell.ToString());
                cell.Length = 0;
            }
            else if (ch == '\n')
            {
                row.Add(cell.ToString());
                cell.Length = 0;
                if (row.Exists(c => c.Trim() != ""))
                {
                    rows.Add(row.ToArray());
                    lineNos.Add(start);
                }
                row.Clear();
                line++;
                start = line;
            }
            else if (ch != '\r') cell.Append(ch);
        }
        return rows;
    }
}

class PreviewPanel : Panel
{
    public PreviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }
}

class MainForm : Form
{
    readonly DataGridView grid = new DataGridView { Dock = DockStyle.Fill, RowHeadersWidth = 30, AllowUserToResizeRows = false,
        BackgroundColor = SystemColors.Window, SelectionMode = DataGridViewSelectionMode.RowHeaderSelect, EditMode = DataGridViewEditMode.EditOnEnter,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize };
    readonly ComboBox printers = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    readonly Button scan = new Button { Text = "Scan", AutoSize = true };
    readonly Button connect = new Button { Text = "Connect", AutoSize = true };
    readonly Label dot = new Label { Text = "\u25CF", AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
    readonly Label connection = new Label { AutoSize = true };
    readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 2000 };
    readonly NumericUpDown gap = new NumericUpDown { Minimum = 0, Maximum = 50, Value = 2, Width = 60 };
    readonly ComboBox cutLines = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    readonly PreviewPanel preview = new PreviewPanel { Dock = DockStyle.Fill, BackColor = Color.Gainsboro };
    readonly HScrollBar scroll = new HScrollBar { Dock = DockStyle.Bottom };
    readonly Button print = new Button { Text = "Print", Width = 120, Height = 36 };
    readonly Label status = new Label { AutoSize = true, Text = "Ready" };

    Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
    List<Bitmap> labels = new List<Bitmap>();       // in print order, copies repeated
    List<int> labelRow = new List<int>();           // grid row of each label
    int[] offsets = new int[0];
    int total;
    bool loading, printing;
    string busy;                                    // "Scanning..." and so on, or null
    Printer printer;                                // the open connection, or null
    public Func<string, bool> Confirm;              // asks a yes/no question
    public string LastResult;                       // set when a print job ends

    public MainForm()
    {
        Text = AppInfo.Name + " " + AppInfo.Version;
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch (Exception)
        {
        }
        Confirm = q => MessageBox.Show(this, q, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) ==
            DialogResult.Yes;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(860, 560);
        MinimumSize = new Size(720, 460);
        StartPosition = FormStartPosition.CenterScreen;

        for (int i = 1; i <= 3; i++) grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "line" + i, HeaderText = "Line " + i, FillWeight = 100 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "size", HeaderText = "Size %", FillWeight = 38 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "bold", HeaderText = "Bold", FillWeight = 32 });
        var fonts = new DataGridViewComboBoxColumn { Name = "font", HeaderText = "Font", FillWeight = 95, FlatStyle = FlatStyle.Flat };
        foreach (var f in FontFamily.Families)
            if (f.Name != "") fonts.Items.Add(f.Name);
        grid.Columns.Add(fonts);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "length", HeaderText = "Length mm", FillWeight = 48, ToolTipText = "0 = as long as the text" });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "copies", HeaderText = "Copies", FillWeight = 38 });
        foreach (DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;

        cutLines.Items.AddRange(new object[] { "None", "Between labels", "Everywhere" });     // same order as CutLines
        cutLines.SelectedIndex = (int)CutLines.Between;
        LoadSettings();

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(10) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var view = new Panel { Dock = DockStyle.Fill };
        view.Controls.Add(preview);
        view.Controls.Add(scroll);
        layout.Controls.Add(Row(Cap("Printer"), printers, scan, connect, dot, connection));
        layout.Controls.Add(Row(Btn("Import BOM...", BomClick), Btn("Open labels...", ImportClick), Btn("Save labels...", SaveClick),
            Btn("Add label", AddClick), Btn("Duplicate", DuplicateClick), Btn("Remove", RemoveClick), Btn("Clear all", ClearClick)));
        layout.Controls.Add(grid);
        layout.Controls.Add(Row(Cap("Space between labels, mm"), gap, Cap("   Cutting lines"), cutLines));
        layout.Controls.Add(view);
        layout.Controls.Add(Row(print, status));
        Controls.Add(layout);

        grid.DefaultValuesNeeded += delegate(object o, DataGridViewRowEventArgs e) { Fill(e.Row, new LabelOptions()); };
        grid.CellValueChanged += delegate { UpdateStrip(); };
        grid.RowsRemoved += delegate { UpdateStrip(); };
        grid.CurrentCellDirtyStateChanged += delegate
        {
            // Text, bold and font show in the preview at once; numbers when the cell is left.
            string n = grid.CurrentCell == null ? "" : grid.CurrentCell.OwningColumn.Name;
            if (grid.IsCurrentCellDirty && (n == "bold" || n == "font")) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.EditingControlShowing += delegate(object o, DataGridViewEditingControlShowingEventArgs e)
        {
            e.Control.TextChanged -= EditTextChanged;
            if (e.Control is TextBox) e.Control.TextChanged += EditTextChanged;
        };
        grid.CellValidating += CheckCell;
        grid.DataError += delegate(object o, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
        grid.CurrentCellChanged += delegate { ShowCurrent(); };
        gap.ValueChanged += delegate
        {
            UpdateStrip();
            SaveSettings();
        };
        cutLines.SelectedIndexChanged += delegate
        {
            UpdateStrip();
            SaveSettings();
        };
        preview.Paint += PaintPreview;
        preview.Resize += delegate { SetScroll(); };
        scroll.ValueChanged += delegate { preview.Invalidate(); };
        print.Click += delegate { StartPrint(); };
        scan.Click += delegate { StartScan(); };
        connect.Click += delegate
        {
            if (printer != null) Disconnect("Disconnected");
            else StartConnect(null);
        };
        printers.SelectedIndexChanged += delegate
        {
            ShowConnection(null);
            SaveSettings();
        };
        watch.Tick += delegate
        {
            if (printer != null && busy == null && !printer.StillConnected()) Disconnect("The printer disconnected");
        };
        watch.Start();
        FormClosing += delegate(object o, FormClosingEventArgs e)
        {
            // Stopping in the middle of a job could leave the printer waiting or feeding.
            e.Cancel = printing && !Confirm("A print is still running, and stopping now could waste tape. Close anyway?");
            if (!e.Cancel)
            {
                watch.Stop();
                if (printer != null) printer.Dispose();
            }
        };
        ShowConnection(null);

        AddLabels(new[] { new LabelOptions { Text = "Hello" } });
    }

    CutLines Cut
    {
        get {
            return (CutLines)cutLines.SelectedIndex;
        }
    }

    static Label Cap(string t) { return new Label { Text = t, AutoSize = true }; }
    static Button Btn(string t, EventHandler h)
    {
        var b = new Button { Text = t, AutoSize = true };
        b.Click += h;
        return b;
    }
    static FlowLayoutPanel Row(params Control[] cs)
    {
        var p = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        foreach (var c in cs)
        {
            c.Anchor = AnchorStyles.Left;
            p.Controls.Add(c);
        }
        return p;
    }

    // ---- label list ----

    static void Fill(DataGridViewRow r, LabelOptions o)
    {
        string[] l = o.Lines();
        object[] v = { l[0], l[1], l[2], o.SizePercent, o.Bold, o.Font, o.LengthMm, o.Copies };
        for (int i = 0; i < v.Length; i++) r.Cells[i].Value = v[i];
    }

    LabelOptions Get(DataGridViewRow r)
    {
        var o = new LabelOptions();
        var t = new string[3];
        for (int i = 0; i < 3; i++)
        {
            t[i] = Convert.ToString(r.Cells[i].Value);
            if (editing != null && grid.CurrentCell == r.Cells[i]) t[i] = editing;
        }
        o.SetLines(t[0], t[1], t[2]);
        o.SizePercent = Num(r.Cells["size"].Value, 100);
        o.Bold = r.Cells["bold"].Value is bool && (bool)r.Cells["bold"].Value;
        o.Font = Convert.ToString(r.Cells["font"].Value);
        if (o.Font == "") o.Font = new LabelOptions().Font;
        o.LengthMm = Num(r.Cells["length"].Value, 0);
        o.Copies = Num(r.Cells["copies"].Value, 1);
        return o;
    }
    static int Num(object v, int standard)
    {
        int n;
        return int.TryParse(Convert.ToString(v), out n) ? n : standard;
    }

    void AddLabels(IEnumerable<LabelOptions> list)
    {
        loading = true;
        try
        {
            foreach (var o in list)
            {
                int i = grid.Rows.Add();
                Fill(grid.Rows[i], o);
            }
        }
        finally
        {
            loading = false;
        }
        UpdateStrip();
    }

    List<LabelOptions> AllLabels()
    {
        var all = new List<LabelOptions>();
        foreach (DataGridViewRow r in grid.Rows)
        {
            var o = Get(r);
            if (!o.IsEmpty) all.Add(o);
        }
        return all;
    }

    string editing;     // text being typed, not yet stored in the grid
    void EditTextChanged(object sender, EventArgs e)
    {
        if (grid.CurrentCell == null || grid.CurrentCell.ColumnIndex > 2) return;
        editing = ((Control)sender).Text;
        UpdateStrip();
        editing = null;
    }

    void CheckCell(object o, DataGridViewCellValidatingEventArgs e)
    {
        string n = grid.Columns[e.ColumnIndex].Name, v = Convert.ToString(e.FormattedValue).Trim();
        int min, max;
        if (n == "size")
        {
            min = LabelOptions.MinSize;
            max = LabelOptions.MaxSize;
        }
        else if (n == "length")
        {
            min = 0;
            max = LabelOptions.MaxLengthMm;
        }
        else if (n == "copies")
        {
            min = 1;
            max = LabelOptions.MaxCopies;
        }
        else return;
        int x;
        if (v == "" || (int.TryParse(v, out x) && x >= min && x <= max)) return;
        e.Cancel = true;
        status.Text = grid.Columns[e.ColumnIndex].HeaderText + " must be a whole number from " + min + " to " + max + ".";
    }

    void ImportClick(object s, EventArgs e)
    {
        using (var d = new OpenFileDialog { Filter = "CSV files|*.csv;*.txt;*.tsv|All files|*.*" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                ImportFile(d.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Nothing was imported", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    void BomClick(object s, EventArgs e)
    {
        using (var d = new OpenFileDialog { Title = "Import BOM", Filter = "BOM files (CSV)|*.csv;*.txt;*.tsv|All files|*.*" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                Bom bom = Bom.Load(d.FileName);
                if (bom.Rows.Count == 0) throw new Exception("The file contains no parts.");
                grid.EndEdit();
                using (var f = new BomForm(bom, AllLabels())) if (f.ShowDialog(this) == DialogResult.OK) AddImported(f.Labels());
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Nothing was imported", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // Adds the labels to the list. The untouched "Hello" example is replaced.
    public void ImportFile(string path)
    {
        var ignored = new List<string>();
        string text = CsvLabels.ReadText(path);
        if (Bom.LooksLikeBom(text)) throw new Exception("This looks like a BOM. Use Import BOM instead.");
        List<LabelOptions> list = CsvLabels.Parse(text, ignored);
        if (list.Count == 0) throw new Exception("The file contains no labels.");
        grid.EndEdit();
        AddImported(list);
        if (ignored.Count > 0) status.Text += " Ignored columns: " + string.Join(", ", ignored.ToArray());
    }

    public void AddImported(List<LabelOptions> list)
    {
        List<LabelOptions> now = AllLabels();
        if (now.Count == 1 && now[0].Key() == new LabelOptions { Text = "Hello" }.Key()) ClearRows();
        AddLabels(list);
        status.Text = "Imported " + list.Count + " labels. " + Summary();
    }

    void SaveClick(object s, EventArgs e)
    {
        if (!grid.EndEdit()) return;
        using (var d = new SaveFileDialog { Filter = "CSV files|*.csv", FileName = "labels.csv" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                File.WriteAllText(d.FileName, CsvLabels.Write(AllLabels()), new UTF8Encoding(true));
                status.Text = "Saved " + d.FileName;
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
            }
        }
    }

    void AddClick(object s, EventArgs e)
    {
        if (!grid.EndEdit()) return;
        // New labels take the look of the last one.
        var o = new LabelOptions();
        int n = grid.Rows.Count - 2;    // the last grid row is the empty "new" row
        if (n >= 0)
        {
            LabelOptions p = Get(grid.Rows[n]);
            o.SizePercent = p.SizePercent;
            o.Bold = p.Bold;
            o.Font = p.Font;
            o.LengthMm = p.LengthMm;
        }
        AddLabels(new[] { o });
        grid.CurrentCell = grid.Rows[grid.Rows.Count - 2].Cells[0];
        grid.Focus();
    }

    List<DataGridViewRow> Chosen()
    {
        var rows = new List<DataGridViewRow>();
        foreach (DataGridViewRow r in grid.Rows)
            if (!r.IsNewRow && (r.Selected || (grid.SelectedRows.Count == 0 && r == grid.CurrentRow))) rows.Add(r);
        return rows;
    }
    void DuplicateClick(object s, EventArgs e)
    {
        if (grid.EndEdit()) AddLabels(Chosen().ConvertAll(r => Get(r)));
    }
    void RemoveClick(object s, EventArgs e)
    {
        grid.CancelEdit();
        foreach (var r in Chosen()) grid.Rows.Remove(r);
    }
    void ClearClick(object s, EventArgs e)
    {
        if (AllLabels().Count > 1 && MessageBox.Show(this, "Remove all labels from the list?", "Clear all", MessageBoxButtons.OKCancel) != DialogResult.OK)
            return;
        ClearRows();
    }
    void ClearRows()
    {
        grid.CancelEdit();
        grid.Rows.Clear();
        UpdateStrip();
    }

    // ---- preview ----

    void UpdateStrip()
    {
        if (loading) return;
        var next = new Dictionary<string, Bitmap>();
        var list = new List<Bitmap>();
        var rows = new List<int>();
        string error = null;
        foreach (DataGridViewRow r in grid.Rows)
        {
            LabelOptions o = Get(r);
            if (o.IsEmpty) continue;
            string k = o.Key();
            Bitmap b;
            if (!next.TryGetValue(k, out b))
            {
                if (!cache.TryGetValue(k, out b))
                {
                    try
                    {
                        b = LabelRenderer.Render(o);
                    }
                    catch (Exception ex)
                    {
                        error = "Label " + (r.Index + 1) + ": " + ex.Message;
                        continue;
                    }
                }
                next[k] = b;
            }
            for (int i = 0; i < o.Copies; i++)
            {
                list.Add(b);
                rows.Add(r.Index);
            }
        }
        foreach (var old in cache)
            if (!next.ContainsKey(old.Key)) old.Value.Dispose();
        cache = next;
        labels = list;
        labelRow = rows;
        offsets = Strip.Offsets(labels, (int)gap.Value, Cut, out total);
        print.Enabled = Printer.PrintingAllowed && busy == null && error == null && labels.Count > 0 && total <= Strip.MaxRows;
        status.Text = error ?? Summary();
        SetScroll();
        preview.Invalidate();
    }

    string Summary()
    {
        if (labels.Count == 0) return "No labels";
        string s = (Printer.PrintingAllowed ? "" : "PRINTING LOCKED. ") + labels.Count + (labels.Count == 1 ? " label, " : " labels, ") +
            (total / LabelRenderer.DotsPerMm / 10).ToString("0.0") + " cm, plus about " + BlankEndsCm + " cm of blank ends";
        return total > Strip.MaxRows ? s + " - too long, the limit is 7.9 m per print" : s;
    }

    float Zoom
    {
        get {
            return Math.Max(0.2f, (preview.ClientSize.Height - 10) / (float)LabelRenderer.Head);
        }
    }

    void SetScroll()
    {
        int page = Math.Max(1, (int)(preview.ClientSize.Width / Zoom) - 10);
        scroll.Enabled = total > page;
        scroll.Maximum = Math.Max(0, total - 1);
        scroll.LargeChange = Math.Min(page, scroll.Maximum + 1);
        scroll.SmallChange = 40;
        int max = Math.Max(0, total - page);
        if (scroll.Value > max) scroll.Value = max;
    }

    void ShowCurrent()
    {
        if (loading || grid.CurrentRow == null) return;
        int i = labelRow.IndexOf(grid.CurrentRow.Index);
        if (i < 0 || !scroll.Enabled) return;
        scroll.Value = Math.Max(0, Math.Min(offsets[i] - 20, scroll.Maximum - scroll.LargeChange + 1));
    }

    void PaintPreview(object sender, PaintEventArgs e)
    {
        float z = Zoom;
        Graphics g = e.Graphics;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        for (int i = 0; i < labels.Count; i++)
        {
            float x = 5 + (offsets[i] - scroll.Value) * z;
            if (x > preview.ClientSize.Width) break;
            if (x + labels[i].Width * z < 0) continue;
            g.DrawImage(labels[i], new RectangleF(x, 5, labels[i].Width * z, LabelRenderer.Head * z), new RectangleF(0, 0, labels[i].Width, LabelRenderer.Head),
                GraphicsUnit.Pixel);
        }
        using (var pen = new Pen(Color.Black) { DashStyle = DashStyle.Dash }) foreach (int row in Strip.CutRows(labels, (int)gap.Value, Cut))
        {
            float x = 5 + (row - scroll.Value) * z;
            g.DrawLine(pen, x, 5, x, 5 + LabelRenderer.Head * z);
        }
    }

    // ---- connection ----

    public void ShowPrinters(List<PrinterId> found)
    {
        PrinterId old = printers.SelectedItem as PrinterId;
        printers.Items.Clear();
        foreach (var p in found) printers.Items.Add(p);
        int i = old == null ? -1 : found.FindIndex(p => p.Address == old.Address);
        if (i >= 0 || found.Count == 1) printers.SelectedIndex = Math.Max(i, 0);
        ShowConnection(found.Count > 1 && i < 0 ? found.Count + " printers found - pick one" : null);
    }

    public void ShowConnection(string message)
    {
        bool idle = busy == null;
        printers.Enabled = scan.Enabled = idle && printer == null;
        connect.Enabled = idle && (printer != null || printers.SelectedItem != null);
        connect.Text = printer != null ? "Disconnect" : "Connect";
        dot.ForeColor = printer != null ? Color.ForestGreen : idle ? Color.Gray : Color.DarkOrange;
        connection.Text = busy ??
            (printer != null ? "Connected, battery " + printer.Battery + "%"
                             : message ?? (printers.SelectedItem == null ? "Click Scan to find your printer" : "Not connected"));
    }

    // Runs slow work outside the window's thread. done gets the error, or null.
    void Work(string what, Action work, Action<Exception> done)
    {
        busy = what;
        print.Enabled = false;
        ShowConnection(null);
        var t = new Thread(delegate() {
            Exception error = null;
            try
            {
                work();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            Ui(delegate {
                busy = null;
                done(error);
            });
        });
        t.IsBackground = true;
        t.Start();
    }

    void StartScan()
    {
        if (busy != null || printer != null) return;
        List<PrinterId> found = null;
        Work("Scanning, about 10 seconds...", delegate { found = BtFinder.Scan(); },
            delegate(Exception error) {
                UpdateStrip();
                if (error != null) ShowConnection("Scanning failed: " + error.Message);
                else if (found.Count == 0) ShowConnection("No P3100D found. Is it switched on, and not connected to a phone?");
                else ShowPrinters(found);
            });
    }

    // then is called when the connection is open.
    void StartConnect(Action then)
    {
        var id = printers.SelectedItem as PrinterId;
        if (busy != null || printer != null || id == null) return;
        Printer p = null;
        Work("Connecting...", delegate { p = new Printer(id); },
            delegate(Exception error) {
                printer = p;
                UpdateStrip();
                ShowConnection(error == null ? null : error.Message);
                if (error != null)
                {
                    if (then != null) status.Text = LastResult = "Not printed: " + error.Message;
                }
                else if (then != null) then();
            });
    }

    void Disconnect(string message)
    {
        if (busy != null || printer == null) return;
        printer.Dispose();
        printer = null;
        ShowConnection(message);
    }

    // ---- printing ----

    public const int AskFromCm = 30;

    // The question to ask before printing, or null when no question is needed.
    public static string PrintQuestion(int labelCount, int rows, PrinterId id)
    {
        double cm = rows / LabelRenderer.DotsPerMm / 10 + BlankEndsCm;
        string q = "";
        if (!id.Tested) q += "This program has only been tested with the P3100D, not with the " + id.Name + ". It could waste tape.\n\n";
        if (cm >= AskFromCm) q += "This is a long strip.\n\n";
        return q == "" ? null : q + "Print " + labelCount + (labelCount == 1 ? " label" : " labels") + ", using about " + cm.ToString("0") + " cm of tape?";
    }
    const int BlankEndsCm = 5;

    public void StartPrint()
    {
        if (!Printer.PrintingAllowed)
        {
            status.Text = LastResult = Printer.LockedText;
            return;
        }
        if (busy != null || !grid.EndEdit()) return;
        UpdateStrip();
        if (!print.Enabled) return;
        var id = printer != null ? printer.Id : printers.SelectedItem as PrinterId;
        if (id == null)
        {
            status.Text = LastResult = "Click Scan and pick your printer first.";
            return;
        }
        byte[] strip;
        try
        {
            strip = Strip.Build(labels, (int)gap.Value, Cut);
        }
        catch (Exception ex)
        {
            status.Text = LastResult = ex.Message;
            return;
        }
        string question = PrintQuestion(labels.Count, total, id);
        if (question != null && !Confirm(question))
        {
            status.Text = LastResult = "Not printed";
            return;
        }
        LastResult = null;
        if (printer != null) Send(strip);
        else StartConnect(delegate { Send(strip); });
    }

    void Send(byte[] strip)
    {
        printing = true;
        Work("Printing...", delegate { printer.Print(strip, Say); },
            delegate(Exception error) {
                printing = false;
                UpdateStrip();
                if (!printer.StillConnected()) Disconnect("The printer disconnected");
                else ShowConnection(null);
                status.Text = LastResult = error == null ? "Printed"
                    : error is SocketException           ? "The connection was lost while printing. If tape is still coming out, switch the printer off now!"
                                                         : error.Message;
            });
    }

    void Say(string m)
    {
        Ui(delegate { status.Text = m; });
    }
    void Ui(MethodInvoker a)
    {
        try
        {
            BeginInvoke(a);
        }
        catch (InvalidOperationException)
        {
        }
    }

    // ---- settings ----

    void LoadSettings()
    {
        Dictionary<string, string> d = Settings.Load();
        string v;
        int n;
        if (d.TryGetValue("gap", out v) && int.TryParse(v, out n) && n >= gap.Minimum && n <= gap.Maximum) gap.Value = n;
        if (d.TryGetValue("cutlines", out v) && int.TryParse(v, out n) && n >= 0 && n <= 2) cutLines.SelectedIndex = n;
        if (d.TryGetValue("printer", out v))
        {
            PrinterId id = PrinterId.Load(v);
            if (id != null)
            {
                printers.Items.Add(id);
                printers.SelectedIndex = 0;
            }
        }
    }

    void SaveSettings()
    {
        var d = new Dictionary<string, string>();
        d["gap"] = ((int)gap.Value).ToString();
        d["cutlines"] = cutLines.SelectedIndex.ToString();
        var id = printers.SelectedItem as PrinterId;
        if (id != null) d["printer"] = id.Save();
        Settings.Save(d);
    }
}

static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    [STAThread]
    static void Main()
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
