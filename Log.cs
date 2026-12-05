using System;
using System.IO;

namespace DynamicIsland;

static class Log
{
    public static void Write(string msg)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "log.txt");
            if (File.Exists(file) && new FileInfo(file).Length > 512 * 1024) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:s}  {msg}{Environment.NewLine}");
        }
        catch { }
    }
}
