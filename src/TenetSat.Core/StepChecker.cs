using System.Runtime.CompilerServices;

namespace TenetSat;

/// <summary>
/// Checks single LRAT addition steps. One instance per worker thread; it only reads
/// the shared <see cref="ClauseDb"/>.
///
/// Every hint must be a clause that is live at this step. Under the current assignment it
/// must be unit or falsified, or satisfied: a satisfied hint adds nothing and is skipped,
/// as lrat-check, lrat-trim and cake_lpr do (CaDiCaL proofs contain such hints). A hint
/// with two unassigned literals and no true one rejects the step.
/// </summary>
internal sealed class StepChecker
{
    private enum Hint { Unit, Conflict, Satisfied, Bad }

    private readonly ClauseDb _db;
    // The current assignment, one byte per variable: 0 unassigned, 1 the variable is true,
    // 2 it is false. Every assigned variable is on the trail, and Check clears them from it at
    // the start of each step. One byte per variable keeps the array in L1 for most formulas,
    // and one load answers both "is l true" and "is l false".
    private byte[] _val = new byte[4096];
    private int[] _trail = new int[256];   // variables assigned in the current step, in order
    private int _trailLen;
    private readonly HashSet<long> _candidates = new();

    public string? Error;
    public long RatSteps;

    public StepChecker(ClauseDb db) => _db = db;

    /// <summary>The literal's variable. Branchless: a literal's sign is close to random, so a
    /// branch on it mispredicts often (it was the hottest spot in a one-thread profile).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Var(int lit)
    {
        int s = lit >> 31;
        return (lit ^ s) - s;
    }

    /// <summary>The value of <c>_val[Var(lit)]</c> that makes the literal true: 1 if positive, 2 if negative.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TrueValue(int lit) => 1 + (int)((uint)lit >> 31);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ValueOf(int v)
    {
        var a = _val;
        return (uint)v < (uint)a.Length ? a[v] : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsTrue(int lit) => ValueOf(Var(lit)) == TrueValue(lit);

    /// <summary>Makes the literal true. Its variable must be unassigned or already have that value.</summary>
    private void Assign(int lit)
    {
        int v = Var(lit);
        if (v >= _val.Length) Array.Resize(ref _val, Math.Max(v + 1, _val.Length * 2));
        _val[v] = (byte)TrueValue(lit);
        if (_trailLen == _trail.Length) Array.Resize(ref _trail, _trailLen * 2);
        _trail[_trailLen++] = v;
    }

    private void Unassign(int downTo)
    {
        var a = _val;
        var t = _trail;
        while (_trailLen > downTo) a[t[--_trailLen]] = 0;
    }

    /// <summary>A clause usable by the step with this ID at this batch-local index, or null.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Clause LiveAt(long hintId, long stepId, int stepIndex)
    {
        if (hintId >= stepId) return default;          // IDs increase, so this means "added later"
        var c = _db.Get(hintId);
        if (c.IsNull || c[0] <= stepIndex) return default; // never existed, or deleted earlier
        return c;
    }

    private Hint Propagate(long hintId, Clause c)
    {
        if (c.IsNull) { Error = $"hint {hintId} is not a live clause"; return Hint.Bad; }
        // Accumulate the bits present and absent in unassigned literals.
        // A bit in both masks means two distinct literals differ there.
        // Repeated copies of one literal still make a unit, including negatives.
        int ones = 0, zeros = 0, sat = 0;
        var literals = c.Slab!.AsSpan(c.Off + 2, c.Length - 1);
        foreach (int l in literals)
        {
            int x = ValueOf(Var(l));
            int free = (x - 1) >> 31; // all bits set only when unassigned
            ones |= l & free;
            zeros |= ~l & free;
            sat |= ((x ^ TrueValue(l)) - 1) >> 31;
        }
        // Satisfaction takes precedence even when other literals are free.
        if (sat != 0) return Hint.Satisfied;
        if ((ones & zeros) != 0) { Error = $"hint {hintId} is not unit"; return Hint.Bad; }
        // Literals are nonzero, so no set bits means every literal was false.
        if (ones == 0) return Hint.Conflict;
        Assign(ones);
        return Hint.Unit;
    }

    public bool Check(long id, Clause clause, ReadOnlySpan<long> hints, int stepIndex)
    {
        Unassign(0); // the previous step's assignment, including one that returned early

        // Assume the negation of the clause. A tautology is trivially implied.
        for (int k = 1; k < clause.Length; k++)
        {
            int l = clause[k];
            if (IsTrue(l)) return true;
            Assign(-l);
        }

        int i = 0;
        // Clause liveness is fixed for this step. Resolve the next lookup
        // early, but only validate it if the current hint did not conflict.
        Clause next = hints.Length > 0 && hints[0] > 0 ? LiveAt(hints[0], id, stepIndex) : default;
        for (; i < hints.Length && hints[i] > 0; i++)
        {
            var current = next;
            if (i + 1 < hints.Length && hints[i + 1] > 0)
                next = LiveAt(hints[i + 1], id, stepIndex);
            switch (Propagate(hints[i], current))
            {
                case Hint.Conflict: return true;
                case Hint.Bad: return false;
            }
        }

        // No conflict from the plain hints: this must be a RAT step on the first literal.
        if (clause.Length == 1) { Error = "hints do not derive the empty clause"; return false; }
        RatSteps++;
        int negPivot = -clause[1];

        _candidates.Clear();
        for (int k = i; k < hints.Length; k++)
            if (hints[k] < 0) _candidates.Add(-hints[k]);

        // Every live clause containing the negated pivot must be listed as a candidate.
        // This scans the whole database, so RAT-heavy proofs are slow here.
        long missing = 0;
        bool complete = _db.All(id, (cid, c) =>
        {
            if (c[0] <= stepIndex) return true;
            for (int k = 1; k < c.Length; k++)
                if (c[k] == negPivot)
                {
                    if (_candidates.Contains(cid)) return true;
                    missing = cid;
                    return false;
                }
            return true;
        });
        if (!complete) { Error = $"RAT check: clause {missing} contains the negated pivot but is not listed"; return false; }

        int baseTrail = _trailLen;
        while (i < hints.Length)
        {
            long cid = -hints[i++];
            var c = LiveAt(cid, id, stepIndex);
            if (c.IsNull) { Error = $"RAT candidate {cid} is not a live clause"; return false; }

            bool conflict = false;
            for (int k = 1; k < c.Length; k++)
            {
                int l = c[k];
                if (l == negPivot) continue;
                if (IsTrue(l)) { conflict = true; break; } // resolvent already satisfied
                if (!IsTrue(-l)) Assign(-l);
            }
            for (; i < hints.Length && hints[i] > 0; i++)
            {
                if (conflict) continue;
                switch (Propagate(hints[i], LiveAt(hints[i], id, stepIndex)))
                {
                    case Hint.Conflict: conflict = true; break;
                    case Hint.Bad: return false;
                }
            }
            if (!conflict) { Error = $"RAT candidate {cid}: hints do not reach a conflict"; return false; }

            Unassign(baseTrail);
        }
        return true;
    }
}
