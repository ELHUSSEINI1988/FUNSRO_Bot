using FunSro.Core.Components;
using FunSro.Core.Objects.Spawn;

namespace FunSro.Core.Objects;

public class DialogState
{
    private uint _dialogNpcId;
    internal uint RequestedCloseNpcId = 0;

    internal uint RequestedNpcId = 0;
    // Direct bot packets do not pass through the client request handlers.
    internal void RequestClose(uint npcId)
    {
        if (_dialogNpcId != 0 && _dialogNpcId == npcId)
            RequestedCloseNpcId = npcId;
    }
    internal bool HasMatchingCloseRequest => _dialogNpcId != 0 && RequestedCloseNpcId == _dialogNpcId;
    public bool IsInDialog => _dialogNpcId != 0;
    public TalkOption TalkOption { get; set; }

    //Special trader shops with Bargain goods has started.
    public bool IsSpecialityTime { get; set; }

    public SpawnedNpc Npc
    {
        get => _dialogNpcId == 0 ? null : SpawnManager.GetEntity<SpawnedNpc>(_dialogNpcId);
        set => _dialogNpcId = value?.UniqueId ?? 0;
    }
}
