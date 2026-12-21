namespace TenetSat.Tests;

public class StreamingTests
{
    [Theory]
    [InlineData("3 0 1 2 0\n", true)]
    [InlineData("3 0 1 0\n", false)]
    [InlineData("3 1 0 1 0\n3 d 1 0\n4 0 3 2 0\n", true)]
    [InlineData("3 1 0 1 0\n3 d 3 0\n4 0 3 2 0\n", false)]
    [InlineData("3 0 1 3 0\n", false)]
    [InlineData("3 0 1 2 0\n3 0 1 2 0\n", false)]
    [InlineData("2 d 3 0\n3 0 1 2 0\n", true)]
    public void SequentialVerdicts(string proof, bool expected)
    {
        using var d = new TempDir();
        var result = LratChecker.Check(d.File("f", "p cnf 1 2\n1 0\n-1 0\n"),
            d.File("p", Gen.ToBinaryLrat(proof)), new CheckOptions { Threads = 1 });
        Assert.Equal(expected, result.Verified);
        Assert.True(result.Streaming);
    }

    [Fact]
    public void CompareWithBatchChecker()
    {
        using var d = new TempDir();
        var f = d.File("f", "p cnf 1024 6\n1 0\n-1 65 0\n-65 1023 0\n-1023 0\n3 4 0\n-3 4 0\n");
        var rng = new Random(1729);
        for (int i = 0; i < 500; i++)
        {
            string hints = string.Join(" ", Enumerable.Range(0, rng.Next(1,9)).Select(_ => rng.Next(1,10)));
            string proof = "7 65 0 1 2 0\n8 4 0 5 6 0\n8 d " + rng.Next(1,10) + " 0\n9 0 " +
                (i % 3 == 0 ? "7 3 4" : hints) + " 0\n";
            var bytes = Gen.ToBinaryLrat(proof);
            if (i % 7 == 0) Array.Resize(ref bytes, rng.Next(1, bytes.Length));
            string p = d.File("p",bytes);
            bool Check(int threads) => LratChecker.Check(f,p,new CheckOptions {Threads=threads}).Verified;
            Assert.Equal(Check(2), Check(1));
        }
    }

