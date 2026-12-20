using System.Runtime.CompilerServices;

namespace TenetSat;

/// <summary>
/// A view of one stored clause. <c>c[0]</c> is the deletion stamp (the batch-local index of
/// the step that deletes it, or <see cref="ClauseDb.Live"/>), <c>c[1..Length-1]</c> are the
/// literals. The clause lives inside a large shared int array (a slab), so millions of
/// clauses cost the garbage collector a handful of objects instead of millions.
/// </summary>
public readonly struct Clause
{
    internal readonly int[]? Slab;
    // Layout in the slab: [Off] = Length (1 + literal count), [Off + 1] = stamp, [Off + 2 ..] = literals.
    internal readonly int Off;

    internal Clause(int[] slab, int off) { Slab = slab; Off = off; }

    public bool IsNull => Slab is null;
    /// <summary>1 + the number of literals, as for the old int[] form.</summary>
    public int Length => Slab![Off];

    public ref int this[int k]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ref Slab![Off + 1 + k];
    }

    /// <summary>Copy as [stamp, literals...].</summary>
    public int[] ToArray()
    {
        var a = new int[Length];
        Array.Copy(Slab!, Off + 1, a, 0, a.Length);
        return a;
    }
}

/// <summary>
/// Clauses written one after another by a single thread. While it is being written it may
/// grow (and move); once handed to <see cref="ClauseDb.RegisterSlab"/> it never changes size.
/// </summary>
internal sealed class ClauseBuffer
{
    public int[] Data;
    public int Used;
    public int Clauses;

    public ClauseBuffer(int capacity = 1 << 16) => Data = GC.AllocateUninitializedArray<int>(Math.Max(16, capacity));

    /// <summary>Starts empty on an existing array (a recycled slab); its contents are overwritten.</summary>
    public ClauseBuffer(int[] reuse) => Data = reuse;

    /// <summary>Starts a clause; returns its offset.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Begin()
    {
        if (Used + 2 > Data.Length) Grow(2);
        int off = Used;
        Data[off + 1] = ClauseDb.Live;
        Used += 2;
        return off;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Push(int lit)
    {
        if (Used == Data.Length) Grow(1);
        Data[Used++] = lit;
    }

    /// <summary>Finishes the clause started at <paramref name="off"/>.</summary>
    public void End(int off)
    {
        Data[off] = Used - off - 1;
        Clauses++;
    }

    private void Grow(int need)
    {
        long size = Math.Max((long)Data.Length * 2, (long)Used + need);
        if (size > Array.MaxLength) throw new InsufficientMemoryException("a parse chunk needs more than 2^31 ints; use a smaller --batch-mb");
        var bigger = GC.AllocateUninitializedArray<int>((int)size);
        Array.Copy(Data, bigger, Used);
        Data = bigger;
    }

    /// <summary>Offset of the clause after the one at <paramref name="off"/>.</summary>
    public int Next(int off) => off + 1 + Data[off];
}

/// <summary>
/// Live clauses indexed by clause ID, in pages so that fully deleted ID ranges give their
/// memory back. A page holds 64-bit handles (slab number + 1, offset), not object
/// references, so the garbage collector has nothing to scan in it. A slab is dropped once
/// every clause in it has been removed.
///
/// Threading contract: a batch runs an add phase, a stamp phase, a check phase and a remove
/// phase, one after another. Within a phase many threads may work at once, but adds, removes
/// and reads never overlap each other. Slabs are registered single-threaded, before the adds
/// that use them. <see cref="Add"/> and <see cref="Remove"/> are the single-threaded forms.
/// </summary>
public sealed class ClauseDb
{
    public const int Live = int.MaxValue;

    private const int PageBits = 16;
    private const int PageSize = 1 << PageBits;
    private const int PageMask = PageSize - 1;

    private long[]?[] _pages = new long[]?[64];
    // One counter per page and per slab, spaced a cache line apart so threads working on
    // neighbouring ones do not contend.
    private const int CounterShift = 4;
    private int[] _liveInPage = new int[64 << CounterShift];

