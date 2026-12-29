using Hydra.Platform.Linux;

namespace Tests.Setup;

// CopiedFiles compared by content: a record compares its list by reference
public sealed class SameFiles : IEqualityComparer<CopiedFiles>
{
    public static readonly SameFiles Comparer = new();

    public bool Equals(CopiedFiles? x, CopiedFiles? y) =>
        x is not null && y is not null && x.Paths.SequenceEqual(y.Paths) && x.Cut == y.Cut && x.NotLocal == y.NotLocal;

    public int GetHashCode(CopiedFiles obj) => obj.Paths.Count;
}
