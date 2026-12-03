// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;

namespace Content.Shared._Kestrel.Admin;

/// <summary>
/// Raised on a Bluespace Technician when its admin uses the "Depart" action.
/// It lives in Shared because the action prototype names it with <c>!type:</c>, and the client loads that YAML too.
/// </summary>
public sealed partial class KestrelBluespaceDepartEvent : InstantActionEvent
{
}
