using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Session Palette")]
[assembly: AssemblyProduct("Session Palette")]
[assembly: AssemblyDescription("Tray switcher for Claude Code sessions in the Claude desktop app")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

enum Stage { NeedsYou, Running, Error, Review, Done }

class PlanItem { public string Text, Status; }

class Artifact { public string Title, Url; }

class Session
{
    public string Id, CliId, Title, Project, Cwd, WrapDescription, WrapNeedsUser;
    public string SummaryCategory, SummaryDetail, SummaryAction;
    public bool SummaryFresh, Interrupted, CutShort, IsArchived, IsStarred, IsRemote;
    public string Error;
    public long ErrorAt, LastTurnAt, LastActivity, LastFocused, CreatedAt;
    public string MetaBranch, WorktreePath, GitAnchor, Model, Effort, Mode, ParentId, ParentTitle;
    public List<Artifact> Artifacts = new List<Artifact>();
    public int Turns;
    public DateTime FileTime;
    public long FileLength;

    // Filled on every load from the transcript and the classifier.
    public Stage Stage;
    public string StageDetail = "", Recap = "", Ask = "", Branch, GitDir;
    public bool Unread, HasTranscript, InTurn;
    public long Answered;
    public long Activity;
    public List<PlanItem> Plan;
    public int PlanDone, PlanCurrent = -1;
    public List<Session> Children = new List<Session>();

    public Session Snapshot()
    {
        var copy = (Session)MemberwiseClone();
        copy.Children = new List<Session>();
        return copy;
    }

    public string RowDetail()
    {
        if (Stage == Stage.Running && Plan != null && Plan.Count > 0)
            return PlanStep() + " · " + (PlanCurrent >= 0 ? Plan[PlanCurrent].Text : "finishing");
        if (Stage == Stage.Done) return Recap;
        return StageDetail;
    }

    public string PlanStep()
    {
        if (Plan == null) return "";
        int step = PlanCurrent >= 0 ? PlanCurrent + 1 : PlanDone;
        return step + "/" + Plan.Count;
    }
}

static class Native
{
    public const int WH_KEYBOARD_LL = 13, WM_KEYUP = 0x101, WM_SYSKEYUP = 0x105, VK_CONTROL = 0x11;
    public const uint LLKHF_EXTENDED = 0x1, LLKHF_ALTDOWN = 0x20, KEYEVENTF_KEYUP = 0x2;
    public const byte VK_UNASSIGNED = 0xE8, VK_F24 = 0x87;
    public const int WM_HOTKEY = 0x312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2;
    public const int VK_RMENU = 0xA5;
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyInfo { public uint Vk, Scan, Flags, Time; public UIntPtr Extra; }

    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public const int EM_SETCUEBANNER = 0x1501, DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);
}

static class IconNative
{
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr handle);
}

static class Theme
{
    public static readonly Color Back = Color.FromArgb(31, 30, 29);
    public static readonly Color Panel = Color.FromArgb(37, 36, 34);
    public static readonly Color Border = Color.FromArgb(62, 60, 57);
    public static readonly Color Selected = Color.FromArgb(48, 46, 44);
    public static readonly Color Hover = Color.FromArgb(41, 40, 38);
    public static readonly Color Text = Color.FromArgb(236, 234, 228);
    public static readonly Color Dim = Color.FromArgb(150, 147, 139);
    public static readonly Color Faint = Color.FromArgb(105, 102, 96);
    public static readonly Color Accent = Color.FromArgb(217, 119, 87);
    public static readonly Color Active = Color.FromArgb(112, 190, 120);

    static readonly Color[] ProjectTones =
    {
        Color.FromArgb(214, 140, 110), Color.FromArgb(205, 172, 98), Color.FromArgb(145, 184, 120), Color.FromArgb(98, 178, 170),
        Color.FromArgb(122, 158, 214), Color.FromArgb(168, 138, 210), Color.FromArgb(208, 128, 162), Color.FromArgb(172, 182, 96),
    };

    public static Color StageColor(Stage stage)
    {
        switch (stage)
        {
            case Stage.Running: return Color.FromArgb(0xD9, 0x77, 0x57);
            case Stage.NeedsYou: return Color.FromArgb(0xE5, 0xA9, 0x3B);
            case Stage.Error: return Color.FromArgb(0xE0, 0x6C, 0x6C);
            case Stage.Review: return Color.FromArgb(0x6F, 0xA8, 0xDC);
            default: return Color.FromArgb(0x70, 0xBE, 0x78);
        }
    }

    public static string StageLabel(Stage stage)
    {
        switch (stage)
        {
            case Stage.Running: return "Running";
            case Stage.NeedsYou: return "Needs you";
            case Stage.Error: return "Error";
            case Stage.Review: return "Review";
            default: return "Done";
        }
    }

    public static Color ProjectColor(string project)
    {
        uint hash = 2166136261;
        foreach (char c in (project ?? "").ToLowerInvariant()) { hash ^= c; hash *= 16777619; }
        return ProjectTones[hash % (uint)ProjectTones.Length];
    }

    public static Color Blend(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static readonly string FontFamily = PickFamily();

    static string PickFamily()
    {
        try
        {
            using (var fonts = new InstalledFontCollection())
                if (fonts.Families.Any(f => f.Name == "Segoe UI Variable Text")) return "Segoe UI Variable Text";
        }
        catch (Exception) { }
        return "Segoe UI";
    }

    public static Font Font(float size, FontStyle style)
    {
        return new Font(FontFamily, size, style);
    }

    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        int d = Math.Max(1, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(Graphics g, Rectangle r, int radius, Color color)
    {
        using (var path = Rounded(r, radius))
        using (var brush = new SolidBrush(color))
            g.FillPath(brush, path);
    }

    public static void DrawStageIcon(Graphics g, Stage stage, RectangleF r, float phase)
    {
        Color color = StageColor(stage);
        float w = r.Width;
        switch (stage)
        {
            case Stage.Running:
                using (var track = new Pen(Color.FromArgb(70, color), w / 7f))
                using (var arc = new Pen(color, w / 7f))
                {
                    RectangleF ring = RectangleF.Inflate(r, -w / 7f, -w / 7f);
                    arc.StartCap = arc.EndCap = LineCap.Round;
                    g.DrawEllipse(track, ring);
                    g.DrawArc(arc, ring, phase * 360f - 90f, 110f);
                }
                break;
            case Stage.NeedsYou:
                using (var brush = new SolidBrush(color)) g.FillEllipse(brush, RectangleF.Inflate(r, -w / 14f, -w / 14f));
                using (var mark = new Pen(Back, w / 7.5f))
                {
                    mark.StartCap = mark.EndCap = LineCap.Round;
                    float cx = r.X + w / 2f;
                    g.DrawLine(mark, cx, r.Y + w * 0.27f, cx, r.Y + w * 0.55f);
                    g.DrawLine(mark, cx, r.Y + w * 0.73f, cx, r.Y + w * 0.735f);
                }
                break;
            case Stage.Error:
                using (var brush = new SolidBrush(color)) g.FillEllipse(brush, RectangleF.Inflate(r, -w / 14f, -w / 14f));
                using (var mark = new Pen(Back, w / 8f))
                {
                    mark.StartCap = mark.EndCap = LineCap.Round;
                    float a = w * 0.33f, b = w * 0.67f;
                    g.DrawLine(mark, r.X + a, r.Y + a, r.X + b, r.Y + b);
                    g.DrawLine(mark, r.X + b, r.Y + a, r.X + a, r.Y + b);
                }
                break;
            case Stage.Review:
                using (var brush = new SolidBrush(color))
                {
                    float cx = r.X + w / 2f, cy = r.Y + w / 2f, d = w * 0.38f;
                    g.FillPolygon(brush, new[] { new PointF(cx, cy - d), new PointF(cx + d, cy), new PointF(cx, cy + d), new PointF(cx - d, cy) });
                }
                break;
            default:
                using (var pen = new Pen(color, w / 7.5f))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new[] { new PointF(r.X + w * 0.2f, r.Y + w * 0.53f), new PointF(r.X + w * 0.42f, r.Y + w * 0.74f), new PointF(r.X + w * 0.82f, r.Y + w * 0.3f) });
                }
                break;
        }
    }

    public static void DrawPlanGlyph(Graphics g, string status, RectangleF r, float phase)
    {
        float w = r.Width;
        if (status == "completed")
        {
            using (var pen = new Pen(Blend(StageColor(Stage.Done), Back, 0.25f), w / 7.5f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.DrawLines(pen, new[] { new PointF(r.X + w * 0.2f, r.Y + w * 0.53f), new PointF(r.X + w * 0.42f, r.Y + w * 0.74f), new PointF(r.X + w * 0.82f, r.Y + w * 0.3f) });
            }
        }
        else if (status == "in_progress") DrawStageIcon(g, Stage.Running, r, phase);
        else
            using (var pen = new Pen(Faint, w / 9f))
                g.DrawEllipse(pen, RectangleF.Inflate(r, -w / 5f, -w / 5f));
    }

    public static string Ago(long at)
    {
        if (at <= 0) return "";
        long minutes = (Now() - at) / 60000;
        if (minutes < 1) return "now";
        if (minutes < 60) return minutes + "m";
        if (minutes < 1440) return (minutes / 60) + "h";
        return (minutes / 1440) + "d";
    }

    public static string Duration(long ms)
    {
        long minutes = Math.Max(0, ms) / 60000;
        if (minutes < 1) return "<1 min";
        if (minutes < 60) return minutes + " min";
        return (minutes / 60) + " h " + (minutes % 60) + " min";
    }

    public static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
}

static class Json
{
    public static object Get(Dictionary<string, object> map, string key)
    {
        object value;
        return map != null && map.TryGetValue(key, out value) ? value : null;
    }

    public static string Str(Dictionary<string, object> map, string key)
    {
        return Get(map, key) as string;
    }

    public static long Long(Dictionary<string, object> map, string key)
    {
        object value = Get(map, key);
        if (value == null) return 0;
        try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); }
        catch (Exception) { return 0; }
    }

    public static Dictionary<string, object> Map(Dictionary<string, object> map, string key)
    {
        return Get(map, key) as Dictionary<string, object>;
    }

    public static IEnumerable<object> List(object value)
    {
        var list = value as IEnumerable;
        if (list == null || value is string) yield break;
        foreach (object item in list) yield return item;
    }

    // Deserializes only the wanted top-level keys; the rest of the object is skipped without parsing.
    public static Dictionary<string, object> ParseSelected(string text, HashSet<string> keys, JavaScriptSerializer json)
    {
        int i = Space(text, 0);
        if (i >= text.Length || text[i] != '{') return null;
        i++;
        var result = new Dictionary<string, object>();
        while (true)
        {
            i = Space(text, i);
            if (i >= text.Length) return null;
            if (text[i] == '}') return result;
            if (text[i] != '"') return null;
            int keyStart = i;
            i = SkipString(text, i);
            string key = text.Substring(keyStart + 1, i - keyStart - 2);
            i = Space(text, i);
            if (i >= text.Length || text[i] != ':') return null;
            i = Space(text, i + 1);
            int valueStart = i;
            i = SkipValue(text, i);
            if (keys.Contains(key)) result[key] = json.DeserializeObject(text.Substring(valueStart, i - valueStart));
            i = Space(text, i);
            if (i < text.Length && text[i] == ',') i++;
        }
    }

    static int Space(string text, int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        return i;
    }

    static int SkipString(string text, int i)
    {
        for (i++; i < text.Length; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') return i + 1;
        }
        return text.Length;
    }

    static int SkipValue(string text, int i)
    {
        if (i >= text.Length) return i;
        char c = text[i];
        if (c == '"') return SkipString(text, i);
        if (c == '{' || c == '[')
        {
            int depth = 0;
            while (i < text.Length)
            {
                c = text[i];
                if (c == '"') { i = SkipString(text, i); continue; }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') { depth--; if (depth == 0) return i + 1; }
                i++;
            }
            return i;
        }
        while (i < text.Length && text[i] != ',' && text[i] != '}' && text[i] != ']' && !char.IsWhiteSpace(text[i])) i++;
        return i;
    }

    public static long Time(Dictionary<string, object> map, string key)
    {
        string text = Str(map, key);
        DateTime parsed;
        if (text == null || !DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed)) return 0;
        return new DateTimeOffset(parsed.ToUniversalTime()).ToUnixTimeMilliseconds();
    }
}

class TranscriptState
{
    public long Length;
    public DateTime Mtime;
    public bool InTurn, Found;
    public List<PlanItem> Plan;
    public string WrapRecap, WrapAsk;
    public long WrapAt, LastEntryAt;
}

