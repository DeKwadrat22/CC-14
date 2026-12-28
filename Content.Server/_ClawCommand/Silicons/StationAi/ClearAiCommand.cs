// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Administration;
using Content.Server.Silicons.StationAi;
using Content.Shared.Administration;
using Content.Shared.Silicons.StationAi;
using Robust.Shared.Console;

namespace Content.Server._ClawCommand.Silicons.StationAi;

/// <summary>
/// Claw Command - frees a station AI right away: ghosts its player, empties the core and reopens the job slot.
/// </summary>
[AdminCommand(AdminFlags.Moderator)]
public sealed partial class ClearAiCommand : LocalizedEntityCommands
{
    [Dependency] private StationAiSystem _stationAi = default!;
    [Dependency] private StationAiVacancySystem _vacancy = default!;

    public override string Command => "clearai";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var occupied = OccupiedAis();

        EntityUid brain;
        switch (args.Length)
        {
            case 0 when occupied.Count == 0:
                shell.WriteError(Loc.GetString("cmd-clearai-none"));
                return;
            case 0 when occupied.Count > 1:
                shell.WriteError(Loc.GetString("cmd-clearai-pick"));
                foreach (var ai in occupied)
                {
                    shell.WriteLine(Loc.GetString("cmd-clearai-entry",
                        ("id", EntityManager.GetNetEntity(ai)),
                        ("name", EntityManager.GetComponent<MetaDataComponent>(ai).EntityName)));
                }
                return;
            case 0:
                brain = occupied[0];
                break;
            case 1:
                if (!NetEntity.TryParse(args[0], out var net) || !EntityManager.TryGetEntity(net, out var picked))
                {
                    shell.WriteError(Loc.GetString("cmd-clearai-bad-id", ("id", args[0])));
                    return;
                }

                // Accept the core as well as the AI itself.
                brain = EntityManager.TryGetComponent<StationAiCoreComponent>(picked, out var core)
                        && _stationAi.TryGetHeld((picked.Value, core), out var held)
                    ? held.Value
                    : picked.Value;
                break;
            default:
                shell.WriteError(Loc.GetString("cmd-clearai-help"));
                return;
        }

        var name = EntityManager.GetComponent<MetaDataComponent>(brain).EntityName;
        if (!_vacancy.Vacate(brain, shell.Player))
        {
            shell.WriteError(Loc.GetString("cmd-clearai-not-ai", ("id", args.Length > 0 ? args[0] : name)));
            return;
        }

        shell.WriteLine(Loc.GetString("cmd-clearai-done", ("name", name)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length != 1)
            return CompletionResult.Empty;

        var options = OccupiedAis().Select(ai => new CompletionOption(
            EntityManager.GetNetEntity(ai).ToString(),
            EntityManager.GetComponent<MetaDataComponent>(ai).EntityName));
        return CompletionResult.FromHintOptions(options, Loc.GetString("cmd-clearai-arg"));
    }

    private List<EntityUid> OccupiedAis()
    {
        var list = new List<EntityUid>();
        var query = EntityManager.EntityQueryEnumerator<StationAiCoreComponent>();
        while (query.MoveNext(out var core, out var comp))
        {
            if (_stationAi.TryGetHeld((core, comp), out var held))
                list.Add(held.Value);
        }

        return list;
    }
}
