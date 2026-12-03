// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: the [datetime] paper tag, ported from Starlight (https://github.com/ss14Starlight/space-station-14).

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Client.Paper.UI;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Utility;

namespace Content.Client._Kestrel.Paper;

/// <summary>
/// Turns [datetime] tags into buttons. Clicking one asks the server to write in the station date and
/// shift time (see PaperSystem.DateTime.cs).
/// </summary>
public sealed class DateTimeTagHandler : IMarkupTagHandler
{
    public string Name => "datetime";

    private static int _dateTimeCounter;

    /// <summary>Set by PaperWindow so the button matches the text height.</summary>
    public static float FontLineHeight { get; set; } = 16.0f;

    /// <summary>Resets numbering before the paper is drawn again.</summary>
    public static void ResetDateTimeCounter() => _dateTimeCounter = 0;

    public void PushDrawContext(MarkupNode node, MarkupDrawingContext context) { }
    public void PopDrawContext(MarkupNode node, MarkupDrawingContext context) { }
    public string TextBefore(MarkupNode node) => "";
    public string TextAfter(MarkupNode node) => "";

    public bool TryCreateControl(MarkupNode node, [NotNullWhen(true)] out Control? control)
    {
        var btn = new Button
        {
            Text = Loc.GetString("kestrel-paper-datetime-button"),
            MinSize = new Vector2(120, FontLineHeight + 4),
            MaxHeight = FontLineHeight + 4,
            Margin = new Thickness(1, 2, 1, 2),
            StyleClasses = { "ButtonSquare" },
            TextAlign = Label.AlignMode.Center,
        };

        btn.Name = $"datetime_{_dateTimeCounter++}";

        btn.OnPressed += _ =>
        {
            var parent = btn.Parent;
            while (parent is not null and not PaperWindow)
                parent = parent.Parent;

            if (parent is PaperWindow paperWindow)
                paperWindow.SendDateTimeRequest(CountDateTimeButtonsBefore(btn));
        };

        control = btn;
        return true;
    }

    /// <summary>
    /// Which [datetime] tag a button stands for: the number of date buttons before it on the page.
    /// </summary>
    private static int CountDateTimeButtonsBefore(Control clicked)
    {
        var root = clicked;
        while (root.Parent != null)
            root = root.Parent;

        var count = 0;
        var found = false;
        CountRecursive(root, clicked, ref count, ref found);
        return found ? count : 0;
    }

    private static void CountRecursive(Control control, Control target, ref int count, ref bool found)
    {
        if (found)
            return;

        if (control is Button btn && btn.Name?.StartsWith("datetime_") == true)
        {
            if (control == target)
            {
                found = true;
                return;
            }

            count++;
        }

        foreach (var child in control.Children)
            CountRecursive(child, target, ref count, ref found);
    }
}