class TranscriptReader
{
    const int Chunk = 256 * 1024;
    const long ScanLimit = 8L * 1024 * 1024;
    const int MaxLine = 4 * 1024 * 1024;
    const string PlanTool = "mcp__ccd_turn__update_plan", WrapTool = "mcp__ccd_turn__wrap_up";

    readonly Dictionary<string, string> index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TranscriptState> cache = new Dictionary<string, TranscriptState>(StringComparer.OrdinalIgnoreCase);
    long indexedAt = -1;
    public int Scanned;

    static string ProjectsRoot()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
    }

    void BuildIndex()
    {
        indexedAt = Theme.Now();
        index.Clear();
        string root = ProjectsRoot();
        if (!Directory.Exists(root)) return;
        foreach (string path in Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories))
        {
            if (path.IndexOf("\\subagents\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            index[Path.GetFileNameWithoutExtension(path)] = path;
        }
    }

    string Find(string id, string cwd)
    {
        string path;
        if (index.TryGetValue(id, out path) && File.Exists(path)) return path;
        if (!string.IsNullOrEmpty(cwd))
        {
            // The CLI names the project folder after cwd with every non-alphanumeric character replaced by "-".
            var folder = new StringBuilder(cwd.Length);
            foreach (char c in cwd) folder.Append(c < 128 && char.IsLetterOrDigit(c) ? c : '-');
            path = Path.Combine(ProjectsRoot(), folder.ToString(), id + ".jsonl");
            if (File.Exists(path)) { index[id] = path; return path; }
        }
        if (indexedAt < 0 || Theme.Now() - indexedAt > 30000)
        {
            BuildIndex();
            if (index.TryGetValue(id, out path)) return path;
        }
        return null;
    }

    public TranscriptState Read(string id, string cwd)
    {
        if (string.IsNullOrEmpty(id)) return null;
        string path;
        lock (index) path = Find(id, cwd);
        if (path == null) return null;
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        TranscriptState known;
        lock (cache)
            if (cache.TryGetValue(path, out known) && known.Length == info.Length && known.Mtime == info.LastWriteTimeUtc) return known;
        TranscriptState state = Scan(path, info);
        lock (cache) cache[path] = state;
        return state;
    }

    static bool IsServiceLine(string line)
    {
        if (!line.StartsWith("{\"type\":\"", StringComparison.Ordinal)) return false;
        return !(line.StartsWith("{\"type\":\"user\"", StringComparison.Ordinal)
            || line.StartsWith("{\"type\":\"assistant\"", StringComparison.Ordinal)
            || line.StartsWith("{\"type\":\"system\"", StringComparison.Ordinal));
    }

    TranscriptState Scan(string path, FileInfo info)
    {
        Interlocked.Increment(ref Scanned);
        var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var state = new TranscriptState { Length = info.Length, Mtime = info.LastWriteTimeUtc, Found = true };
        var calls = new List<Dictionary<string, object>>();
        bool decided = false, hasBase = false, closed = false, seenTurnTool = false;
        try
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                foreach (string line in LinesBackward(stream, ScanLimit, Chunk))
                {
                    if (IsServiceLine(line)) continue;
                    bool hasTool = line.IndexOf("mcp__ccd_turn__", StringComparison.Ordinal) >= 0;
                    if (decided && !hasTool) continue;
                    Dictionary<string, object> entry;
                    try { entry = json.DeserializeObject(line) as Dictionary<string, object>; }
                    catch (Exception) { continue; }
                    if (entry == null || Equals(Json.Get(entry, "isSidechain"), true)) continue;
                    string type = Json.Str(entry, "type");
                    if (!decided)
                    {
                        int verdict = TurnVerdict(type, entry);
                        if (verdict != 0)
                        {
                            decided = true;
                            state.InTurn = verdict > 0;
                            state.LastEntryAt = Json.Time(entry, "timestamp");
                        }
                    }
                    if (!hasTool || type != "assistant") continue;
                    var message = Json.Map(entry, "message");
                    var blocks = Json.List(Json.Get(message, "content")).ToList();
                    for (int i = blocks.Count - 1; i >= 0 && !hasBase; i--)
                    {
                        var block = blocks[i] as Dictionary<string, object>;
                        if (block == null || Json.Str(block, "type") != "tool_use") continue;
                        string name = Json.Str(block, "name");
                        var input = Json.Map(block, "input");
                        if (input == null) continue;
                        if (name == WrapTool)
                        {
                            if (!seenTurnTool) closed = true;
                            seenTurnTool = true;
                            if (state.WrapAt == 0)
                            {
                                state.WrapAt = Math.Max(1, Json.Time(entry, "timestamp"));
                                state.WrapRecap = Json.Str(input, "recap");
                                state.WrapAsk = Json.Str(input, "ask");
                            }
                        }
                        else if (name == PlanTool)
                        {
                            seenTurnTool = true;
                            calls.Add(input);
                            if (Json.Get(input, "items") != null) hasBase = true;
                        }
                    }
                    if (decided && hasBase) break;
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (hasBase) state.Plan = BuildPlan(calls, closed);
        return state;
    }

    // 1 = a turn is in progress, -1 = the turn ended, 0 = entry says nothing about it.
    static int TurnVerdict(string type, Dictionary<string, object> entry)
    {
        if (type == "system")
        {
            string subtype = Json.Str(entry, "subtype");
            return subtype == "stop_hook_summary" || subtype == "turn_duration" ? -1 : 0;
        }
        var message = Json.Map(entry, "message");
        if (type == "assistant")
        {
            string reason = Json.Str(message, "stop_reason");
            return reason == "end_turn" || reason == "stop_sequence" || reason == "refusal" ? -1 : 1;
        }
        if (type == "user")
        {
            string text = Json.Get(message, "content") as string;
            if (text == null)
                foreach (object item in Json.List(Json.Get(message, "content")))
                {
                    var block = item as Dictionary<string, object>;
                    if (block != null && Json.Str(block, "type") == "text") { text = Json.Str(block, "text"); break; }
                }
            if (text != null)
            {
                if (text.StartsWith("[Request interrupted", StringComparison.Ordinal)) return -1;
                if (text.StartsWith("<local-command", StringComparison.Ordinal) || text.StartsWith("<command-name>", StringComparison.Ordinal)) return 0;
            }
            return 1;
        }
        return 0;
    }

    static List<PlanItem> BuildPlan(List<Dictionary<string, object>> newestFirst, bool closed)
    {
        var items = new List<PlanItem>();
        foreach (object raw in Json.List(Json.Get(newestFirst[newestFirst.Count - 1], "items")))
        {
            var item = raw as Dictionary<string, object>;
            if (item == null) continue;
            items.Add(new PlanItem { Text = Json.Str(item, "content") ?? "", Status = Json.Str(item, "status") ?? "pending" });
        }
        for (int i = newestFirst.Count - 2; i >= 0; i--)
        {
            var call = newestFirst[i];
            foreach (object number in Json.List(Json.Get(call, "done"))) SetStatus(items, number, "completed");
            if (Equals(Json.Get(call, "advance"), true))
            {
                int current = items.FindIndex(p => p.Status == "in_progress");
                if (current >= 0) items[current].Status = "completed";
                int next = items.FindIndex(Math.Max(0, current), p => p.Status == "pending");
                if (next < 0) next = items.FindIndex(p => p.Status == "pending");
                if (next >= 0) items[next].Status = "in_progress";
            }
            if (Json.Get(call, "start") != null)
            {
                foreach (PlanItem p in items) if (p.Status == "in_progress") p.Status = "completed";
                SetStatus(items, Json.Get(call, "start"), "in_progress");
            }
        }
        if (closed) foreach (PlanItem p in items) p.Status = "completed";
        return items;
    }

    static void SetStatus(List<PlanItem> items, object number, string status)
    {
        int n;
        try { n = Convert.ToInt32(number, CultureInfo.InvariantCulture); }
        catch (Exception) { return; }
        if (n >= 1 && n <= items.Count) items[n - 1].Status = status;
    }

    // Complete lines from the end of the file backward; lines longer than MaxLine are skipped.
    static IEnumerable<string> LinesBackward(FileStream stream, long maxBytes, int chunk)
    {
        long stop = Math.Max(0, stream.Length - maxBytes), pos = stream.Length;
        var pending = new List<byte[]>();
        long pendingLength = 0;
        bool skipping = false;
        var buffer = new byte[chunk];
        while (pos > stop)
        {
            int count = (int)Math.Min(chunk, pos - stop);
            pos -= count;
            stream.Position = pos;
            int read = 0;
            while (read < count)
            {
                int got = stream.Read(buffer, read, count - read);
                if (got <= 0) yield break;
                read += got;
            }
            int end = count;
            for (int i = count - 1; i >= 0; i--)
            {
                if (buffer[i] != (byte)'\n') continue;
                string line = skipping ? null : Assemble(buffer, i + 1, end, pending);
                pending.Clear();
                pendingLength = 0;
                skipping = false;
                end = i;
                if (!string.IsNullOrEmpty(line)) yield return line;
            }
            if (end > 0 && !skipping)
            {
                pendingLength += end;
                if (pendingLength > MaxLine) { skipping = true; pending.Clear(); }
                else
                {
                    var piece = new byte[end];
                    Buffer.BlockCopy(buffer, 0, piece, 0, end);
                    pending.Insert(0, piece);
                }
            }
        }
        if (pos == 0 && !skipping && pending.Count > 0)
        {
            string first = Assemble(new byte[0], 0, 0, pending);
            if (!string.IsNullOrEmpty(first)) yield return first;
        }
    }

    static string Assemble(byte[] buffer, int start, int end, List<byte[]> pending)
    {
        int total = end - start;
        foreach (byte[] piece in pending) total += piece.Length;
        if (total <= 0) return null;
        var bytes = new byte[total];
        Buffer.BlockCopy(buffer, start, bytes, 0, end - start);
        int offset = end - start;
        foreach (byte[] piece in pending) { Buffer.BlockCopy(piece, 0, bytes, offset, piece.Length); offset += piece.Length; }
        return Encoding.UTF8.GetString(bytes).TrimEnd('\r');
    }
}

class GitStatus
{
    public string Branch;
    public int Ahead, Behind, Changed;
    public bool HasUpstream, Ok;
    public long At;
}

static class GitInfo
{
    static readonly Dictionary<string, KeyValuePair<long, string>> heads = new Dictionary<string, KeyValuePair<long, string>>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, GitStatus> statuses = new Dictionary<string, GitStatus>(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly object gate = new object();

    public static string FindDir(Session s)
    {
        if (s.IsRemote) return null;
        if (!string.IsNullOrEmpty(s.WorktreePath) && Exists(s.WorktreePath)) return s.WorktreePath;
        if (!string.IsNullOrEmpty(s.Cwd) && Exists(s.Cwd)) return s.Cwd;
        if (!string.IsNullOrEmpty(s.GitAnchor) && Exists(s.GitAnchor)) return s.GitAnchor;
        return null;
    }

    static bool Exists(string dir)
    {
        try { return Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")); }
        catch (Exception) { return false; }
    }

    // Reads the branch from HEAD without starting git; worktrees keep a "gitdir:" pointer in a .git file.
    public static string Head(string dir)
    {
        long now = Theme.Now();
        lock (gate)
        {
            KeyValuePair<long, string> known;
            if (heads.TryGetValue(dir, out known) && now - known.Key < 30000) return known.Value;
        }
        string branch = null;
        try
        {
            string git = Path.Combine(dir, ".git");
            string headFile = Path.Combine(git, "HEAD");
            if (File.Exists(git))
            {
                string pointer = File.ReadAllText(git).Trim();
                if (pointer.StartsWith("gitdir:")) headFile = Path.Combine(Path.GetFullPath(Path.Combine(dir, pointer.Substring(7).Trim())), "HEAD");
            }
            string head = File.ReadAllText(headFile).Trim();
            if (head.StartsWith("ref: refs/heads/")) branch = head.Substring(16);
            else if (head.Length >= 7) branch = head.Substring(0, 7);
        }
        catch (Exception) { }
        lock (gate) heads[dir] = new KeyValuePair<long, string>(now, branch);
        return branch;
    }

    public static GitStatus Cached(string dir)
    {
        if (dir == null) return null;
        lock (gate)
        {
            GitStatus known;
            return statuses.TryGetValue(dir, out known) ? known : null;
        }
    }

    public static void Request(string dir, Action done)
    {
        if (dir == null) return;
        lock (gate)
        {
            GitStatus known;
            if (statuses.TryGetValue(dir, out known) && Theme.Now() - known.At < 30000) return;
            if (!running.Add(dir)) return;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            GitStatus status = Run(dir);
            lock (gate) { statuses[dir] = status; running.Remove(dir); }
            if (done != null) done();
        });
    }

    public static GitStatus Run(string dir)
    {
        var status = new GitStatus { At = Theme.Now() };
        try
        {
            var info = new ProcessStartInfo("git", "-C \"" + dir + "\" status --porcelain=v2 --branch")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using (var process = Process.Start(info))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(2000))
                {
                    try { process.Kill(); } catch (Exception) { }
                    return status;
                }
                foreach (string line in output.Result.Split('\n'))
                {
                    string l = line.TrimEnd('\r');
                    if (l.Length == 0) continue;
                    if (l.StartsWith("# branch.head ")) status.Branch = l.Substring(14);
                    else if (l.StartsWith("# branch.upstream ")) status.HasUpstream = true;
                    else if (l.StartsWith("# branch.ab "))
                    {
                        string[] parts = l.Substring(12).Split(' ');
                        if (parts.Length == 2)
                        {
                            int.TryParse(parts[0].TrimStart('+'), out status.Ahead);
                            int.TryParse(parts[1].TrimStart('-'), out status.Behind);
                        }
                    }
                    else if (!l.StartsWith("#")) status.Changed++;
                }
                status.Ok = process.ExitCode == 0;
            }
        }
        catch (Exception) { }
        return status;
    }
}

