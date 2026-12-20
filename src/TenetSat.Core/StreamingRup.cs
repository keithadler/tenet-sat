using System.Runtime.CompilerServices;

namespace TenetSat;

/// <summary>Binary LRAT in proof order. Only one step's hints and literals are buffered.
/// ClauseDb retains the live clauses and applies deletions immediately.</summary>
internal sealed unsafe class StreamingRup(ClauseDb db)
{
    // With B = 2^24 and |lit| <= B/2, a free term is in [2.5B, 3.5B].
    // False contributes zero, true contributes 4B, two free terms at least 5B.
    // Four terms fit in uint and the sum over any clause fits in ulong.
    private const int Bias = 3 << 24;
    private const uint True = 4u << 24;
    private uint[] _values = [];
    private int _center;
    private int[] _trail = new int[256];
    private int _count;
    private readonly StepChecker _full = new(db);
    public long RatSteps => _full.RatSteps;
    public long Adds, Deletes;
    public bool Empty;

    private static uint Unknown(int lit) => (uint)(Bias + lit);

    // The dense table is a cache. For sparse/high variables use StepChecker's
    // ordinary per-variable representation instead of allocating two uint entries.
    private bool Grow(int v)
    {
        if (v >= 1 << 23) return false;
        int center = Math.Max(1024, (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)v + 1));
        var values = GC.AllocateUninitializedArray<uint>(2 * center + 1);
        for (int i = 0; i < values.Length; i++) values[i] = Unknown(i - center);
        values[center] = 0; // neutral padding
        _values = values;
        _center = center;
        _count = 0;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Assign(int lit, ref uint zero)
    {
        if (_count == _trail.Length) Array.Resize(ref _trail, _count * 2);
        _trail[_count++] = lit;
        Unsafe.Add(ref zero, lit) = True;
        Unsafe.Add(ref zero, -lit) = 0;
    }

    // Select once per step. Value-type specialization keeps the choice
    // outside the hot loop, including when learned variables grow the table.
    private readonly struct Direct { }
    private readonly struct Lookahead { }
    private const int LookaheadMaxVariable = (1 << 17) - 1; // ~1 MiB centered table

    private bool Rup<TMode>(ReadOnlySpan<int> clause, ref byte* cursor, byte* end) where TMode : struct
    {
        if ((_values.Length == 0 || db.MaxVariable > _center) && !Grow(db.MaxVariable))
            return false;
        byte* p = cursor;
        var a = _values;
        int mid = _center;
        // Add tracks every literal before Rup starts. The table covers
        // [-MaxVariable, MaxVariable], including the zero padding.
        ref uint zero = ref a[mid];
        for (int i = 0; i < _count; i++)
        {
            int l = _trail[i];
            Unsafe.Add(ref zero, l) = Unknown(l);
            Unsafe.Add(ref zero, -l) = Unknown(-l);
        }
        _count = 0;
        foreach (int l in clause)
        {
            if (a[mid + l] == True) goto Proven; // tautology
            Assign(-l, ref zero);
        }
        // Resolve one clause ahead so its lookup can overlap propagation.
        // Keep p just past the current hint for the conflict tail parser.
        bool ahead = typeof(TMode) == typeof(Lookahead);
        long entry = ahead ? Resolve(Read(ref p, end)) : 0;
        byte* after = p;
        for (long next = 0; ; entry = next, p = after)
        {
            if (!ahead) entry = Resolve(Read(ref after, end));
            if (entry == 0) return false;
            if (ahead) next = Resolve(Read(ref after, end));
            else p = after;
            if (entry < 0)
            {
                uint left = a[mid + ClauseDb.First(entry)], right = a[mid + (int)entry];
                uint pair = left + right;
                if (pair == 0) goto Proven;
                if (pair < True) Assign((int)pair - Bias, ref zero);
                else if (left != True && right != True) return false;
                continue;
            }
            var c = db.View(entry);
            if (c.IsNull) return false;
            ulong sum = 0;
            int len = c.Length - 1;
            // Streaming slabs pad to four terms, so the tail needs no branches.
            ref int first = ref c.Slab![c.Off];
            for (int j = 0; j < len; j += 4)
                sum += Unsafe.Add(ref zero, Unsafe.Add(ref first, j + 2)) +
                       Unsafe.Add(ref zero, Unsafe.Add(ref first, j + 3)) +
                       Unsafe.Add(ref zero, Unsafe.Add(ref first, j + 4)) +
                       Unsafe.Add(ref zero, Unsafe.Add(ref first, j + 5));
            if (sum == 0) goto Proven;
            if (sum >= True)
            {
                // A satisfied hint is a no-op. Avoid replaying its entire prefix.
                bool satisfied = false;
                for (int j = 0; j < len; j++)
                    if (a[mid + c[j + 1]] == True) { satisfied = true; break; }
                if (satisfied) continue;
                return false;
            }
            Assign((int)sum - Bias, ref zero);
        }
    Proven:
        // Even unused hints after a conflict must be structurally well formed.
        while (true)
        {
            if (p < end && *p == 0) { p++; break; }
            ulong raw = Read(ref p, end);
            if (raw == 0) break;
            if (raw == 1) throw new FormatException();
            if ((raw & 1) != 0) return false;
        }
        cursor = p;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long Resolve(ulong raw)
    {
        long id = (long)(raw >> 1);
        return (raw & 1) == 0 && id > 0 && id < db.MaxId ? db.Lookup(id) : 0;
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Literal(ref byte* p, byte* end)
    {
        if (BitConverter.IsLittleEndian && end - p >= 4)
        {
            uint w = Unsafe.ReadUnaligned<uint>(p);
            if ((w & 0x8080) != 0x8080)
            {
                int more = (int)((w >> 7) & 1);
                p += more + 1;
                return (w & 127) | ((w >> 1) & 0x3f80 & (uint)-more);
            }
            // Two continuation bytes imply at least three bytes. A fourth
            // continuation bit requires the full, bounds-checked decoder.
            if ((w & 0x80800000) != 0x80800000)
            {
                int more = (int)((w >> 23) & 1);
                p += more + 3;
                return (w & 127) | ((w >> 1) & 0x3f80) |
                    ((w >> 2) & 0x1fc000) | ((w >> 3) & 0xfe00000 & (uint)-more);
            }
        }
        return Read(ref p, end);
    }

    public string? Run(MappedFile proof)
    {
        const long window = 16L << 20;
        long consumed = 0;
        byte* start = proof.Ptr, p = start, end = start + proof.Length;
        int[] clause = new int[128];
        long[] hints = new long[256];
        try
        {
            while (p < end)
            {
                // Remap only between complete steps. A long step may exceed the
                // window and its hints may be reread before the view is released.
                if (p - start >= window)
                {
                    consumed += p - start;
                    proof.MapRemaining(consumed);
                    start = p = proof.Ptr;
                    end = start + (proof.Length - consumed);
                }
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
                while ((x = Literal(ref p, end)) != 0)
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
                bool ok = db.MaxVariable <= LookaheadMaxVariable
                    ? Rup<Lookahead>(lits, ref p, end)
                    : Rup<Direct>(lits, ref p, end);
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
        catch (FormatException) { return $"malformed binary LRAT near byte {consumed + (p - start)}"; }
    }
}
