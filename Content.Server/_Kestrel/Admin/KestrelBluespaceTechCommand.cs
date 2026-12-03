// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Kestrel.Admin;

/// <summary>
/// bstech: spawn in as a Bluespace Technician where you are, or depart if you already are one.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelBluespaceTechCommand : LocalizedEntityCommands
{
    [Dependency] private readonly KestrelBluespaceTechSystem _bluespaceTech = default!;

    public override string Command => "bstech";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (!_bluespaceTech.TryToggle(player, out var error))
            shell.WriteError(Loc.GetString(error));
    }
}