static class Classifier
{
    const long StallMs = 10 * 60 * 1000;

    public static void Classify(Session s, TranscriptState t, long now)
    {
        s.HasTranscript = t != null;
        s.InTurn = t != null && t.InTurn;
        s.Activity = s.LastActivity;
        if (t != null)
        {
            long written = new DateTimeOffset(t.Mtime).ToUnixTimeMilliseconds();
            if (written > s.Activity) s.Activity = written;
        }
        s.Unread = s.LastActivity > s.LastFocused + 5000;
        s.Answered = s.InTurn ? s.Activity : t != null && t.LastEntryAt > 0 ? t.LastEntryAt : s.LastActivity;

        s.Plan = t == null ? null : t.Plan;
        s.PlanDone = s.Plan == null ? 0 : s.Plan.Count(p => p.Status == "completed");
        s.PlanCurrent = s.Plan == null ? -1 : s.Plan.FindIndex(p => p.Status == "in_progress");

        bool wrapIsCurrent = t != null && t.WrapAt > 0 && t.WrapAt >= s.LastTurnAt;
        s.Recap = FirstOf(wrapIsCurrent ? t.WrapRecap : null, s.WrapDescription, s.SummaryFresh ? s.SummaryDetail : null, s.SummaryDetail);
        s.Ask = FirstOf(wrapIsCurrent ? t.WrapAsk : null, s.WrapNeedsUser);

        bool stalled = s.InTurn && now - s.Activity >= StallMs;
        if (s.InTurn && !stalled)
        {
            s.Stage = Stage.Running;
            s.StageDetail = "Working";
        }
        else if (s.Interrupted || !string.IsNullOrEmpty(s.Ask) || (s.SummaryFresh && s.SummaryCategory == "blocked"))
        {
            s.Stage = Stage.NeedsYou;
            s.StageDetail = FirstOf(s.Ask, s.SummaryCategory == "blocked" ? s.SummaryAction : null, s.Interrupted ? "Interrupted, waiting for you" : null, s.SummaryDetail);
        }
        else if (stalled || s.CutShort || (!string.IsNullOrEmpty(s.Error) && s.ErrorAt >= s.LastTurnAt))
        {
            s.Stage = Stage.Error;
            s.StageDetail = stalled ? "No activity for " + Theme.Duration(now - s.Activity) + ", turn did not finish"
                : FirstOf(s.Error, "Turn was cut short");
        }
        else if (s.SummaryFresh && s.SummaryCategory == "review_ready")
        {
            s.Stage = Stage.Review;
            s.StageDetail = FirstOf(s.SummaryDetail, s.Recap);
        }
        else
        {
            s.Stage = Stage.Done;
            s.StageDetail = s.Recap;
        }
        s.StageDetail = OneLine(s.StageDetail);
        s.Recap = OneLine(s.Recap);
    }

    static string FirstOf(params string[] values)
    {
        foreach (string v in values) if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        return "";
    }

    static string OneLine(string text)
    {
        return (text ?? "").Replace("\r", "").Replace('\n', ' ');
    }
}

class SessionStore
{
    readonly Dictionary<string, Session> cache = new Dictionary<string, Session>();
    public readonly TranscriptReader Transcripts = new TranscriptReader();

    static readonly HashSet<string> Fields = new HashSet<string>
    {
        "sessionId", "cliSessionId", "title", "cwd", "turnWrapUp", "postTurnSummary", "postTurnSummaryFor", "lastAssistantUuid",
        "sshConfig", "spawnedFrom", "gitAnchors", "interruptedAwaitingPerson", "lastTurnCutShort", "error", "errorAt",
        "lastTurnEdgeAt", "lastActivityAt", "lastFocusedAt", "createdAt", "isArchived", "isStarred", "branch", "worktreePath",
        "model", "effort", "permissionMode", "forkedFromSessionId", "completedTurns", "publishedArtifacts",
    };

    static IEnumerable<string> Roots()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string data = Path.Combine(local, "Claude-Data");
        if (Directory.Exists(data))
            foreach (string dir in Directory.GetDirectories(data, "claude_*"))
                yield return Path.Combine(dir, "claude-code-sessions");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude-code-sessions");
    }

    public List<Session> Load(long windowMs)
    {
        var seen = new HashSet<string>();
        var changed = new List<KeyValuePair<string, FileInfo>>();
        foreach (string root in Roots())
        {
            if (!Directory.Exists(root)) continue;
            foreach (string path in Directory.EnumerateFiles(root, "local_*.json", SearchOption.AllDirectories))
            {
                seen.Add(path);
                var info = new FileInfo(path);
                Session known;
                if (cache.TryGetValue(path, out known) && known.FileTime == info.LastWriteTimeUtc && known.FileLength == info.Length) continue;
                changed.Add(new KeyValuePair<string, FileInfo>(path, info));
            }
        }
        var parsed = new Session[changed.Count];
        System.Threading.Tasks.Parallel.For(0, changed.Count, i => parsed[i] = Parse(changed[i].Key, changed[i].Value));
        for (int i = 0; i < changed.Count; i++)
            if (parsed[i] != null) cache[changed[i].Key] = parsed[i];
        foreach (string gone in cache.Keys.Where(k => !seen.Contains(k)).ToList()) cache.Remove(gone);

        long now = Theme.Now();
        // The same session can exist under several app data folders; keep the freshest copy.
        var result = cache.Values.GroupBy(s => s.Id).Select(g => g.OrderByDescending(s => s.LastActivity).First())
            .Where(s => !s.IsArchived).Select(s => s.Snapshot()).ToList();
        System.Threading.Tasks.Parallel.ForEach(result, s =>
        {
            bool relevant = s.IsStarred || now - s.LastActivity < windowMs;
            TranscriptState t = relevant ? Transcripts.Read(s.CliId, s.IsRemote ? null : s.Cwd) : null;
            Classifier.Classify(s, t, now);
            if (relevant)
            {
                s.GitDir = GitInfo.FindDir(s);
                s.Branch = !string.IsNullOrEmpty(s.MetaBranch) ? s.MetaBranch : (s.GitDir == null ? null : GitInfo.Head(s.GitDir));
            }
        });
        var byId = result.ToDictionary(s => s.Id);
        foreach (Session s in result)
        {
            Session parent;
            if (s.ParentId != null && byId.TryGetValue(s.ParentId, out parent)) parent.Children.Add(s);
        }
        return result.OrderByDescending(s => s.Activity).ToList();
    }

    Session Parse(string path, FileInfo info)
    {
        try
        {
            string text;
            // The app may be writing the file; a partial read just fails and is retried next time.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                text = reader.ReadToEnd();
            var map = Json.ParseSelected(text, Fields, new JavaScriptSerializer { MaxJsonLength = int.MaxValue });
            if (map == null) return null;
            var wrapUp = Json.Map(map, "turnWrapUp");
            var summary = Json.Map(map, "postTurnSummary");
            var ssh = Json.Map(map, "sshConfig");
            var spawned = Json.Map(map, "spawnedFrom");
            string cwd = Json.Str(map, "cwd") ?? "";
            string sshHost = Json.Str(ssh, "sshHost");
            string summaryFor = Json.Str(map, "postTurnSummaryFor");
            string anchor = null;
            foreach (object item in Json.List(Json.Get(map, "gitAnchors")))
            {
                anchor = Json.Str(item as Dictionary<string, object>, "gitRoot");
                if (anchor != null) break;
            }
            var s = new Session
            {
                Id = Json.Str(map, "sessionId") ?? Path.GetFileNameWithoutExtension(path),
                CliId = Json.Str(map, "cliSessionId"),
                Title = Json.Str(map, "title") ?? "Untitled",
                Cwd = cwd,
                IsRemote = !string.IsNullOrEmpty(sshHost),
                Project = !string.IsNullOrEmpty(sshHost) ? sshHost.Substring(sshHost.IndexOf('@') + 1) : ProjectName(cwd),
                WrapDescription = Json.Str(wrapUp, "description"),
                WrapNeedsUser = Json.Str(wrapUp, "needsUser"),
                SummaryCategory = Json.Str(summary, "status_category"),
                SummaryDetail = Json.Str(summary, "status_detail"),
                SummaryAction = Json.Str(summary, "needs_action"),
                SummaryFresh = summary != null && summaryFor != null && summaryFor == Json.Str(map, "lastAssistantUuid"),
                Interrupted = Equals(Json.Get(map, "interruptedAwaitingPerson"), true),
                CutShort = Equals(Json.Get(map, "lastTurnCutShort"), true),
                Error = Json.Str(map, "error"),
                ErrorAt = Json.Long(map, "errorAt"),
                LastTurnAt = Json.Long(map, "lastTurnEdgeAt"),
                LastActivity = Json.Long(map, "lastActivityAt"),
                LastFocused = Json.Long(map, "lastFocusedAt"),
                CreatedAt = Json.Long(map, "createdAt"),
                IsArchived = Equals(Json.Get(map, "isArchived"), true),
                IsStarred = Equals(Json.Get(map, "isStarred"), true),
                MetaBranch = Json.Str(map, "branch"),
                WorktreePath = Json.Str(map, "worktreePath"),
                GitAnchor = anchor,
                Model = Json.Str(map, "model"),
                Effort = Json.Str(map, "effort"),
                Mode = Json.Str(map, "permissionMode"),
                ParentId = Json.Str(spawned, "sessionId") ?? Json.Str(map, "forkedFromSessionId"),
                ParentTitle = Json.Str(spawned, "title"),
                Turns = (int)Json.Long(map, "completedTurns"),
                FileTime = info.LastWriteTimeUtc,
                FileLength = info.Length,
            };
            foreach (object item in Json.List(Json.Get(map, "publishedArtifacts")))
            {
                var a = item as Dictionary<string, object>;
                string url = Json.Str(a, "url");
                if (url != null && url.StartsWith("https://")) s.Artifacts.Add(new Artifact { Url = url, Title = Json.Str(a, "title") ?? url });
            }
            return s;
        }
        catch (Exception) { return null; }
    }

    static string ProjectName(string cwd)
    {
        string[] parts = cwd.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        int worktree = Array.IndexOf(parts, ".claude");
        if (worktree > 0) return parts[worktree - 1];
        return parts.Length > 0 ? parts[parts.Length - 1] : "";
    }
}

class Entry
{
    public Session Session;
    public int Y, Height, Depth;
}

class RowList : Control
{
    public List<Entry> Entries = new List<Entry>();
    public int Selected = -1, RowHeight;
    public float Phase;
    int scroll;
    readonly float scale;
    public event Action Chosen, SelectionChanged;
    readonly Font titleFont, titleBold, detailFont, chipFont;

    public RowList(float scale)
    {
        this.scale = scale;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Back;
        titleFont = Theme.Font(10.25f, FontStyle.Regular);
        titleBold = Theme.Font(10.25f, FontStyle.Bold);
        detailFont = Theme.Font(8.75f, FontStyle.Regular);
        chipFont = Theme.Font(8.25f, FontStyle.Bold);
    }

    public Session Current { get { return Selected >= 0 && Selected < Entries.Count ? Entries[Selected].Session : null; } }

