using System.Runtime.CompilerServices;

namespace TenetSat;

/// <summary>Binary LRAT in proof order. Only one step's hints and literals are buffered.
/// ClauseDb retains the live clauses and applies deletions immediately.</summary>
internal sealed unsafe class StreamingRup(ClauseDb db)
{
    // Each free literal contributes Free plus its signed 32-bit representation.
    // False contributes 0, true contributes 2*Free. Even int.MaxValue terms fit
    // in ulong. Only a unit can have a sum in [Free,2*Free). Ambiguous sums
    // (duplicates, satisfied hints etc.) are checked by the full step checker.
    private const ulong Free = 1UL << 32;
    private ulong[] _values = [];
    private int _center;
    private int[] _trail = new int[256];
    private int _count;
    private readonly StepChecker _full = new(db);
    public long RatSteps => _full.RatSteps;
    public long Adds, Deletes;
    public bool Empty;

    private static ulong Unknown(int lit) => Free + unchecked((uint)lit);

    // The dense table is a cache. For sparse/high variables use StepChecker's
    // ordinary per-variable representation instead of allocating two ulong entries.
    private bool Grow(int v)
    {
        if (v >= 1 << 23) return false;
        int center = Math.Max(1024, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)v + 1));
        var values = GC.AllocateUninitializedArray<ulong>(2 * center + 1);
        for (int i = 0; i < values.Length; i++) values[i] = Unknown(i - center);
        values[center] = 0; // neutral padding
        _values = values;
        _center = center;
        _count = 0;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Assign(int lit)
    {
        if (_count == _trail.Length) Array.Resize(ref _trail, _count * 2);
        _trail[_count++] = lit;
        _values[_center + lit] = 2 * Free;
        _values[_center - lit] = 0;
    }

    private bool Rup(ReadOnlySpan<int> clause, ref byte* cursor, byte* end)
    {
        if ((_values.Length == 0 || db.MaxVariable > _center) && !Grow(db.MaxVariable))
            return false;
        byte* p = cursor;
        var a = _values;
        int mid = _center;
        while (_count > 0)
        {
            int l = _trail[--_count];
            a[mid + l] = Unknown(l);
            a[mid - l] = Unknown(-l);
        }
        foreach (int l in clause)
        {
            if (a[mid + l] == 2 * Free) goto Proven; // tautology
            Assign(-l);
        }
        for (;;)
        {
            ulong raw = Read(ref p, end);
            if (raw == 0 || (raw & 1) != 0) return false;
            long id = (long)(raw >> 1);
            if (id >= db.MaxId) return false;
            var c = db.Get(id);
            if (c.IsNull) return false;
            ulong sum = 0;
            int len = c.Length - 1;
            var lits = c.Slab!.AsSpan(c.Off + 2, (len + 3) & ~3);
            for (int j = 0; j < len; j += 4)
                sum += a[mid + lits[j]] + a[mid + lits[j + 1]] +
                       a[mid + lits[j + 2]] + a[mid + lits[j + 3]];
            if (sum == 0) goto Proven;
            if (sum >= 2 * Free) return false;
            Assign(unchecked((int)sum));
        }
    Proven:
        // Even unused hints after a conflict must be structurally well formed.
        while (true)
        {
            ulong raw = Read(ref p, end);
            if (raw == 0) break;
            if (raw == 1) throw new FormatException();
            if ((raw & 1) != 0) return false;
        }
        cursor = p;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Read(ref byte* p, byte* end)
    {
        if (BitConverter.IsLittleEndian && end - p >= 4)
        {
            uint word = Unsafe.ReadUnaligned<uint>(p);
            int count = System.Numerics.BitOperations.TrailingZeroCount(~word & 0x80808080u) >> 3;
            if (count < 4)
            {
                p += count + 1;
                uint packed = (word & 127) | ((word >> 1) & 0x3f80) |
                              ((word >> 2) & 0x1fc000) | ((word >> 3) & 0xfe00000);
                return packed & ((1u << (7 * (count + 1))) - 1);
            }
        }
        if (!Scan.ReadVarint(ref p, end, out ulong x)) throw new FormatException();
        return x;
    }

    public string? Run(byte* start, long size)
    {
        byte* p = start, end = start + size;
        int[] clause = new int[128];
        long[] hints = new long[256];
        try
        {
            while (p < end)
            {
                int tag = *p++;
                ulong x;
                if (tag == 'd')
                {
                    while ((x = Read(ref p, end)) != 0)
                    {
                        if ((x & 1) != 0) throw new FormatException();
                        db.Remove((long)(x >> 1));
                    }
                    Deletes++;
                    continue;
                }
                if (tag != 'a') throw new FormatException();
                x = Read(ref p, end);
                if ((x & 1) != 0 || x == 0) throw new FormatException();
                long id = (long)(x >> 1);
                if (id <= db.MaxId) return $"step {id}: clause IDs must strictly increase (previous was {db.MaxId})";
                int n = 0, m = 0;
                while ((x = Read(ref p, end)) != 0)
                {
                    if (x < 2 || x >> 1 > Scan.MaxVar) throw new FormatException();
                    if (n == clause.Length) Array.Resize(ref clause, checked(n * 2));
                    int v = (int)(x >> 1);
                    clause[n++] = (x & 1) == 0 ? v : -v;
                }
                var lits = clause.AsSpan(0, n);
                // Only the full checker needs to materialize hints. Both paths
                // reject references to the newly added clause by ID.
                db.Add(id, lits);
                bool ok = Rup(lits, ref p, end);
                Adds++;
                if (!ok)
                {
                    while ((x = Read(ref p, end)) != 0)
                    {
                        if (x < 2) throw new FormatException();
                        if (m == hints.Length) Array.Resize(ref hints, checked(m * 2));
                        long h = (long)(x >> 1);
                        hints[m++] = (x & 1) == 0 ? h : -h;
                    }
                    if (!_full.Check(id, db.Get(id), hints.AsSpan(0, m), 0))
                        return $"step {id}: {_full.Error}";
                }
                Empty |= n == 0;
            }
            return null;
        }
        catch (FormatException) { return $"malformed binary LRAT near byte {p - start}"; }
    }
}
