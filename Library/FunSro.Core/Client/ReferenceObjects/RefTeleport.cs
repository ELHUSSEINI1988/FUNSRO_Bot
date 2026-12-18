using System.Collections.Generic;
using System.Linq;
using FunSro.Core.Objects;

namespace FunSro.Core.Client.ReferenceObjects;

public class RefTeleport : IReference<uint>
{
    public bool Load(ReferenceParser parser)
    {
        //Skip disabled
        if (!parser.TryParse(0, out Service) || Service == 0)
            return false;

        //Skip invalid ID (PK)
        if (!parser.TryParse(1, out ID))
            return false;

        //Skip invalid CodeName
        if (!parser.TryParse(2, out CodeName))
            return false;

        parser.TryParse(3, out AssocRefObjId);
        parser.TryParse(4, out ZoneName128);
        // Native text may encode the 16-bit region as a signed SQL smallint.
        // Parsing directly as ushort silently mapped those destinations to region 0.
        if (!parser.TryParse(5, out int region) || region < short.MinValue || region > ushort.MaxValue)
            return false;
        GenRegionID = unchecked((ushort)region);
        parser.TryParse(6, out GenPos_X);
        parser.TryParse(7, out GenPos_Z);
        parser.TryParse(8, out GenPos_Y);
        parser.TryParse(9, out GenAreaRadius);
        parser.TryParse(10, out CanBeResurrectPos);
        parser.TryParse(11, out CanGotoResurrectPos);

        return true;
    }

    /// <summary>
    ///     Gets the links.
    /// </summary>
    /// <returns></returns>
    public List<RefTeleportLink> GetLinks()
    {
        return Game.ReferenceManager.TeleportLinks.Where(tl => tl.OwnerTeleport == ID).ToList();
    }

    /// <summary>
    ///     Gets the position of the teleporter.
    /// </summary>
    /// <returns></returns>
    public Position GetPosition()
    {
        return new Position(GenRegionID, GenPos_X, GenPos_Y, GenPos_Z);
    }

    public Position GetApproachPosition()
    {
        return CalculateApproachPosition(GetPosition(), Character?.TeleportObjectPosition);
    }

    internal static Position CalculateApproachPosition(Position arrival, Position? physical)
    {
        if (!physical.HasValue) return arrival;

        var npcPosition = physical.Value;
        if (npcPosition.Region.Id != arrival.Region.Id || npcPosition.WorldId != arrival.WorldId
            || npcPosition.LayerId != arrival.LayerId)
            return arrival;

        const float npcSelectionApproachDistance = 4f;
        var distance = npcPosition.DistanceTo(arrival);
        if (!double.IsFinite(distance) || distance <= npcSelectionApproachDistance) return arrival;

        // Keep the validated NavMesh endpoint just outside the NPC collision centre,
        // but close enough for the server to accept native selection after arrival.
        var fraction = npcSelectionApproachDistance / (float)distance;
        return new Position(npcPosition.X + (arrival.X - npcPosition.X) * fraction,
            npcPosition.Y + (arrival.Y - npcPosition.Y) * fraction)
        {
            ZOffset = arrival.ZOffset,
            WorldId = arrival.WorldId,
            LayerId = arrival.LayerId,
        };
    }

    #region Fields

    public byte Service;
    public uint ID;
    public string CodeName;
    public string AssocRefObjCodeName;
    public uint AssocRefObjId;
    public string ZoneName128;
    public ushort GenRegionID;
    public short GenPos_X;
    public short GenPos_Y;
    public short GenPos_Z;
    public short GenAreaRadius;
    public byte CanBeResurrectPos;
    public byte CanGotoResurrectPos;
    public string ZoneName => Game.ReferenceManager.GetTranslation(ZoneName128);
    public RefObjChar Character => Game.ReferenceManager.GetRefObjChar(AssocRefObjId);

    public uint PrimaryKey => ID;

    #endregion Fields
}