    private int[]?[] _slabs = new int[]?[256];
    /// <summary>Arrays of slabs whose clauses have all been removed, for reuse by later parses.</summary>
    // One bin per power-of-two size: chunk buffers are allocated in those sizes, so a dead
    // slab always fits a later chunk of the same class.
    private readonly System.Collections.Concurrent.ConcurrentBag<int[]>[] _recycled =
        Enumerable.Range(0, 32).Select(_ => new System.Collections.Concurrent.ConcurrentBag<int[]>()).ToArray();
    public long SlabsRecycled, SlabsReused;
    private int[] _liveInSlab = new int[256 << CounterShift];
    private int _slabCount;

    // Single-threaded adds go into a fixed-size slab that is registered when it is started.
    private const int SeqSlabInts = 1 << 22;
    // Binary streaming sums four terms per iteration. Padding is invisible
    // through Clause.Length and never exposed to the general step checker.
    internal bool Streaming { get; init; }
    // Padded size classes for learned clauses. Slab indices are never reused,
    // so a freed slab invalidates its cached handles without a list traversal.
    private readonly Stack<long>?[] _slots = new Stack<long>?[65];
    internal long OriginalLimit = long.MaxValue;
    internal int MaxVariable { get; private set; }
    private int[]? _seq;
    private int _seqIndex, _seqUsed;