    public bool HasRunning { get { return Entries.Any(e => e.Session.Stage == Stage.Running); } }

    public void SetEntries(List<Entry> entries, string keepId, bool resetScroll)
    {
        string before = Current == null ? null : Current.Id;
        int y = 0;
        foreach (Entry e in entries)
        {
            e.Y = y;
            e.Height = RowHeight;
            y += e.Height;
        }
        Entries = entries;
        int found = keepId == null ? -1 : entries.FindIndex(e => e.Session.Id == keepId);
        Selected = found >= 0 ? found : entries.Count > 0 ? 0 : -1;
        if (resetScroll) scroll = 0;
        ClampScroll();
        Reveal();
        string after = Current == null ? null : Current.Id;
        if (before != after && SelectionChanged != null) SelectionChanged();
    }

    int ContentHeight { get { return Entries.Count == 0 ? 0 : Entries[Entries.Count - 1].Y + Entries[Entries.Count - 1].Height; } }

    void ClampScroll()
    {
        scroll = Math.Max(0, Math.Min(scroll, ContentHeight - Height));
    }

    public int Page { get { return Math.Max(1, Height / Math.Max(1, RowHeight) - 1); } }

    public void Step(int delta)
    {
        if (Entries.Count == 0) return;
        Select(Math.Max(0, Math.Min(Entries.Count - 1, Math.Max(0, Selected) + delta)));
    }

    public void Select(int index)
    {
        if (index < 0 || index >= Entries.Count) return;
        bool changed = index != Selected;
        Selected = index;
        Reveal();
        if (changed && SelectionChanged != null) SelectionChanged();
    }

    public void SelectNth(int n)
    {
        if (Entries.Count > 0) Select(Math.Max(0, Math.Min(Entries.Count - 1, n)));
    }

    void Reveal()
    {
        if (Selected >= 0 && Selected < Entries.Count)
        {
            Entry e = Entries[Selected];
            int top = e.Y;
            if (top < scroll) scroll = top;
            if (e.Y + e.Height > scroll + Height) scroll = e.Y + e.Height - Height;
            ClampScroll();
        }
        Invalidate();
    }

    int HitTest(int y)
    {
        int at = y + scroll;
        return Entries.FindIndex(e => at >= e.Y && at < e.Y + e.Height);
    }

