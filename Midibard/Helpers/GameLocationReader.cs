using Dalamud.Utility;

using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

using Lumina.Excel.Sheets;

namespace MidiBard.Util;

/// <summary>Reads the local player's location from the game. Call on the framework thread.</summary>
public static unsafe class GameLocationReader
{
    // HousingManager.GetCurrentPlot: apartment building in the main division / subdivision
    private const sbyte ApartmentMainPlot = -128;
    private const sbyte ApartmentSubdivisionPlot = -127;

    /// <summary>The current location, or null when no character is logged in.</summary>
    public static GameLocation? GetCurrent()
    {
        var player = DalamudApi.ObjectTable.LocalPlayer;
        if (player == null)
            return null;

        var currentWorld = player.CurrentWorld.ValueNullable;
        var world = currentWorld?.Name.ToString() ?? string.Empty;
        var dataCenter = currentWorld is { } w ? GetDisplayDataCenterName(w) : string.Empty;
        var homeWorld = player.HomeWorld.ValueNullable?.Name.ToString() ?? string.Empty;

        // Housing
        int? ward = null, plot = null, room = null;
        bool isApartment = false, isSubdivision = false, isInside = false;
        var housing = HousingManager.Instance();
        if (housing != null)
        {
            isInside = housing->IsInside();
            var rawWard = housing->GetCurrentWard(); // 0-based, -1 outside housing
            if (rawWard >= 0)
            {
                ward = rawWard + 1;
                var rawPlot = housing->GetCurrentPlot();
                isApartment = rawPlot is ApartmentMainPlot or ApartmentSubdivisionPlot;
                isSubdivision = rawPlot == ApartmentSubdivisionPlot || housing->GetCurrentDivision() == 2;
                if (rawPlot >= 0)
                    plot = rawPlot + 1;
                var rawRoom = housing->GetCurrentRoom();
                if (rawRoom > 0)
                    room = rawRoom;
            }
        }

        // Zone: inside a house the territory is the interior, so name it after the house's original territory.
        var territoryId = isInside
            ? HousingManager.GetOriginalHouseTerritoryTypeId()
            : DalamudApi.ClientState.TerritoryType;
        string zone = string.Empty, region = string.Empty;
        if (DalamudApi.DataManager.GetExcelSheet<TerritoryType>().TryGetRow(territoryId, out var territory))
        {
            zone = territory.PlaceName.ValueNullable?.Name.ToString() ?? string.Empty;
            region = territory.PlaceNameRegion.ValueNullable?.Name.ToString() ?? string.Empty;
        }

        // Instance
        var uiState = UIState.Instance();
        var instanceId = uiState != null ? uiState->PublicInstance.InstanceId : 0;

        // Map coordinates mean nothing inside a house or apartment.
        float? x = null, y = null;
        if (!isInside)
        {
            var coords = MapUtil.GetMapCoordinates(player);
            x = coords.X;
            y = coords.Y;
        }

        return new GameLocation(
            world, dataCenter, homeWorld, zone, region,
            instanceId > 0 ? (int)instanceId : null,
            x, y, ward, plot, room, isApartment, isSubdivision);
    }

    /// <summary>
    /// The data center players know the world by. <c>World.DataCenter</c> is the <b>logical</b> DC: since the JP
    /// merge every JP world points to Elemental, while <c>World.Unknown0</c> keeps the original <b>display</b> DC
    /// (Elemental / Gaia / Mana / Meteor). Elsewhere both are equal. Same rule as MasterOfPuppets' WorldCatalog.
    /// </summary>
    private static string GetDisplayDataCenterName(World world)
    {
        var displayId = (uint)world.Unknown0;
        var dcId = displayId != 0 ? displayId : world.DataCenter.RowId;
        return DalamudApi.DataManager.GetExcelSheet<WorldDCGroupType>().GetRowOrDefault(dcId)?.Name.ToString()
               ?? string.Empty;
    }
}
