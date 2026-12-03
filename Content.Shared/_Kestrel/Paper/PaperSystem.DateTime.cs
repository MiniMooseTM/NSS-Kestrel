// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: the [datetime] paper tag, ported from Starlight (https://github.com/ss14Starlight/space-station-14).
// This is the rest of Goob's (partial) PaperSystem. Its Initialize subscribes OnDateTimeRequest and
// CleanUnfilledTags removes unfilled [datetime] tags (both lines marked "// Kestrel" there).

using Content.Shared._Kestrel.Time;
using Robust.Shared.Serialization;

namespace Content.Shared.Paper;

public sealed partial class PaperSystem
{
    [Dependency] private readonly KestrelStationTimeSystem _kestrelTime = default!;

    /// <summary>
    /// A player clicked a [datetime] button: replace that tag with the station date and shift time.
    /// </summary>
    private void OnDateTimeRequest(Entity<PaperComponent> entity, ref PaperDateTimeRequestMessage args)
    {
        var shift = _kestrelTime.GetShiftDuration();
        var formatted = Loc.GetString("kestrel-paper-datetime-format",
            ("date", _kestrelTime.GetDate()),
            ("time", $"{(int) shift.TotalHours:D2}:{shift.Minutes:D2}"));

        var newText = ReplaceNthDateTimeTag(entity.Comp.Content, args.DateTimeIndex, formatted);
        if (newText != entity.Comp.Content)
            SetContent(entity, newText);
    }

    /// <summary>
    /// Replaces the nth (zero-based) [datetime] tag in the text.
    /// </summary>
    private static string ReplaceNthDateTimeTag(string text, int index, string replacement)
    {
        const string tag = "[datetime]";
        var current = 0;
        var pos = 0;

        while (pos < text.Length)
        {
            var found = text.IndexOf(tag, pos, StringComparison.Ordinal);
            if (found == -1)
                break;

            if (current == index)
                return text[..found] + replacement + text[(found + tag.Length)..];

            current++;
            pos = found + tag.Length;
        }

        return text;
    }
}

/// <summary>
/// Sent by the paper window when a [datetime] button is clicked.
/// </summary>
[Serializable, NetSerializable]
public sealed class PaperDateTimeRequestMessage : BoundUserInterfaceMessage
{
    public readonly int DateTimeIndex;

    public PaperDateTimeRequestMessage(int dateTimeIndex)
    {
        DateTimeIndex = dateTimeIndex;
    }
}
