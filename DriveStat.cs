using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DiskMonitor;

// One fixed drive, and how all of them are read. A sleeping or failing disk can take seconds to answer.
internal sealed class DriveStat
{
    public string Name { get; set; } = "";
    public string Letter => Name.TrimEnd(':');
    public string Label { get; set; } = "";
    public string Title => Label != "" ? Label : "Local Disk"; // as Windows Explorer names it
    public long Total { get; set; }
    public long Free { get; set; }
    public long Used { get; set; }
    public double Percentage { get; set; }

    // A warning begins at 80 or 90 % and ends one point lower, so that a drive near a limit does not change its colour
    // and its place on the bar again and again.
    public bool AlmostFull => Percentage >= (wasAlmostFull ? 89 : 90);
    public bool FillingUp => Percentage >= (wasFillingUp ? 79 : 80);
    private bool wasAlmostFull, wasFillingUp;
    public void Follow(DriveStat before) => (wasAlmostFull, wasFillingUp) = (before.AlmostFull, before.FillingUp);

    public static List<DriveStat> ReadAll()
    {
        var found = new List<DriveStat>();
        foreach (DriveInfo drive in DriveInfo.GetDrives().OrderBy(d => d.Name))
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                long total = drive.TotalSize;
                long free = drive.AvailableFreeSpace;
                found.Add(new DriveStat
                {
                    Name = drive.Name.TrimEnd('\\'),
                    Label = ReadLabel(drive),
                    Total = total,
                    Free = free,
                    Used = total - free,
                    Percentage = total > 0 ? (double)(total - free) / total * 100 : 0
                });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // one failing drive must not hide the others
            }
        }
        return found;
    }

    private static string ReadLabel(DriveInfo drive)
    {
        try { return drive.VolumeLabel.Trim(); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return ""; }
    }

    public static string FormatBytes(
        long bytes)
    {
        const double KB = 1024;
        const double MB = KB * 1024;
        const double GB = MB * 1024;
        const double TB = GB * 1024;

        if (bytes >= TB)
            return
                $"{bytes / TB:0.##} TB";

        if (bytes >= GB)
            return
                $"{bytes / GB:0.#} GB";

        if (bytes >= MB)
            return
                $"{bytes / MB:0.#} MB";

        return
            $"{bytes / KB:0.#} KB";
    }
}
