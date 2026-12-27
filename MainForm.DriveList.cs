using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DiskMonitor;

// Any number of drives in a limited space: the bar shows a few and "+N", the card scrolls its list.
public partial class MainForm
{
    private const int MostOnBar = 4;
    private const int MostRows = 4;           // more drives scroll
    private const int ScreenMargin = 16;      // the card never touches both screen edges
    private const float ScrollZone = 16;      // at the right edge of the card; the visible line is thinner
    private const float ScrollLine = 3, ShortestThumb = 24;

    private float listOffset; // how far the list is scrolled
    private bool scrolling;   // the scroll line is held with the mouse

    // ---- bar ----

    private List<DriveStat> barDrives = new();
    private int barMore; // drives that are not on the bar

    // Almost full drives come first, so they are never hidden behind "+N" while another drive is shown.
    private void ChooseBarDrives(int count)
    {
        barDrives = drives.OrderByDescending(d => d.AlmostFull).Take(count).OrderBy(drives.IndexOf).ToList();
        barMore = drives.Count - barDrives.Count;
    }

    private bool HiddenAlmostFull => drives.Count(d => d.AlmostFull) > barDrives.Count;

    // ---- card ----

    private float ListLength => drives.Count * ExpandedRowHeight;
    private float MostOffset => Math.Max(0, ListLength - ListHeight);
    private bool ListScrolls => MostOffset > 0;

    // Whole rows; fewer on a small screen, so that the power timer and the footer always fit.
    private int ListHeight
    {
        get
        {
            int rest = HeaderHeight + PowerTimerHeaderHeight + ExpandedFooterHeight + (powerTimerSectionExpanded ? PowerTimerContentHeight : 0);
            int height = TargetArea.Height;
            int fit = height <= 0 ? MostRows : (int)((height / Ui.Scale - ScreenMargin - rest) / ExpandedRowHeight);
            return ExpandedRowHeight * Math.Max(1, Math.Min(Math.Max(drives.Count, 1), Math.Min(MostRows, fit)));
        }
    }

    private void ScrollList(float offset)
    {
        offset = Math.Max(0, Math.Min(MostOffset, offset));
        if (offset == listOffset) return;
        listOffset = offset;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!expanded) return;
        StartCollapseTimer();
        ScrollList(listOffset - e.Delta / (float)SystemInformation.MouseWheelScrollDelta * ExpandedRowHeight); // touchpads send small steps
    }

    private bool ScrollWithKey(Keys key)
    {
        if (!ListScrolls) return false;
        switch (key)
        {
            case Keys.PageDown: ScrollList(listOffset + ListHeight); return true;
            case Keys.PageUp: ScrollList(listOffset - ListHeight); return true;
            case Keys.Home when !TypingMinutes: ScrollList(0); return true;
            case Keys.End when !TypingMinutes: ScrollList(MostOffset); return true;
        }
        return false;
    }

    private RectangleF ScrollThumb
    {
        get
        {
            float length = Math.Max(ShortestThumb, ListHeight * ListHeight / ListLength);
            return new RectangleF(W - 6 - ScrollLine, HeaderHeight + (ListHeight - length) * listOffset / MostOffset, ScrollLine, length);
        }
    }

    private bool OnScrollLine(PointF p) => expanded && ListScrolls && p.X >= W - ScrollZone && p.Y >= HeaderHeight && p.Y < HeaderHeight + ListHeight;

    // The held line follows the pointer with its middle.
    private void DragScrollLine(PointF p)
    {
        float length = ScrollThumb.Height;
        ScrollList((p.Y - HeaderHeight - length / 2) / (ListHeight - length) * MostOffset);
    }

    private void DrawList(Graphics g)
    {
        if (drives.Count == 0)
        {
            using var none = Theme.Regular(9.5f);
            Theme.Write(g, NoDrives, none, Theme.Quiet, new RectangleF(Pad, HeaderHeight, 200, ExpandedRowHeight));
            return;
        }
        listOffset = Math.Min(listOffset, MostOffset); // a drive was removed, or the list has more room now
        var state = g.Save();
        g.SetClip(new RectangleF(0, HeaderHeight, W, ListHeight), CombineMode.Intersect);
        using var main = DriveMain();
        float capacity = drives.Max(d => Theme.Width(g, FreeText(d), main)); // the capacities stand below each other
        for (int i = 0; i < drives.Count; i++)
        {
            float top = HeaderHeight + i * ExpandedRowHeight - listOffset;
            if (top > HeaderHeight - ExpandedRowHeight && top < HeaderHeight + ListHeight) DrawDrive(g, drives[i], top, capacity, i % 2 == 0 ? Theme.First : Theme.Second);
        }
        if (ListScrolls) Theme.Fill(g, ScrollThumb, ScrollLine / 2, scrolling ? Theme.Quiet : Theme.Track);
        g.Restore(state);
    }

    // In the footer while some drives are scrolled out of sight: how many there are, and which are almost full.
    private void DrawListSummary(Graphics g, RectangleF footer, Font font)
    {
        if (!ListScrolls) return;
        string count = $"{drives.Count} drives", which = FullLetters();
        float first = Theme.Width(g, count, font), gap = which == "" ? 0 : 12;
        footer.X += (footer.Width - first - gap - Theme.Width(g, which, font)) / 2;
        Theme.Write(g, count, font, Theme.Faint, footer);
        footer.X += first + gap;
        Theme.Write(g, which, font, Theme.Coral, footer);
    }

    private string FullLetters()
    {
        List<DriveStat> full = drives.Where(d => d.AlmostFull).ToList();
        return full.Count == 0 ? "" : (full.Count > 4 ? full.Count.ToString() : string.Join(", ", full.Select(d => d.Letter))) + " almost full";
    }
}