    Point lastMouse;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        // Ignore synthetic moves that come from content scrolling under a still cursor.
        if (e.Location == lastMouse) return;
        lastMouse = e.Location;
        int index = HitTest(e.Y);
        if (index >= 0 && index != Selected) Select(index);
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        int index = HitTest(e.Y);
        if (index < 0) return;
        Select(index);
        if (Chosen != null) Chosen();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        scroll -= Math.Sign(e.Delta) * RowHeight;
        ClampScroll();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ClampScroll();
    }

    const TextFormatFlags Line = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.Left | TextFormatFlags.VerticalCenter;

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        if (Entries.Count == 0)
        {
            TextRenderer.DrawText(g, "No sessions match", titleFont, new Rectangle(0, 0, Width, RowHeight * 2), Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        for (int i = 0; i < Entries.Count; i++)
        {
            Entry entry = Entries[i];
            int y = entry.Y - scroll;
            if (y + entry.Height < 0 || y > Height) continue;
            DrawRow(g, entry.Session, y, i == Selected, entry.Depth);
        }
        if (ContentHeight > Height)
        {
            int track = Height, thumb = Math.Max((int)(24 * scale), track * Height / ContentHeight);
            int top = (track - thumb) * scroll / Math.Max(1, ContentHeight - Height);
            Theme.FillRounded(g, new Rectangle(Width - (int)(4 * scale), top, (int)(3 * scale), thumb), (int)(1.5f * scale), Theme.Border);
        }
    }

    // Yellow waits for you, blue is finished and not opened yet, no dot is idle.
    void DrawStatus(Graphics g, Session s, RectangleF r)
    {
        if (s.Stage == Stage.Running) { Theme.DrawStageIcon(g, Stage.Running, r, Phase); return; }
        Color? color = null;
        if (s.Stage == Stage.NeedsYou) color = Theme.StageColor(Stage.NeedsYou);
        else if (s.Stage == Stage.Error) color = Theme.StageColor(Stage.Error);
        else if (s.Unread) color = Theme.StageColor(Stage.Review);
        if (color == null) return;
        float d = r.Width * 0.62f;
        using (var brush = new SolidBrush(color.Value)) g.FillEllipse(brush, r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
    }

    void DrawRow(Graphics g, Session s, int y, bool selected, int depth)
    {
        int pad = (int)(12 * scale), h = RowHeight;
        if (selected) Theme.FillRounded(g, new Rectangle((int)(4 * scale), y + 1, Width - (int)(10 * scale), h - 2), (int)(8 * scale), Theme.Selected);

        int lineTop = y + (int)(7 * scale), lineHeight = (int)(21 * scale);
        int icon = (int)(15 * scale);
        int indent = (int)(26 * scale) * Math.Min(depth, 3);
        int iconX = pad + (int)(6 * scale) + indent;
        if (depth > 0)
            using (var pen = new Pen(Theme.Border, Math.Max(1, scale)))
            {
                int lx = iconX - (int)(13 * scale), mid = lineTop + lineHeight / 2;
                g.DrawLine(pen, lx, y, lx, mid);
                g.DrawLine(pen, lx, mid, iconX - (int)(4 * scale), mid);
            }
        DrawStatus(g, s, new RectangleF(iconX, lineTop + (lineHeight - icon) / 2f, icon, icon));
        int textLeft = iconX + icon + (int)(11 * scale);
        int right = Width - pad;

        string ago = Theme.Ago(s.Answered);
        int agoWidth = TextRenderer.MeasureText(g, ago, detailFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, ago, detailFont, new Rectangle(right - agoWidth, lineTop, agoWidth + 2, lineHeight), Theme.Dim, Line | TextFormatFlags.NoPadding);

        int titleLeft = textLeft;
        if (s.Project.Length > 0)
        {
            Color tone = Theme.ProjectColor(s.Project);
            string project = s.Project.Length > 18 ? s.Project.Substring(0, 17) + "…" : s.Project;
            int chipWidth = TextRenderer.MeasureText(g, project, chipFont, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(14 * scale);
            int chipHeight = (int)(19 * scale);
            var chip = new Rectangle(textLeft, lineTop + (lineHeight - chipHeight) / 2, chipWidth, chipHeight);
            Theme.FillRounded(g, chip, (int)(5 * scale), Theme.Blend(selected ? Theme.Selected : Theme.Back, tone, 0.32f));
            TextRenderer.DrawText(g, project, chipFont, chip, Theme.Blend(tone, Color.White, 0.35f), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            titleLeft = chip.Right + (int)(8 * scale);
        }

        TextRenderer.DrawText(g, s.Title, s.Unread ? titleBold : titleFont, new Rectangle(titleLeft, lineTop, Math.Max(10, right - agoWidth - (int)(10 * scale) - titleLeft), lineHeight), Theme.Text, Line);

        int secondTop = lineTop + lineHeight - (int)(1 * scale);
        int secondHeight = (int)(19 * scale);
        string detail = s.RowDetail();
        Color color = Theme.Dim;
        if (s.Stage == Stage.NeedsYou) color = Theme.Blend(Theme.StageColor(Stage.NeedsYou), Theme.Text, 0.35f);
        else if (s.Stage == Stage.Error) color = Theme.Blend(Theme.StageColor(Stage.Error), Theme.Text, 0.3f);
        int detailLeft = textLeft;
        if (s.Stage == Stage.Running && s.Plan != null && s.Plan.Count > 0)
        {
            string step = s.PlanStep();
            int stepWidth = TextRenderer.MeasureText(g, step, detailFont, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, step, detailFont, new Rectangle(textLeft, secondTop, stepWidth + 2, secondHeight), Theme.Accent, Line | TextFormatFlags.NoPadding);
            detailLeft = textLeft + stepWidth + (int)(6 * scale);
            detail = s.PlanCurrent >= 0 ? s.Plan[s.PlanCurrent].Text : "Finishing";
            color = Theme.Blend(Theme.Dim, Theme.Text, 0.45f);
        }
        if (string.IsNullOrEmpty(detail)) { detail = Theme.StageLabel(s.Stage); color = Theme.Faint; }
        TextRenderer.DrawText(g, detail, detailFont, new Rectangle(detailLeft, secondTop, right - detailLeft, secondHeight), color, Line);

        if (s.Stage == Stage.Running && s.Plan != null && s.Plan.Count > 0)
        {
            int barY = y + h - (int)(6 * scale), barHeight = Math.Max(2, (int)(2 * scale));
            int barWidth = right - textLeft;
            using (var track = new SolidBrush(Color.FromArgb(56, 54, 51))) g.FillRectangle(track, textLeft, barY, barWidth, barHeight);
            using (var fill = new SolidBrush(Theme.Accent)) g.FillRectangle(fill, textLeft, barY, barWidth * s.PlanDone / s.Plan.Count, barHeight);
        }
    }
}

class DetailPane : Control
{
    readonly float scale;
    readonly Font titleFont, metaFont, bodyFont, labelFont, stepFont, stepBold;
    readonly List<KeyValuePair<Rectangle, Action>> links = new List<KeyValuePair<Rectangle, Action>>();
    public Session Session;
    public float Phase;
    public event Action<string> OpenUrl, OpenSession, OpenFolder;

    public DetailPane(float scale)
    {
        this.scale = scale;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Panel;
        titleFont = Theme.Font(12f, FontStyle.Bold);
        metaFont = Theme.Font(8.5f, FontStyle.Regular);
        bodyFont = Theme.Font(9.25f, FontStyle.Regular);
        labelFont = Theme.Font(7.5f, FontStyle.Bold);
        stepFont = Theme.Font(9.25f, FontStyle.Regular);
        stepBold = Theme.Font(9.25f, FontStyle.Bold);
    }

    int S(float v) { return (int)(v * scale); }

    const TextFormatFlags Single = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
    const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;

    int Wrapped(Graphics g, string text, Font font, int x, int y, int width, int maxLines, Color color)
    {
        int lineHeight = TextRenderer.MeasureText(g, "Ag", font, Size.Empty, TextFormatFlags.NoPadding).Height;
        Size need = TextRenderer.MeasureText(g, text, font, new Size(width, int.MaxValue), Wrap);
        int height = Math.Min(need.Height, lineHeight * maxLines);
        TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, height), color, Wrap);
        return height;
    }

    int Divider(Graphics g, int y)
    {
        y += S(12);
        using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, S(20), y, Width - S(20), y);
        return y + S(12);
    }

    int Label(Graphics g, string text, int x, int y)
    {
        TextRenderer.DrawText(g, text.ToUpperInvariant(), labelFont, new Point(x, y), Theme.Faint, Single);
        return y + S(17);
    }

    void Link(Graphics g, string prefix, string text, int x, int y, int width, Action action)
    {
        int prefixWidth = 0;
        if (prefix != null)
        {
            prefixWidth = TextRenderer.MeasureText(g, prefix, metaFont, Size.Empty, TextFormatFlags.NoPadding).Width + S(6);
            TextRenderer.DrawText(g, prefix, metaFont, new Point(x, y), Theme.Dim, Single);
        }
        var rect = new Rectangle(x + prefixWidth, y, width - prefixWidth, S(17));
        Size used = TextRenderer.MeasureText(g, text, metaFont, rect.Size, Single);
        TextRenderer.DrawText(g, text, metaFont, rect, Theme.Blend(Theme.Accent, Theme.Text, 0.15f), Single);
        links.Add(new KeyValuePair<Rectangle, Action>(new Rectangle(rect.X, rect.Y, Math.Min(rect.Width, used.Width), rect.Height), action));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        links.Clear();
        Session s = Session;
        if (s == null)
        {
            TextRenderer.DrawText(g, "Select a session", bodyFont, ClientRectangle, Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        int x = S(20), width = Width - S(40), y = S(16), bottom = Height - S(14);

        y += Wrapped(g, s.Title, titleFont, x, y, width, 2, Theme.Text) + S(6);

        // Meta line: project, branch, model, effort, mode.
        int mx = x;
        Color tone = Theme.ProjectColor(s.Project);
        if (s.Project.Length > 0)
        {
            TextRenderer.DrawText(g, s.Project, metaFont, new Point(mx, y), Theme.Blend(tone, Color.White, 0.2f), Single);
            mx += TextRenderer.MeasureText(g, s.Project, metaFont, Size.Empty, TextFormatFlags.NoPadding).Width;
        }
        var meta = new List<string>();
        if (!string.IsNullOrEmpty(s.Branch))
        {
            string branch = "⎇ " + s.Branch;
            GitStatus git = GitInfo.Cached(s.GitDir);
            if (git != null && git.Ok)
            {
                if (!string.IsNullOrEmpty(git.Branch) && git.Branch != "(detached)") branch = "⎇ " + git.Branch;
                if (git.Ahead > 0) branch += " ↑" + git.Ahead;
                if (git.Behind > 0) branch += " ↓" + git.Behind;
                if (git.Changed > 0) branch += " ✎" + git.Changed;
            }
            meta.Add(branch);
        }
        if (!string.IsNullOrEmpty(s.Model)) meta.Add(s.Model.Replace("claude-", ""));
        if (!string.IsNullOrEmpty(s.Effort)) meta.Add(s.Effort);
        if (!string.IsNullOrEmpty(s.Mode)) meta.Add(s.Mode);
        if (meta.Count > 0)
        {
            string rest = (s.Project.Length > 0 ? "  ·  " : "") + string.Join("  ·  ", meta);
            TextRenderer.DrawText(g, rest, metaFont, new Rectangle(mx, y, x + width - mx, S(17)), Theme.Dim, Single);
        }
        y += S(22);

        // Stage line.
        int icon = S(14);
        Theme.DrawStageIcon(g, s.Stage, new RectangleF(x, y + S(1), icon, icon), Phase);
        string label = Theme.StageLabel(s.Stage);
        TextRenderer.DrawText(g, label, stepBold, new Point(x + icon + S(8), y), Theme.StageColor(s.Stage), Single);
        int lx = x + icon + S(8) + TextRenderer.MeasureText(g, label, stepBold, Size.Empty, TextFormatFlags.NoPadding).Width;
        string when;
        if (s.Stage == Stage.Running) when = Theme.Duration(Theme.Now() - (s.LastTurnAt > 0 ? s.LastTurnAt : s.Activity)) + "  ·  turn " + (s.Turns + 1);
        else when = Theme.Ago(s.Answered) + " ago  ·  " + s.Turns + (s.Turns == 1 ? " turn" : " turns");
        if (s.Unread) when += "  ·  unread";
        TextRenderer.DrawText(g, "  ·  " + when, metaFont, new Rectangle(lx, y + S(1), x + width - lx, S(17)), Theme.Dim, Single);
        y += S(20);

        // Plan.
        if (s.Plan != null && s.Plan.Count > 0)
        {
            y = Divider(g, y);
            Label(g, "Plan", x, y);
            string progress = s.PlanDone + "/" + s.Plan.Count;
            int pw = TextRenderer.MeasureText(g, progress, metaFont, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, progress, metaFont, new Point(x + width - pw, y), Theme.Dim, Single);
            int barLeft = x + S(44), barRight = x + width - pw - S(10), barY = y + S(6);
            Theme.FillRounded(g, new Rectangle(barLeft, barY, barRight - barLeft, S(4)), S(2), Color.FromArgb(56, 54, 51));
            int fill = (barRight - barLeft) * s.PlanDone / s.Plan.Count;
            if (fill > S(4)) Theme.FillRounded(g, new Rectangle(barLeft, barY, fill, S(4)), S(2), s.PlanDone == s.Plan.Count ? Theme.StageColor(Stage.Done) : Theme.Accent);
            y += S(20);
            int stepHeight = S(21);
            int room = Math.Max(3, (bottom - y - S(150)) / stepHeight);
            int shown = Math.Min(s.Plan.Count, room);
            int first = 0;
            if (s.Plan.Count > shown && s.PlanCurrent >= 0) first = Math.Max(0, Math.Min(s.Plan.Count - shown, s.PlanCurrent - shown / 2));
            for (int i = first; i < first + shown; i++)
            {
                PlanItem item = s.Plan[i];
                int glyph = S(13);
                Theme.DrawPlanGlyph(g, item.Status, new RectangleF(x + S(1), y + (stepHeight - glyph) / 2f - S(1), glyph, glyph), Phase);
                bool current = item.Status == "in_progress";
                Color color = item.Status == "completed" ? Theme.Dim : (current ? Theme.Text : Theme.Blend(Theme.Dim, Theme.Text, 0.4f));
                TextRenderer.DrawText(g, item.Text, current ? stepBold : stepFont, new Rectangle(x + S(24), y, width - S(24), stepHeight), color, Single | TextFormatFlags.VerticalCenter);
                y += stepHeight;
            }
            if (s.Plan.Count > shown)
            {
                TextRenderer.DrawText(g, "+" + (s.Plan.Count - shown) + " more", metaFont, new Point(x + S(24), y + S(2)), Theme.Faint, Single);
                y += S(18);
            }
        }

        // Outcome.
        string heading, body, extra = null;
        switch (s.Stage)
        {
            case Stage.NeedsYou: heading = "Needs you"; body = s.StageDetail; if (s.Recap != body) extra = s.Recap; break;
            case Stage.Error: heading = "Error"; body = s.StageDetail; extra = s.Recap; break;
            case Stage.Review: heading = "Ready for review"; body = s.StageDetail; break;
            case Stage.Running: heading = "Last result"; body = s.Recap; break;
            default: heading = "Summary"; body = s.Recap; break;
        }
        if (!string.IsNullOrEmpty(body))
        {
            y = Divider(g, y);
            y = Label(g, heading, x, y);
            Color color = s.Stage == Stage.NeedsYou ? Theme.Blend(Theme.StageColor(Stage.NeedsYou), Theme.Text, 0.4f) : Theme.Text;
            int lines = Math.Max(2, Math.Min(6, (bottom - y - S(60)) / S(18)));
            y += Wrapped(g, body, bodyFont, x, y, width, lines, color) + S(4);
            if (!string.IsNullOrEmpty(extra) && bottom - y > S(110))
                y += Wrapped(g, extra, metaFont, x, y + S(2), width, 3, Theme.Dim) + S(6);
        }

        // Links.
        var linkRows = new List<KeyValuePair<string, KeyValuePair<string, Action>>>();
        foreach (Artifact a in s.Artifacts.Take(3))
        {
            string url = a.Url;
            linkRows.Add(Row("Artifact", a.Title + " ↗", () => { if (OpenUrl != null) OpenUrl(url); }));
        }
        if (s.ParentId != null)
        {
            string parent = s.ParentId;
            linkRows.Add(Row("From", s.ParentTitle ?? "parent session", () => { if (OpenSession != null) OpenSession(parent); }));
        }
        foreach (Session child in s.Children.OrderByDescending(c => c.Activity).Take(3))
        {
            string id = child.Id;
            linkRows.Add(Row("Started", child.Title, () => { if (OpenSession != null) OpenSession(id); }));
        }
        int pathTop = bottom - S(17);
        if (linkRows.Count > 0 && pathTop - y > S(50))
        {
            y = Divider(g, y);
            foreach (var row in linkRows)
            {
                if (y + S(19) > pathTop - S(8)) break;
                Link(g, row.Key, row.Value.Key, x, y, width, row.Value.Value);
                y += S(19);
            }
        }

        string folder = !string.IsNullOrEmpty(s.WorktreePath) ? s.WorktreePath : s.Cwd;
        if (!string.IsNullOrEmpty(folder))
        {
            if (s.IsRemote) TextRenderer.DrawText(g, s.Project + ":" + folder, metaFont, new Rectangle(x, pathTop, width, S(17)), Theme.Faint, Single | TextFormatFlags.PathEllipsis);
            else
            {
                string path = folder;
                var rect = new Rectangle(x, pathTop, width, S(17));
                TextRenderer.DrawText(g, folder, metaFont, rect, Theme.Faint, Single | TextFormatFlags.PathEllipsis);
                links.Add(new KeyValuePair<Rectangle, Action>(rect, () => { if (OpenFolder != null) OpenFolder(path); }));
            }
        }
    }

    static KeyValuePair<string, KeyValuePair<string, Action>> Row(string prefix, string text, Action action)
    {
        return new KeyValuePair<string, KeyValuePair<string, Action>>(prefix, new KeyValuePair<string, Action>(text, action));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = links.Any(l => l.Key.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        foreach (var link in links)
            if (link.Key.Contains(e.Location)) { link.Value(); return; }
    }
}

class HeaderBar : Control
{
    public readonly TextBox Search = new TextBox();
    readonly float scale;
    readonly Font counterFont;
    readonly List<KeyValuePair<Rectangle, object>> hits = new List<KeyValuePair<Rectangle, object>>();
    public Dictionary<Stage, int> Counts = new Dictionary<Stage, int>();
    public Stage? Filter;
    public bool Week, Compact;
    public float Phase;
    public event Action<Stage> StageClicked;
    public event Action WindowClicked;
    static readonly Stage[] Shown = { Stage.Running, Stage.NeedsYou, Stage.Error, Stage.Review };

    public HeaderBar(float scale)
    {
        this.scale = scale;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Back;
        counterFont = Theme.Font(8.75f, FontStyle.Regular);
        Search.BorderStyle = BorderStyle.None;
        Search.BackColor = Theme.Back;
        Search.ForeColor = Theme.Text;
        Search.Font = Theme.Font(12.5f, FontStyle.Regular);
        Controls.Add(Search);
    }

    int S(float v) { return (int)(v * scale); }

    static string Word(Stage stage, int count)
    {
        switch (stage)
        {
            case Stage.Running: return count + " running";
            case Stage.NeedsYou: return count + (count == 1 ? " needs you" : " need you");
            case Stage.Error: return count + (count == 1 ? " error" : " errors");
            case Stage.Review: return count + " review";
            default: return count + " done";
        }
    }

    int Count(Stage stage)
    {
        int n;
        return Counts.TryGetValue(stage, out n) ? n : 0;
    }

    // Lays out the counters from the right edge and gives the rest to the search box.
    public void Arrange()
    {
        hits.Clear();
        int right = Width - S(14), h = S(26), top = (Height - h) / 2;
        string window = Week ? "7 days" : "24 h";
        int ww = TextRenderer.MeasureText(window, counterFont).Width + S(10);
        right -= ww;
        hits.Add(new KeyValuePair<Rectangle, object>(new Rectangle(right, top, ww, h), "window"));
        right -= S(8);
        var stages = new List<Stage>(Shown);
        if (Filter == Stage.Done) stages.Add(Stage.Done);
        for (int i = stages.Count - 1; i >= 0; i--)
        {
            Stage stage = stages[i];
            int count = Count(stage);
            if (count == 0 && Filter != stage) continue;
            string text = Compact ? count.ToString() : Word(stage, count);
            int w = S(18) + TextRenderer.MeasureText(text, counterFont).Width + S(6);
            right -= w;
            hits.Add(new KeyValuePair<Rectangle, object>(new Rectangle(right, top, w, h), stage));
            right -= S(4);
        }
        int inset = S(46);
        Search.SetBounds(inset, (Height - Search.PreferredHeight) / 2, Math.Max(S(120), right - inset - S(12)), Search.PreferredHeight);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Arrange();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        using (var pen = new Pen(Theme.Dim, Math.Max(1.5f, 1.6f * scale)))
        {
            pen.StartCap = pen.EndCap = LineCap.Round;
            float cx = S(26), cy = Height / 2f - S(2), r = S(6);
            g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
            g.DrawLine(pen, cx + r * 0.72f, cy + r * 0.72f, cx + r * 1.55f, cy + r * 1.55f);
        }
        foreach (var hit in hits)
        {
            Rectangle r = hit.Key;
            if (hit.Value is Stage)
            {
                var stage = (Stage)hit.Value;
                bool on = Filter == stage;
                if (on) Theme.FillRounded(g, r, r.Height / 2, Theme.Blend(Theme.Back, Theme.StageColor(stage), 0.22f));
                int icon = S(12);
                Theme.DrawStageIcon(g, stage, new RectangleF(r.X + S(6), r.Y + (r.Height - icon) / 2f, icon, icon), Phase);
                string text = Compact ? Count(stage).ToString() : Word(stage, Count(stage));
                TextRenderer.DrawText(g, text, counterFont, new Rectangle(r.X + S(20), r.Y, r.Width - S(20), r.Height), on ? Theme.Text : Theme.Blend(Theme.StageColor(stage), Theme.Text, 0.35f),
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
            else
            {
                Theme.FillRounded(g, r, r.Height / 2, Theme.Selected);
                TextRenderer.DrawText(g, Week ? "7 days" : "24 h", counterFont, r, Week ? Theme.Accent : Theme.Dim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = hits.Any(h => h.Key.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        foreach (var hit in hits)
        {
            if (!hit.Key.Contains(e.Location)) continue;
            if (hit.Value is Stage) { if (StageClicked != null) StageClicked((Stage)hit.Value); }
            else if (WindowClicked != null) WindowClicked();
            return;
        }
    }
}

class ChipBar : Control
{
    const string AllLabel = "All";
    readonly Font font, countFont;
    readonly float scale;
    List<string> items = new List<string>();
    Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    HashSet<string> busy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    int total;
    readonly List<Rectangle> rects = new List<Rectangle>();
    public string Selected;
    public event Action Changed;

    public ChipBar(float scale)
    {
        this.scale = scale;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Back;
        font = Theme.Font(9f, FontStyle.Regular);
        countFont = Theme.Font(8f, FontStyle.Regular);
    }

    // Returns true when the set of chips changed and the layout needs a new height.
    public bool SetItems(List<string> projects, Dictionary<string, int> projectCounts, HashSet<string> running, int all)
    {
        bool changed = !projects.SequenceEqual(items);
        items = projects;
        counts = projectCounts;
        busy = running;
        total = all;
        if (Selected != null && !items.Contains(Selected, StringComparer.OrdinalIgnoreCase)) { Selected = null; changed = true; }
        Invalidate();
        return changed;
    }

    string Label(int index) { return index == 0 ? AllLabel : items[index - 1]; }

    string CountText(int index)
    {
        if (index == 0) return total.ToString();
        int n;
        return counts.TryGetValue(items[index - 1], out n) ? n.ToString() : "0";
    }

    // Returns the height the chips need at this width.
    public int Arrange(int width)
    {
        int height = (int)(26 * scale), gap = (int)(6 * scale), pad = (int)(11 * scale);
        int x = 0, y = 0;
        rects.Clear();
        for (int i = 0; i <= items.Count; i++)
        {
            int w = TextRenderer.MeasureText(Label(i), font).Width + TextRenderer.MeasureText(CountText(i) + "  ", countFont).Width + pad * 2;
            if (i > 0) w += (int)(10 * scale);
            if (i > 0 && busy.Contains(items[i - 1])) w += (int)(9 * scale);
            if (x > 0 && x + w > width) { x = 0; y += height + gap; }
            rects.Add(new Rectangle(x, y, w, height));
            x += w + gap;
        }
        Invalidate();
        return y + height;
    }

    public void Step(int delta)
    {
        int count = items.Count + 1;
        int current = Selected == null ? 0 : items.IndexOf(Selected) + 1;
        Select((current + delta + count) % count);
    }

    void Select(int index)
    {
        Selected = index == 0 ? null : items[index - 1];
        Invalidate();
        if (Changed != null) Changed();
    }

    int HitTest(Point p)
    {
        return rects.FindIndex(r => r.Contains(p));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = HitTest(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        int index = HitTest(e.Location);
        if (index >= 0) Select(index);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        int current = Selected == null ? 0 : items.IndexOf(Selected) + 1;
        int pad = (int)(11 * scale);
        for (int i = 0; i < rects.Count && i <= items.Count; i++)
        {
            bool isCurrent = i == current;
            Rectangle r = rects[i];
            Color tone = i == 0 ? Theme.Accent : Theme.ProjectColor(items[i - 1]);
            Color fill = isCurrent ? Theme.Blend(Theme.Back, tone, i == 0 ? 0.85f : 0.42f) : Theme.Selected;
            Theme.FillRounded(g, new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), r.Height / 2 - 1, fill);
            int x = r.X + pad;
            if (i > 0)
            {
                using (var brush = new SolidBrush(tone))
                {
                    int dot = (int)(6 * scale);
                    if (!isCurrent) g.FillEllipse(brush, r.X + (int)(10 * scale), r.Y + (r.Height - dot) / 2, dot, dot);
                }
                x += (int)(10 * scale);
            }
            string label = Label(i);
            int lw = TextRenderer.MeasureText(g, label, font, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, label, font, new Rectangle(x, r.Y, lw + 2, r.Height), isCurrent ? Color.White : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            x += lw + (int)(6 * scale);
            string count = CountText(i);
            int cw = TextRenderer.MeasureText(g, count, countFont, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, count, countFont, new Rectangle(x, r.Y, cw + 2, r.Height), isCurrent ? Color.FromArgb(230, 255, 255, 255) : Theme.Dim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            if (i > 0 && busy.Contains(items[i - 1]))
                using (var brush = new SolidBrush(isCurrent ? Color.White : Theme.StageColor(Stage.Running)))
                {
                    int dot = (int)(5 * scale);
                    g.FillEllipse(brush, x + cw + (int)(5 * scale), r.Y + (r.Height - dot) / 2, dot, dot);
                }
        }
    }
}

class Palette : Form
{
    const long DayMs = 24L * 60 * 60 * 1000, WeekMs = 7 * DayMs;
    readonly float scale;
    readonly bool wide;
    readonly int contentWidth, contentHeight, contentGap, chipInset, headerHeight, footerHeight;
    readonly SessionStore store = new SessionStore();
    readonly HeaderBar header;
    readonly ChipBar chips;
    readonly RowList rows;
    readonly DetailPane detail;
    readonly TextBox search;
    readonly Font footerFont;
    readonly System.Windows.Forms.Timer live = new System.Windows.Forms.Timer(), poll = new System.Windows.Forms.Timer(), animation = new System.Windows.Forms.Timer();
    List<Session> all = new List<Session>();
    Stage? stageFilter;
    bool week;
    int loading;
    int bodyTop, bodyBottom, listWidth;
    public event Action<List<Session>> DataLoaded;

    public Palette() : this(0) { }

    public Palette(int forcedWidth)
    {
        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;

        Text = "Session Palette";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Theme.Back;
        KeyPreview = true;
        DoubleBuffered = true;

        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        if (forcedWidth > 0) contentWidth = (int)(forcedWidth * scale);
        else contentWidth = area.Width >= (int)(1100 * scale) ? (int)(1000 * scale) : (int)(680 * scale);
        wide = contentWidth >= (int)(860 * scale);
        contentHeight = Math.Min((int)(620 * scale), area.Height - (int)(60 * scale));
        headerHeight = (int)(54 * scale);
        footerHeight = (int)(30 * scale);
        contentGap = (int)(6 * scale);
        chipInset = (int)(18 * scale);
        footerFont = Theme.Font(8f, FontStyle.Regular);

        header = new HeaderBar(scale) { Compact = !wide };
        header.StageClicked += ToggleStage;
        header.WindowClicked += ToggleWindow;
        search = header.Search;
        search.TextChanged += (s, e) => ApplyFilter(true);
        search.HandleCreated += (s, e) => Native.SendMessage(search.Handle, Native.EM_SETCUEBANNER, (IntPtr)1, "Search sessions…");

        rows = new RowList(scale) { RowHeight = (int)(54 * scale) };
        rows.Chosen += OpenSelected;
        rows.SelectionChanged += OnSelectionChanged;

        detail = new DetailPane(scale) { Visible = wide };
        detail.OpenUrl += url => { Hide(); Launch(url); };
        detail.OpenSession += id => { Hide(); OpenSession(id); };
        detail.OpenFolder += path => { Hide(); OpenFolderPath(path); };

        chips = new ChipBar(scale);
        chips.Changed += () =>
        {
            ApplyFilter(true);
            search.Focus();
        };
        Controls.Add(header);
        Controls.Add(chips);
        Controls.Add(rows);
        Controls.Add(detail);
        ArrangeContent();

        live.Interval = 1500;
        live.Tick += (s, e) => Reload();
        poll.Interval = 15000;
        poll.Tick += (s, e) => { if (!Visible) Reload(); };
        animation.Interval = 60;
        animation.Tick += (s, e) => Animate();
        VisibleChanged += (s, e) =>
        {
            live.Enabled = Visible && !rendering;
            UpdateAnimation();
        };
    }

    int S(float v) { return (int)(v * scale); }

    public void StartPolling()
    {
        poll.Start();
    }

    void ArrangeContent()
    {
        ClientSize = new Size(contentWidth, contentHeight);
        header.SetBounds(1, 1, contentWidth - 2, headerHeight);
        int chipWidth = contentWidth - chipInset * 2;
        int chipHeight = chips.Arrange(chipWidth);
        int chipTop = headerHeight + contentGap * 2;
        chips.SetBounds(chipInset, chipTop, chipWidth, chipHeight);
        bodyTop = chipTop + chipHeight + contentGap * 2;
        bodyBottom = contentHeight - footerHeight;
        listWidth = wide ? (int)(contentWidth * 0.56f) : contentWidth;
        rows.SetBounds(contentGap, bodyTop, listWidth - contentGap * 2, bodyBottom - bodyTop - contentGap);
        detail.SetBounds(listWidth, bodyTop - contentGap, contentWidth - listWidth - 1, bodyBottom - bodyTop + contentGap);
        Invalidate();
    }

    long WindowMs { get { return week ? WeekMs : DayMs; } }

    bool InWindow(Session s, long now)
    {
        return s.IsStarred || now - s.Activity < WindowMs;
    }

    void RefreshChips()
    {
        long now = Theme.Now();
        var inWindow = all.Where(s => InWindow(s, now) && s.Project.Length > 0).ToList();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var busy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Session s in inWindow)
        {
            int n;
            counts.TryGetValue(s.Project, out n);
            counts[s.Project] = n + 1;
            if (s.Stage == Stage.Running) busy.Add(s.Project);
        }
        var projects = counts.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        if (chips.SetItems(projects, counts, busy, all.Count(s => InWindow(s, now)))) ArrangeContent();
        else chips.Arrange(contentWidth - chipInset * 2);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Tab) { chips.Step(1); return true; }
        if (keyData == (Keys.Tab | Keys.Shift)) { chips.Step(-1); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOOLWINDOW = 0x80, CS_DROPSHADOW = 0x20000;
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        using (var pen = new Pen(Theme.Border))
        {
            g.DrawLine(pen, 0, bodyBottom, ClientSize.Width, bodyBottom);
            if (wide) g.DrawLine(pen, listWidth - 1, bodyTop - contentGap, listWidth - 1, bodyBottom);
            g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }
        string hints = wide
            ? "↑↓ select    Enter open    Tab project    Ctrl+1…5 stage    Ctrl+H 24h / 7d    Ctrl+C copy link    Ctrl+O folder    Ctrl+0 reset    Esc close"
            : "↑↓ select   Enter open   Tab project   Ctrl+1…5 stage   Ctrl+H 24h/7d   Esc";
        TextRenderer.DrawText(g, hints, footerFont, new Rectangle(chipInset, bodyBottom + 1, ClientSize.Width - chipInset * 2, footerHeight - 2), Theme.Faint,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    public bool RegisterHotkey()
    {
        // RegisterHotKey does not fire on the Russian layout here, so match physical keys instead.
        hookProc = OnKey;
        // Windows silently drops a low-level hook whose thread stalls, so it gets its own thread and is renewed.
        var installed = new ManualResetEvent(false);
        var hookThread = new Thread(() =>
        {
            hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, hookProc, Native.GetModuleHandle(null), 0);
            installed.Set();
            var renew = new System.Windows.Forms.Timer { Interval = 2000 };
            renew.Tick += (s, e) =>
            {
                IntPtr fresh = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, hookProc, Native.GetModuleHandle(null), 0);
                if (fresh == IntPtr.Zero) { Log("hook renew failed"); return; }
                IntPtr old = hook;
                hook = fresh;
                if (old != IntPtr.Zero) Native.UnhookWindowsHookEx(old);
            };
            renew.Start();
            Application.Run();
        });
        hookThread.IsBackground = true;
        hookThread.SetApartmentState(ApartmentState.STA);
        hookThread.Start();
        installed.WaitOne(3000);
        bool relay = Native.RegisterHotKey(Handle, RELAY_ID, Native.MOD_ALT, Native.VK_F24);
        Native.RegisterHotKey(Handle, RELAY_ALTGR_ID, Native.MOD_ALT | Native.MOD_CONTROL, Native.VK_F24);
        // Kept as a second path for windows whose keys the hook cannot see.
        bool period = Native.RegisterHotKey(Handle, PERIOD_ID, Native.MOD_ALT, 0xBE);
        bool slash = Native.RegisterHotKey(Handle, SLASH_ID, Native.MOD_ALT, 0xBF);
        Log("hook installed=" + (hook != IntPtr.Zero) + " relay=" + relay + " period=" + period + " slash=" + slash);
        relayFallback.Interval = 80;
        relayFallback.Tick += (s, e) =>
        {
            relayFallback.Stop();
            if (!isRelayPending) return;
            isRelayPending = false;
            Log("relay did not fire, toggling directly");
            Toggle();
        };
        return hook != IntPtr.Zero;
    }

    const int RELAY_ID = 1, PERIOD_ID = 2, SLASH_ID = 3, RELAY_ALTGR_ID = 4;
    readonly System.Windows.Forms.Timer relayFallback = new System.Windows.Forms.Timer();
    volatile bool isRelayPending;
    bool isRightAltDown;
    readonly bool traceKeys = File.Exists(Path.Combine(Path.GetTempPath(), "session-palette.trace"));
    Native.HookProc hookProc;
    IntPtr hook;
    bool isChordDown;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY)
        {
            Log("hotkey id=" + m.WParam);
            isRelayPending = false;
            relayFallback.Stop();
            Toggle();
            return;
        }
        base.WndProc(ref m);
    }

    IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var key = (Native.KeyInfo)Marshal.PtrToStructure(data, typeof(Native.KeyInfo));
            int msg = message.ToInt32();
            if (key.Vk == Native.VK_RMENU) isRightAltDown = msg != Native.WM_KEYUP && msg != Native.WM_SYSKEYUP;
            if (traceKeys && (key.Vk == Native.VK_RMENU || key.Vk == 0xA2 || key.Scan == 0x34 || key.Scan == 0x35))
                Log("key vk=" + key.Vk + " scan=" + key.Scan + " flags=" + key.Flags + " msg=" + msg + " chord=" + isChordDown);
            // Scan 0x34 is "." on English, 0x35 is "." on Russian; extended 0x35 is the numpad slash.
            bool isOurKey = (key.Scan == 0x34 || key.Scan == 0x35) && (key.Flags & Native.LLKHF_EXTENDED) == 0;
            if (isOurKey)
            {
                bool isUp = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                if (isUp && isChordDown)
                {
                    isChordDown = false;
                    return (IntPtr)1;
                }
                // Right Alt acts as AltGr here: it arrives with a fake Left Ctrl and may not set the Alt flag.
                bool isRightAlt = isRightAltDown || (Native.GetAsyncKeyState(Native.VK_RMENU) & 0x8000) != 0;
                bool isAlt = isRightAlt || (key.Flags & Native.LLKHF_ALTDOWN) != 0;
                bool isCtrl = !isRightAlt && (Native.GetAsyncKeyState(Native.VK_CONTROL) & 0x8000) != 0;
                if (!isUp && (isAlt || isCtrl) && !(isAlt && !isCtrl)) Log("dot skipped scan=" + key.Scan + " flags=" + key.Flags + " ralt=" + isRightAltDown + " ctrl=" + isCtrl);
                if (!isUp && isAlt && !isCtrl)
                {
                    if (!isChordDown)
                    {
                        isChordDown = true;
                        Log("chord scan=" + key.Scan + " vk=" + key.Vk);
                        // A bare Alt release would focus the menu of the app underneath; an unassigned key cancels that.
                        Native.keybd_event(Native.VK_UNASSIGNED, 0, 0, UIntPtr.Zero);
                        Native.keybd_event(Native.VK_UNASSIGNED, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
                        // Only WM_HOTKEY grants the right to take the foreground, so relay through a registered Alt + F24.
                        isRelayPending = true;
                        Native.keybd_event(Native.VK_F24, 0, 0, UIntPtr.Zero);
                        Native.keybd_event(Native.VK_F24, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
                        BeginInvoke(new Action(relayFallback.Start));
                    }
                    return (IntPtr)1;
                }
            }
        }
        return Native.CallNextHookEx(hook, code, message, data);
    }

    public static void Log(string line)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "session-palette.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + Environment.NewLine); }
        catch (IOException) { }
    }

    public void Toggle()
    {
        if (Visible && Native.GetForegroundWindow() == Handle) CloseAndRestore(); else Open();
    }

    IntPtr previousWindow;

    void CloseAndRestore()
    {
        Hide();
        if (previousWindow != IntPtr.Zero) Native.SetForegroundWindow(previousWindow);
    }

    void Open()
    {
        IntPtr current = Native.GetForegroundWindow();
        if (current != Handle) previousWindow = current;
        search.Text = "";
        chips.Selected = null;
        stageFilter = null;
        week = false;
        header.Week = false;
        RefreshChips();
        ApplyFilter(true);
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + Math.Max(0, Math.Min(area.Height / 8, area.Height - Height)));
        openedAt = Environment.TickCount;
        Show();
        TakeForeground();
        search.Focus();
        Reload();
    }

    // Windows refuses SetForegroundWindow unless the caller shares input with the current foreground thread.
    void TakeForeground()
    {
        for (int attempt = 0; attempt < 5 && Native.GetForegroundWindow() != Handle; attempt++)
        {
            uint self = Native.GetCurrentThreadId();
            uint other = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), IntPtr.Zero);
            bool attached = other != 0 && other != self && Native.AttachThreadInput(self, other, true);
            Native.BringWindowToTop(Handle);
            Native.SetForegroundWindow(Handle);
            Activate();
            if (attached) Native.AttachThreadInput(self, other, false);
            if (Native.GetForegroundWindow() != Handle) Thread.Sleep(30);
        }
        Log("open foreground=" + (Native.GetForegroundWindow() == Handle));
    }

    public void Reload()
    {
        if (Interlocked.Exchange(ref loading, 1) == 1) return;
        long windowMs = WindowMs;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<Session> loaded = null;
            try { lock (store) loaded = store.Load(windowMs); }
            catch (Exception ex) { Log("load failed: " + ex.Message); }
            Interlocked.Exchange(ref loading, 0);
            if (loaded == null || !IsHandleCreated) return;
            try { BeginInvoke(new Action(() => Apply(loaded))); }
            catch (InvalidOperationException) { }
        });
    }

    void Apply(List<Session> loaded)
    {
        all = loaded;
        if (Visible || rendering)
        {
            RefreshChips();
            ApplyFilter(false);
        }
        if (DataLoaded != null) DataLoaded(loaded);
    }

    public static bool Demo;

    public void LoadNow()
    {
        if (Demo) all = DemoData.Build();
        else lock (store) all = store.Load(WindowMs);
        RefreshChips();
        ApplyFilter(true);
    }

    static readonly Stage[] StageKeys = { Stage.NeedsYou, Stage.Running, Stage.Error, Stage.Review, Stage.Done };

    void ApplyFilter(bool resetScroll)
    {
        long now = Theme.Now();
        string[] words = search.Text.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var matching = all.Where(s =>
        {
            if (!InWindow(s, now)) return false;
            if (chips.Selected != null && !string.Equals(s.Project, chips.Selected, StringComparison.OrdinalIgnoreCase)) return false;
            if (words.Length == 0) return true;
            string hay = (s.Title + " " + s.Project + " " + s.Branch + " " + s.Recap + " " + s.StageDetail).ToLowerInvariant();
            return words.All(w => hay.Contains(w));
        }).ToList();

        var counts = new Dictionary<Stage, int>();
        foreach (Session s in matching)
        {
            int n;
            counts.TryGetValue(s.Stage, out n);
            counts[s.Stage] = n + 1;
        }
        header.Counts = counts;
        header.Filter = stageFilter;
        header.Week = week;
        header.Arrange();

        if (stageFilter != null) matching = matching.Where(s => s.Stage == stageFilter.Value).ToList();
        var entries = Nest(matching);
        string keep = rows.Current == null ? null : rows.Current.Id;
        rows.SetEntries(entries, resetScroll ? null : keep, resetScroll);
        detail.Session = rows.Current;
        detail.Invalidate();
        UpdateAnimation();
    }

    // Subsessions go under their parent; a family is ordered by its latest reply.
    static List<Entry> Nest(List<Session> matching)
    {
        var ids = new HashSet<string>(matching.Select(s => s.Id));
        var kids = matching.Where(s => s.ParentId != null && s.ParentId != s.Id && ids.Contains(s.ParentId))
            .GroupBy(s => s.ParentId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.Answered).ToList());
        Func<Session, int, long> newest = null;
        newest = (s, guard) =>
        {
            long best = s.Answered;
            List<Session> list;
            if (guard < 8 && kids.TryGetValue(s.Id, out list)) foreach (Session c in list) best = Math.Max(best, newest(c, guard + 1));
            return best;
        };
        var roots = matching.Where(s => s.ParentId == null || s.ParentId == s.Id || !ids.Contains(s.ParentId)).ToList();
        var entries = new List<Entry>();
        var placed = new HashSet<string>();
        Action<Session, int> add = null;
        add = (s, depth) =>
        {
            if (!placed.Add(s.Id)) return;
            entries.Add(new Entry { Session = s, Depth = depth });
            List<Session> list;
            if (kids.TryGetValue(s.Id, out list)) foreach (Session c in list) add(c, depth + 1);
        };
        foreach (Session r in roots.OrderByDescending(r => newest(r, 0))) add(r, 0);
        foreach (Session s in matching.OrderByDescending(s => s.Answered)) add(s, 0);
        return entries;
    }

    void OnSelectionChanged()
    {
        Session s = rows.Current;
        detail.Session = s;
        detail.Invalidate();
        if (wide && s != null && s.GitDir != null && !rendering)
            GitInfo.Request(s.GitDir, () =>
            {
                try { BeginInvoke(new Action(() => detail.Invalidate())); }
                catch (InvalidOperationException) { }
            });
    }

    void UpdateAnimation()
    {
        bool need = Visible && !rendering && rows.HasRunning;
        if (animation.Enabled != need) animation.Enabled = need;
    }

    void Animate()
    {
        float phase = (Environment.TickCount % 1100) / 1100f;
        rows.Phase = detail.Phase = header.Phase = phase;
        rows.Invalidate();
        header.Invalidate();
        if (detail.Session != null && (detail.Session.Stage == Stage.Running || detail.Session.Plan != null)) detail.Invalidate();
    }

    void ToggleStage(Stage stage)
    {
        stageFilter = stageFilter == stage ? (Stage?)null : stage;
        ApplyFilter(true);
        search.Focus();
    }

    void ToggleWindow()
    {
        week = !week;
        RefreshChips();
        ApplyFilter(true);
        Reload();
        search.Focus();
    }

    void OpenSelected()
    {
        Session s = rows.Current;
        if (s == null) return;
        Hide();
        OpenSession(s.Id);
    }

    public static void OpenSession(string id)
    {
        if (string.IsNullOrEmpty(id) || !id.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-')) return;
        Launch("claude://claude.ai/epitaxy/" + id);
    }

    // Only web and Claude links are handed to the shell, never paths or other protocols from session files.
    static void Launch(string target)
    {
        Uri uri;
        if (!Uri.TryCreate(target, UriKind.Absolute, out uri) || (uri.Scheme != "https" && uri.Scheme != "claude"))
        {
            Log("open refused: unsupported link");
            return;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Log("open failed: " + ex.Message); }
    }

    static void OpenFolderPath(string path)
    {
        if (!Directory.Exists(path)) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log("folder failed: " + ex.Message); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Control)
        {
            Session s = rows.Current;
            switch (e.KeyCode)
            {
                case Keys.D1: case Keys.D2: case Keys.D3: case Keys.D4: case Keys.D5:
                    ToggleStage(StageKeys[e.KeyCode - Keys.D1]);
                    break;
                case Keys.D0:
                    stageFilter = null;
                    chips.Selected = null;
                    search.Text = "";
                    if (week) ToggleWindow(); else ApplyFilter(true);
                    break;
                case Keys.H: ToggleWindow(); break;
                case Keys.C:
                    if (search.SelectionLength > 0) return;
                    if (s != null) Clipboard.SetText("claude://claude.ai/epitaxy/" + s.Id);
                    break;
                case Keys.O:
                    if (s != null && !s.IsRemote) { Hide(); OpenFolderPath(!string.IsNullOrEmpty(s.WorktreePath) ? s.WorktreePath : s.Cwd); }
                    break;
                default: return;
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        switch (e.KeyCode)
        {
            case Keys.Escape: CloseAndRestore(); break;
            case Keys.Return: OpenSelected(); break;
            case Keys.Down: rows.Step(1); break;
            case Keys.Up: rows.Step(-1); break;
            case Keys.PageDown: rows.Step(rows.Page); break;
            case Keys.PageUp: rows.Step(-rows.Page); break;
            case Keys.Home: rows.Step(-100000); break;
            case Keys.End: rows.Step(100000); break;
            default: return;
        }
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    bool rendering;
    int openedAt;
    protected override bool ShowWithoutActivation { get { return rendering; } }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        uint pid;
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
        string owner = "none";
        try { if (pid != 0) owner = Process.GetProcessById((int)pid).ProcessName; }
        catch (ArgumentException) { }
        Log("deactivate after " + (Environment.TickCount - openedAt) + "ms, foreground=" + owner + " alt=" + ((Native.GetAsyncKeyState(0x12) & 0x8000) != 0));
        // The Alt release right after the hotkey can bounce activation while the window opens.
        if (Environment.TickCount - openedAt > 400) Hide();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
        Native.UnregisterHotKey(Handle, RELAY_ID);
        Native.UnregisterHotKey(Handle, RELAY_ALTGR_ID);
        Native.UnregisterHotKey(Handle, PERIOD_ID);
        Native.UnregisterHotKey(Handle, SLASH_ID);
        base.OnFormClosed(e);
    }

    public void RenderTo(string file, string project, int select, Stage? stage, bool weekWindow)
    {
        rendering = true;
        week = weekWindow;
        LoadNow();
        chips.Selected = project;
        stageFilter = stage;
        RefreshChips();
        ApplyFilter(true);
        if (select >= 0) rows.SelectNth(select);
        Session current = rows.Current;
        if (current != null && current.GitDir != null)
        {
            GitInfo.Request(current.GitDir, null);
            for (int i = 0; i < 40 && GitInfo.Cached(current.GitDir) == null; i++) Thread.Sleep(50);
        }
        rows.Phase = detail.Phase = header.Phase = 0.15f;
        // Children only paint on a shown form, so show it off screen without taking focus.
        Location = new Point(-5000, -5000);
        Show();
        Application.DoEvents();
        using (var bitmap = new Bitmap(Width, Height))
        {
            DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height));
            bitmap.Save(file, ImageFormat.Png);
        }
    }

    public static Stage? ParseStage(string text)
    {
        switch ((text ?? "").ToLowerInvariant().Replace("-", "").Replace(" ", ""))
        {
            case "needsyou": case "needs": case "blocked": return Stage.NeedsYou;
            case "running": return Stage.Running;
            case "error": return Stage.Error;
            case "review": return Stage.Review;
            case "done": return Stage.Done;
            default: return null;
        }
    }

    public static int Dump(string file, bool weekWindow)
    {
        long windowMs = weekWindow ? WeekMs : DayMs;
        var store = new SessionStore();
        var watch = Stopwatch.StartNew();
        List<Session> sessions = store.Load(windowMs);
        long cold = watch.ElapsedMilliseconds;
        int scanned = store.Transcripts.Scanned;
        watch.Restart();
        sessions = store.Load(windowMs);
        long warm = watch.ElapsedMilliseconds;
        int rescanned = store.Transcripts.Scanned - scanned;
        watch.Restart();
        new SessionStore().Load(1);
        long meta = watch.ElapsedMilliseconds;

        long now = Theme.Now();
        var list = new List<object>();
        foreach (Session s in sessions.Where(x => x.IsStarred || now - x.Activity < windowMs))
        {
            GitStatus git = s.GitDir == null ? null : GitInfo.Run(s.GitDir);
            object plan = null;
            if (s.Plan != null)
                plan = new Dictionary<string, object>
                {
                    { "done", s.PlanDone }, { "total", s.Plan.Count },
                    { "current", s.PlanCurrent >= 0 ? s.Plan[s.PlanCurrent].Text : null },
                    { "step", s.PlanStep() },
                };
            list.Add(new Dictionary<string, object>
            {
                { "id", s.Id }, { "cli", s.CliId }, { "title", s.Title }, { "project", s.Project },
                { "stage", s.Stage.ToString() }, { "unread", s.Unread }, { "starred", s.IsStarred },
                { "ago", Theme.Ago(s.Activity) }, { "transcript", s.HasTranscript }, { "inTurn", s.InTurn },
                { "plan", plan }, { "branch", s.Branch },
                { "ahead", git == null ? (object)null : git.Ahead }, { "behind", git == null ? (object)null : git.Behind },
                { "changed", git == null ? (object)null : git.Changed },
                { "detail", s.RowDetail() }, { "recap", s.Recap }, { "children", s.Children.Count },
            });
        }
        var result = new Dictionary<string, object>
        {
            { "window", weekWindow ? "7d" : "24h" }, { "files", sessions.Count }, { "shown", list.Count },
            { "coldMs", cold }, { "warmMs", warm }, { "transcriptsScanned", scanned }, { "transcriptsRescanned", rescanned },
            { "sessions", list },
        };
        File.WriteAllText(file, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(result), new UTF8Encoding(false));
        string timing = "cold=" + cold + "ms warm=" + warm + "ms metadataOnly=" + meta + "ms files=" + sessions.Count + " shown=" + list.Count + " transcripts=" + scanned + " rescanned=" + rescanned;
        try { Console.Error.WriteLine(timing); } catch (Exception) { }
        Log("dump " + timing);
        return 0;
    }
}

class TrayController : IDisposable
{
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Palette palette;
    IntPtr iconHandle;
    Icon icon;
    string iconKey;

    public TrayController(Palette palette)
    {
        this.palette = palette;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open (Alt + .)", null, (s, e) => palette.Toggle());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (s, e) => Application.Exit());
        tray.ContextMenuStrip = menu;
        tray.Text = "Session Palette (Alt + .)";
        SetIcon(0, false);
        tray.Visible = true;
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) palette.Toggle(); };
        palette.DataLoaded += Update;
    }

    void Update(List<Session> sessions)
    {
        long now = Theme.Now();
        var recent = sessions.Where(s => s.IsStarred || now - s.Activity < 24L * 60 * 60 * 1000).ToList();
        int running = recent.Count(s => s.Stage == Stage.Running);
        int waiting = recent.Count(s => s.Stage == Stage.NeedsYou);
        SetIcon(waiting, running > 0);
        string text = running + " running, " + waiting + (waiting == 1 ? " needs you" : " need you") + " (Alt + .)";
        tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
    }

    void SetIcon(int waiting, bool running)
    {
        string key = waiting + "/" + running;
        if (key == iconKey) return;
        iconKey = key;
        Size size = SystemInformation.SmallIconSize;
        using (var bitmap = new Bitmap(size.Width, size.Height))
        {
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float w = size.Width;
                var circle = new RectangleF(w * 0.03f, w * 0.03f, w * 0.94f, w * 0.94f);
                if (waiting > 0)
                {
                    using (var brush = new SolidBrush(Theme.StageColor(Stage.NeedsYou))) g.FillEllipse(brush, circle);
                    string digits = waiting > 9 ? "9+" : waiting.ToString();
                    using (var font = new Font("Segoe UI", w * (digits.Length > 1 ? 0.5f : 0.66f), FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(Theme.Back))
                    using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(digits, font, brush, new RectangleF(0, w * 0.04f, w, w), format);
                }
                else
                {
                    using (var brush = new SolidBrush(Theme.Selected)) g.FillEllipse(brush, circle);
                    using (var pen = new Pen(Theme.Text, w / 9f)) g.DrawEllipse(pen, RectangleF.Inflate(circle, -w * 0.22f, -w * 0.22f));
                }
                if (running)
                {
                    float d = w * 0.46f;
                    using (var border = new SolidBrush(Theme.Back)) g.FillEllipse(border, w - d - 0.5f, w - d - 0.5f, d + 0.5f, d + 0.5f);
                    using (var brush = new SolidBrush(Theme.StageColor(Stage.Running))) g.FillEllipse(brush, w - d + w * 0.06f, w - d + w * 0.06f, d - w * 0.12f, d - w * 0.12f);
                }
            }
            IntPtr handle = bitmap.GetHicon();
            Icon next = Icon.FromHandle(handle);
            tray.Icon = next;
            if (icon != null) icon.Dispose();
            if (iconHandle != IntPtr.Zero) IconNative.DestroyIcon(iconHandle);
            icon = next;
            iconHandle = handle;
        }
    }

    public void Dispose()
    {
        tray.Visible = false;
        tray.Dispose();
        if (icon != null) icon.Dispose();
        if (iconHandle != IntPtr.Zero) IconNative.DestroyIcon(iconHandle);
    }
}

