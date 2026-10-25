using System;

namespace TNBot.Core.Objects;

[Flags]
public enum AutoInverstType : byte
{
    None = 0,
    Beginner = 1,
    Helpful = 2,
}
