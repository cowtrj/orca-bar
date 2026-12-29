// From the project root:
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /r:System.Web.Extensions.dll /out:out\PresetStoreTests.exe Presets.cs tests\PresetStoreTests.cs
// .\out\PresetStoreTests.exe
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

internal static class PresetStoreTests
{
    static int checks;
    static string path;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
        checks++;
    }
    static void Reject(Action action)
    {
        byte[] before = File.Exists(path) ? File.ReadAllBytes(path) : null;
        try { action(); }
        catch (InvalidDataException e) {
            Check(!String.IsNullOrWhiteSpace(e.Message) &&
                (before == null ? !File.Exists(path) : before.SequenceEqual(File.ReadAllBytes(path))),
                "Invalid input was not reported or changed the file");
            return;
        }
        throw new Exception("Expected InvalidDataException");
    }
    static string Add(string snapshot, string key)
    {
        return Presets.Save(path, snapshot, -1, "汇报", "agy", "Gemini Helium", "Low", "", key, "");
    }
    static Preset[] Read(string expected)
    {
        string actual;
        var rows = Presets.Load(path, out actual);
        Check(actual == expected && File.ReadAllBytes(path).SequenceEqual(Utf8.GetBytes(expected)), "Snapshot mismatch");
        return rows.ToArray();
    }

    static void Crud()
    {
        Reject(() => Presets.Load(path));
        Reject(() => Presets.Delete(path, null, 0));
        Reject(() => Presets.Save(path, null, 0, "无", "agy", "Gemini Neon", "High", "", "", ""));
        var one = Add(null, "Alt+1");
        var row = Read(one).Single();
        Check(row.Text == "Gemini Helium (Low)" && row.CustomText == "", "Automatic text");
        Reject(() => Add(null, "Alt+3"));
        Reject(() => Add(one, "alt+1"));
        var two = Add(one, "Alt+2");
        Reject(() => Presets.Delete(path, one, 0));
        Reject(() => Presets.Move(path, one, 0, 1));
        Reject(() => Presets.Move(path, two, 0, -1));
        Reject(() => Presets.Move(path, two, 1, 1));
        Reject(() => Presets.Move(path, two, 1, 0));
        Reject(() => Presets.Delete(path, two, -1));
        Reject(() => Presets.Delete(path, two, 2));
        Reject(() => Presets.Save(path, two, 1, "甲", "agy", "Gemini Neon", "High", "", "", "Alt+1"));
        Reject(() => Presets.Save(path, two, 1, "甲", "codex", "Gemini Neon", "High", "", "", ""));
        Reject(() => Presets.Save(path, two, 1, "甲", "codex", "GPT-6.2-Astra", "Persistent", "", "", ""));
        Reject(() => Presets.Save(path, two, 1, "甲", "agy", "Gemini Neon", "High", "x\ny", "", ""));
        const string custom = "  ✨ 中英 😀 \\ \" / \\n () ] }   ";
        var edited = Presets.Save(path, two, 1, "主力", "codex", "GPT-6.3-Astra", "Ultra", custom, "Alt+3", "Ctrl+Alt+F12");
        row = Read(edited)[1];
        Check(row.CustomText == custom && row.Text == custom && row.Agent == "codex" && row.Title == "主力" &&
            row.Effort == "Ultra" && row.SwitchHotkey == "Alt+3" && row.FillHotkey == "Ctrl+Alt+F12", "Edit in place");
        var moved = Presets.Move(path, edited, 1, -1);
        Check(Read(moved)[0].Title == "主力", "Move up");
        Check(Presets.Move(path, moved, 0, 1) == edited, "Move down");
        var cleared = Presets.Save(path, edited, 1, "主力", "codex", "GPT-6.3-Astra", "Max", "", "", "");
        row = Read(cleared)[1];
        Check(row.Text == "GPT-6.3-Astra (Max)" && row.SwitchHotkey == "" && row.FillHotkey == "", "Clear optional fields");
        var empty = Presets.Delete(path, Presets.Delete(path, cleared, 0), 0);
        Check(Read(empty).Length == 0, "Delete last");
        Check(Read(Add(empty, "Alt+1")).Length == 1, "Re-add");
    }

    static void Legacy()
    {
        const string extension = "[ 1.200000000000000000000000000001e-8, null, true, false, {\"n\":\"[,}]\"} ]";
        const string source = "\uFEFF{\"presets\":[{\"label\":\"旧\", \"title\":\"title\", \"accent\":\"#00FF01\", " +
            "\"icon\":\"Antigravity\", \"model\":\"Gemini Helium\",\"effort\":\"Med\",\"extra\":" + extension +
            "}],\"options\":" + extension + "}\n";
        File.WriteAllText(path, source, Utf8);
        var row = Read(source).Single();
        Check(row.Title == "旧" && row.Agent == "agy" && row.Effort == "Medium", "Read aliases");
        var updated = Presets.Save(path, source, 0, "新", "codex", "GPT-6.3-Astra", "极高", "", "", "");
        row = Read(updated).Single();
        Check(updated.StartsWith("\uFEFF", StringComparison.Ordinal) && updated.Contains("\"label\"") &&
            updated.Contains("\"title\"") && updated.Contains("\"icon\"") && updated.IndexOf(extension, StringComparison.Ordinal) !=
            updated.LastIndexOf(extension, StringComparison.Ordinal) && row.Title == "新" && row.Agent == "codex" &&
            row.Effort == "Extra high" && row.Accent == "#00FF01", "Keep unknown, alias and accent values");
        Presets.Append(path, "新", "agy", "Gemini Neon", "High", "自定义", "Alt+3");
        Check(Presets.Load(path).Count == 2, "Append compatibility");
    }

    static void Invalid()
    {
        foreach (var bad in new[] {
            "", "null", "{}", "{presets:[]}", "{'presets':[]}", "{\"presets\":[]},", "{\"presets\":[,]}",
            "{\"presets\":{},\"presets\":[]}", "{\"presets\":[],\"\\u0070resets\":[]}",
            "{\"presets\":[{\"model\":\"Gemini Neon\",\"effort\":\"Low\",\"effort\":\"High\"}]}",
            "{\"presets\":[],\"x\":{\"x\":1,\"x\":2}}", "{\"presets\":[],\"x\":01}",
            "{\"presets\":[],\"x\":\"\\uD800\"}", "{\"presets\":[],\"x\":\"\\a\"}",
            "{\"presets\":[],\"x\":\"\n\"}", "{\"presets\":[null]}", "{\"presets\":[] } garbage"
        }) {
            File.WriteAllText(path, bad, Utf8);
            Reject(() => Presets.Load(path));
            Reject(() => Add(bad, "Alt+2"));
        }
        File.WriteAllBytes(path, new byte[] { 0xFF, 0xFF, 0xFF });
        Reject(() => Presets.Load(path));
        Reject(() => Add(null, "Alt+1"));
    }

    static void Concurrent()
    {
        const string original = "{\"presets\":[]}";
        File.WriteAllText(path, original + " ", Utf8);
        Reject(() => Add(original, "Alt+3"));
        File.WriteAllText(path, original, Utf8);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Reject(() => Add(original, "Alt+3"));
        int successes = 0;
        Parallel.For(0, 4, i => {
            try { Add(original, "Alt+" + (1 + i)); System.Threading.Interlocked.Increment(ref successes); }
            catch (InvalidDataException) { }
        });
        Check(successes == 1 && Presets.Load(path).Count == 1, "Conflicting writes");
        File.Delete(path);
        Reject(() => Add(original, "Alt+4"));
    }
    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "OrcaBar.Store." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        path = Path.Combine(dir, "presets.json");
        try {
            Crud();
            Legacy();
            Invalid();
            Concurrent();
            Check(Directory.GetFiles(dir).Length == 0, "Orphan temporary file");
            Console.WriteLine("Preset store OK: " + checks + " checks");
        } finally {
            File.Delete(path);
            Directory.Delete(dir);
        }
    }
}
