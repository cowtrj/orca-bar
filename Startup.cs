using Microsoft.Win32;
using System;
using System.IO;
using System.Reflection;
using System.Security;

internal static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string SettingsKey = @"Software\OrcaQuickBar";
    const string Name = "OrcaBar", Marker = "StartupPath";

    internal static bool Enabled() { return Apply(Operation.Query); }
    internal static bool RepairMovedPath() { return Apply(Operation.Repair); }
    internal static void SetEnabled(bool enabled) { Apply(enabled ? Operation.Enable : Operation.Disable); }

    internal enum Operation { Query, Repair, Enable, Disable }

    static bool Apply(Operation op)
    {
        return Apply(op, RunKey, SettingsKey, Assembly.GetExecutingAssembly().Location);
    }

    static string Read(RegistryKey key, string name)
    {
        if (key == null || !Array.Exists(key.GetValueNames(), n => String.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            return null;
        if (key.GetValueKind(name) != RegistryValueKind.String)
            throw new InvalidOperationException("自启动项类型异常，未修改");
        return (string)key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    static bool Missing(string path)
    {
        // Don't redirect a valid registration just because access was denied.
        try { File.GetAttributes(path); return false; }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
    }

    // Tests supply isolated keys. A path marker outside Run lets us distinguish a
    // moved portable copy from an unrelated command using the same value name.
    internal static bool Apply(Operation op, string runKey, string settingsKey, string exe)
    {
        try {
            string command = "\"" + exe + "\"";
            string original, previous;
            using (var run = Registry.CurrentUser.OpenSubKey(runKey)) original = Read(run, Name);
            bool current = String.Equals(original, command, StringComparison.OrdinalIgnoreCase);
            if (current || original == null) {
                if (op == Operation.Query) return current;
                if (op == Operation.Repair) return false;
            }
            using (var settings = Registry.CurrentUser.OpenSubKey(settingsKey)) previous = Read(settings, Marker);
            if (original != null && !current) {
                if (String.IsNullOrEmpty(previous) || previous.IndexOf('"') >= 0 ||
                    !String.Equals(original, "\"" + previous + "\"", StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(Path.GetFullPath(previous), previous, StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(Path.GetFileName(previous), Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("同名自启动项冲突，未修改");
                if (op == Operation.Query) return false;
                if (op == Operation.Repair && !Missing(previous)) return false;
            }

            bool enable = op != Operation.Disable;
            if (enable && command.Length > 260) throw new InvalidOperationException("程序路径过长，无法开启自启动");
            if (enable && current && previous == exe) return true;
            if (!enable && original == null && previous == null) return false;
            using (var run = Registry.CurrentUser.CreateSubKey(runKey))
            using (var settings = Registry.CurrentUser.CreateSubKey(settingsKey)) {
                if (Read(run, Name) != original || Read(settings, Marker) != previous)
                    throw new InvalidOperationException("自启动项已变化，请重试");
                if (enable) {
                    settings.SetValue(Marker, exe, RegistryValueKind.String);
                    try { run.SetValue(Name, command, RegistryValueKind.String); }
                    catch {
                        if (previous == null) settings.DeleteValue(Marker, false);
                        else settings.SetValue(Marker, previous, RegistryValueKind.String);
                        throw;
                    }
                } else {
                    run.DeleteValue(Name, false);
                    settings.DeleteValue(Marker, false);
                }
                if (Read(run, Name) != (enable ? command : null))
                    throw new InvalidOperationException("自启动状态未生效，请重试");
            }
            return enable;
        }
        catch (SecurityException e) { throw new InvalidOperationException("没有权限访问自启动项", e); }
        catch (UnauthorizedAccessException e) { throw new InvalidOperationException("没有权限访问自启动项", e); }
        catch (IOException e) { throw new InvalidOperationException("无法读写自启动项，请检查路径和权限", e); }
        catch (ArgumentException e) { throw new InvalidOperationException("自启动路径无效", e); }
        catch (NotSupportedException e) { throw new InvalidOperationException("自启动路径无效", e); }
    }
}