static class DemoData
{
    public static List<Session> Build()
    {
        long now = Theme.Now();
        Func<int, long> ago = minutes => now - minutes * 60000L;
        var list = new List<Session>();
        Func<string, string, string, Stage, int, Session> add = (id, project, title, stage, minutes) =>
        {
            var s = new Session { Id = id, CliId = id, Title = title, Project = project, Cwd = @"C:\Projects\" + project, Stage = stage, Activity = ago(minutes), Answered = ago(minutes), LastActivity = ago(minutes), Turns = 6, Model = "opus", Effort = "high", Mode = "auto" };
            list.Add(s);
            return s;
        };
        Session api = add("demo-1", "api", "Rate limiter for public endpoints", Stage.Running, 0);
        api.InTurn = true;
        api.Plan = new List<PlanItem>
        {
            new PlanItem { Text = "Read current middleware", Status = "completed" },
            new PlanItem { Text = "Add token bucket per key", Status = "completed" },
            new PlanItem { Text = "Write load tests", Status = "in_progress" },
            new PlanItem { Text = "Update docs", Status = "pending" },
        };
        api.PlanDone = 2; api.PlanCurrent = 2; api.StageDetail = "Working";
        Session auth = add("demo-2", "api", "Token refresh race", Stage.NeedsYou, 4);
        auth.Ask = auth.StageDetail = "Keep the old refresh endpoint for one release?";
        auth.ParentId = api.Id;
        Session docs = add("demo-3", "api", "Docs: rate limit headers", Stage.Done, 9);
        docs.Unread = true; docs.Recap = docs.StageDetail = "Documented X-RateLimit headers and retry rules.";
        docs.ParentId = api.Id;
        Session web = add("demo-4", "web", "Checkout page redesign", Stage.Review, 14);
        web.Unread = true; web.Recap = web.StageDetail = "New layout ready, screenshots at 375 and 1440 px.";
        Session ci = add("demo-5", "infra", "Nightly build cache", Stage.Error, 22);
        ci.StageDetail = "No activity for 22m, turn did not finish";
        Session blog = add("demo-6", "web", "Blog post on caching", Stage.Done, 47);
        blog.Recap = blog.StageDetail = "Draft saved, links checked.";
        Session mig = add("demo-7", "infra", "Postgres 17 upgrade plan", Stage.Done, 95);
        mig.Recap = mig.StageDetail = "Plan written: dump, restore, smoke tests, rollback.";
        foreach (Session s in list)
        {
            Session parent = list.FirstOrDefault(p => p.Id == s.ParentId);
            if (parent != null) { parent.Children.Add(s); s.ParentTitle = parent.Title; }
        }
        return list;
    }
}

static class Program
{
    static string Option(string[] args, string name)
    {
        int at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    [STAThread]
    static int Main(string[] args)
    {
        Native.SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // A tray app must not stop on a modal error dialog; log and keep running.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => Palette.Log("error: " + e.Exception);

        if (args.Length >= 1 && args[0] == "--version")
        {
            Console.WriteLine("Session Palette " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            return 0;
        }

        if (args.Length >= 2 && args[0] == "--dump")
            return Palette.Dump(args[1], Option(args, "--window") == "7d");

        if (args.Length >= 2 && args[0] == "--render")
        {
            Palette.Demo = Array.IndexOf(args, "--demo") >= 0;
            string project = args.Length > 2 && !args[2].StartsWith("--") ? args[2] : null;
            int select = -1, width = 0;
            string selectText = Option(args, "--select"), widthText = Option(args, "--width");
            if (selectText != null) int.TryParse(selectText, out select);
            if (widthText != null) int.TryParse(widthText, out width);
            new Palette(width).RenderTo(args[1], project, select, Palette.ParseStage(Option(args, "--stage")), Option(args, "--window") == "7d");
            return 0;
        }

        bool isFirst;
        using (var mutex = new Mutex(true, "SessionPaletteSingleInstance", out isFirst))
        {
            if (!isFirst) return 0;

            var palette = new Palette();
            IntPtr handle = palette.Handle;
            if (!palette.RegisterHotkey())
            {
                MessageBox.Show("Could not install the Alt + . keyboard hook.", "Session Palette");
                return 1;
            }
            using (new TrayController(palette))
            {
                palette.Reload();
                palette.StartPolling();
                Application.Run();
            }
            GC.KeepAlive(handle);
        }
        return 0;
    }
}
