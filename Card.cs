using System;
using System.Windows.Media;

namespace DynamicIsland;

public enum CardKind { Music, Notification, Volume, Brightness, Mic, Battery, Device, Download }

/// <summary>Одна «карточка» события в островке. Их может быть несколько одновременно.</summary>
public sealed class Card
{
    public string Key { get; set; } = "";
    public CardKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string AppName { get; set; } = "";
    public string RightText { get; set; } = "";
    public string Glyph { get; set; } = "";
    public bool GlyphIsText { get; set; }
    public Color AvatarColor { get; set; } = Colors.Gray;
    public Brush? Tint { get; set; }
    public ImageSource? Image { get; set; }
    public double Value { get; set; }
    public double Seconds { get; set; }
    public DateTime? Expires { get; set; }
}
