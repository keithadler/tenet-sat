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

    private Hint Propagate(long hintId, long stepId, int stepIndex)
    {
        var c = LiveAt(hintId, stepId, stepIndex);
        if (c.IsNull) { Error = $"hint {hintId} is not a live clause"; return Hint.Bad; }
        // Branchless: every hint has one unassigned literal at an unpredictable position, so a
        // branch on "unassigned" mispredicted about once per hint. Masks are -1 (yes) or 0 (no).
        int unit = 0;     // the first unassigned literal
        int twoFree = 0;  // -1 once a second, different unassigned literal is seen
        int sat = 0;      // -1 once a true literal is seen
        int len = c.Length;
        for (int k = 1; k < len; k++)
        {
            int l = c[k];
            int x = ValueOf(Var(l));                       // 0, 1 or 2
            int free = (x - 1) >> 31;                      // x == 0
            int d = x ^ TrueValue(l);                      // 0 iff l is true; 0..3
            sat |= (d - 1) >> 31;
            int haveUnit = (unit | -unit) >> 31;           // unit != 0
            int diff = unit ^ l;
            twoFree |= free & haveUnit & ((diff | -diff) >> 31);
            unit |= l & free & ~haveUnit;
        }
        // A satisfied hint adds nothing; skipping it cannot help a step pass. It wins over
        // twoFree, as when the loop returned at the first true literal.
        if (sat != 0) return Hint.Satisfied;
        if (twoFree != 0) { Error = $"hint {hintId} is not unit"; return Hint.Bad; }
        if (unit == 0) return Hint.Conflict;
        Assign(unit);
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
        for (; i < hints.Length && hints[i] > 0; i++)
        {
            switch (Propagate(hints[i], id, stepIndex))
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
                switch (Propagate(hints[i], id, stepIndex))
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
