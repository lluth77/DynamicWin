using System;
using Microsoft.Win32;

namespace DynamicIsland;

static class StartupService
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "DynamicIsland";

    public static bool IsEnabled()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(ValueName) != null; }
        catch { return false; }
    }

    public static void Set(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue(ValueName, "\"" + Environment.ProcessPath + "\"");
            else k.DeleteValue(ValueName, false);
        }
        catch (Exception ex) { Log.Write("startup: " + ex.Message); }
    }
}
