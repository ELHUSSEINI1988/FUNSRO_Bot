using System;
using FunSro.Core.Network;

namespace FunSro.Core.Objects;

public sealed class FatigueStatus
{
    private readonly object _lock = new();

    private uint _secondsSpent;
    private byte _fullExpHours;
    private byte _totalRewardHours;
    private DateTime _lastUpdate;
    private bool _isActive;

    public void Update(uint secondsSpent, byte fullExpHours, byte totalRewardHours)
    {
        lock (_lock)
        {
            _secondsSpent = secondsSpent;
            _fullExpHours = fullExpHours;
            _totalRewardHours = totalRewardHours;
            _lastUpdate = DateTime.UtcNow;
            _isActive = fullExpHours > 0 && totalRewardHours >= fullExpHours;
        }
    }

    public FatigueSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            if (!_isActive)
                return new FatigueSnapshot(FatigueBonusState.Unknown, 0, 0, 0, 0);

            var elapsedSeconds = Math.Max(0L, (long)(DateTime.UtcNow - _lastUpdate).TotalSeconds);
            var secondsSpent = Math.Min(uint.MaxValue, (ulong)_secondsSpent + (ulong)elapsedSeconds);
            var fullExpSeconds = (ulong)_fullExpHours * 3600;
            var totalRewardSeconds = (ulong)_totalRewardHours * 3600;

            FatigueBonusState state;
            ulong remaining;
            if (secondsSpent < fullExpSeconds)
            {
                state = FatigueBonusState.Green;
                remaining = fullExpSeconds - secondsSpent;
            }
            else if (secondsSpent < totalRewardSeconds)
            {
                state = FatigueBonusState.Orange;
                remaining = totalRewardSeconds - secondsSpent;
            }
            else
            {
                state = FatigueBonusState.Black;
                remaining = 0;
            }

            return new FatigueSnapshot(state, (int)Math.Min(int.MaxValue, remaining), (uint)secondsSpent, _fullExpHours, _totalRewardHours);
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _secondsSpent = 0;
            _fullExpHours = 0;
            _totalRewardHours = 0;
            _lastUpdate = default;
            _isActive = false;
        }
    }

    /// <summary>
    ///     Parses a fatigue (VOZ) packet (opcodes 0x3122 / 0x3123) and updates the current status.
    /// </summary>
    internal static void Parse(Packet packet)
    {
        try
        {
            var bytes = packet.GetBytes();

            // Compact form: 0x3122 with a 4-byte payload (seconds:ushort, fullExpHours:byte, totalRewardHours:byte).
            if (packet.Opcode == 0x3122 && bytes.Length == 4)
            {
                var seconds = BitConverter.ToUInt16(bytes, 0);
                var fullExpHours = bytes[2];
                var totalRewardHours = bytes[3];

                if (IsValid(fullExpHours, totalRewardHours))
                {
                    Game.Fatigue.Update(seconds, fullExpHours, totalRewardHours);
                    Log.Debug($"VOZ fatigue updated: {seconds}s used, limits {fullExpHours}/{totalRewardHours}h.");

                    return;
                }
            }

            // Extended form: try the two known offsets (15 then 0, or the reverse depending on opcode).
            var offsets = packet.Opcode != 0x3122 ? new[] { 15, 0 } : new[] { 0, 15 };
            foreach (var offset in offsets)
            {
                if (TryRead(bytes, offset, out var seconds, out var fullExpHours, out var totalRewardHours))
                {
                    Game.Fatigue.Update(seconds, fullExpHours, totalRewardHours);

                    return;
                }
            }

            Game.Fatigue.Reset();
            Log.Debug($"Unable to parse fatigue packet {packet.HexCode}: unsupported payload length {bytes.Length}.");
        }
        catch (Exception ex)
        {
            Game.Fatigue.Reset();
            Log.Debug($"Unable to parse fatigue packet {packet.HexCode}: {ex.Message}");
        }
    }

    private static bool TryRead(byte[] bytes, int offset, out uint seconds, out byte fullExpHours, out byte totalRewardHours)
    {
        seconds = 0;
        fullExpHours = 0;
        totalRewardHours = 0;

        if (offset < 0 || bytes == null || bytes.Length < offset + 11)
            return false;

        seconds = BitConverter.ToUInt32(bytes, offset);
        fullExpHours = bytes[offset + 9];
        totalRewardHours = bytes[offset + 10];

        return IsValid(fullExpHours, totalRewardHours);
    }

    private static bool IsValid(byte fullExpHours, byte totalRewardHours)
        => fullExpHours > 0 && fullExpHours <= 24 && totalRewardHours >= fullExpHours && totalRewardHours <= 24;
}
