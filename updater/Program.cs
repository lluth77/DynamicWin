using System.Diagnostics;
using System.IO.Compression;

if (args.Length != 3)
    return 2;

string zip = Path.GetFullPath(args[0]);
string installDir = Path.GetFullPath(args[1]);
if (!int.TryParse(args[2], out int processId))
    return 3;

try
{
    try { using var old = Process.GetProcessById(processId); old.WaitForExit(60000); } catch { }
    if (!File.Exists(zip) || !Directory.Exists(installDir))
        throw new FileNotFoundException("Не найден архив обновления или папка приложения.");

    using (var archive = ZipFile.OpenRead(zip))
    {
        if (!archive.Entries.Any(e => string.Equals(e.Name, "DynamicIsland.exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("В архиве отсутствует DynamicIsland.exe.");

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            if (string.Equals(entry.Name, "DynamicIsland-Updater.exe", StringComparison.OrdinalIgnoreCase)) continue;
            string destination = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
            if (!destination.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Недопустимый путь в архиве.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            entry.ExtractToFile(destination, true);
        }
    }

    File.Delete(zip);
    string app = Path.Combine(installDir, "DynamicIsland.exe");
    Process.Start(new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = installDir });
    return 0;
}
catch (Exception ex)
{
    string log = Path.Combine(Path.GetTempPath(), "DynamicIsland-updater-error.txt");
    File.WriteAllText(log, ex.ToString());
    return 1;
}