    public long MaxId { get; private set; }
    public long LiveCount { get; private set; }
    public long PeakLiveCount { get; private set; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Clause Get(long id)
    {
        long h = Lookup(id);
        return h == 0 ? default : View(h);
    }

    // Negative entries hold two signed literals directly in the ID page.
    // The first fits in 31 signed bits (Scan.MaxVar), leaving the sign tag.
    // Positive entries are slab handles, zero means absent.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int First(long h) => (int)(h >> 32) << 1 >> 1;

    // Borrow only for a single streaming step, after Add and before any
    // deletion. All positive two-byte hints are then strictly older IDs.
    internal long[]? ShortHintPage => MaxId >= 8192 ? _pages[0] : null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal long Lookup(long id)
    {
        if (id <= 0) return 0;
        long p = id >> PageBits;
        var pages = _pages;
        if (p >= pages.Length) return 0;
        var page = pages[p];
        return page is null ? 0 : page[(int)(id & PageMask)];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Clause View(long h)
    {
        // Only the general checker needs a stamped view of inline clauses.
        if (h < 0) return Expand(h);
        var slab = _slabs[(int)(h >> 32) - 1];
        return slab is null ? default : new Clause(slab, (int)h);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Clause Expand(long h) => new(new int[] { 3, Live, First(h), (int)h }, 0);

    /// <summary>
    /// Single-threaded. Makes <paramref name="data"/> a slab holding <paramref name="clauses"/>
    /// clauses that are about to be added; returns its number.
    /// </summary>
    internal int RegisterSlab(int[] data, int clauses)
    {
        int si = _slabCount++;
        if (si == _slabs.Length)
        {
            Array.Resize(ref _slabs, si * 2);
            Array.Resize(ref _liveInSlab, (si * 2) << CounterShift);
        }
        _slabs[si] = data;
        _liveInSlab[si << CounterShift] = clauses;
        return si;
    }

    /// <summary>Single-threaded add of a clause given by its literals.</summary>
    public void Add(long id, ReadOnlySpan<int> literals)
    {
        if (Streaming && literals.Length == 2)
        {
            int a = literals[0], b = literals[1];
            MaxVariable = Math.Max(MaxVariable, Math.Max(Math.Abs(a), Math.Abs(b)));
            SetEntry(id, long.MinValue | ((long)a << 32) | (uint)b);
            return;
        }
        int padding = Streaming ? (-literals.Length & 3) : 0;
        int need = checked(literals.Length + padding + 2);
        int bin = (need - 2) >> 2;
        if (id > OriginalLimit && bin < _slots.Length && _slots[bin] is { } slots)
        {
            while (slots.TryPop(out long h))
            {
                int si = (int)(h >> 32) - 1;
                if (_slabs[si] is { } storage)
                {
                    Store(id, literals, padding, si, storage, (int)h);
                    return;
                }
            }
        }
        if (_seq is null || need > _seq.Length - _seqUsed)
        {
            // Smaller slabs let a sequential proof release deleted runs earlier.
            const int streamInts = 1 << 18;
            if (Streaming && _seq != null && _liveInSlab[_seqIndex << CounterShift] == 0)
                _slabs[_seqIndex] = null;
            _seq = Streaming ? (need <= streamInts ? TakeArray(streamInts) : new int[need])
                             : new int[Math.Max(SeqSlabInts, need)];
            _seqUsed = 0;
            _seqIndex = RegisterSlab(_seq, 0);
        }
        Store(id, literals, padding, _seqIndex, _seq, _seqUsed);
        _seqUsed += need;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Store(long id, ReadOnlySpan<int> literals, int padding, int si, int[] storage, int off)
    {
        storage[off] = literals.Length + 1;
        storage[off + 1] = Live;
        var dest = storage.AsSpan(off + 2, literals.Length);
        if (Streaming)
        {
            int max = MaxVariable;
            for (int j = 0; j < literals.Length; j++)
            {
                int lit = literals[j];
                dest[j] = lit;
                max = Math.Max(max, Math.Abs(lit));
            }
            MaxVariable = max;
            storage.AsSpan(off + 2 + literals.Length, padding).Clear();
        }
        else literals.CopyTo(dest);

        _liveInSlab[si << CounterShift]++;

        SetEntry(id, Handle(si, off));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetEntry(long id, long entry)
    {
        EnsureCapacity(id);
        var page = _pages[id >> PageBits] ??= new long[PageSize];
        int i = (int)(id & PageMask);
        if (page[i] == 0)
        {
            _liveInPage[(id >> PageBits) << CounterShift]++;
            if (++LiveCount > PeakLiveCount) PeakLiveCount = LiveCount;
        }
        else if (page[i] > 0) ReleaseFromSlab(page[i]);
        page[i] = entry;
    }

    public void Remove(long id)
    {
        if (id <= 0) return;
        long p = id >> PageBits;
        if (p >= _pages.Length) return;
        var page = _pages[p];
        if (page is null) return;
        int i = (int)(id & PageMask);
        long h = page[i];
        if (h == 0) return;
        page[i] = 0;
        LiveCount--;
        if (h > 0 && id > OriginalLimit)
        {
            int[] slab = _slabs[(int)(h >> 32) - 1]!;
            int bin = (slab[(int)h] + 2) >> 2;
            if (bin < _slots.Length)
            {
                var slots = _slots[bin] ??= new Stack<long>();
                if (slots.Count < 16384) slots.Push(h);
            }
        }
        if (h > 0) ReleaseFromSlab(h);
        if (--_liveInPage[p << CounterShift] == 0) _pages[p] = null;
    }

    /// <summary>Single-threaded. Makes room so that concurrent adds up to this ID never resize.</summary>
    public void EnsureCapacity(long maxId)
    {
        long p = maxId >> PageBits;
        if (p >= _pages.Length)
        {
            int n = _pages.Length;
            while (n <= p) n = checked(n * 2);
            Array.Resize(ref _pages, n);
            Array.Resize(ref _liveInPage, n << CounterShift);
        }
        if (maxId > MaxId) MaxId = maxId;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long Handle(int slab, int off) => ((long)(slab + 1) << 32) | (uint)off;

    /// <summary>
    /// Thread-safe against other concurrent adds of different IDs. Needs
    /// <see cref="EnsureCapacity"/> and <see cref="RegisterSlab"/> first. The caller counts its
    /// adds per page in <paramref name="runPage"/>/<paramref name="runCount"/> (start both at 0)
    /// and must call <see cref="FlushRun"/> at the end; IDs arrive in increasing order, so this
    /// turns one shared-counter update per clause into one per page.
    /// </summary>
    internal void AddConcurrent(long id, int slab, int off, ref long runPage, ref int runCount)
    {
        long p = id >> PageBits;
        if (p != runPage) { FlushRun(runPage, runCount); runPage = p; runCount = 0; }
        var page = Volatile.Read(ref _pages[p]);
        if (page is null)
        {
            var fresh = new long[PageSize];
            page = Interlocked.CompareExchange(ref _pages[p], fresh, null) ?? fresh;
        }
        page[(int)(id & PageMask)] = Handle(slab, off);
        runCount++;
    }

    internal void FlushRun(long runPage, int runCount)
    {
        if (runCount != 0) Interlocked.Add(ref _liveInPage[runPage << CounterShift], runCount);
    }

    /// <summary>Thread-safe against other concurrent removes. Returns whether the clause was there.</summary>
    internal bool RemoveConcurrent(long id)
    {
        if (id <= 0) return false;
        long p = id >> PageBits;
        if (p >= _pages.Length) return false;
        var page = Volatile.Read(ref _pages[p]);
        if (page is null) return false;
        long h = Interlocked.Exchange(ref page[(int)(id & PageMask)], 0);
        if (h == 0) return false;
        ReleaseFromSlab(h);
        if (Interlocked.Decrement(ref _liveInPage[p << CounterShift]) == 0) Volatile.Write(ref _pages[p], null);
        return true;
    }

    private void ReleaseFromSlab(long h)
    {
        int si = (int)(h >> 32) - 1;
        // The single-threaded slab still being filled is never dropped.
        ref int count = ref _liveInSlab[si << CounterShift];
        int remaining = Streaming ? --count : Interlocked.Decrement(ref count);
        if (remaining == 0 && !(si == _seqIndex && _seq is not null))
        {
            // Nothing can reach this slab any more: every handle into it has been removed.
            var dead = Interlocked.Exchange(ref _slabs[si], null);
            if (dead is not null && (dead.Length & (dead.Length - 1)) == 0)
            {
                _recycled[System.Numerics.BitOperations.Log2((uint)dead.Length)].Add(dead);
                Interlocked.Increment(ref SlabsRecycled);
            }
        }
    }

    /// <summary>A recycled slab array with room for at least <paramref name="ints"/> ints, or a new one.</summary>
    internal int[] TakeArray(int ints)
    {
        int bin = System.Numerics.BitOperations.Log2(System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(16, ints)));
        // An exact-size bin first, then one size up (wastes at most half of it).
        for (int b = bin; b <= Math.Min(30, bin + 1); b++)
            if (_recycled[b].TryTake(out var a)) { Interlocked.Increment(ref SlabsReused); return a; }
        return GC.AllocateUninitializedArray<int>(1 << bin);
    }

    /// <summary>Single-threaded. Accounts for clauses added or removed by the concurrent forms.</summary>
    internal void NoteLiveDelta(long delta)
    {
        LiveCount += delta;
        if (LiveCount > PeakLiveCount) PeakLiveCount = LiveCount;
    }

    /// <summary>Visits every stored clause with ID below <paramref name="idLimit"/>.</summary>
    internal bool All(long idLimit, Func<long, Clause, bool> predicate)
    {
        var pages = _pages;
        long lastPage = Math.Min(pages.Length - 1, (idLimit - 1) >> PageBits);
        for (long p = 0; p <= lastPage; p++)
        {
            var page = pages[p];
            if (page is null) continue;
            long baseId = p << PageBits;
            for (int i = 0; i < PageSize; i++)
            {
                long h = page[i];
                if (h == 0) continue;
                long id = baseId + i;
                if (id >= idLimit) return true;
                var clause = View(h);
                if (!clause.IsNull && !predicate(id, clause)) return false;
            }
        }
        return true;
    }
}
