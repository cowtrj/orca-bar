// From the repository root (out must exist):
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /out:out\StartupTests.exe Startup.cs tests\StartupTests.cs
// .\out\StartupTests.exe
using Microsoft.Win32;
using System;
using System.IO;
using Op = Startup.Operation;

internal static class StartupTests
{
    static readonly string Root = @"Software\OrcaBar.Test." + Guid.NewGuid().ToString("N");
    static readonly string Run = Root + @"\Entries", Settings = Root + @"\Settings";
    static int count;

    static bool Apply(Op operation, string exe)
    {
        return Startup.Apply(operation, Run, Settings, exe);
    }

    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        count++;
    }

    static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException e) {
            Check(!String.IsNullOrWhiteSpace(e.Message), "Missing status");
            return;
        }
        throw new Exception("Expected rejection");
    }

    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "OrcaBar 启动 测试 " + Guid.NewGuid().ToString("N"));
        string first = Path.Combine(dir, "OrcaBar.exe"), second = Path.Combine(dir, @"new\OrcaBar.exe");
        Directory.CreateDirectory(dir);
        try {
            Check(!Apply(Op.Query, first) && !Apply(Op.Repair, first), "Initial state");
            Check(Registry.CurrentUser.OpenSubKey(Root) == null, "Reads must not create keys");
            using (var run = Registry.CurrentUser.CreateSubKey(Run))
            using (var settings = Registry.CurrentUser.CreateSubKey(Settings)) {
                run.SetValue("Other", "unrelated");
                settings.SetValue("Other", "unrelated");
                File.WriteAllText(first, "");
                Apply(Op.Enable, first);
                string quoted = "\"" + first + "\"";
                Check(run.GetValueKind("OrcaBar") == RegistryValueKind.String && (string)run.GetValue("OrcaBar") == quoted, "Quoted path");
                Check(Apply(Op.Query, first.ToUpperInvariant()) && !Apply(Op.Repair, first), "Current path");
                Check(!Apply(Op.Query, second) && !Apply(Op.Repair, second), "Keep existing other copy");
                Check((string)run.GetValue("OrcaBar") == quoted, "No automatic takeover");
                Apply(Op.Enable, second);
                Check(Apply(Op.Query, second), "Explicit migration");
                Apply(Op.Enable, first);
                File.Delete(first);
                Check(Apply(Op.Repair, second) && Apply(Op.Query, second), "Repair moved path");
                Check(!Apply(Op.Repair, second), "Idempotent repair");
                run.DeleteValue("OrcaBar");
                Check(!Apply(Op.Query, second) && !Apply(Op.Repair, first), "External removal respected");
                Apply(Op.Enable, second);
                Apply(Op.Disable, second);
                Check(run.GetValue("OrcaBar") == null && settings.GetValue("StartupPath") == null, "Remove registration and marker");
                Check(!Apply(Op.Disable, second), "Idempotent disable");
                Reject(() => Apply(Op.Enable, Path.Combine(dir, new string('z', 245), "OrcaBar.exe")));
                Check(run.GetValue("OrcaBar") == null, "Overlong registration untouched");
                foreach (var foreign in new object[] { 123, quoted, quoted + " /extra", first, "\"different.exe\"" }) {
                    run.SetValue("OrcaBar", foreign);
                    Reject(() => Apply(Op.Query, second));
                    Reject(() => Apply(Op.Repair, second));
                    Reject(() => Apply(Op.Enable, second));
                    Reject(() => Apply(Op.Disable, second));
                    Check(Object.Equals(run.GetValue("OrcaBar"), foreign), "Foreign command changed");
                }
                settings.SetValue("StartupPath", first);
                run.SetValue("OrcaBar", quoted + " /extra");
                Reject(() => Apply(Op.Disable, first));
                Reject(() => Apply(Op.Repair, second));
                run.SetValue("OrcaBar", quoted, RegistryValueKind.ExpandString);
                Reject(() => Apply(Op.Enable, first));
                Check(run.GetValueKind("OrcaBar") == RegistryValueKind.ExpandString, "Foreign value type changed");
                Check((string)run.GetValue("Other") == "unrelated" && (string)settings.GetValue("Other") == "unrelated", "Unrelated registry values");
            }
            Console.WriteLine("Startup OK: " + count + " isolated checks");
        }
        finally {
            Registry.CurrentUser.DeleteSubKeyTree(Root, false);
            File.Delete(first);
            Directory.Delete(dir);
        }
    }
}