    [Theory]
    [InlineData(511, 1023)]
    [InlineData(512, 1023)]
    [InlineData(10001, 200000)]
    [InlineData(511, 1024)]
    public void BoundaryClauses(int length, int maxVar)
    {
        using var d = new TempDir();
        string clause = string.Join(" ", Enumerable.Range(1, length - 1).Select(v => -v));
        string units = string.Concat(Enumerable.Range(1, length - 1).Select(v => $"{v} 0\n"));
        string cnf = $"p cnf {maxVar} {length + 1}\n{units}{clause} {maxVar} 0\n-{maxVar} 0\n";
        string proof = $"{length + 2} 0 {string.Join(" ", Enumerable.Range(1, length + 1))} 0\n";
        var r = LratChecker.Check(d.File("f", cnf), d.File("p", Gen.ToBinaryLrat(proof)),
            new CheckOptions { Threads = 1 });
        Assert.True(r.Verified, r.Message);
        Assert.True(r.Streaming);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RejectsEveryTruncationOfFinalStep(int threads)
    {
        using var d = new TempDir();
        var f = d.File("f", "p cnf 1 2\n1 0\n-1 0\n");
        byte[] proof = Gen.ToBinaryLrat("4095 0 1 2 0\n");
        for (int i = 0; i < proof.Length; i++)
            Assert.False(LratChecker.Check(f, d.File("p", proof[..i]),
                new CheckOptions { Threads = threads }).Verified);
    }

    [Fact]
    public void LongLearnedClauseAndWideDeletion()
    {
        using var d = new TempDir();
        var proof = $"2 d 134217729 0\n3 {string.Join(" ", Enumerable.Range(1, 8193))} 0 1 0\n4 0 1 2 0\n";
        var r = LratChecker.Check(d.File("f", "p cnf 8193 2\n1 0\n-1 0\n"),
            d.File("p", Gen.ToBinaryLrat(proof)), new CheckOptions { Threads = 1, BatchBytes = 1 });
        Assert.True(r.Verified && r.Streaming, r.Message);
        Assert.Equal(2, r.Additions);
        Assert.Equal(1, r.Deletions);
    }

    [Fact]
    public void RatAndSparseVariablesRemainInStream()
    {
        using var d = new TempDir();
        string cnf = "p cnf 9000000 4\n-1 3 0\n3 2 0\n9000000 0\n-9000000 0\n";
        var r = LratChecker.Check(d.File("f", cnf),
            d.File("p", Gen.ToBinaryLrat("5 1 2 0 -1 2 0\n6 0 3 4 0\n")),
            new CheckOptions { Threads = 1 });
        Assert.True(r.Verified && r.Streaming, r.Message);
        Assert.Equal(1, r.RatSteps);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RejectsOverflowAfterConflict(int threads)
    {
        using var d = new TempDir();
        var bytes = Gen.ToBinaryLrat("3 0 1 2 0\n");
        byte[] malformed = [..bytes[..^1], ..Enumerable.Repeat((byte)128, 9), 2, 0];
        var r = LratChecker.Check(d.File("f", "p cnf 1 2\n1 0\n-1 0\n"),
            d.File("p", malformed), new CheckOptions { Threads = threads });
        Assert.False(r.Verified);
    }

    [Fact]
    public void StreamingRemapsAfterLongStepAndReportsAbsoluteOffset()
    {
        using var d = new TempDir();
        var formula = d.File("f", "p cnf 1 2\n1 0\n-1 0\n");
        // Delete a missing ID repeatedly. The next step begins off a page boundary.
        var final = Gen.ToBinaryLrat("3 0 1 2 0\n");
        int offset = (16 << 20) + 3;
        var data = new byte[offset + final.Length];
        data[0] = (byte)'d';
        Array.Fill(data, (byte)6, 1, offset - 2);
        final.CopyTo(data, offset);
        CheckResult Check() => LratChecker.Check(formula, d.File("p", data),
            new CheckOptions { Threads = 1 });
        Assert.True(Check().Verified);
        data[offset] = (byte)'!';
        var bad = Check();
        Assert.False(bad.Verified);
        Assert.Contains($"byte {offset + 1}", bad.Message);
    }

    [Fact]
    public void ReusedSlotsClearPaddingAndDoNotReviveDeletedIds()
    {
        using var d = new TempDir();
        var f = d.File("f", "p cnf 4 2\n1 0\n-1 0\n");
        const string prefix = "3 1 2 3 4 0 1 0\n3 d 3 0\n4 1 0 1 0\n";
        bool Check(int id) => LratChecker.Check(f,
            d.File("p", Gen.ToBinaryLrat(prefix + $"5 0 {id} 2 0\n")),
            new CheckOptions { Threads = 1 }).Verified;
        Assert.True(Check(4));
        Assert.False(Check(3));
    }

    [Theory]
    [InlineData(8388607)]
    [InlineData(-8388607)]
    public void DenseAssignmentBoundary(int lit)
    {
        using var d = new TempDir();
        var f = d.File("f", $"p cnf 8388607 3\n{lit} 0\n{lit} 1 2 0\n{-lit} 0\n");
        var r = LratChecker.Check(f, d.File("p", Gen.ToBinaryLrat("4 0 1 2 3 0\n")),
            new CheckOptions { Threads = 1 });
        Assert.True(r.Verified, r.Message);
    }

    [Theory]
    [InlineData(63)]
    [InlineData(-64)]
    [InlineData(8191)]
    [InlineData(-8192)]
    [InlineData(1048575)]
    [InlineData(-1048576)]
    [InlineData(134217728)]
    public void LearnedLiteralDecoderBoundaries(int lit)
    {
        using var d = new TempDir();
        // Assume -lit, forcing the matching original unit to conflict.
        // The second step needs the learned clause with its original sign.
        var f = d.File("f", $"p cnf {Math.Abs(lit)} 2\n{lit} 0\n{-lit} 0\n");
        foreach (int l in new[] { lit, -lit })
        {
            var bytes = Gen.ToBinaryLrat($"3 {l} 0 1 0\n4 0 3 2 0\n");
            var r = LratChecker.Check(f, d.File("p", bytes), new CheckOptions { Threads = 1 });
            Assert.Equal(l == lit, r.Verified);
        }
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(1, -2)]
    [InlineData(-1, 2)]
    [InlineData(-1, -2)]
    [InlineData(-8388608, 2)]
    public void InlinePairsPreserveSignsAndDeletion(int a, int b)
    {
        using var d = new TempDir();
        var f = d.File("f", $"p cnf {Math.Max(2, Math.Abs(a))} 3\n{a} {b} 0\n{-a} 0\n{-b} 0\n");
        bool Check(string proof) => LratChecker.Check(f, d.File("p", Gen.ToBinaryLrat(proof)),
            new CheckOptions { Threads = 1 }).Verified;
        Assert.True(Check("4 0 2 1 3 0\n"));
        Assert.True(Check("4 0 3 1 2 0\n"));
        Assert.False(Check("3 d 1 1 0\n4 0 2 1 3 0\n"));
        Assert.False(Check("4 0 1 2 3 0\n"));
    }

    [Fact]
    public void InlineLearnedPairDoesNotSurviveDeletion()
    {
        using var d = new TempDir();
        var f = d.File("f", "p cnf 2 3\n1 0\n-1 0\n2 0\n");
        bool Check(string steps) => LratChecker.Check(f,
            d.File("p", Gen.ToBinaryLrat($"4 1 -2 0 1 0\n{steps}5 0 3 4 2 0\n")),
            new CheckOptions { Threads = 1 }).Verified;
        Assert.True(Check(""));
        Assert.False(Check("4 d 4 0\n"));
    }

    [Theory]
    [InlineData(131071)]
    [InlineData(131072)]
    public void HintModeHandlesGrowthAndConflictTails(int v)
    {
        using var d = new TempDir();
        var f = d.File("f", $"p cnf {v} 2\n1 0\n-1 0\n");
        bool Check(byte[] bytes) => LratChecker.Check(f, d.File("p", bytes),
            new CheckOptions { Threads = 1 }).Verified;
        string prefix = $"3 1 0 1 2 0\n4 1 {v} 0 3 0\n";
        Assert.True(Check(Gen.ToBinaryLrat(prefix + "5 0 3 2 1 0\n")));
        Assert.False(Check(Gen.ToBinaryLrat(prefix + "5 0 3 5 2 0\n")));
        var proof = Gen.ToBinaryLrat(prefix + "5 0 3 2 0\n");
        proof[^1] = 0x80;
        Assert.False(Check(proof));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    public void BufferedProofRefillsAtStepBoundaries(int split)
    {
        using var d = new TempDir();
        var formula = d.File("f", "p cnf 1 2\n1 0\n-1 0\n");
        var final = Gen.ToBinaryLrat("64 1 0 1 0\n65 0 64 2 0\n");
        int offset = (1 << 20) - split;
        var data = new byte[offset + final.Length];
        // Short deletions leave complete terminators near the block edge.
        int i = 0;
        if ((offset & 1) != 0) { data[i++] = (byte)'d'; data[i++] = 6; data[i++] = 0; }
        for (; i < offset; i += 2) data[i] = (byte)'d';
        final.CopyTo(data, offset);
        CheckResult Check() => LratChecker.Check(formula, d.File("p", data),
            new CheckOptions { Threads = 1 });
        Assert.True(Check().Verified);
        data[^1] = 0x80;
        Assert.False(Check().Verified);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(257)]
    [InlineData(514)]
    public void PropagationHandlesPaddedTailsAndTrailGrowth(int n)
    {
        using var d = new TempDir();
        var ids = Enumerable.Range(1, n);
        string units = string.Concat(ids.Select(i => $"{i} 0\n"));
        string conflict = string.Join(" ", ids.Select(i => -i));
        var f = d.File("f", $"p cnf {n} {n + 1}\n{units}{conflict} 0\n");
        bool Check(IEnumerable<int> hints) => LratChecker.Check(f,
            d.File("p", Gen.ToBinaryLrat($"{n + 2} 0 {string.Join(" ", hints)} 0\n")),
            new CheckOptions { Threads = 1 }).Verified;
        Assert.True(Check(ids.Skip(1).Append(n + 1).Append(1)));
        Assert.False(Check(ids.Skip(2).Append(n + 1).Append(1)));
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(8191)]
    [InlineData(8192)]
    [InlineData(1048575)]
    [InlineData(1048576)]
    [InlineData(134217727)]
    [InlineData(134217728)]
    public void PackedHintsRespectIdWidthAndFollowingBytes(int id)
    {
        using var d = new TempDir();
        var formula = d.File("f", "p cnf 1 2\n1 0\n-1 0\n");
        // Both hints name learned units. The bytes of the second hint
        // must not contribute to the first, even across a width change.
        bool Check(int first, int threads) => LratChecker.Check(formula, d.File("p",
            Gen.ToBinaryLrat($"{id} 1 0 1 0\n{id + 1} -1 0 2 0\n{id + 2} 0 {first} {id + 1} 1 2 0\n")),
            new CheckOptions { Threads = threads }).Verified;
        foreach (int threads in new[] { 1, 2 })
        {
            Assert.True(Check(id, threads));
            Assert.False(Check(id - 1, threads));
            Assert.False(Check(id + 2, threads));
        }
    }

    [Fact]
    public void HintWidthSamplingPreservesTheFirstHintAndTerminator()
    {
        using var d = new TempDir();
        string filler = string.Concat(Enumerable.Repeat("1 0\n", 63));
        var f = d.File("f", $"p cnf 8 72\n{filler}" +
            string.Concat(Enumerable.Range(1, 8).Select(i => $"{i} 0\n")) +
            "-1 -2 -3 -4 -5 -6 -7 -8 0\n");
        bool Check(int first) => LratChecker.Check(f, d.File("p",
            Gen.ToBinaryLrat($"73 0 {first} 65 66 67 68 69 70 71 72 0\n")),
            new CheckOptions { Threads = 1 }).Verified;
        Assert.True(Check(64));
        Assert.False(Check(65));
    }

    [Theory]
    [InlineData(8191)]
    [InlineData(8192)]
    [InlineData(65536)]
    public void ShortHintPageChecksDeletionsAndCurrentId(int id)
    {
        using var d = new TempDir();
        string filler = string.Concat(Enumerable.Repeat("1 0\n", 63));
        var f = d.File("f", $"p cnf 8 72\n{filler}" +
            string.Concat(Enumerable.Range(1, 8).Select(i => $"{i} 0\n")) +
            "-1 -2 -3 -4 -5 -6 -7 -8 0\n");
        bool Check(string prefix, int first) => LratChecker.Check(f, d.File("p",
            Gen.ToBinaryLrat($"{prefix}{id} 0 {first} 65 66 67 68 69 70 71 72 0\n")),
            new CheckOptions { Threads = 1 }).Verified;
        Assert.True(Check("", 64));
        Assert.False(Check("72 d 64 0\n", 64));
        Assert.False(Check("", id));
    }
}
